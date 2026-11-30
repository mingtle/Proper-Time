using System;
using NUnit.Framework;
using ProperTime.Core;
using ProperTime.Physics;
using ProperTime.Universe;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    /// <summary>시뮬레이션이 실제 우주의 관측값을 재현하는지 검증한다.</summary>
    public class PhysicsTests
    {
        private static CelestialBody Find(PlanetarySystem s, string name) => s.Bodies.Find(b => b.Name == name);

        [Test]
        public void EarthOrbitalPeriod_IsSiderealYear()
        {
            var earth = Find(SolarSystemData.Create(), "Earth");
            double days = earth.Orbit.Period / Constants.Day;
            Assert.AreEqual(365.256, days, 0.01, "항성년 365.256일");
        }

        [Test]
        public void MarsAndJupiterPeriods_MatchObservation()
        {
            var sys = SolarSystemData.Create();
            Assert.AreEqual(686.98, Find(sys, "Mars").Orbit.Period / Constants.Day, 0.5);
            Assert.AreEqual(11.862, Find(sys, "Jupiter").Orbit.Period / Constants.JulianYear, 0.01);
        }

        [Test]
        public void MoonOrbitalPeriod_IsSiderealMonth()
        {
            var moon = Find(SolarSystemData.Create(), "Moon");
            Assert.AreEqual(27.32, moon.Orbit.Period / Constants.Day, 0.1);
        }

        [Test]
        public void EarthSurfaceGravityAndEscapeVelocity()
        {
            var earth = Find(SolarSystemData.Create(), "Earth");
            Assert.AreEqual(9.82, earth.SurfaceGravity, 0.01);
            Assert.AreEqual(11186, earth.EscapeVelocity, 10);
        }

        [Test]
        public void EarthSphereOfInfluence_About925000km()
        {
            var earth = Find(SolarSystemData.Create(), "Earth");
            Assert.AreEqual(9.25e8, earth.SphereOfInfluence, 0.1e8);
        }

        [Test]
        public void EarthSunDistance_StaysBetweenPerihelionAndAphelion()
        {
            var earth = Find(SolarSystemData.Create(), "Earth");
            double min = double.MaxValue, max = 0;
            for (int d = 0; d < 366; d++)
            {
                double r = math.length(earth.GetPosition(d * Constants.Day));
                min = Math.Min(min, r);
                max = Math.Max(max, r);
            }
            Assert.AreEqual(147.1e9, min, 0.1e9, "근일점 1억 4710만 km");
            Assert.AreEqual(152.1e9, max, 0.1e9, "원일점 1억 5210만 km");
        }

        [Test]
        public void Kepler_StateRepeatsAfterOnePeriod()
        {
            var mars = Find(SolarSystemData.Create(), "Mars");
            Kepler.GetStateAt(mars.Orbit, 1e7, out double3 p0, out _);
            Kepler.GetStateAt(mars.Orbit, 1e7 + mars.Orbit.Period, out double3 p1, out _);
            Assert.Less(math.distance(p0, p1), 1.0, "한 주기 뒤 같은 위치 (1 m 이내)");
        }

        [Test]
        public void Kepler_StateVectorRoundTrip()
        {
            var o = new OrbitalElements
            {
                SemiMajorAxis = 2.4e7, Eccentricity = 0.3, Inclination = 0.7,
                LongitudeOfAscendingNode = 1.2, ArgumentOfPeriapsis = 2.1, MeanAnomalyAtEpoch = 0.4,
                Epoch = 0, Mu = Constants.EarthGM,
            };
            Kepler.GetStateAt(o, 5000, out double3 r, out double3 v);
            var back = Kepler.FromStateVectors(r, v, o.Mu, 5000);
            Kepler.GetStateAt(back, 5000, out double3 r2, out double3 v2);

            Assert.AreEqual(o.SemiMajorAxis, back.SemiMajorAxis, 1e-3);
            Assert.AreEqual(o.Eccentricity, back.Eccentricity, 1e-10);
            Assert.AreEqual(o.Inclination, back.Inclination, 1e-10);
            Assert.AreEqual(o.LongitudeOfAscendingNode, back.LongitudeOfAscendingNode, 1e-10);
            Assert.AreEqual(o.ArgumentOfPeriapsis, back.ArgumentOfPeriapsis, 1e-9);
            Assert.Less(math.distance(r, r2), 1e-3);
            Assert.Less(math.distance(v, v2), 1e-6);
        }

        [Test]
        public void Integrator_LowEarthOrbit_ConservesEnergyOver10Orbits()
        {
            var earth = new CelestialBody { Name = "Earth", GM = Constants.EarthGM, Radius = Constants.EarthRadius };
            var bodies = new[] { earth };
            double r0 = Constants.EarthRadius + 400e3;
            double3 r = new double3(r0, 0, 0);
            double3 v = new double3(0, Kepler.CircularSpeed(earth.GM, r0), 0);
            double period = Constants.TwoPi * Math.Sqrt(r0 * r0 * r0 / earth.GM);
            Assert.AreEqual(92.6, period / 60, 0.2, "ISS 고도 궤도주기 약 92.6분");

            double Energy(double3 rr, double3 vv) => math.lengthsq(vv) * 0.5 - earth.GM / math.length(rr);
            double e0 = Energy(r, v);

            double t = 0, end = 10 * period;
            while (t < end)
            {
                double dt = Math.Min(end - t, GravityIntegrator.SuggestTimeStep(r, t, bodies));
                GravityIntegrator.Step(ref r, ref v, t, dt, bodies, double3.zero);
                t += dt;
            }

            Assert.Less(Math.Abs((Energy(r, v) - e0) / e0), 1e-4, "궤도 에너지 보존");
            Assert.Less(math.distance(r, new double3(r0, 0, 0)), 5000, "10바퀴 후 출발점 복귀 (5 km 이내)");
        }

        [Test]
        public void DominantBody_NearEarthIsEarth_NearMoonIsMoon()
        {
            var sys = SolarSystemData.Create();
            var earth = Find(sys, "Earth");
            var moon = Find(sys, "Moon");
            double3 nearEarth = earth.GetPosition(0) + new double3(7e6, 0, 0);
            double3 nearMoon = moon.GetPosition(0) + new double3(2e6, 0, 0);
            Assert.AreSame(earth, sys.FindDominantBody(nearEarth, 0));
            Assert.AreSame(moon, sys.FindDominantBody(nearMoon, 0));
            Assert.AreEqual("Sun", sys.FindDominantBody(new double3(3 * Constants.AU, 0, 0), 0).Name);
        }
    }
}
