using System;
using ProperTime.Core;
using ProperTime.Physics;
using Unity.Mathematics;

namespace ProperTime.Universe
{
    /// <summary>
    /// 지구형 행성 지형: 대륙(저주파 fBm) + 습곡 산맥(능선 노이즈) + 구릉(고주파 fBm) + 해저.
    /// 높이 0 = 해수면. 모든 값은 시드와 방향만으로 결정된다.
    /// </summary>
    public sealed class TerrestrialTerrain : ITerrain
    {
        public const int MaxDetailOctaves = 14;

        private readonly ulong _seed;
        private readonly double _radius;
        public double ContinentFrequency = 1.6;
        public double SeaLevelOffset = 0.085; // 클수록 바다가 넓다 (0.085 ≈ 지구처럼 약 70%)
        public double MountainHeight = 6500;
        public double OceanDepth = 5500;

        public TerrestrialTerrain(ulong seed, double radius)
        {
            _seed = seed;
            _radius = radius;
        }

        public bool HasOcean => true;
        public double MaxHeight => MountainHeight + 2500;

        public double Height(double3 direction)
        {
            Sample(direction, MaxDetailOctaves, out double h, out _);
            return h;
        }

        public void Sample(double3 dir, int detailOctaves, out double height, out double moisture)
        {
            double3 p = dir * ContinentFrequency;
            // 도메인 왜곡: 해안선을 덜 둥글게
            double3 warp = new double3(
                Noise.Fbm(p + 11.3, _seed + 1, 3),
                Noise.Fbm(p + 27.1, _seed + 2, 3),
                Noise.Fbm(p + 41.7, _seed + 3, 3)) * 0.35;
            double c = Noise.Fbm(p + warp, _seed, 7) - SeaLevelOffset;

            if (c >= 0)
            {
                double inland = Smooth(0.0, 0.12, c);
                double ridge = Noise.Ridged(dir * 5.0 + warp, _seed + 10, 8);
                double mountains = ridge * ridge * MountainHeight * inland;
                double hills = Noise.Fbm(dir * 60.0, _seed + 20, Math.Max(1, detailOctaves)) * 350.0 * Smooth(0.0, 0.03, c);
                height = c * 2500.0 + mountains + hills;
            }
            else
            {
                // 대륙붕(얕음) → 대륙사면 → 심해저
                double shelf = Smooth(0.0, -0.08, c);
                height = -150.0 * Smooth(0.0, -0.01, c) - shelf * OceanDepth
                         + Noise.Fbm(dir * 40.0, _seed + 30, Math.Max(1, detailOctaves - 4)) * 300.0 * shelf;
            }

            // 습도: 해양성 + 위도 (아열대 고압대 = 위도 15~35°가 건조)
            double lat = Math.Abs(dir.z);
            double subtropic = 1.0 - Math.Min(1.0, Math.Abs(lat - 0.42) * 4.0);
            moisture = math.saturate(0.55 + 0.6 * Noise.Fbm(dir * 2.7 + 7.7, _seed + 40, 4) - 0.35 * subtropic);
        }

        private static double Smooth(double e0, double e1, double x)
        {
            double t = math.saturate((x - e0) / (e1 - e0));
            return t * t * (3 - 2 * t);
        }
    }

    /// <summary>
    /// 대기 없는 암석 천체 (달·수성·화성): 운석 충돌 크레이터 + 어두운 용암 평원(바다) + 기복.
    /// 크레이터 깊이/지름 비율은 실제 관측처럼 작은 크레이터 ~0.2, 큰 크레이터일수록 얕다.
    /// </summary>
    public sealed class CrateredTerrain : ITerrain
    {
        public const int MaxDetailOctaves = 14;

        private readonly ulong _seed;
        private readonly double _radius;
        public double ReliefHeight = 3000;        // 대규모 기복
        public double MariaDepth = 1500;          // 용암 평원이 낮은 정도
        public double CraterProbability = 0.65;   // 셀당 크레이터가 있을 확률 (화성은 침식으로 낮음)
        public int BaseCraterScales = 4;
        public double LargestCraterCell = 0.30;   // 단위 구 좌표 기준 가장 큰 크레이터 셀 크기

        public CrateredTerrain(ulong seed, double radius)
        {
            _seed = seed;
            _radius = radius;
        }

        public bool HasOcean => false;
        public double MaxHeight => ReliefHeight + 9000;

        public double Height(double3 direction)
        {
            Sample(direction, MaxDetailOctaves, out double h, out _);
            return h;
        }

        public void Sample(double3 dir, int detailOctaves, out double height, out double maria)
        {
            double relief = Noise.Fbm(dir * 1.8, _seed, 6) * ReliefHeight;
            double m = Noise.Fbm(dir * 1.3 + 3.3, _seed + 1, 4);
            maria = math.saturate((m - 0.02) * 5.0);
            height = relief - maria * MariaDepth;

            // 크레이터: 큰 것부터 작은 것까지 여러 단계. 세밀한 LOD일수록 작은 크레이터까지 계산
            int scales = BaseCraterScales + detailOctaves / 2;
            double cell = LargestCraterCell;
            double craters = 0;
            for (int s = 0; s < scales; s++)
            {
                // 용암 평원은 나중에 생겨 오래된 크레이터를 덮었다 → 큰 크레이터가 적다
                double probability = CraterProbability * (s < 2 ? 1.0 - 0.7 * maria : 1.0);
                craters += CraterLayer(dir, cell, _seed + 100 + (ulong)s, probability);
                cell *= 0.5;
            }
            // 겹친 크레이터의 깊이가 무한정 쌓이지 않게 (새 충돌은 이전 지형을 파내고 다시 채운다)
            const double maxCraterDepth = 7000;
            if (craters < 0) craters = -maxCraterDepth * Math.Tanh(-craters / maxCraterDepth);
            height += craters;
            height += Noise.Fbm(dir * 80.0, _seed + 50, Math.Max(1, detailOctaves)) * 120.0;
        }

        private double CraterLayer(double3 p, double cell, ulong seed, double probability)
        {
            double3 g = math.floor(p / cell);
            double h = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                long cx = (long)g.x + dx, cy = (long)g.y + dy, cz = (long)g.z + dz;
                var rng = new DeterministicRandom(Hash.Combine(seed, cx, cy, cz));
                if (rng.NextDouble() > probability) continue;
                // 중심은 셀 안의 3D 점 그대로 쓴다. (구면으로 투영하면 중심이 이웃 셀 탐색 범위를 벗어나
                // 셀 경계를 따라 높이가 끊긴다.) 구면이 중심 근처를 지나는 크레이터만 보이고, 비껴 지나면 얕아진다.
                double3 center = (new double3(cx, cy, cz) + new double3(rng.NextDouble(), rng.NextDouble(), rng.NextDouble())) * cell;
                double r = cell * rng.Range(0.18, 0.45);
                double d = math.distance(p, center) / r;
                if (d >= 1.6) continue;

                // 달 크레이터 실측 관계 (Pike 1980, D·d·h 단위 km):
                //   단순(D < 15 km): 깊이 d = 0.196·D,      테두리 h = 0.036·D^1.014
                //   복합(D ≥ 15 km): 깊이 d = 1.044·D^0.301, 테두리 h = 0.236·D^0.399
                double dKm = 2.0 * r * _radius / 1000.0;
                double depth = (dKm < 15 ? 0.196 * dKm : 1.044 * Math.Pow(dKm, 0.301)) * 1000.0;
                double rim = (dKm < 15 ? 0.036 * Math.Pow(dKm, 1.014) : 0.236 * Math.Pow(dKm, 0.399)) * 1000.0;
                if (d < 1.0)
                    h += depth * (d * d - 1.0) + rim * d * d * d * d;
                else
                {
                    double t = (d - 1.0) / 0.6;
                    h += rim * (1.0 - t) * (1.0 - t);
                }
            }
            return h;
        }
    }
}
