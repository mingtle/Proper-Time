using System;
using NUnit.Framework;
using ProperTime.Core;
using ProperTime.Physics;
using ProperTime.Ship;
using ProperTime.Universe;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.Tests
{
    public class ShipTests
    {
        private static CelestialBody Find(PlanetarySystem s, string n) => s.Bodies.Find(b => b.Name == n);

        [Test]
        public void Autopilot_EarthToMars_MatchesEndpointsAndRespectsAccelerationLimit()
        {
            var sys = SolarSystemData.Create();
            var earth = Find(sys, "Earth");
            var mars = Find(sys, "Mars");
            double t0 = 0;
            earth.GetState(t0, out double3 ep, out double3 ev);
            double r = earth.Radius + 400e3;
            double3 p0 = ep + new double3(r, 0, 0);
            double3 v0 = ev + new double3(0, Kepler.CircularSpeed(earth.GM, r), 0);

            var plan = TransferPlan.Solve(mars, t0, p0, v0, 9.80665);
            TestContext.WriteLine($"Earth → Mars at ≤1 g: {plan.Duration / Constants.Day:N2} days");

            // 출발 상태 일치
            plan.Evaluate(t0, out double3 sp, out double3 sv, out _);
            Assert.Less(math.distance(sp, p0), 1e-3);
            Assert.Less(math.distance(sv, v0), 1e-6);

            // 도착: 화성 주위 원궤도 (궤도 요소로 확인)
            plan.Evaluate(plan.EndTime, out double3 epos, out double3 evel, out _);
            mars.GetState(plan.EndTime, out double3 mp, out double3 mv);
            var orbit = Kepler.FromStateVectors(epos - mp, evel - mv, mars.GM, plan.EndTime);
            Assert.Less(orbit.Eccentricity, 1e-6, "원궤도");
            Assert.AreEqual(plan.OrbitRadius, orbit.SemiMajorAxis, 1.0);

            // 경로 내내 가속도 1 g 이하
            double maxA = 0;
            for (int i = 0; i <= 200; i++)
            {
                plan.Evaluate(t0 + plan.Duration * i / 200, out _, out _, out double3 a);
                maxA = Math.Max(maxA, math.length(a));
            }
            Assert.LessOrEqual(maxA, 9.80665 * 1.001);
            Assert.That(plan.Duration / Constants.Day, Is.InRange(1.0, 10.0), "1 g로 화성까지 며칠");
        }

        [Test]
        public void Autopilot_VelocityIsDerivativeOfPosition()
        {
            var sys = SolarSystemData.Create();
            var moon = Find(sys, "Moon");
            var earth = Find(sys, "Earth");
            earth.GetState(0, out double3 ep, out double3 ev);
            var plan = TransferPlan.Solve(moon, 0, ep + new double3(7e6, 0, 0), ev, 9.80665);
            double t = plan.Duration * 0.37, h = 0.01;
            plan.Evaluate(t - h, out double3 a, out _, out _);
            plan.Evaluate(t + h, out double3 b, out _, out _);
            plan.Evaluate(t, out _, out double3 v, out double3 acc);
            Assert.Less(math.distance((b - a) / (2 * h), v), 1e-2);
            plan.Evaluate(t - h, out _, out double3 va, out _);
            plan.Evaluate(t + h, out _, out double3 vb, out _);
            Assert.Less(math.distance((vb - va) / (2 * h), acc), 1e-3);
        }

        [Test]
        public void Sas_TurnsThrustAxisToTargetAndStops()
        {
            var att = new ShipAttitude(40000, new Vector3(10, 4, 10), 3e5f) { Mode = SasMode.Prograde };
            Vector3 target = new Vector3(0.3f, -0.2f, 0.93f).normalized;
            float t = 0;
            while (t < 20)
            {
                att.Step(0.02f, Vector3.zero, target);
                t += 0.02f;
            }
            Assert.Less(Vector3.Angle(att.ThrustAxis, target), 0.5f, "20초 안에 목표 방향");
            Assert.Less(att.AngularVelocity.magnitude, 0.01f, "회전이 멈춘다");
        }

        [Test]
        public void ReactionWheel_AngularAccelerationFollowsTorqueOverInertia()
        {
            var att = new ShipAttitude(40000, new Vector3(10, 4, 10), 3e5f) { Mode = SasMode.Off };
            att.Step(1f, new Vector3(1, 0, 0), null); // 최대 토크로 1초 피치
            float expected = 3e5f / att.Inertia.x;    // α = τ / I
            Assert.AreEqual(expected, att.AngularVelocity.magnitude, expected * 1e-3);
        }

        [Test]
        public void RegionQuery_FindsLuminousStarsOnly()
        {
            var g = new GalaxyModel(20261130);
            var list = StarCatalog.QueryParallel(g, GalaxyModel.SunPositionParsec, 60, s => s.Luminosity >= 3, includeSun: false);
            Assert.Greater(list.Count, 50);
            foreach (var s in list) Assert.GreaterOrEqual(s.Star.Luminosity, 3);
            var again = StarCatalog.QueryParallel(g, GalaxyModel.SunPositionParsec, 60, s => s.Luminosity >= 3, includeSun: false);
            Assert.AreEqual(list.Count, again.Count, "결정론적");
            TestContext.WriteLine($"{list.Count} stars ≥ 3 Lsun within 60 pc");
        }
    }
}
