using NUnit.Framework;
using ProperTime.Core;
using ProperTime.Physics;
using ProperTime.Universe;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    public class RotationTests
    {
        private static CelestialBody Find(string name) => SolarSystemData.Create().Bodies.Find(b => b.Name == name);

        /// <summary>자전축과 공전 궤도면 법선 사이 각 = 자전축 기울기(obliquity)</summary>
        private static double AxialTilt(CelestialBody b)
        {
            var o = b.Orbit;
            double3 orbitNormal = new double3(
                System.Math.Sin(o.LongitudeOfAscendingNode) * System.Math.Sin(o.Inclination),
                -System.Math.Cos(o.LongitudeOfAscendingNode) * System.Math.Sin(o.Inclination),
                System.Math.Cos(o.Inclination));
            // 오른손 법칙 자전축(각속도 방향) 기준. 역자전하는 금성은 180° 가까이 나온다.
            return math.degrees(math.acos(math.dot(math.normalize(b.Rotation.AngularVelocity), orbitNormal)));
        }

        [Test]
        public void EarthSiderealDay_Is23h56m4s()
        {
            Assert.AreEqual(86164.09, Find("Earth").Rotation.SiderealPeriod, 0.01);
        }

        [Test]
        public void AxialTilts_MatchObservation()
        {
            Assert.AreEqual(23.44, AxialTilt(Find("Earth")), 0.02, "지구");
            Assert.AreEqual(25.19, AxialTilt(Find("Mars")), 0.1, "화성");
            Assert.AreEqual(3.13, AxialTilt(Find("Jupiter")), 0.1, "목성");
            Assert.AreEqual(26.73, AxialTilt(Find("Saturn")), 0.15, "토성");
            Assert.AreEqual(177.4, AxialTilt(Find("Venus")), 0.2, "금성 (거꾸로 자전)");
        }

        [Test]
        public void EarthEquatorSurfaceSpeed_Is465ms()
        {
            var earth = Find("Earth");
            double3 equatorPoint = earth.FromBodyFixed(new double3(earth.Radius, 0, 0), 0);
            // 465.1 m/s는 적도 반지름(6378 km) 기준. 게임은 평균 반지름(6371 km)이라 2π·6371 km / 86164 s = 464.6 m/s
            Assert.AreEqual(464.58, math.length(earth.RotationalVelocity(equatorPoint)), 0.05);
        }

        [Test]
        public void BodyFixedFrame_RoundTripsAndRepeatsAfterSiderealDay()
        {
            var mars = Find("Mars");
            double3 p = new double3(1.2e6, -3.4e6, 2.2e6);
            double3 local = mars.ToBodyFixed(p, 12345);
            Assert.Less(math.distance(mars.FromBodyFixed(local, 12345), p), 1e-6);

            double3 a = mars.FromBodyFixed(new double3(mars.Radius, 0, 0), 1000);
            double3 b = mars.FromBodyFixed(new double3(mars.Radius, 0, 0), 1000 + mars.Rotation.SiderealPeriod);
            Assert.Less(math.distance(a, b), 1.0);
        }

        [Test]
        public void GreenwichMeridian_AtJ2000_PointsToSiderealTime280Degrees()
        {
            // J2000.0 (2000-01-01 12:00 TT)의 그리니치 항성시 ≈ 280.46°
            Find("Earth").GetAxes(0, out double3 x, out _, out _);
            double3 eq = new double3(x.x,
                math.cos(CoordinateTransforms.Obliquity) * x.y - math.sin(CoordinateTransforms.Obliquity) * x.z,
                math.sin(CoordinateTransforms.Obliquity) * x.y + math.cos(CoordinateTransforms.Obliquity) * x.z);
            CoordinateTransforms.ToRaDec(eq, out double ra, out double dec);
            Assert.AreEqual(280.15, ra, 0.4);
            Assert.AreEqual(0, dec, 1e-6);
        }
    }
}
