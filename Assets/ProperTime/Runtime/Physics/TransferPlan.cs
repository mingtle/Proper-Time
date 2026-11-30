using System;
using Unity.Mathematics;

namespace ProperTime.Physics
{
    /// <summary>
    /// 항성계 안 자동 조종: 출발 상태(위치·속도)에서 목표 천체 주위 원궤도 상태로 가는 매끄러운 경로.
    ///
    /// 3차 에르미트 곡선은 시작·끝의 위치와 속도를 정확히 맞추고, 가속도가 시간에 대해 1차식이라
    /// 최대 가속도가 항상 양 끝에서 나온다:
    ///   a(0) = (6Δp − (4v0 + 2v1)T) / T²,   a(T) = (−6Δp + (2v0 + 4v1)T) / T²
    /// 이 최댓값이 엔진 한계 이하가 되는 가장 짧은 T를 찾는다 (목표 천체는 그동안 궤도를 따라 움직인다).
    ///
    /// 경로는 운동학적으로 정해지고, 엔진 추력 = 경로 가속도 − 중력 가속도 로 계산한다.
    /// (항성 간 항해와 같은 1 g급 핵융합 추진을 가정 — 중력보다 훨씬 강해 직선에 가까운 경로가 가능)
    /// </summary>
    public sealed class TransferPlan
    {
        public readonly CelestialBody Target;
        public readonly double StartTime, Duration, OrbitRadius, MaxAcceleration;
        private readonly double3 _p0, _v0, _p1, _v1;

        public double EndTime => StartTime + Duration;
        public double3 EndPosition => _p1;
        public double3 EndVelocity => _v1;
        public double3 StartPosition => _p0;
        public double3 StartVelocity => _v0;

        /// <summary>저장·동기화된 값으로 같은 경로를 다시 만든다</summary>
        public static TransferPlan Restore(CelestialBody target, double t0, double duration, double orbitR, double aMax,
                                           double3 p0, double3 v0, double3 p1, double3 v1) =>
            new TransferPlan(target, t0, duration, orbitR, aMax, p0, v0, p1, v1);

        private TransferPlan(CelestialBody target, double t0, double T, double orbitR, double aMax,
                             double3 p0, double3 v0, double3 p1, double3 v1)
        {
            Target = target; StartTime = t0; Duration = T; OrbitRadius = orbitR; MaxAcceleration = aMax;
            _p0 = p0; _v0 = v0; _p1 = p1; _v1 = v1;
        }

        /// <summary>목표 천체의 궤도 반지름: 대기 위로 충분히 (대기 없으면 반지름의 15%)</summary>
        public static double ParkingOrbitRadius(CelestialBody b)
        {
            if (b.IsStar) return b.Radius * 20;
            double above = b.AtmosphereDensity > 0 ? Math.Max(b.AtmosphereScaleHeight * 12, 100e3) : Math.Max(b.Radius * 0.15, 30e3);
            return b.Radius + above;
        }

        private static void Arrival(CelestialBody target, double t, double3 fromPos, double orbitR,
                                    out double3 p1, out double3 v1)
        {
            target.GetState(t, out double3 bp, out double3 bv);
            double3 dir = math.normalizesafe(fromPos - bp, new double3(1, 0, 0));
            // 극궤도: 궤도면이 자전축을 포함 → 행성이 자전하는 동안 모든 위도 위를 지나간다
            // (실제 탐사선·지도 위성이 쓰는 궤도. 극지방 얼음에 내려가기 좋다)
            target.GetAxes(t, out _, out _, out double3 pole);
            double3 tangent = pole - dir * math.dot(pole, dir);
            if (math.lengthsq(tangent) < 1e-6) tangent = math.cross(new double3(1, 0, 0), dir);
            tangent = math.normalize(tangent);
            p1 = bp + dir * orbitR;
            v1 = bv + tangent * Kepler.CircularSpeed(target.GM, orbitR);
        }

        public static double PeakAcceleration(double3 p0, double3 v0, double3 p1, double3 v1, double T)
        {
            double3 dp = p1 - p0;
            double3 a0 = (6 * dp - (4 * v0 + 2 * v1) * T) / (T * T);
            double3 a1 = (-6 * dp + (2 * v0 + 4 * v1) * T) / (T * T);
            return Math.Max(math.length(a0), math.length(a1));
        }

        /// <summary>최대 가속도 aMax 이하로 가능한 가장 빠른 전이를 찾는다.</summary>
        public static TransferPlan Solve(CelestialBody target, double t0, double3 p0, double3 v0, double aMax)
        {
            double orbitR = ParkingOrbitRadius(target);
            double Feasible(double T)
            {
                Arrival(target, t0 + T, p0, orbitR, out double3 p1, out double3 v1);
                return PeakAcceleration(p0, v0, p1, v1, T) - aMax;
            }

            // 10초부터 1.4배씩 늘리며 처음 가능한 T를 찾고, 그 앞 구간을 이분법으로 좁힌다
            double lo = 10, hi = 10;
            while (Feasible(hi) > 0 && hi < 1e10) { lo = hi; hi *= 1.4; }
            for (int i = 0; i < 50 && hi - lo > 0.5; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Feasible(mid) > 0) lo = mid; else hi = mid;
            }
            Arrival(target, t0 + hi, p0, orbitR, out double3 end, out double3 endV);
            return new TransferPlan(target, t0, hi, orbitR, aMax, p0, v0, end, endV);
        }

        /// <summary>시각 t의 위치·속도·경로 가속도</summary>
        public void Evaluate(double t, out double3 position, out double3 velocity, out double3 acceleration)
        {
            double T = Duration;
            double s = math.clamp((t - StartTime) / T, 0, 1);
            double s2 = s * s, s3 = s2 * s;
            // 에르미트 기저 함수
            double h00 = 2 * s3 - 3 * s2 + 1, h10 = s3 - 2 * s2 + s, h01 = -2 * s3 + 3 * s2, h11 = s3 - s2;
            position = h00 * _p0 + h10 * T * _v0 + h01 * _p1 + h11 * T * _v1;
            double d00 = 6 * s2 - 6 * s, d10 = 3 * s2 - 4 * s + 1, d01 = -6 * s2 + 6 * s, d11 = 3 * s2 - 2 * s;
            velocity = (d00 * _p0 + d01 * _p1) / T + d10 * _v0 + d11 * _v1;
            double e00 = 12 * s - 6, e10 = 6 * s - 4, e01 = -12 * s + 6, e11 = 6 * s - 2;
            acceleration = (e00 * _p0 + e01 * _p1) / (T * T) + (e10 * _v0 + e11 * _v1) / T;
        }
    }
}
