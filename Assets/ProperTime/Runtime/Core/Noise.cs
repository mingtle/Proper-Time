using System;
using Unity.Mathematics;

namespace ProperTime.Core
{
    /// <summary>
    /// 결정론적 3D 노이즈 (double). 지형·성간 먼지 등 "어디서 계산해도 같은 값"이 필요한 곳에 쓴다.
    /// 그래디언트 노이즈(Perlin 계열): 격자 꼭짓점마다 해시로 정한 기울기 벡터를 보간한다.
    /// 반환 범위 대략 [-1, 1].
    /// </summary>
    public static class Noise
    {
        private static double Grad(long ix, long iy, long iz, ulong seed, double fx, double fy, double fz)
        {
            ulong h = Hash.Combine(seed, ix, iy, iz);
            // 12개 모서리 방향 중 하나 (Perlin 개선판)
            switch ((int)(h % 12))
            {
                case 0: return fx + fy;
                case 1: return -fx + fy;
                case 2: return fx - fy;
                case 3: return -fx - fy;
                case 4: return fx + fz;
                case 5: return -fx + fz;
                case 6: return fx - fz;
                case 7: return -fx - fz;
                case 8: return fy + fz;
                case 9: return -fy + fz;
                case 10: return fy - fz;
                default: return -fy - fz;
            }
        }

        private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);

        public static double Gradient(double3 p, ulong seed)
        {
            double flx = Math.Floor(p.x), fly = Math.Floor(p.y), flz = Math.Floor(p.z);
            long ix = (long)flx, iy = (long)fly, iz = (long)flz;
            double fx = p.x - flx, fy = p.y - fly, fz = p.z - flz;
            double u = Fade(fx), v = Fade(fy), w = Fade(fz);

            double n000 = Grad(ix, iy, iz, seed, fx, fy, fz);
            double n100 = Grad(ix + 1, iy, iz, seed, fx - 1, fy, fz);
            double n010 = Grad(ix, iy + 1, iz, seed, fx, fy - 1, fz);
            double n110 = Grad(ix + 1, iy + 1, iz, seed, fx - 1, fy - 1, fz);
            double n001 = Grad(ix, iy, iz + 1, seed, fx, fy, fz - 1);
            double n101 = Grad(ix + 1, iy, iz + 1, seed, fx - 1, fy, fz - 1);
            double n011 = Grad(ix, iy + 1, iz + 1, seed, fx, fy - 1, fz - 1);
            double n111 = Grad(ix + 1, iy + 1, iz + 1, seed, fx - 1, fy - 1, fz - 1);

            double x00 = n000 + u * (n100 - n000);
            double x10 = n010 + u * (n110 - n010);
            double x01 = n001 + u * (n101 - n001);
            double x11 = n011 + u * (n111 - n011);
            double y0 = x00 + v * (x10 - x00);
            double y1 = x01 + v * (x11 - x01);
            return y0 + w * (y1 - y0);
        }

        /// <summary>프랙탈 합 (fBm). 옥타브마다 주파수 2배, 진폭 gain배.</summary>
        public static double Fbm(double3 p, ulong seed, int octaves, double lacunarity = 2.0, double gain = 0.5)
        {
            double sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Gradient(p, seed + (ulong)i * 0x9E37UL);
                norm += amp;
                amp *= gain;
                p *= lacunarity;
            }
            return sum / norm;
        }

        /// <summary>능선 노이즈: 1 − |n| 을 겹쳐 날카로운 산맥을 만든다. 범위 [0, 1].</summary>
        public static double Ridged(double3 p, ulong seed, int octaves, double lacunarity = 2.0, double gain = 0.5)
        {
            double sum = 0, amp = 1, norm = 0, weight = 1;
            for (int i = 0; i < octaves; i++)
            {
                double n = 1.0 - Math.Abs(Gradient(p, seed + (ulong)i * 0x7F4AUL));
                n *= n;
                n *= weight;
                weight = Math.Min(1.0, Math.Max(0.0, n * 2.0));
                sum += amp * n;
                norm += amp;
                amp *= gain;
                p *= lacunarity;
            }
            return sum / norm;
        }
    }
}
