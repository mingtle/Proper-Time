using System;
using ProperTime.Core;

namespace ProperTime.Universe
{
    public enum SpectralClass { O, B, A, F, G, K, M }

    public enum StellarStage { MainSequence, Giant, Supergiant, WhiteDwarf, NeutronStar, BlackHole }

    /// <summary>주계열성 데이터. 값은 태양 단위(Mass, Luminosity, Radius).</summary>
    [Serializable]
    public struct StarData
    {
        public ulong Seed;
        public double Mass;          // [M☉]
        public double Luminosity;    // [L☉]
        public double Radius;        // [R☉]
        public double Temperature;   // [K]
        public double MainSequenceLifetime; // [yr]
        public double Age;           // [yr]
        public SpectralClass Class;
        public StellarStage Stage;

        public bool IsGiant => Stage == StellarStage.Giant || Stage == StellarStage.Supergiant;

        public double GM => Mass * Constants.SunGM;
        public double RadiusMeters => Radius * Constants.SunRadius;

        /// <summary>보수적 생명가능지대 (액체 물이 가능한 거리) [AU].</summary>
        public double HabitableZoneInnerAU => Math.Sqrt(Luminosity / 1.1);
        public double HabitableZoneOuterAU => Math.Sqrt(Luminosity / 0.53);

        /// <summary>설선(frost line): 이보다 바깥에서 얼음이 응결해 거대행성이 잘 생긴다 [AU].</summary>
        public double FrostLineAU => 2.7 * Math.Sqrt(Luminosity);
    }

    public static class StarGenerator
    {
        // 크루파(Kroupa 2001) 초기질량함수: dN/dm ∝ m^-α
        //   0.08–0.5 M☉ : α = 1.3
        //   0.5–100 M☉  : α = 2.3
        // 실제 우주처럼 별의 약 3/4이 적색왜성(M형)이 된다.
        public const double MinMass = 0.08, BreakMass = 0.5, MaxMass = 100.0;
        private const double Alpha1 = 1.3, Alpha2 = 2.3;
        private static readonly double LowSegmentWeight;

        static StarGenerator()
        {
            // 두 구간이 BreakMass에서 연속이 되도록 계수를 맞춘 뒤 각 구간의 적분 비율을 구한다
            double k2 = Math.Pow(BreakMass, Alpha2 - Alpha1);
            double w1 = PowerIntegral(MinMass, BreakMass, Alpha1);
            double w2 = k2 * PowerIntegral(BreakMass, MaxMass, Alpha2);
            LowSegmentWeight = w1 / (w1 + w2);
        }

        private static double PowerIntegral(double a, double b, double alpha) =>
            (Math.Pow(b, 1 - alpha) - Math.Pow(a, 1 - alpha)) / (1 - alpha);

        private static double SamplePowerLaw(double a, double b, double alpha, double u)
        {
            double p = 1 - alpha;
            double lo = Math.Pow(a, p), hi = Math.Pow(b, p);
            return Math.Pow(lo + u * (hi - lo), 1.0 / p);
        }

        public static double SampleKroupaMass(ref DeterministicRandom rng)
        {
            bool low = rng.NextDouble() < LowSegmentWeight;
            double u = rng.NextDouble();
            return low ? SamplePowerLaw(MinMass, BreakMass, Alpha1, u)
                       : SamplePowerLaw(BreakMass, MaxMass, Alpha2, u);
        }

        /// <summary>주계열 질량–광도 관계 (구간별 거듭제곱 근사).</summary>
        public static double MainSequenceLuminosity(double m)
        {
            if (m < 0.43) return 0.23 * Math.Pow(m, 2.3);
            if (m < 2.0) return Math.Pow(m, 4.0);
            if (m < 55.0) return 1.4 * Math.Pow(m, 3.5);
            return 32000.0 * m;
        }

        /// <summary>주계열 질량–반지름 관계.</summary>
        public static double MainSequenceRadius(double m) => m < 1.0 ? Math.Pow(m, 0.8) : Math.Pow(m, 0.57);

        /// <summary>슈테판–볼츠만 법칙 L = 4πR²σT⁴ 을 태양 단위로 정리한 것.</summary>
        public static double EffectiveTemperature(double luminosity, double radius) =>
            Constants.SunTemperature * Math.Pow(luminosity / (radius * radius), 0.25);

        public static SpectralClass Classify(double t)
        {
            if (t >= 30000) return SpectralClass.O;
            if (t >= 10000) return SpectralClass.B;
            if (t >= 7500) return SpectralClass.A;
            if (t >= 6000) return SpectralClass.F;
            if (t >= 5200) return SpectralClass.G;
            if (t >= 3700) return SpectralClass.K;
            return SpectralClass.M;
        }

        public static StarData FromMass(double mass, ulong seed = 0, double age = 4.6e9)
        {
            double l = MainSequenceLuminosity(mass);
            double r = MainSequenceRadius(mass);
            double t = EffectiveTemperature(l, r);
            return new StarData
            {
                Seed = seed,
                Mass = mass,
                Luminosity = l,
                Radius = r,
                Temperature = t,
                MainSequenceLifetime = 1e10 * Math.Pow(mass, -2.5),
                Age = age,
                Class = Classify(t),
            };
        }

        /// <summary>은하 원반의 나이. 별 생성률이 일정했다고 보고 나이를 0~이 값에서 균등하게 뽑는다.</summary>
        public const double DiskAge = 10.0e9;

        /// <summary>거성 단계 길이 = 주계열 수명의 약 10% (헬륨 연소까지 포함한 대략값)</summary>
        public const double GiantPhaseFraction = 0.1;

        public static StarData Generate(ulong seed)
        {
            var rng = new DeterministicRandom(seed);
            double mass = SampleKroupaMass(ref rng);
            double age = rng.NextDouble() * DiskAge;
            var star = FromMass(mass, seed, age);
            double post = age - star.MainSequenceLifetime;
            if (post <= 0) return star; // 아직 주계열 (대부분의 별)

            double giantDuration = GiantPhaseFraction * star.MainSequenceLifetime;
            double f = post / giantDuration; // 거성 단계 진행도 (0~1)

            if (mass < 8.0)
            {
                if (f < 1.0)
                {
                    // 적색거성: 중심 헬륨핵 수축, 외피 팽창. 밝아지면서 차가워진다.
                    // 대부분의 시간을 적색 덩어리(~50 L☉, 4800 K) 근처에서 보내고, 끝에 빠르게 밝아진다.
                    star.Stage = StellarStage.Giant;
                    star.Luminosity = 30.0 * Math.Sqrt(mass) * Math.Pow(10.0, 1.6 * f * f);
                    star.Temperature = 4900.0 - 1300.0 * f * f;
                }
                else
                {
                    // 백색왜성: 외피를 행성상성운으로 날리고 남은 지구 크기의 핵이 식어간다
                    star.Stage = StellarStage.WhiteDwarf;
                    star.Mass = 0.55 + 0.1 * (mass - 1.0) / 7.0;
                    double coolingAge = post - giantDuration;
                    star.Temperature = Math.Max(4000.0, 25000.0 * Math.Pow(1.0 + coolingAge / 1e8, -0.4));
                    star.Radius = 0.0125;
                    star.Luminosity = star.Radius * star.Radius * Math.Pow(star.Temperature / Constants.SunTemperature, 4);
                }
            }
            else
            {
                if (f < 1.0)
                {
                    // 초거성: 광도는 거의 그대로, 표면온도는 청색↔적색 사이를 오간다 (베텔게우스, 리겔)
                    star.Stage = StellarStage.Supergiant;
                    star.Luminosity *= 1.3;
                    star.Temperature = rng.NextDouble() < 0.6 ? rng.Range(3400, 4200) : rng.Range(10000, 25000);
                }
                else
                {
                    // 초신성 폭발 후 잔해
                    star.Stage = mass < 25.0 ? StellarStage.NeutronStar : StellarStage.BlackHole;
                    star.Mass = mass < 25.0 ? 1.4 : mass * 0.3;
                    star.Radius = mass < 25.0 ? 1.4e-5 : 2.0 * Constants.G * star.Mass * Constants.SunMass
                                                         / (Constants.SpeedOfLight * Constants.SpeedOfLight) / Constants.SunRadius;
                    star.Luminosity = 1e-6;
                    star.Temperature = mass < 25.0 ? 600000 : 0;
                    star.Class = SpectralClass.O;
                    return star;
                }
            }

            if (star.Stage == StellarStage.Giant || star.Stage == StellarStage.Supergiant)
                star.Radius = RadiusFromLuminosity(star.Luminosity, star.Temperature);
            star.Class = Classify(star.Temperature);
            return star;
        }

        /// <summary>슈테판–볼츠만 법칙의 역: R = √L · (T☉/T)²  (태양 단위)</summary>
        public static double RadiusFromLuminosity(double luminosity, double temperature) =>
            Math.Sqrt(luminosity) * Math.Pow(Constants.SunTemperature / temperature, 2);

        /// <summary>
        /// 복사 보정 BC(T): 전체 복사 등급 → 눈에 보이는 V 등급. (Reed 1998 근사)
        /// 차가운 적색거성과 뜨거운 청색별은 빛의 상당 부분이 적외선·자외선이라 눈에는 덜 밝다.
        /// </summary>
        public static double BolometricCorrection(double temperature)
        {
            if (temperature <= 0) return -10;
            double x = Math.Log10(Math.Max(2500, Math.Min(50000, temperature))) - 4.0;
            return -8.499 * x * x * x * x + 13.421 * x * x * x - 8.131 * x * x - 3.901 * x - 0.438;
        }

        /// <summary>절대 V 등급 (10 pc 거리에서의 밝기)</summary>
        public static double AbsoluteVisualMagnitude(double luminosity, double temperature) =>
            4.74 - 2.5 * Math.Log10(Math.Max(luminosity, 1e-12)) - BolometricCorrection(temperature);
    }
}
