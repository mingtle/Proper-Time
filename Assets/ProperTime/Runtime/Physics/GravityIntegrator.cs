using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace ProperTime.Physics
{
    /// <summary>
    /// 우주선 같은 "가벼운 물체"의 운동을 뉴턴 중력으로 적분한다.
    /// 립프로그(Kick-Drift-Kick) 적분기: 심플렉틱이라 오래 돌려도 궤도 에너지가 새지 않는다.
    /// (일반적인 오일러 적분은 궤도가 점점 커지거나 작아지는 오류가 쌓인다.)
    /// </summary>
    public static class GravityIntegrator
    {
        public static double3 Acceleration(double3 r, double t, IReadOnlyList<CelestialBody> bodies)
        {
            double3 a = double3.zero;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                double3 d = b.GetPosition(t) - r;
                double dist2 = math.lengthsq(d);
                double minR = b.Radius * b.Radius;
                if (dist2 < minR) dist2 = minR; // 천체 내부에서 발산 방지
                a += d * (b.GM / (dist2 * Math.Sqrt(dist2)));
            }
            return a;
        }

        /// <summary>중력 외의 가속도 (추력·대기 저항 등). 속도에 의존할 수 있다.</summary>
        public delegate double3 ExtraAcceleration(double3 r, double3 v, double t);

        public static void Step(ref double3 r, ref double3 v, double t, double dt,
                                IReadOnlyList<CelestialBody> bodies, ExtraAcceleration extra)
        {
            double3 a0 = Acceleration(r, t, bodies) + extra(r, v, t);
            v += a0 * (dt * 0.5);
            r += v * dt;
            double3 a1 = Acceleration(r, t + dt, bodies) + extra(r, v, t + dt);
            v += a1 * (dt * 0.5);
        }

        /// <summary>
        /// 대기 저항 가속도: a = −½·ρ·|v|·v / β  (β = 탄도 계수 m/(Cd·A) [kg/m²]).
        /// 공기는 행성과 함께 자전하므로 상대 속도 = 우주선 속도 − (천체 속도 + ω×r).
        /// </summary>
        public static double3 Drag(double3 r, double3 v, double t, CelestialBody body, double ballisticCoefficient,
                                   out double density, out double3 airRelativeVelocity)
        {
            density = 0;
            airRelativeVelocity = double3.zero;
            if (body.AtmosphereDensity <= 0) return double3.zero;
            body.GetState(t, out double3 bp, out double3 bv);
            double3 rel = r - bp;
            double altitude = math.length(rel) - body.Radius;
            if (altitude > body.AtmosphereScaleHeight * 20) return double3.zero;
            density = body.AtmosphereDensityAt(altitude);
            airRelativeVelocity = v - (bv + body.RotationalVelocity(rel));
            return -0.5 * density * math.length(airRelativeVelocity) * airRelativeVelocity / ballisticCoefficient;
        }

        public static void Step(ref double3 r, ref double3 v, double t, double dt,
                                IReadOnlyList<CelestialBody> bodies, double3 thrustAccel)
        {
            double3 a0 = Acceleration(r, t, bodies) + thrustAccel;
            v += a0 * (dt * 0.5);
            r += v * dt;
            double3 a1 = Acceleration(r, t + dt, bodies) + thrustAccel;
            v += a1 * (dt * 0.5);
        }

        /// <summary>
        /// 안정적인 스텝 크기: 각 천체의 궤도 시간척도 √(d³/GM)의 일부.
        /// 행성 가까이 있을수록 작은 스텝이 필요하다.
        /// </summary>
        public static double SuggestTimeStep(double3 r, double t, IReadOnlyList<CelestialBody> bodies,
                                             double factor = 0.005)
        {
            double best = double.PositiveInfinity;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                double d = Math.Max(math.distance(r, b.GetPosition(t)), b.Radius);
                double tau = Math.Sqrt(d * d * d / b.GM);
                if (tau < best) best = tau;
            }
            return best * factor;
        }
    }
}
