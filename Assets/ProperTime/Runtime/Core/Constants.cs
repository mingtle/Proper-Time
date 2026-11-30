using System;

namespace ProperTime.Core
{
    /// <summary>
    /// 물리 상수 (SI 단위: m, kg, s, K).
    /// 질량 대신 GM(표준 중력 변수)을 기준으로 둔다. GM은 관측으로 G·M보다 훨씬 정밀하게 알려져 있다.
    /// </summary>
    public static class Constants
    {
        public const double G = 6.67430e-11;                 // 만유인력 상수 [m³/(kg·s²)]
        public const double SpeedOfLight = 299_792_458.0;    // [m/s]
        public const double StefanBoltzmann = 5.670374419e-8;
        public const double Boltzmann = 1.380649e-23;        // [J/K]
        public const double AtomicMassUnit = 1.66053906660e-27; // [kg]

        public const double AU = 1.495978707e11;             // 천문단위 [m]
        public const double LightYear = 9.4607304725808e15;  // [m]
        public const double Parsec = 3.0856775814913673e16;  // [m]

        public const double Day = 86400.0;
        public const double JulianYear = 365.25 * Day;

        // 태양 (IAU 2015 공칭값)
        public const double SunGM = 1.32712440018e20;
        public const double SunMass = SunGM / G;
        public const double SunRadius = 6.957e8;
        public const double SunLuminosity = 3.828e26;        // [W]
        public const double SunTemperature = 5772.0;         // 유효온도 [K]

        // 지구
        public const double EarthGM = 3.986004418e14;
        public const double EarthMass = EarthGM / G;
        public const double EarthRadius = 6.371e6;

        // 목성
        public const double JupiterGM = 1.26686534e17;
        public const double JupiterRadius = 6.9911e7;

        public const double Deg2Rad = Math.PI / 180.0;
        public const double Rad2Deg = 180.0 / Math.PI;
        public const double TwoPi = 2.0 * Math.PI;
    }
}
