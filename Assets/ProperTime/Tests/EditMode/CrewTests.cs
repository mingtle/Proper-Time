using NUnit.Framework;
using ProperTime.Game;
using ProperTime.Player;
using ProperTime.Ship;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    public class CrewTests
    {
        private static PlayerState.Conditions OnDeck => new PlayerState.Conditions();

        [Test]
        public void Inventory_StacksSplitsAndRemoves()
        {
            var p = new PlayerState();
            Assert.AreEqual(300, p.Add(Resource.Metal, 300), 1e-9, "200 kg씩 두 칸");
            Assert.AreEqual(300, p.Count(Resource.Metal), 1e-9);
            Assert.AreEqual(3, p.Add(Resource.Water, 3), 1e-9);
            // 남은 칸: 19 - 2(금속) - 1(물) = 16칸 → 식량 4 kg × 16 = 64 kg까지만
            Assert.AreEqual(64, p.Add(Resource.Food, 100), 1e-9, "가방이 차면 일부만 들어간다");
            Assert.AreEqual(250, p.Remove(Resource.Metal, 250), 1e-9);
            Assert.AreEqual(50, p.Count(Resource.Metal), 1e-9);
            Assert.IsFalse(p.Slots[0].Used, "0번 칸은 망치");
        }

        [Test]
        public void SuitOxygen_LastsEightHours_OnTheDeck()
        {
            var p = new PlayerState();
            int seconds = 0;
            while (!p.Down && seconds < 12 * 3600) { p.Tick(10, OnDeck); seconds += 10; }
            Assert.That(seconds / 3600.0, Is.InRange(8.0, 8.2), "EMU 8시간 + 질식 약 4분");
        }

        [Test]
        public void EatingAndDrinking_FollowNasaRates()
        {
            var p = new PlayerState { Food = 0.5, Water = 0.5 };
            p.Add(Resource.Food, 2);
            p.Add(Resource.Water, 5);
            int foodSlot = System.Array.FindIndex(p.Slots, s => s.Used && s.Item == Resource.Food);
            int waterSlot = System.Array.FindIndex(p.Slots, s => s.Used && s.Item == Resource.Water);
            Assert.AreEqual(0.25, p.Use(foodSlot), 1e-9);
            Assert.AreEqual(0.75, p.Food, 1e-9, "식량 0.25 kg = 하루치(1 kg)의 25%");
            Assert.AreEqual(0.5, p.Use(waterSlot), 1e-9);
            Assert.AreEqual(0.7, p.Water, 1e-9, "물 0.5 kg = 하루치(2.5 kg)의 20%");

            var q = new PlayerState();
            q.Tick(43200, new PlayerState.Conditions { InsidePressurized = true });
            Assert.AreEqual(0.5, q.Food, 1e-9, "반나절이면 포만감 절반");
            Assert.AreEqual(0.5, q.Water, 1e-9);
        }

        [Test]
        public void Down_Then_RespawnLosesItems()
        {
            var p = new PlayerState { Health = 0.001, SuitO2 = 0 };
            p.Add(Resource.Metal, 100);
            for (int i = 0; i < 10 && !p.Down; i++) p.Tick(1, OnDeck);
            Assert.IsTrue(p.Down);
            Assert.AreEqual(PlayerState.RespawnSeconds, p.DownTimer, 1.0);
            p.Respawn();
            Assert.IsFalse(p.Down);
            Assert.AreEqual(0, p.Count(Resource.Metal), 1e-9, "소지품을 잃는다");
            Assert.AreEqual(PlayerState.SuitO2Capacity, p.SuitO2, 1e-9);
        }

        [Test]
        public void Placement_RulesAndDemolishKeepDeckConnected()
        {
            var s = new ShipSystems();
            Assert.IsFalse(s.CanPlace(ModuleType.Solar, new int2(0, 0), out _), "거주 모듈 자리");
            Assert.IsTrue(s.CanPlace(ModuleType.Solar, new int2(1, 1), out _));
            Assert.IsFalse(s.CanPlace(ModuleType.Solar, new int2(5, 5), out _), "갑판 밖");
            Assert.IsTrue(s.CanPlace(ModuleType.DeckPlate, new int2(2, 0), out _), "갑판에 붙은 빈 칸");
            Assert.IsFalse(s.CanPlace(ModuleType.DeckPlate, new int2(4, 0), out _), "떨어진 칸");

            Assert.IsTrue(s.PlaceAt(ModuleType.DeckPlate, new int2(2, 0)));
            Assert.IsTrue(s.PlaceAt(ModuleType.DeckPlate, new int2(3, 0)));
            Assert.IsTrue(s.PlaceAt(ModuleType.Solar, new int2(3, 0)));
            Assert.IsFalse(s.CanPlace(ModuleType.Battery, new int2(3, 0), out _), "이미 모듈");

            var solar = s.Demolish(new int2(3, 0), out _);
            Assert.IsNotNull(solar, "모듈 철거");
            Assert.AreEqual(2, System.Array.Find(solar, x => x.res == Resource.SolarCell).amount, 1e-9, "비용의 절반 환급 (태양전지 4 → 2)");
            Assert.IsNull(s.Demolish(new int2(2, 0), out _), "가운데 판을 빼면 (3,0)이 떨어진다 → 거부");
            Assert.AreEqual(2, s.Demolish(new int2(3, 0), out _)[0].amount, 1e-9, "갑판 판: 금속 판 4 → 2");
            Assert.IsNotNull(s.Demolish(new int2(2, 0), out _));
            Assert.IsNull(s.Demolish(new int2(0, 0), out _), "기본 갑판은 뜯을 수 없다");
        }

        [Test]
        public void CrewStates_RoundTripInSaves_AndOldSavesStillLoad()
        {
            var w = new WorldState { WorldName = "Crew" };
            var p = new PlayerState { Name = "Mate", Health = 0.4, Food = 0.3 };
            p.Add(Resource.Metal, 120);
            w.Crew.Add(p);
            var back = WorldState.FromBytes(w.ToBytes());
            Assert.AreEqual(1, back.Crew.Count);
            Assert.AreEqual("Mate", back.Crew[0].Name);
            Assert.AreEqual(0.4, back.Crew[0].Health, 1e-12);
            Assert.AreEqual(120, back.Crew[0].Count(Resource.Metal), 1e-9);

            // 형식 1 (승무원 목록 없음)도 읽힌다: 마지막 Crew.Count(int)를 잘라낸 데이터
            var bytes = new WorldState { WorldName = "Old" }.ToBytes();
            var trimmed = new byte[bytes.Length - 20]; // Crew.Count, Broken.Count, 형식 3 블록(int 3개)
            System.Array.Copy(bytes, trimmed, trimmed.Length);
            Assert.AreEqual(0, WorldState.FromBytes(trimmed).Crew.Count);
        }
    }
}
