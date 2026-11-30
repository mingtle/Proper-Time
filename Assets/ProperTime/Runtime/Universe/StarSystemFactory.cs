using System;
using ProperTime.Core;
using ProperTime.Physics;
using Unity.Mathematics;

namespace ProperTime.Universe
{
    /// <summary>
    /// 별 주소(StarRef) → 실제로 날아다닐 수 있는 항성계 (천체·궤도·자전·지형·대기).
    /// 태양은 실제 태양계 데이터, 나머지는 시드로 결정론적으로 생성한다.
    /// </summary>
    public static class StarSystemFactory
    {
        private const double GasConstant = 8.314462618; // J/(mol·K)

        public static PlanetarySystem Build(in StarRef star)
        {
            if (star.IsSun) return SolarSystemData.Create();

            var s = star.Star;
            var sys = new PlanetarySystem();
            var rng = new DeterministicRandom(Hash.Combine(s.Seed, 0x524F54UL));
            var starBody = sys.Add(new CelestialBody
            {
                Name = star.Name,
                GM = s.GM,
                Radius = Math.Max(s.RadiusMeters, 1e4),
                IsStar = true,
                Temperature = s.Temperature,
                Color = World.StarfieldBuilder.TemperatureToColor(s.Temperature).gamma,
                Rotation = RandomRotation(ref rng, new double3(0, 0, 1), rng.Range(10, 40) * Constants.Day),
                Metadata = s,
            });

            var planets = PlanetGenerator.Generate(s);
            for (int i = 0; i < planets.Length; i++)
            {
                var p = planets[i];
                bool giant = p.Type == PlanetType.GasGiant || p.Type == PlanetType.IceGiant;
                var prng = new DeterministicRandom(Hash.Combine(p.Seed, 0x5350494EUL));
                double period = giant ? prng.Range(9, 18) * 3600 : prng.LogRange(10, 120) * 3600;
                double3 orbitNormal = OrbitNormal(p.Orbit);

                var body = sys.Add(new CelestialBody
                {
                    Name = $"{star.Name}{(char)('b' + i)}",
                    GM = p.GM,
                    Radius = p.RadiusMeters,
                    Parent = starBody,
                    Orbit = p.Orbit,
                    Temperature = p.EquilibriumTemperature,
                    Rotation = RandomRotation(ref prng, orbitNormal, period),
                    Metadata = p,
                });

                if (!giant)
                {
                    SetAtmosphere(body, p);
                    bool oceanWorld = p.InHabitableZone && p.RetainsNitrogen;
                    body.Terrain = oceanWorld
                        ? new TerrestrialTerrain(p.Seed, body.Radius)
                        : new CrateredTerrain(p.Seed, body.Radius)
                        {
                            // 두꺼운 대기는 작은 운석을 태우고 풍화로 크레이터를 지운다
                            CraterProbability = body.AtmosphereDensity > 0.1 ? 0.25 : 0.65,
                            ReliefHeight = 3000 * Math.Pow(1.0 / Math.Max(p.SurfaceGravity / 9.81, 0.2), 0.5),
                        };
                }
            }
            return sys;
        }

        /// <summary>
        /// 대기: 표면 기압은 행성 질량에 대략 비례한다고 가정 (지구 1 bar).
        /// 스케일 높이 H = R·T / (M·g), 밀도 ρ = P·M / (R·T)  — 이상기체 법칙.
        /// 질소를 붙잡지 못하고 이산화탄소만 남는 행성은 화성처럼 옅은 CO₂ 대기.
        /// </summary>
        public static void SetAtmosphere(CelestialBody body, in PlanetData p)
        {
            double pressure, molarMass;
            if (p.RetainsNitrogen)
            {
                pressure = 101325 * math.clamp(p.MassEarth, 0.05, 90);
                molarMass = 0.029;
            }
            else if (p.RetainsCarbonDioxide)
            {
                pressure = 600 * math.clamp(p.MassEarth / 0.107, 0.1, 10);
                molarMass = 0.044;
            }
            else return;

            // 온실효과: 기압이 높을수록 표면이 평형온도보다 따뜻하다 (지구 +33 K)
            double surfaceT = p.EquilibriumTemperature + 33 * Math.Pow(pressure / 101325, 0.3);
            body.AtmosphereDensity = pressure * molarMass / (GasConstant * surfaceT);
            body.AtmosphereScaleHeight = GasConstant * surfaceT / (molarMass * p.SurfaceGravity);
        }

        private static double3 OrbitNormal(in OrbitalElements o) => new double3(
            Math.Sin(o.LongitudeOfAscendingNode) * Math.Sin(o.Inclination),
            -Math.Cos(o.LongitudeOfAscendingNode) * Math.Sin(o.Inclination),
            Math.Cos(o.Inclination));

        /// <summary>자전축: 궤도 법선에서 최대 약 30° 기울어진 임의 방향 (태양계 행성들과 비슷한 분포)</summary>
        private static RotationModel RandomRotation(ref DeterministicRandom rng, double3 orbitNormal, double periodSeconds)
        {
            double tilt = Math.Min(rng.Rayleigh(15 * Constants.Deg2Rad), 60 * Constants.Deg2Rad);
            double azimuth = rng.Range(0, Constants.TwoPi);
            double3 a = math.normalize(math.cross(orbitNormal, math.abs(orbitNormal.z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0)));
            double3 b = math.cross(orbitNormal, a);
            double3 pole = math.normalize(orbitNormal * Math.Cos(tilt) + (a * Math.Cos(azimuth) + b * Math.Sin(azimuth)) * Math.Sin(tilt));
            double3 eq = CoordinateTransforms.EclipticToEquatorial(pole);
            CoordinateTransforms.ToRaDec(eq, out double ra, out double dec);
            return new RotationModel(ra, dec, rng.Range(0, 360), 360.0 * Constants.Day / periodSeconds);
        }
    }
}
