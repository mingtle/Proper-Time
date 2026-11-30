using System;
using ProperTime.Core;
using Unity.Mathematics;

namespace ProperTime.Physics
{
    /// <summary>
    /// 케플러 궤도 요소. 좌표계: 오른손, z축이 기준면(황도면)의 북쪽.
    /// 각도는 라디안, 거리는 m, 시간은 J2000 기준 초.
    /// </summary>
    [Serializable]
    public struct OrbitalElements
    {
        public double SemiMajorAxis;          // a [m] (쌍곡선이면 음수)
        public double Eccentricity;           // e
        public double Inclination;            // i
        public double LongitudeOfAscendingNode; // Ω
        public double ArgumentOfPeriapsis;    // ω
        public double MeanAnomalyAtEpoch;     // M0
        public double Epoch;                  // t0 [s]
        public double Mu;                     // G(M+m) [m³/s²]

        public bool IsBound => Eccentricity < 1.0 && SemiMajorAxis > 0;
        public double MeanMotion => Math.Sqrt(Mu / Math.Abs(SemiMajorAxis * SemiMajorAxis * SemiMajorAxis));
        public double Period => IsBound ? Constants.TwoPi / MeanMotion : double.PositiveInfinity;
        public double Periapsis => SemiMajorAxis * (1.0 - Eccentricity);
        public double Apoapsis => IsBound ? SemiMajorAxis * (1.0 + Eccentricity) : double.PositiveInfinity;
    }

    public static class Kepler
    {
        public static double WrapPi(double x)
        {
            x %= Constants.TwoPi;
            if (x > Math.PI) x -= Constants.TwoPi;
            else if (x < -Math.PI) x += Constants.TwoPi;
            return x;
        }

        /// <summary>케플러 방정식 E − e·sinE = M 을 뉴턴법으로 푼다 (타원 궤도).</summary>
        public static double SolveEccentricAnomaly(double meanAnomaly, double e)
        {
            double m = WrapPi(meanAnomaly);
            double E = e < 0.8 ? m : (m >= 0 ? Math.PI : -Math.PI);
            for (int k = 0; k < 64; k++)
            {
                double f = E - e * Math.Sin(E) - m;
                double fp = 1.0 - e * Math.Cos(E);
                double dE = f / fp;
                E -= dE;
                if (Math.Abs(dE) < 1e-15) break;
            }
            return E;
        }

        /// <summary>궤도 요소 → 시각 t의 위치·속도 (부모 천체 기준).</summary>
        public static void GetStateAt(in OrbitalElements o, double t, out double3 position, out double3 velocity)
        {
            double a = o.SemiMajorAxis, e = o.Eccentricity;
            double n = Math.Sqrt(o.Mu / (a * a * a));
            double E = SolveEccentricAnomaly(o.MeanAnomalyAtEpoch + n * (t - o.Epoch), e);

            double cosE = Math.Cos(E), sinE = Math.Sin(E);
            double s = Math.Sqrt(1.0 - e * e);
            double r = a * (1.0 - e * cosE);

            // 근점 좌표계(perifocal)
            double x = a * (cosE - e);
            double y = a * s * sinE;
            double k = Math.Sqrt(o.Mu * a) / r;
            double vx = -k * sinE;
            double vy = k * s * cosE;

            GetPQ(o, out double3 P, out double3 Q);
            position = x * P + y * Q;
            velocity = vx * P + vy * Q;
        }

        /// <summary>근점 방향(P)과 그에 수직인 궤도면 내 방향(Q).</summary>
        public static void GetPQ(in OrbitalElements o, out double3 P, out double3 Q)
        {
            double cO = Math.Cos(o.LongitudeOfAscendingNode), sO = Math.Sin(o.LongitudeOfAscendingNode);
            double cw = Math.Cos(o.ArgumentOfPeriapsis), sw = Math.Sin(o.ArgumentOfPeriapsis);
            double ci = Math.Cos(o.Inclination), si = Math.Sin(o.Inclination);

            P = new double3(cO * cw - sO * sw * ci, sO * cw + cO * sw * ci, sw * si);
            Q = new double3(-cO * sw - sO * cw * ci, -sO * sw + cO * cw * ci, cw * si);
        }

        /// <summary>위치·속도 → 궤도 요소. 우주선 HUD(원지점·근지점)와 궤도 예측에 사용.</summary>
        public static OrbitalElements FromStateVectors(double3 r, double3 v, double mu, double epoch)
        {
            double rl = math.length(r);
            double3 h = math.cross(r, v);
            double hl = math.length(h);
            double3 eVec = math.cross(v, h) / mu - r / rl;
            double e = math.length(eVec);
            double energy = math.lengthsq(v) * 0.5 - mu / rl;
            double a = Math.Abs(energy) < 1e-30 ? double.PositiveInfinity : -mu / (2.0 * energy);

            double hxy = Math.Sqrt(h.x * h.x + h.y * h.y);
            double inc = Math.Atan2(hxy, h.z);
            double raan = hxy > 1e-12 * hl ? Math.Atan2(h.x, -h.y) : 0.0;

            double cO = Math.Cos(raan), sO = Math.Sin(raan);
            double cI = Math.Cos(inc), sI = Math.Sin(inc);
            double3 hHat = h / hl;

            double3 eHat;
            double argp;
            if (e > 1e-11)
            {
                eHat = eVec / e;
                double cw = eHat.x * cO + eHat.y * sO;
                double sw = eHat.z * sI + (-eHat.x * sO + eHat.y * cO) * cI;
                argp = Math.Atan2(sw, cw);
            }
            else
            {
                // 원궤도: 근점이 정의되지 않으므로 승교점 방향을 기준으로 삼는다
                argp = 0.0;
                eHat = new double3(cO, sO, 0.0);
            }

            double3 rHat = r / rl;
            double nu = Math.Atan2(math.dot(hHat, math.cross(eHat, rHat)), math.dot(eHat, rHat));

            double M;
            if (e < 1.0)
            {
                double E = 2.0 * Math.Atan2(Math.Sqrt(1.0 - e) * Math.Sin(nu * 0.5), Math.Sqrt(1.0 + e) * Math.Cos(nu * 0.5));
                M = E - e * Math.Sin(E);
            }
            else
            {
                double x = Math.Sqrt((e - 1.0) / (e + 1.0)) * Math.Tan(nu * 0.5);
                double F = Math.Log((1.0 + x) / (1.0 - x)); // 2·atanh(x)
                M = e * Math.Sinh(F) - F;
            }

            return new OrbitalElements
            {
                SemiMajorAxis = a,
                Eccentricity = e,
                Inclination = inc,
                LongitudeOfAscendingNode = raan,
                ArgumentOfPeriapsis = argp,
                MeanAnomalyAtEpoch = M,
                Epoch = epoch,
                Mu = mu,
            };
        }

        /// <summary>원궤도 속도 √(μ/r).</summary>
        public static double CircularSpeed(double mu, double r) => Math.Sqrt(mu / r);

        /// <summary>탈출 속도 √(2μ/r).</summary>
        public static double EscapeSpeed(double mu, double r) => Math.Sqrt(2.0 * mu / r);
    }
}
