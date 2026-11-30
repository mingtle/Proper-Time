using System;
using NUnit.Framework;
using ProperTime.Core;
using ProperTime.Physics;
using ProperTime.Universe;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    public class TerrainTests
    {
        private static double3 RandomDir(ref DeterministicRandom rng) =>
            math.normalize(new double3(rng.Gaussian(), rng.Gaussian(), rng.Gaussian()));

        [Test]
        public void EarthTerrain_OceanCoversAboutSeventyPercent()
        {
            var t = new TerrestrialTerrain(1, Constants.EarthRadius);
            var rng = new DeterministicRandom(5);
            int ocean = 0;
            double maxH = double.MinValue, minH = double.MaxValue;
            const int n = 20000;
            for (int i = 0; i < n; i++)
            {
                t.Sample(RandomDir(ref rng), 6, out double h, out _);
                if (h < 0) ocean++;
                maxH = Math.Max(maxH, h);
                minH = Math.Min(minH, h);
            }
            TestContext.WriteLine($"ocean {100.0 * ocean / n:F1}%, highest {maxH:N0} m, deepest {minH:N0} m");
            Assert.That((double)ocean / n, Is.InRange(0.62, 0.78), "지구 표면의 71%가 바다");
            Assert.Less(maxH, t.MaxHeight);
            Assert.Greater(maxH, 3000, "높은 산맥이 있다");
            Assert.Less(minH, -3000, "심해가 있다");
        }

        [Test]
        public void Terrain_IsDeterministicAndContinuous()
        {
            var t = new TerrestrialTerrain(1, Constants.EarthRadius);
            double3 d = math.normalize(new double3(0.3, -0.5, 0.8));
            Assert.AreEqual(t.Height(d), new TerrestrialTerrain(1, Constants.EarthRadius).Height(d));

            // 1 m 떨어진 두 점의 높이 차이는 작아야 한다 (절벽처럼 끊기지 않음)
            double3 d2 = math.normalize(d + new double3(1.0 / Constants.EarthRadius, 0, 0));
            Assert.Less(Math.Abs(t.Height(d) - t.Height(d2)), 5.0);
        }

        [Test]
        public void CrateredTerrain_IsContinuousEverywhere()
        {
            // 셀 경계 근처를 포함해 아무 곳에서나 1 m 옆 높이 차이가 작아야 한다 (단차가 없어야 한다)
            var t = new CrateredTerrain(4, 3.3895e6) { ReliefHeight = 7000, CraterProbability = 0.35, MariaDepth = 2500 };
            var rng = new DeterministicRandom(11);
            double step = 1.0 / 3.3895e6, worst = 0;
            for (int i = 0; i < 4000; i++)
            {
                double3 d = RandomDir(ref rng);
                double3 d2 = math.normalize(d + RandomDir(ref rng) * step);
                worst = Math.Max(worst, Math.Abs(t.Height(d) - t.Height(d2)));
            }
            TestContext.WriteLine($"largest height change over ~1 m: {worst:N2} m");
            Assert.Less(worst, 5.0);
        }

        [Test]
        public void MoonTerrain_HasCraters()
        {
            var t = new CrateredTerrain(7, 1.7374e6);
            var rng = new DeterministicRandom(9);
            double minH = double.MaxValue, maxH = double.MinValue;
            for (int i = 0; i < 5000; i++)
            {
                t.Sample(RandomDir(ref rng), 8, out double h, out _);
                minH = Math.Min(minH, h);
                maxH = Math.Max(maxH, h);
            }
            TestContext.WriteLine($"moon height range {minH:N0} .. {maxH:N0} m");
            Assert.Less(minH, -2000, "깊은 크레이터");
            Assert.Less(maxH, t.MaxHeight);
        }

        [Test]
        public void FallingCapsule_ReachesTerminalVelocity()
        {
            // 해수면 근처 종단 속도 v = √(2βg/ρ) = √(2·400·9.82/1.225) ≈ 80 m/s
            var earth = new CelestialBody
            {
                Name = "Earth", GM = Constants.EarthGM, Radius = Constants.EarthRadius,
                AtmosphereDensity = 1.225, AtmosphereScaleHeight = 7200,
            };
            var bodies = new[] { earth };
            const double beta = 400;
            double3 r = new double3(Constants.EarthRadius + 3000, 0, 0);
            double3 v = double3.zero;
            double t = 0;
            GravityIntegrator.ExtraAcceleration drag = (rr, vv, tt) =>
                GravityIntegrator.Drag(rr, vv, tt, earth, beta, out _, out _);
            while (math.length(r) - Constants.EarthRadius > 200)
            {
                GravityIntegrator.Step(ref r, ref v, t, 0.01, bodies, drag);
                t += 0.01;
            }
            double altitude = math.length(r) - Constants.EarthRadius;
            double expected = Math.Sqrt(2 * beta * earth.SurfaceGravity / earth.AtmosphereDensityAt(altitude));
            TestContext.WriteLine($"fell 2.8 km in {t:N1} s, speed {math.length(v):N1} m/s (terminal {expected:N1})");
            // 위쪽의 옅은 공기에서 더 빨랐던 속도가 아직 다 줄지 않아 약간 빠르다 (실제로도 그렇다)
            Assert.AreEqual(expected, math.length(v), expected * 0.03);
        }

        [Test]
        public void Reentry_DragLowersOrbit()
        {
            // 근지점 100 km 타원 궤도: 대기를 지날 때마다 에너지를 잃어 원지점이 낮아진다 (대기 제동)
            var earth = new CelestialBody
            {
                Name = "Earth", GM = Constants.EarthGM, Radius = Constants.EarthRadius,
                AtmosphereDensity = 1.225, AtmosphereScaleHeight = 7200,
            };
            var bodies = new[] { earth };
            double rp = Constants.EarthRadius + 100e3, ra = Constants.EarthRadius + 1000e3;
            double a = (rp + ra) / 2;
            double3 r = new double3(ra, 0, 0);
            double3 v = new double3(0, Math.Sqrt(earth.GM * (2 / ra - 1 / a)), 0);
            GravityIntegrator.ExtraAcceleration drag = (rr, vv, tt) =>
                GravityIntegrator.Drag(rr, vv, tt, earth, 400, out _, out _);

            double t = 0, period = Constants.TwoPi * Math.Sqrt(a * a * a / earth.GM);
            while (t < period * 1.0)
            {
                double dt = Math.Min(GravityIntegrator.SuggestTimeStep(r, t, bodies, 0.001), 2.0);
                GravityIntegrator.Step(ref r, ref v, t, dt, bodies, drag);
                t += dt;
            }
            var o = Kepler.FromStateVectors(r, v, earth.GM, t);
            double newApo = o.Apoapsis - Constants.EarthRadius;
            TestContext.WriteLine($"apoapsis after one pass: {newApo / 1000:N1} km (was 1000 km)");
            Assert.Less(newApo, 990e3);
            Assert.Greater(newApo, 100e3);
        }
    }
}
