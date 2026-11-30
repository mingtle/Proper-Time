using System;

namespace ProperTime.Core
{
    /// <summary>
    /// 좌표 → 시드 해시. 같은 입력이면 어떤 PC·어떤 실행에서도 같은 값을 돌려준다.
    /// 우주 전체를 저장하지 않고 "계산"하기 위한 핵심.
    /// </summary>
    public static class Hash
    {
        public static ulong Mix(ulong z)
        {
            unchecked
            {
                z += 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        public static ulong Combine(ulong a, ulong b) => Mix(a ^ Mix(b));
        public static ulong Combine(ulong a, long b) => Combine(a, unchecked((ulong)b));
        public static ulong Combine(ulong seed, long x, long y, long z) => Combine(Combine(Combine(seed, x), y), z);
    }

    /// <summary>
    /// SplitMix64 기반 결정론적 난수. System.Random/UnityEngine.Random은
    /// 버전·플랫폼에 따라 결과가 바뀔 수 있어 절차적 생성에는 쓰지 않는다.
    /// </summary>
    public struct DeterministicRandom
    {
        private ulong _state;

        public DeterministicRandom(ulong seed) { _state = seed; }

        public ulong NextULong()
        {
            unchecked
            {
                _state += 0x9E3779B97F4A7C15UL;
                ulong z = _state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        /// <summary>[0, 1)</summary>
        public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

        public double Range(double min, double max) => min + (max - min) * NextDouble();

        public int RangeInt(int minInclusive, int maxExclusive) =>
            minInclusive + (int)(NextDouble() * (maxExclusive - minInclusive));

        /// <summary>로그 균등분포. 질량·거리처럼 자릿수가 크게 변하는 값에 사용.</summary>
        public double LogRange(double min, double max) => Math.Exp(Range(Math.Log(min), Math.Log(max)));

        public double Gaussian()
        {
            double u1 = 1.0 - NextDouble();
            double u2 = NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(Constants.TwoPi * u2);
        }

        /// <summary>레일리 분포. 실제 외계행성 궤도 이심률·경사각 분포에 잘 맞는다.</summary>
        public double Rayleigh(double sigma) => sigma * Math.Sqrt(-2.0 * Math.Log(1.0 - NextDouble()));

        public int Poisson(double lambda)
        {
            if (lambda <= 0) return 0;
            if (lambda < 30)
            {
                double limit = Math.Exp(-lambda);
                int k = 0;
                double p = 1.0;
                do { k++; p *= NextDouble(); } while (p > limit);
                return k - 1;
            }
            // 큰 λ는 정규근사
            int n = (int)Math.Round(lambda + Math.Sqrt(lambda) * Gaussian());
            return n < 0 ? 0 : n;
        }
    }
}
