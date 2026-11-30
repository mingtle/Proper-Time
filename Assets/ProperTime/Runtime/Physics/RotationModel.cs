using System;
using ProperTime.Core;
using ProperTime.Universe;
using Unity.Mathematics;

namespace ProperTime.Physics
{
    /// <summary>
    /// 천체의 자전 모델 (IAU WGCCRE 2015 형식).
    ///   자전축 북극 방향 = 적도좌표 (α0, δ0)
    ///   본초자오선 각 W = W0 + Ẇ·d  (d = J2000 이후 일수)
    /// W는 "천체 적도와 지구 적도의 승교점(RA = α0 + 90°)"에서 잰다.
    /// 장기 세차 항은 생략 (수백 년 단위에서만 차이).
    /// </summary>
    [Serializable]
    public struct RotationModel
    {
        public double PoleRA;   // α0 [deg]
        public double PoleDec;  // δ0 [deg]
        public double W0;       // [deg]
        public double WRate;    // Ẇ [deg/day]. 음수 = 역자전 (금성)

        public RotationModel(double poleRA, double poleDec, double w0, double wRate)
        {
            PoleRA = poleRA; PoleDec = poleDec; W0 = w0; WRate = wRate;
        }

        public bool IsValid => WRate != 0;

        /// <summary>항성일 (별 기준 자전 주기) [s]</summary>
        public double SiderealPeriod => 360.0 / Math.Abs(WRate) * Constants.Day;

        /// <summary>
        /// 천체 고정 좌표축 (황도 좌표로 표현). z = 자전축 북극, x = 본초자오선(경도 0°).
        /// </summary>
        public void GetAxes(double t, out double3 x, out double3 y, out double3 z)
        {
            double a = PoleRA * Constants.Deg2Rad, d = PoleDec * Constants.Deg2Rad;
            double3 zEq = new double3(Math.Cos(d) * Math.Cos(a), Math.Cos(d) * Math.Sin(a), Math.Sin(d));
            double3 nEq = new double3(-Math.Sin(a), Math.Cos(a), 0);  // RA = α0 + 90°
            double3 mEq = math.cross(zEq, nEq);
            double w = (W0 + WRate * t / Constants.Day) * Constants.Deg2Rad;
            double3 xEq = Math.Cos(w) * nEq + Math.Sin(w) * mEq;
            double3 yEq = math.cross(zEq, xEq);

            x = CoordinateTransforms.EquatorialToEcliptic(xEq);
            y = CoordinateTransforms.EquatorialToEcliptic(yEq);
            z = CoordinateTransforms.EquatorialToEcliptic(zEq);
        }

        /// <summary>자전축 방향 (황도 좌표)</summary>
        public double3 Pole
        {
            get
            {
                double a = PoleRA * Constants.Deg2Rad, d = PoleDec * Constants.Deg2Rad;
                return CoordinateTransforms.EquatorialToEcliptic(
                    new double3(Math.Cos(d) * Math.Cos(a), Math.Cos(d) * Math.Sin(a), Math.Sin(d)));
            }
        }

        /// <summary>각속도 벡터 ω [rad/s]</summary>
        public double3 AngularVelocity => Pole * (WRate * Constants.Deg2Rad / Constants.Day);
    }
}
