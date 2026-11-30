using System;
using NUnit.Framework;
using ProperTime.Core;
using ProperTime.Demo;
using ProperTime.Ship;
using ProperTime.Universe;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    public class SurvivalTests
    {
        private static ShipEnvironment Space(double flux = 1361) => new ShipEnvironment { StarFlux = flux };

        [Test]
        public void MainEngine_FollowsTsiolkovsky()
        {
            var s = new ShipSystems();
            double m0 = s.TotalMass, h2 = s.Amount[Resource.Hydrogen];
            double expected = 900 * 9.80665 * Math.Log(m0 / (m0 - h2));
            Assert.AreEqual(expected, s.MainEngineDeltaV, 1e-6);
            // 질량 유량 ṁ = F/(Isp·g0) = 1 MN / (900·9.80665) ≈ 113.3 kg/s
            Assert.AreEqual(113.3, ShipSystems.MainEngineMassFlow, 0.1);
            double used = h2;
            s.BurnMainEngine(1.0, 10);
            Assert.AreEqual(used - 113.3 * 10, s.Amount[Resource.Hydrogen], 2);
        }

        [Test]
        public void Antimatter_RelativisticRocketEquation()
        {
            var s = new ShipSystems();
            // 광자 로켓: 질량비 = e^η. 알파 센타우리 1 g 왕복이 아닌 편도(η ≈ 3.70) → 질량비 약 40
            double eta = 2 * 1.849;
            double fuel = s.AntimatterForRapidity(eta);
            Assert.AreEqual(40.4, s.TotalMass / (s.TotalMass - fuel), 0.5);
            // 저속 극한: 연료 ≈ m·Δv/c (차이는 2차 항 m(Δv/c)²/2 ≈ 2 g 정도)
            Assert.AreEqual(s.TotalMass * 1e5 / ShipSystems.SpeedOfLight, s.AntimatterForDeltaV(1e5), 0.01);
        }

        [Test]
        public void Habitat_BreathesNasaRatePerDay_FoodAndWaterArePersonal()
        {
            var s = new ShipSystems { CabinCrew = 1 };
            double o2 = s.Amount[Resource.Oxygen], food = s.Amount[Resource.Food], water = s.Amount[Resource.Water];
            s.Tick(86400, Space());
            Assert.AreEqual(o2 - 0.84, s.Amount[Resource.Oxygen], 1e-6, "거주 모듈 안 1명 = 산소 0.84 kg/일");
            Assert.AreEqual(food, s.Amount[Resource.Food], 1e-9, "식량은 각자 먹는다");
            Assert.AreEqual(water, s.Amount[Resource.Water], 1e-9);

            var deck = new ShipSystems { CabinCrew = 0 };
            double o2b = deck.Amount[Resource.Oxygen];
            deck.Tick(3600, Space());
            Assert.AreEqual(o2b, deck.Amount[Resource.Oxygen], 1e-9, "모두 갑판(우주복)에 있으면 거주 모듈 공기를 안 쓴다");
        }

        [Test]
        public void NoOxygen_IsDeadlyWithinMinutes_ButCryosleepSlowsIt()
        {
            var p = new ProperTime.Player.PlayerState();
            var noAir = new ProperTime.Player.PlayerState.Conditions { InsidePressurized = true, CabinAirOut = true };
            bool down = false;
            for (int i = 0; i < 300; i++) down |= p.Tick(1, noAir);
            Assert.IsTrue(down && p.Down, "산소 없이 4분이면 쓰러진다");

            var sleeper = new ProperTime.Player.PlayerState();
            for (int i = 0; i < 300; i++) sleeper.Tick(1, new ProperTime.Player.PlayerState.Conditions { CabinAirOut = true, Cryosleep = true });
            Assert.Greater(sleeper.Health, 0.9, "동면 중에는 50배 느리다");
        }

        [Test]
        public void SolarPower_FallsWithInverseSquare()
        {
            var s = new ShipSystems();
            double atEarth = s.SolarPower(1361);
            double atMars = s.SolarPower(1361 / (1.524 * 1.524));
            Assert.AreEqual(1361 * 0.3 * 30, atEarth, 1e-6);
            Assert.AreEqual(atEarth / 2.32, atMars, atEarth * 0.01);
        }

        [Test]
        public void Electrolysis_ConservesMass_AndRunsOnSparePowerOnly()
        {
            var s = new ShipSystems();
            s.Amount[Resource.Metal] = 5000;
            s.Build(ModuleType.Electrolyzer);
            s.Build(ModuleType.Reactor);
            s.Amount[Resource.Water] = 1000;
            double before = s.Amount[Resource.Water] + s.Amount[Resource.Oxygen] + s.Amount[Resource.Hydrogen];
            s.Tick(3600, Space());
            double split = 1000 - s.Amount[Resource.Water];
            Assert.Greater(split, 80, "원자로 전력이면 시간당 약 90 kg 이상 분해");
            double after = s.Amount[Resource.Water] + s.Amount[Resource.Oxygen] + s.Amount[Resource.Hydrogen];
            // 질량 보존 (거주 모듈에서 숨 쉰 산소만 빠짐)
            Assert.AreEqual(before - 0.84 / 24, after, 0.01);

            var poor = new ShipSystems();
            poor.Amount[Resource.Metal] = 500;
            poor.Build(ModuleType.Electrolyzer);
            poor.Amount[Resource.Water] = 1000;
            double battery = poor.BatteryEnergy;
            poor.Tick(60, new ShipEnvironment { StarFlux = 0 });
            Assert.GreaterOrEqual(poor.BatteryEnergy, battery - 2000 * 60 - 1, "배터리를 전기분해에 쓰지 않는다");
        }

        [Test]
        public void Building_AddsMassAndUsesMetal_DeckGrowsOutward()
        {
            var s = new ShipSystems();
            s.Amount[Resource.Metal] = 1000;
            double dry = s.DryMass;
            Assert.IsTrue(s.Build(ModuleType.Solar));
            Assert.AreEqual(dry + 300, s.DryMass, 1e-6);
            Assert.AreEqual(880, s.Amount[Resource.Metal], 1e-6);
            int cells = s.DeckCells.Count;
            Assert.IsTrue(s.Build(ModuleType.DeckPlate));
            Assert.AreEqual(cells + 1, s.DeckCells.Count);
            s.Amount[Resource.Metal] = 0;
            Assert.IsFalse(s.CanBuild(ModuleType.Reactor, out string why));
            StringAssert.Contains("metal", why);
        }

        [Test]
        public void MoonPoles_HaveIce_Equator_DoesNot()
        {
            var sys = SolarSystemData.Create();
            var moon = sys.Bodies.Find(b => b.Name == "Moon");
            double3 pole = moon.GetPosition(0) + moon.FromBodyFixed(new double3(0, 0.05, 1) * moon.Radius * 1.001, 0);
            double3 equator = moon.GetPosition(0) + moon.FromBodyFixed(new double3(1, 0, 0) * moon.Radius * 1.001, 0);
            SolarSystemDemo.SiteComposition(moon, pole, 0, out double polarWater, out _, out string info);
            SolarSystemDemo.SiteComposition(moon, equator, 0, out double eqWater, out double metal, out _);
            TestContext.WriteLine(info);
            Assert.Greater(polarWater * 3600, 50, "극지방 영구 그늘: 시간당 50 kg 이상");
            Assert.AreEqual(0, eqWater, 1e-9, "적도는 너무 뜨거워 얼음이 없다");
            Assert.Greater(metal, 0);
        }
    }
}
