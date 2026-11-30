using System;
using ProperTime.Core;
using Unity.Mathematics;

namespace ProperTime.Physics
{
    /// <summary>
    /// 상대론적 등가속 항해 (특수상대성이론). 출발지에서 정지 → 중간 지점까지 고유가속도 a로 가속 →
    /// 뒤집어서 같은 가속도로 감속 → 목적지에서 정지. 중력은 무시 (항성 간 공간).
    ///
    /// 고유가속도 a (승무원이 느끼는 가속도)로 가속할 때, 좌표시간 t와 고유시간 τ에 대해:
    ///   x(t) = (c²/a)·(√(1 + (at/c)²) − 1)
    ///   v(t) = a·t / √(1 + (at/c)²)            ← 절대 c를 넘지 않는다
    ///   τ(t) = (c/a)·asinh(at/c)               ← 우주선 시계가 느리게 간다 (시간 지연)
    /// </summary>
    public sealed class RelativisticCruise
    {
        private const double C = Constants.SpeedOfLight;

        public readonly double3 Start, End;
        public readonly double Acceleration;   // 고유가속도 [m/s²]
        public readonly double Distance;       // [m]
        public readonly double StartTime;      // 출발 좌표시간 [s]
        public readonly double HalfProperTime;
        public readonly double HalfCoordinateTime;
        private readonly double3 _dir;

        public double TotalCoordinateTime => 2 * HalfCoordinateTime;
        public double TotalProperTime => 2 * HalfProperTime;
        public double EndTime => StartTime + TotalCoordinateTime;
        /// <summary>최고 속도 (중간 지점) β = v/c = tanh(aτ/c)</summary>
        public double PeakBeta => Math.Tanh(Acceleration * HalfProperTime / C);

        public RelativisticCruise(double3 start, double3 end, double acceleration, double startTime)
        {
            Start = start;
            End = end;
            Acceleration = acceleration;
            StartTime = startTime;
            Distance = math.distance(start, end);
            _dir = Distance > 0 ? (end - start) / Distance : new double3(1, 0, 0);
            double half = Distance * 0.5;
            HalfProperTime = C / acceleration * Acosh(1.0 + acceleration * half / (C * C));
            HalfCoordinateTime = C / acceleration * Math.Sinh(acceleration * HalfProperTime / C);
        }

        /// <summary>목적지 방향 단위 벡터</summary>
        public double3 Direction => _dir;

        /// <summary>좌표시간 t에서의 상태. properElapsed = 출발 후 우주선 시계로 흐른 시간.</summary>
        public void Evaluate(double t, out double3 position, out double3 velocity, out double properElapsed,
                             out double beta, out double gamma)
        {
            double tp = math.clamp(t - StartTime, 0, TotalCoordinateTime);
            double x, v;
            if (tp <= HalfCoordinateTime)
            {
                Kinematics(tp, out x, out v, out double tau);
                properElapsed = tau;
            }
            else
            {
                double s = TotalCoordinateTime - tp; // 남은 시간 (감속 구간은 가속 구간의 시간 대칭)
                Kinematics(s, out double xr, out v, out double tauRemaining);
                x = Distance - xr;
                properElapsed = TotalProperTime - tauRemaining;
            }
            position = Start + _dir * x;
            velocity = _dir * v; // 감속 구간에도 진행 방향으로 움직이며 속도만 줄어든다
            beta = v / C;
            gamma = 1.0 / Math.Sqrt(Math.Max(1e-300, 1 - beta * beta));
        }

        private void Kinematics(double t, out double x, out double v, out double tau)
        {
            double u = Acceleration * t / C;
            double root = Math.Sqrt(1 + u * u);
            // √(1+u²) − 1 = u²/(√(1+u²)+1)  (작은 u에서 정밀도 유지)
            x = C * C / Acceleration * (u * u / (root + 1));
            v = Acceleration * t / root;
            tau = C / Acceleration * Asinh(u);
        }

        private static double Asinh(double x) => Math.Log(x + Math.Sqrt(x * x + 1));
        private static double Acosh(double x) => Math.Log(x + Math.Sqrt(x * x - 1));
    }
}
