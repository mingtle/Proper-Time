using NUnit.Framework;
using ProperTime.Core;
using ProperTime.Universe;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    public class UniverseTests
    {
        [Test]
        public void SunLikeStar_HasSolarValues()
        {
            var sun = StarGenerator.FromMass(1.0);
            Assert.AreEqual(1.0, sun.Luminosity, 1e-9);
            Assert.AreEqual(5772, sun.Temperature, 1);
            Assert.AreEqual(SpectralClass.G, sun.Class);
            Assert.AreEqual(1e10, sun.MainSequenceLifetime, 1);
        }

        [Test]
        public void KroupaIMF_AboutThreeQuartersAreRedDwarfs()
        {
            var rng = new DeterministicRandom(42);
            int low = 0;
            const int n = 200000;
            for (int i = 0; i < n; i++)
                if (StarGenerator.SampleKroupaMass(ref rng) < 0.5) low++;
            Assert.AreEqual(0.76, (double)low / n, 0.01);
        }

        [Test]
        public void EarthTwin_HasRealisticTemperatureAndAtmosphere()
        {
            var sun = StarGenerator.FromMass(1.0);
            var orbit = new Physics.OrbitalElements { SemiMajorAxis = Constants.AU, Mu = sun.GM };
            var earth = PlanetGenerator.Build(sun, 0, 1, 1.0, 0.3, orbit);

            Assert.AreEqual(255, earth.EquilibriumTemperature, 3, "지구 복사평형온도 255K");
            Assert.AreEqual(1.0, earth.RadiusEarth, 1e-9);
            Assert.IsTrue(earth.InHabitableZone);
            Assert.IsTrue(earth.RetainsNitrogen, "지구는 질소 대기를 유지");
            Assert.IsFalse(earth.RetainsHydrogen, "지구는 수소를 잃는다");
        }

        [Test]
        public void MoonAndMarsAtmospheres_MatchReality()
        {
            var sun = StarGenerator.FromMass(1.0);
            // 달: 탈출속도 2.38 km/s, 약 270K
            Assert.IsFalse(PlanetGenerator.RetainsGas(2380, 270, 28.014), "달은 대기를 유지 못함");
            // 화성: 탈출속도 5.03 km/s, 평형온도 약 210K → CO₂는 남고 N₂는 대부분 잃음
            Assert.IsTrue(PlanetGenerator.RetainsGas(5030, 210, 44.01), "화성 CO₂ 대기 유지");
            Assert.IsFalse(PlanetGenerator.RetainsGas(5030, 210, 28.014), "화성 N₂ 상실");
        }

        [Test]
        public void JupiterMass_GivesJupiterLikeRadius()
        {
            double r = PlanetGenerator.RadiusFromMass(317.8);
            Assert.That(r, Is.InRange(9.0, 15.0), "목성 반지름 11.2 R⊕ (통계적 관계라 오차 있음)");
        }

        [Test]
        public void Generation_IsDeterministic()
        {
            var a = new GalaxyModel(12345);
            var b = new GalaxyModel(12345);
            var sector = GalaxyModel.SectorOf(GalaxyModel.SunPositionParsec);

            Assert.AreEqual(a.StarCountInSector(sector), b.StarCountInSector(sector));
            var s1 = a.GetStar(sector, 3, out double3 p1);
            var s2 = b.GetStar(sector, 3, out double3 p2);
            Assert.AreEqual(s1.Mass, s2.Mass);
            Assert.AreEqual(p1, p2);

            var planets1 = PlanetGenerator.Generate(s1);
            var planets2 = PlanetGenerator.Generate(s2);
            Assert.AreEqual(planets1.Length, planets2.Length);
            for (int i = 0; i < planets1.Length; i++)
                Assert.AreEqual(planets1[i].MassEarth, planets2[i].MassEarth);

            var other = new GalaxyModel(999).GetStar(sector, 3, out _);
            Assert.AreNotEqual(s1.Mass, other.Mass, "다른 시드면 다른 우주");
        }

        [Test]
        public void SolarNeighborhood_HasRealisticStarDensity()
        {
            var galaxy = new GalaxyModel(1);
            var sector = GalaxyModel.SectorOf(GalaxyModel.SunPositionParsec);
            int count = galaxy.StarCountInSector(sector);
            // 태양 주변 10 pc 정육면체(1000 pc³)에는 실제로 약 100개의 별
            Assert.That(count, Is.InRange(50, 150));
            TestContext.WriteLine($"Stars in Sun's sector: {count}");
        }

        [Test]
        public void GalacticPoleAndCenter_HaveCorrectSkyPositions()
        {
            // 은하 북극: RA 192.86°, Dec +27.13° / 은하 중심(궁수자리 A*): RA 266.40°, Dec −28.94°
            CoordinateTransforms.ToRaDec(CoordinateTransforms.GalacticToEquatorial(new double3(0, 0, 1)), out double ra, out double dec);
            Assert.AreEqual(192.86, ra, 0.01);
            Assert.AreEqual(27.13, dec, 0.01);
            CoordinateTransforms.ToRaDec(CoordinateTransforms.GalacticToEquatorial(new double3(1, 0, 0)), out ra, out dec);
            Assert.AreEqual(266.40, ra, 0.01);
            Assert.AreEqual(-28.94, dec, 0.01);

            // 천구 북극은 황도 좌표에서 황도 북극으로부터 23.44° 기울어져 있다
            double3 ncpEcl = CoordinateTransforms.EquatorialToEcliptic(new double3(0, 0, 1));
            Assert.AreEqual(23.4393, math.degrees(math.acos(ncpEcl.z)), 1e-3);
        }

        [Test]
        public void VisualMagnitudes_MatchRealStars()
        {
            // 태양 절대 V 등급 4.83
            Assert.AreEqual(4.83, World.StarfieldBuilder.ApparentMagnitude(1.0, 5772, 10.0), 0.12);
            // 시리우스 A: 25.4 L☉, 9940 K, 2.64 pc → −1.46
            Assert.AreEqual(-1.46, World.StarfieldBuilder.ApparentMagnitude(25.4, 9940, 2.64), 0.3);
            // 아크투루스(적색거성): 170 L☉, 4286 K, 11.26 pc → −0.05
            Assert.AreEqual(-0.05, World.StarfieldBuilder.ApparentMagnitude(170, 4286, 11.26), 0.4);
            // 베텔게우스(적색초거성): ~1.2e5 L☉, 3600 K, ~168 pc → 약 0.5
            Assert.AreEqual(0.5, World.StarfieldBuilder.ApparentMagnitude(1.2e5, 3600, 168), 0.6);
        }

        [Test]
        public void StellarEvolution_PopulationFractions()
        {
            int giants = 0, whiteDwarfs = 0, remnants = 0;
            const int n = 200000;
            for (ulong i = 0; i < n; i++)
            {
                var s = StarGenerator.Generate(Hash.Mix(i + 77));
                if (s.IsGiant) giants++;
                else if (s.Stage == StellarStage.WhiteDwarf) whiteDwarfs++;
                else if (s.Stage != StellarStage.MainSequence) remnants++;
            }
            TestContext.WriteLine($"giants {100.0 * giants / n:F2}%, white dwarfs {100.0 * whiteDwarfs / n:F2}%, NS/BH {100.0 * remnants / n:F3}%");
            // 태양 근처 실제 비율: 거성 ~0.5~1%, 백색왜성 ~5~7%
            Assert.That((double)giants / n, Is.InRange(0.002, 0.02));
            Assert.That((double)whiteDwarfs / n, Is.InRange(0.03, 0.10));
        }

        [Test]
        public void NakedEyeSky_IsDominatedByLuminousStars()
        {
            var mesh = World.StarfieldBuilder.Build(new GalaxyModel(20261130), 200, 6.5, 1e6f, 0.001f, out var stats);
            UnityEngine.Object.DestroyImmediate(mesh);
            double giantFraction = (double)stats.VisibleGiants / stats.Visible;
            TestContext.WriteLine($"visible {stats.Visible}, giants {giantFraction:P1}, scanned {stats.Scanned}, {stats.Milliseconds:N0} ms");
            // 맨눈에 보이는 별의 상당수는 거성이다 (전체 별 중 거성은 1% 미만인데도)
            Assert.Greater(giantFraction, 0.15);
        }

        [Test]
        public void MilkyWay_PlaneBrighterThanPoles_AndDustDarkensCenterLine()
        {
            double B(double l, double b) =>
                GalaxyModel.SkySurfaceBrightness(CoordinateTransforms.FromGalacticLB(l, b), out _);

            double pole = B(0, 90);
            TestContext.WriteLine($"pole {pole:E2}, center(l0,b-5) {B(0, -5):E2}, anticenter {B(180, 0):E2}, " +
                                  $"l30 b0 {B(30, 0):E2}, l30 b3 {B(30, 3):E2}");
            Assert.Greater(B(0, -5) / pole, 20, "은하 중심 쪽이 극 방향보다 훨씬 밝다");
            Assert.Greater(B(180, 0) / pole, 2, "반대편 은하면도 극보다 밝다");
            Assert.Greater(B(0, -5), B(180, 0), "중심 방향이 반대 방향보다 밝다");
            Assert.Less(B(30, 0), B(30, 3), "은하면 한가운데는 먼지 때문에 오히려 어둡다 (Great Rift)");
        }

        [Test]
        public void Galaxy_TotalStarsAndPlanets_Scale()
        {
            double stars = GalaxyModel.EstimatedTotalStars();
            Assert.That(stars, Is.InRange(1e10, 1e12));

            // 표본 별 2000개로 별당 평균 행성 수 추정
            int planets = 0;
            const int sample = 2000;
            for (ulong i = 0; i < sample; i++)
                planets += PlanetGenerator.Generate(StarGenerator.Generate(Hash.Mix(i))).Length;
            double perStar = (double)planets / sample;

            TestContext.WriteLine($"Stars: {stars:E3}, planets/star: {perStar:F2}, planets: {stars * perStar:E3}");
            Assert.That(perStar, Is.InRange(2.0, 6.0));
        }
    }
}
