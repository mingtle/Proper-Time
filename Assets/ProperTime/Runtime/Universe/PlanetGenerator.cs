using System;
using System.Collections.Generic;
using ProperTime.Core;
using ProperTime.Physics;

namespace ProperTime.Universe
{
    public enum PlanetType { Rocky, SuperEarth, IceGiant, GasGiant }

    [Serializable]
    public struct PlanetData
    {
        public ulong Seed;
        public int Index;
        public PlanetType Type;
        public double MassEarth;        // [M⊕]
        public double RadiusEarth;      // [R⊕]
        public double Albedo;
        public OrbitalElements Orbit;   // 항성 기준
        public double EquilibriumTemperature; // [K]
        public double SurfaceGravity;   // [m/s²]
        public double EscapeVelocity;   // [m/s]
        public bool InHabitableZone;
        public bool RetainsHydrogen;    // 수소 대기 유지 가능 (거대 가스행성)
        public bool RetainsNitrogen;    // 질소 대기 유지 가능 (지구형 대기)
        public bool RetainsCarbonDioxide;

        public double GM => MassEarth * Constants.EarthGM;
        public double RadiusMeters => RadiusEarth * Constants.EarthRadius;
    }

    public static class PlanetGenerator
    {
        // Chen & Kipping (2017) 관측 기반 질량–반지름 관계
        private const double TerranLimit = 2.04;     // M⊕
        private const double NeptunianLimit = 131.6; // M⊕ (0.414 M♃)
        private const double DeuteriumLimit = 4130;  // M⊕ (~13 M♃, 이보다 무거우면 갈색왜성)
        private static readonly double NeptunianCoeff = Math.Pow(TerranLimit, 0.279 - 0.589);
        private static readonly double JovianCoeff = NeptunianCoeff * Math.Pow(NeptunianLimit, 0.589 + 0.044);

        public static double RadiusFromMass(double massEarth)
        {
            if (massEarth < TerranLimit) return Math.Pow(massEarth, 0.279);
            if (massEarth < NeptunianLimit) return NeptunianCoeff * Math.Pow(massEarth, 0.589);
            return JovianCoeff * Math.Pow(massEarth, -0.044); // 거대행성은 무거워져도 거의 안 커진다
        }

        public static PlanetType Classify(double massEarth)
        {
            if (massEarth < TerranLimit) return PlanetType.Rocky;
            if (massEarth < 10) return PlanetType.SuperEarth;
            if (massEarth < NeptunianLimit) return PlanetType.IceGiant;
            return PlanetType.GasGiant;
        }

        /// <summary>복사 평형 온도: T = T★·√(R★/2a)·(1−A)^¼</summary>
        public static double EquilibriumTemperature(in StarData star, double semiMajorAxisMeters, double albedo) =>
            star.Temperature * Math.Sqrt(star.RadiusMeters / (2.0 * semiMajorAxisMeters)) * Math.Pow(1.0 - albedo, 0.25);

        /// <summary>
        /// 진스 탈출 기준: 탈출속도가 기체 분자 열속도의 6배 이상이면 수십억 년간 대기를 유지한다.
        /// 대기 상층(외기권)은 평형온도보다 훨씬 뜨거우므로 약 4배로 근사한다.
        /// 이 근사로 지구(N₂ 유지·H₂ 상실), 화성(CO₂만 유지), 달(대기 없음)이 실제와 맞게 나온다.
        /// </summary>
        public static bool RetainsGas(double escapeVelocity, double equilibriumTemperature, double molecularMassAmu)
        {
            double exosphereTemp = 4.0 * equilibriumTemperature;
            double thermal = Math.Sqrt(3.0 * Constants.Boltzmann * exosphereTemp / (molecularMassAmu * Constants.AtomicMassUnit));
            return escapeVelocity >= 6.0 * thermal;
        }

        public static PlanetData Build(in StarData star, int index, ulong seed, double massEarth, double albedo,
                                       OrbitalElements orbit)
        {
            double radiusEarth = RadiusFromMass(massEarth);
            double gm = massEarth * Constants.EarthGM;
            double r = radiusEarth * Constants.EarthRadius;
            double teq = EquilibriumTemperature(star, orbit.SemiMajorAxis, albedo);
            double vesc = Math.Sqrt(2.0 * gm / r);
            double aAU = orbit.SemiMajorAxis / Constants.AU;

            return new PlanetData
            {
                Seed = seed,
                Index = index,
                Type = Classify(massEarth),
                MassEarth = massEarth,
                RadiusEarth = radiusEarth,
                Albedo = albedo,
                Orbit = orbit,
                EquilibriumTemperature = teq,
                SurfaceGravity = gm / (r * r),
                EscapeVelocity = vesc,
                InHabitableZone = aAU >= star.HabitableZoneInnerAU && aAU <= star.HabitableZoneOuterAU,
                RetainsHydrogen = RetainsGas(vesc, teq, 2.016),
                RetainsNitrogen = RetainsGas(vesc, teq, 28.014),
                RetainsCarbonDioxide = RetainsGas(vesc, teq, 44.01),
            };
        }

        /// <summary>항성 시드로부터 행성계를 결정론적으로 생성.</summary>
        public static PlanetData[] Generate(in StarData star)
        {
            var rng = new DeterministicRandom(Hash.Combine(star.Seed, 0x504C414E4554UL));
            int count = Math.Min(rng.Poisson(4.0), 12);
            var result = new List<PlanetData>(count);

            double minA = Math.Max(0.02, 3.0 * star.Radius * Constants.SunRadius / Constants.AU);
            double aAU = Math.Max(minA, rng.LogRange(0.03, 0.4) * Math.Sqrt(star.Mass));

            for (int i = 0; i < count; i++)
            {
                // 궤도 간격: 이웃 궤도의 주기비가 대략 1.5~3 (실제 다중 행성계에서 관측되는 안정 간격)
                if (i > 0) aAU *= rng.Range(1.4, 2.3);
                if (aAU > 200) break;

                bool beyondFrost = aAU > star.FrostLineAU;
                double mass;
                if (beyondFrost)
                    mass = rng.NextDouble() < 0.5 ? rng.LogRange(10, 3000) : rng.LogRange(0.05, 15);
                else
                    mass = rng.NextDouble() < 0.03 ? rng.LogRange(100, 1500) : rng.LogRange(0.03, 12); // 3%: 뜨거운 목성
                mass = Math.Min(mass, DeuteriumLimit);

                double albedo = Classify(mass) == PlanetType.GasGiant || Classify(mass) == PlanetType.IceGiant
                    ? rng.Range(0.3, 0.5)
                    : rng.Range(0.1, 0.4);

                var orbit = new OrbitalElements
                {
                    SemiMajorAxis = aAU * Constants.AU,
                    Eccentricity = Math.Min(rng.Rayleigh(0.05), 0.6),
                    Inclination = rng.Rayleigh(1.5 * Constants.Deg2Rad),
                    LongitudeOfAscendingNode = rng.Range(0, Constants.TwoPi),
                    ArgumentOfPeriapsis = rng.Range(0, Constants.TwoPi),
                    MeanAnomalyAtEpoch = rng.Range(0, Constants.TwoPi),
                    Epoch = 0,
                    Mu = star.GM + mass * Constants.EarthGM,
                };

                result.Add(Build(star, i, Hash.Combine(star.Seed, i), mass, albedo, orbit));
            }
            return result.ToArray();
        }
    }
}
