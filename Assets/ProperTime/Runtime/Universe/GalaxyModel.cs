using System;
using ProperTime.Core;
using Unity.Mathematics;

namespace ProperTime.Universe
{
    /// <summary>
    /// 우리 은하 원반 모델. 은하를 10 pc 정육면체 "섹터"로 나누고,
    /// 각 섹터의 별 개수·위치·성질을 (시드, 섹터 좌표)로부터 계산한다. 아무것도 저장하지 않는다.
    ///
    /// 좌표: 은하 중심 기준 [pc], z = 은하면 북쪽. 태양은 (R0, 0, zSun).
    /// 밀도: n(R,z) = n0 · exp(−(R−R0)/h_R) · exp(−|z|/h_z)  (얇은 원반, 지수 분포)
    /// </summary>
    public sealed class GalaxyModel
    {
        public const double SectorSizeParsec = 10.0;
        public const double SolarNeighborhoodDensity = 0.1;   // 태양 근처 별 밀도 [별/pc³]
        public const double ScaleLength = 2600.0;             // h_R [pc]
        public const double ScaleHeight = 300.0;              // h_z [pc]
        public const double SunGalactocentricRadius = 8178.0; // R0 [pc] (GRAVITY 2019)
        public const double SunHeight = 20.8;                 // [pc]
        public const double DiskRadiusLimit = 25000.0;        // [pc]

        public readonly ulong Seed;

        public GalaxyModel(ulong seed) { Seed = seed; }

        public static double3 SunPositionParsec => new double3(SunGalactocentricRadius, 0, SunHeight);

        // 팽대부(bulge): 은하 중심의 둥근 별 무리, 약 200억 개. n = n_b·e^(−r/a)
        public const double BulgeScale = 500.0;            // a [pc]
        public const double BulgeCentralDensity = 6.4;     // [별/pc³]

        // 성간 먼지 (은하수 가운데의 검은 띠). 태양 근처 은하면에서 V 등급 소광 약 0.7 등급/kpc
        public const double DustScaleHeight = 110.0;       // [pc]
        public const double DustScaleLength = 3500.0;      // [pc]
        public const double DustExtinctionPerParsec = 0.7e-3 * 0.4 * 2.302585; // 광학 깊이 τ/pc (= A_V·ln10/2.5)

        public static double DiskDensity(double3 p)
        {
            double R = Math.Sqrt(p.x * p.x + p.y * p.y);
            if (R > DiskRadiusLimit) return 0;
            return SolarNeighborhoodDensity
                   * Math.Exp(-(R - SunGalactocentricRadius) / ScaleLength)
                   * Math.Exp(-Math.Abs(p.z) / ScaleHeight);
        }

        public static double BulgeDensity(double3 p) => BulgeCentralDensity * Math.Exp(-math.length(p) / BulgeScale);

        public static double StellarDensity(double3 p) => DiskDensity(p) + BulgeDensity(p);

        /// <summary>먼지 밀도 (태양 근처 은하면 평균 = 1)</summary>
        public static double DustDensity(double3 p)
        {
            double R = Math.Sqrt(p.x * p.x + p.y * p.y);
            if (R > DiskRadiusLimit) return 0;
            return Math.Exp(-(R - SunGalactocentricRadius) / DustScaleLength) * Math.Exp(-Math.Abs(p.z) / DustScaleHeight);
        }

        /// <summary>
        /// 성간 매질은 균일하지 않고 분자구름으로 뭉쳐 있다 (수십~수백 pc 크기).
        /// 평균 1을 유지하면서 0.1~3배로 요동치게 한다. 은하수의 얼룩덜룩한 암흑대를 만든다.
        /// </summary>
        public static double DustClumpiness(double3 p)
        {
            double n = Noise.Fbm(p / 180.0, 0xD057UL, 4);
            return Math.Exp(2.2 * n - 0.35);
        }

        public static int3 SectorOf(double3 parsec) => (int3)math.floor(parsec / SectorSizeParsec);

        public static double3 SectorCenter(int3 sector) => ((double3)sector + 0.5) * SectorSizeParsec;

        private ulong SectorSeed(int3 s) => Hash.Combine(Seed, s.x, s.y, s.z);

        public double ExpectedStarsInSector(int3 sector)
        {
            const double volume = SectorSizeParsec * SectorSizeParsec * SectorSizeParsec;
            return StellarDensity(SectorCenter(sector)) * volume;
        }

        public int StarCountInSector(int3 sector)
        {
            var rng = new DeterministicRandom(SectorSeed(sector));
            return rng.Poisson(ExpectedStarsInSector(sector));
        }

        /// <summary>섹터의 index번째 별. 위치[pc]와 항성 데이터를 돌려준다.</summary>
        public StarData GetStar(int3 sector, int index, out double3 positionParsec)
        {
            ulong starSeed = Hash.Combine(SectorSeed(sector), index);
            var rng = new DeterministicRandom(Hash.Combine(starSeed, 0x504F53UL));
            double3 corner = (double3)sector * SectorSizeParsec;
            positionParsec = corner + new double3(rng.NextDouble(), rng.NextDouble(), rng.NextDouble()) * SectorSizeParsec;
            return StarGenerator.Generate(starSeed);
        }

        /// <summary>
        /// 원반 전체 별 수(해석적 적분): N = n0 · e^(R0/h_R) · 2π h_R² · 2 h_z.
        /// 실제 우리 은하 추정치는 1000억~4000억 개. 이 모델은 얇은 원반만 포함한다 (팽대부·헤일로 제외).
        /// </summary>
        public static double EstimatedTotalStars() =>
            SolarNeighborhoodDensity * Math.Exp(SunGalactocentricRadius / ScaleLength)
            * Constants.TwoPi * ScaleLength * ScaleLength * 2.0 * ScaleHeight
            + BulgeCentralDensity * 8.0 * Math.PI * BulgeScale * BulgeScale * BulgeScale;

        /// <summary>
        /// 태양에서 본 하늘 한 방향의 은하 표면 밝기 (임의 단위). 은하수의 빛.
        /// 시선 방향으로 별의 광도 밀도를 적분하면서 성간 먼지의 소광(e^−τ)을 적용한다:
        ///   I = ∫ j(s)·e^(−τ(s)) ds,   τ(s) = ∫ κ·ρ_dust ds
        /// (면적당 별 수는 s²에 비례해 늘고, 별 하나의 밝기는 1/s²로 줄어 서로 상쇄된다)
        /// </summary>
        /// <param name="helioGalacticDir">태양 기준 은하 좌표의 단위 방향 (x = 은하 중심 방향)</param>
        /// <param name="bulgeFraction">밝기 중 팽대부 비율 (색: 팽대부는 늙은 별이라 더 노랗다)</param>
        public static double SkySurfaceBrightness(double3 helioGalacticDir, out double bulgeFraction,
                                                  double minDistance = 30, int steps = 160)
        {
            double3 sun = SunPositionParsec;
            double3 modelDir = new double3(-helioGalacticDir.x, -helioGalacticDir.y, helioGalacticDir.z);
            const double maxDistance = 40000;
            double ratio = Math.Pow(maxDistance / minDistance, 1.0 / steps);

            double tau = 0, disk = 0, bulge = 0;
            double s = minDistance;
            for (int i = 0; i < steps; i++)
            {
                double next = s * ratio;
                double ds = next - s;
                double3 p = sun + modelDir * (0.5 * (s + next));
                double dustDensity = DustDensity(p);
                if (dustDensity > 1e-3) dustDensity *= DustClumpiness(p);
                double dust = dustDensity * DustExtinctionPerParsec * ds;
                double attenuation = Math.Exp(-(tau + 0.5 * dust));
                disk += DiskDensity(p) * attenuation * ds;
                bulge += BulgeDensity(p) * attenuation * ds;
                tau += dust;
                s = next;
            }
            double total = disk + bulge;
            bulgeFraction = total > 0 ? bulge / total : 0;
            return total;
        }
    }
}
