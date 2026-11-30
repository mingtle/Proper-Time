using ProperTime.Core;
using ProperTime.Physics;
using UnityEngine;

namespace ProperTime.Universe
{
    /// <summary>
    /// 실제 태양계 데이터 (JPL 근사 궤도요소, J2000 기준, 황도 좌표).
    /// 출처: NASA JPL "Approximate Positions of the Planets", Standish (1992).
    /// </summary>
    public static class SolarSystemData
    {
        public static PlanetarySystem Create()
        {
            var sys = new PlanetarySystem();
            var sun = sys.Add(new CelestialBody
            {
                Name = "Sun", GM = Constants.SunGM, Radius = Constants.SunRadius,
                IsStar = true, Color = new Color(1f, 0.92f, 0.75f), Temperature = Constants.SunTemperature,
            });

            //                         name       GM              radius     a[AU]        e           i[°]         L[°]           ϖ[°]           Ω[°]
            Planet(sys, sun, "Mercury", 2.2032e13,      2.4397e6, 0.38709927, 0.20563593, 7.00497902,  252.25032350,  77.45779628,  48.33076593, new Color(0.55f, 0.52f, 0.50f));
            Planet(sys, sun, "Venus",   3.24858592e14,  6.0518e6, 0.72333566, 0.00677672, 3.39467605,  181.97909950, 131.60246718,  76.67984255, new Color(0.90f, 0.80f, 0.60f));
            var earth =
            Planet(sys, sun, "Earth",   Constants.EarthGM, Constants.EarthRadius, 1.00000261, 0.01671123, -0.00001531, 100.46457166, 102.93768193, 0.0, new Color(0.25f, 0.45f, 0.85f));
            Planet(sys, sun, "Mars",    4.282837e13,    3.3895e6, 1.52371034, 0.09339410, 1.84969142,   -4.55343205, -23.94362959,  49.55953891, new Color(0.80f, 0.40f, 0.25f));
            Planet(sys, sun, "Jupiter", Constants.JupiterGM, Constants.JupiterRadius, 5.20288700, 0.04838624, 1.30439695, 34.39644051, 14.72847983, 100.47390909, new Color(0.85f, 0.75f, 0.60f));
            Planet(sys, sun, "Saturn",  3.7931187e16,   5.8232e7, 9.53667594, 0.05386179, 2.48599187,   49.95424423,  92.59887831, 113.66242448, new Color(0.90f, 0.85f, 0.65f));

            const double moonGM = 4.9048695e12;
            sys.Add(new CelestialBody
            {
                Name = "Moon", GM = moonGM, Radius = 1.7374e6, Parent = earth, Color = new Color(0.6f, 0.6f, 0.6f),
                Orbit = new OrbitalElements
                {
                    SemiMajorAxis = 3.844e8,
                    Eccentricity = 0.0549,
                    Inclination = 5.145 * Constants.Deg2Rad,
                    LongitudeOfAscendingNode = 125.08 * Constants.Deg2Rad,
                    ArgumentOfPeriapsis = 318.15 * Constants.Deg2Rad,
                    MeanAnomalyAtEpoch = 135.27 * Constants.Deg2Rad,
                    Epoch = 0,
                    Mu = Constants.EarthGM + moonGM,
                },
            });

            // 자전 (IAU WGCCRE 2015: 자전축 북극 적경·적위, 본초자오선 W0, 자전율 [°/일])
            SetRotation(sys, "Sun",     286.13,     63.87,     84.176,   14.1844);
            SetRotation(sys, "Mercury", 281.0103,   61.4155,  329.5988,   6.1385108);
            SetRotation(sys, "Venus",   272.76,     67.16,    160.20,    -1.4813688); // 역자전
            SetRotation(sys, "Earth",     0.00,     90.00,    190.147,  360.9856235);
            SetRotation(sys, "Moon",    269.9949,   66.5392,   38.3213,  13.17635815); // 동주기 자전
            SetRotation(sys, "Mars",    317.68143,  52.88650, 176.630,  350.89198226);
            SetRotation(sys, "Jupiter", 268.056595, 64.495303, 284.95,  870.5360000);
            SetRotation(sys, "Saturn",   40.589,    83.537,    38.90,   810.7939024);

            // 평균 표면 온도 [K] (가스 행성은 1 bar 고도)
            foreach (var (n, t) in new[] { ("Mercury", 440.0), ("Venus", 737.0), ("Earth", 288.0), ("Moon", 250.0),
                                           ("Mars", 210.0), ("Jupiter", 165.0), ("Saturn", 134.0) })
                Body(sys, n).Temperature = t;

            // 대기 (해수면 밀도 [kg/m³], 스케일 높이 [m])
            // 지구: H = 7.2 km가 0~100 km 실측 밀도(US 표준대기 1976)에 가장 잘 맞는다
            SetAtmosphere(sys, "Earth", 1.225, 7200);
            SetAtmosphere(sys, "Mars", 0.020, 11100);
            SetAtmosphere(sys, "Venus", 65.0, 15900);

            // 지형 (실제 지형 데이터가 아닌 절차적 생성. 크기·높이 범위는 실제와 비슷하게)
            Body(sys, "Earth").Terrain = new TerrestrialTerrain(1, Constants.EarthRadius);
            Body(sys, "Moon").Terrain = new CrateredTerrain(7, 1.7374e6);
            Body(sys, "Mercury").Terrain = new CrateredTerrain(9, 2.4397e6) { MariaDepth = 500 };
            Body(sys, "Mars").Terrain = new CrateredTerrain(4, 3.3895e6)
            {
                ReliefHeight = 7000, CraterProbability = 0.35, MariaDepth = 2500, // 침식으로 크레이터가 적고 기복이 크다
            };
            return sys;
        }

        private static CelestialBody Body(PlanetarySystem sys, string name) => sys.Bodies.Find(b => b.Name == name);

        private static void SetRotation(PlanetarySystem sys, string name, double ra, double dec, double w0, double rate) =>
            sys.Bodies.Find(b => b.Name == name).Rotation = new RotationModel(ra, dec, w0, rate);

        private static void SetAtmosphere(PlanetarySystem sys, string name, double density, double scaleHeight)
        {
            var b = sys.Bodies.Find(x => x.Name == name);
            b.AtmosphereDensity = density;
            b.AtmosphereScaleHeight = scaleHeight;
        }

        private static CelestialBody Planet(PlanetarySystem sys, CelestialBody sun, string name, double gm, double radius,
                                            double aAU, double e, double iDeg, double meanLongitudeDeg,
                                            double longPeriDeg, double nodeDeg, Color color)
        {
            return sys.Add(new CelestialBody
            {
                Name = name, GM = gm, Radius = radius, Parent = sun, Color = color,
                Orbit = new OrbitalElements
                {
                    SemiMajorAxis = aAU * Constants.AU,
                    Eccentricity = e,
                    Inclination = iDeg * Constants.Deg2Rad,
                    LongitudeOfAscendingNode = nodeDeg * Constants.Deg2Rad,
                    ArgumentOfPeriapsis = (longPeriDeg - nodeDeg) * Constants.Deg2Rad,  // ω = ϖ − Ω
                    MeanAnomalyAtEpoch = (meanLongitudeDeg - longPeriDeg) * Constants.Deg2Rad, // M = L − ϖ
                    Epoch = 0,
                    Mu = sun.GM + gm,
                },
            });
        }
    }
}
