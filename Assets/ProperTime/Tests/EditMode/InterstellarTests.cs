using System;
using NUnit.Framework;
using ProperTime.Core;
using ProperTime.Physics;
using ProperTime.Universe;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    public class InterstellarTests
    {
        private static RelativisticCruise CruiseLightYears(double ly) =>
            new RelativisticCruise(double3.zero, new double3(ly * Constants.LightYear, 0, 0), 9.80665, 0);

        [Test]
        public void OneG_ToAlphaCentauri_MatchesTextbook()
        {
            // 4.37 광년을 1 g 가속·감속: 우주선 시계 약 3.6년, 지구 시계 약 6.0년, 최고 속도 약 0.95c
            var c = CruiseLightYears(4.37);
            TestContext.WriteLine($"proper {c.TotalProperTime / Constants.JulianYear:N3} yr, " +
                                  $"coordinate {c.TotalCoordinateTime / Constants.JulianYear:N3} yr, peak {c.PeakBeta:N4} c");
            Assert.AreEqual(3.58, c.TotalProperTime / Constants.JulianYear, 0.03);
            Assert.AreEqual(6.0, c.TotalCoordinateTime / Constants.JulianYear, 0.05);
            Assert.AreEqual(0.952, c.PeakBeta, 0.003);
        }

        [Test]
        public void Cruise_NeverExceedsLightSpeed_AndArrivesAtRest()
        {
            var c = CruiseLightYears(100);
            double maxBeta = 0, lastX = -1;
            for (int i = 0; i <= 1000; i++)
            {
                c.Evaluate(c.TotalCoordinateTime * i / 1000.0, out double3 p, out _, out _, out double beta, out _);
                Assert.Less(beta, 1.0);
                Assert.GreaterOrEqual(p.x, lastX, "항상 앞으로만 간다");
                lastX = p.x;
                maxBeta = Math.Max(maxBeta, beta);
            }
            c.Evaluate(c.EndTime, out double3 end, out double3 v, out double tau, out _, out _);
            Assert.Less(math.distance(end, c.End), 1.0, "목적지 도착 (1 m 이내)");
            Assert.Less(math.length(v), 1e-3, "정지 상태로 도착");
            Assert.AreEqual(c.TotalProperTime, tau, 1.0);
            TestContext.WriteLine($"100 ly: peak {maxBeta:N6} c, ship {c.TotalProperTime / Constants.JulianYear:N2} yr, galaxy {c.TotalCoordinateTime / Constants.JulianYear:N1} yr");
        }

        [Test]
        public void Cruise_IsContinuousAtFlipPoint()
        {
            var c = CruiseLightYears(10);
            double t = c.HalfCoordinateTime;
            c.Evaluate(t - 1, out double3 a, out double3 va, out double ta, out _, out _);
            c.Evaluate(t + 1, out double3 b, out double3 vb, out double tb, out _, out _);
            Assert.AreEqual(c.Distance / 2, (a.x + b.x) / 2, 1e3);
            Assert.Less(math.distance(va, vb), 30, "중간 지점에서 속도가 끊기지 않는다");
            Assert.Greater(tb, ta);
        }

        [Test]
        public void NewtonianLimit_ShortTrip()
        {
            // 짧은 거리에서는 고전역학과 같아야 한다: 가속 구간 x = ½at²
            var c = new RelativisticCruise(double3.zero, new double3(1e12, 0, 0), 10, 0);
            double t = 1000;
            c.Evaluate(t, out double3 p, out double3 v, out double tau, out _, out _);
            // 차이는 상대론 보정항 −a³t⁴/(8c²) ≈ 1.4 mm 뿐 (5000 km 중)
            Assert.AreEqual(0.5 * 10 * t * t - 10.0 * 10 * 10 * t * t * t * t / (8 * Constants.SpeedOfLight * Constants.SpeedOfLight), p.x, 1e-6);
            double u = 10 * t / Constants.SpeedOfLight;
            Assert.AreEqual(10 * t * (1 - u * u / 2), v.x, 1e-8); // v ≈ at(1 − u²/2)
            Assert.AreEqual(t, tau, 1e-6);
        }

        [Test]
        public void GeneratedSystem_IsDeterministicAndPhysical()
        {
            var galaxy = new GalaxyModel(20261130);
            var stars = StarCatalog.Query(galaxy, GalaxyModel.SunPositionParsec, 5, includeSun: false);
            Assert.Greater(stars.Count, 10, "태양 주변 5 pc 안에 별이 여럿 있다 (실제 약 60개)");

            StarRef star = stars[0];
            foreach (var s in stars)
                if (PlanetGenerator.Generate(s.Star).Length >= 2) { star = s; break; }

            var a = StarSystemFactory.Build(star);
            var b = StarSystemFactory.Build(star);
            Assert.AreEqual(a.Bodies.Count, b.Bodies.Count);
            Assert.IsTrue(a.Bodies[0].IsStar);
            for (int i = 1; i < a.Bodies.Count; i++)
            {
                var p = a.Bodies[i];
                Assert.AreEqual(p.GM, b.Bodies[i].GM);
                Assert.AreSame(a.Bodies[0], p.Parent);
                Assert.IsTrue(p.Rotation.IsValid, "모든 행성은 자전한다");
                if (p.AtmosphereDensity > 0)
                    Assert.That(p.AtmosphereScaleHeight, Is.InRange(1000, 200000), $"{p.Name} 대기 스케일 높이");
            }
            TestContext.WriteLine($"{star.Name}: {star.Star.Class} {star.Star.Mass:N2} Msun, {a.Bodies.Count - 1} planets, " +
                                  $"{math.distance(star.PositionParsec, GalaxyModel.SunPositionParsec) * 3.2616:N2} ly away");
        }

        [Test]
        public void EarthLikeAtmosphere_FromIdealGasLaw()
        {
            // 지구 쌍둥이: 1 bar, 질소, 평형온도 255 K + 온실 33 K = 288 K → ρ ≈ 1.23 kg/m³, H ≈ 8.4 km
            var sun = StarGenerator.FromMass(1.0);
            var orbit = new OrbitalElements { SemiMajorAxis = Constants.AU, Mu = sun.GM };
            var p = PlanetGenerator.Build(sun, 0, 1, 1.0, 0.3, orbit);
            var body = new CelestialBody { Radius = p.RadiusMeters, GM = p.GM };
            StarSystemFactory.SetAtmosphere(body, p);
            Assert.AreEqual(1.225, body.AtmosphereDensity, 0.03);
            Assert.AreEqual(8400, body.AtmosphereScaleHeight, 300);
        }

        [Test]
        public void LocalAndGalacticCoordinates_RoundTrip()
        {
            double3 delta = new double3(1.3, -0.4, 0.25); // pc
            double3 local = StarCatalog.ModelDeltaToLocalMeters(delta);
            Assert.AreEqual(math.length(delta) * Constants.Parsec, math.length(local), 1e3);
            Assert.Less(math.distance(StarCatalog.LocalMetersToModelDelta(local), delta), 1e-9);
        }
    }
}
