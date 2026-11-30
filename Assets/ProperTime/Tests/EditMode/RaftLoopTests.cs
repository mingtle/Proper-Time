using NUnit.Framework;
using System.Collections.Generic;
using ProperTime.Game;
using ProperTime.Player;
using ProperTime.Ship;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    public class RaftLoopTests
    {
        [Test]
        public void Crafting_UsesPackFirst_ThenStorage_AndNeedsBenchAndResearch()
        {
            var ship = new ShipSystems();
            var pack = new PlayerState();
            var unlocked = new HashSet<string>();
            pack.Add(Resource.Metal, 15);
            ship.Amount[Resource.Metal] = 100;
            var plate = Recipe.All.Find(r => r.Output == Resource.Plate);
            Assert.IsTrue(Stock.Craft(plate, pack, ship, unlocked, out _));
            Assert.AreEqual(5, pack.Count(Resource.Metal), 1e-9, "가방에서 먼저 10 kg");
            Assert.AreEqual(1, pack.Count(Resource.Plate), 1e-9, "결과는 가방으로");
            Assert.IsTrue(Stock.Craft(plate, pack, ship, unlocked, out _));
            Assert.AreEqual(0, pack.Count(Resource.Metal), 1e-9);
            Assert.AreEqual(95, ship.Amount[Resource.Metal], 1e-9, "모자란 5 kg은 저장고에서");

            var circuit = Recipe.All.Find(r => r.Output == Resource.Circuit);
            Assert.IsFalse(Stock.Craft(circuit, pack, ship, unlocked, out string why1));
            Assert.AreEqual("not researched", why1);
            unlocked.Add("electronics");
            Assert.IsFalse(Stock.Craft(circuit, pack, ship, unlocked, out string why2));
            Assert.AreEqual("needs a crafting bench", why2);
        }

        [Test]
        public void Research_NeedsTable_SpendsSamples_AndUnlocksModules()
        {
            var ship = new ShipSystems();
            var unlocked = new HashSet<string>();
            var tech = Tech.Find("electronics");
            Assert.IsFalse(Tech.ModuleUnlocked(ModuleType.Battery, unlocked));
            Assert.IsTrue(Tech.ModuleUnlocked(ModuleType.CraftingBench, unlocked), "작업대는 처음부터");
            Assert.IsFalse(Stock.Research(tech, null, ship, unlocked, out string why));
            Assert.AreEqual("needs a research table", why);
            ship.PlaceAt(ModuleType.ResearchTable, new int2(1, 1));
            ship.Amount[Resource.Electronics] = 3;
            ship.Amount[Resource.Copper] = 4;
            Assert.IsTrue(Stock.Research(tech, null, ship, unlocked, out _));
            Assert.AreEqual(0, ship.Amount[Resource.Electronics], 1e-9, "표본을 쓴다");
            Assert.IsTrue(Tech.ModuleUnlocked(ModuleType.Battery, unlocked));
            Assert.IsFalse(Stock.Research(tech, null, ship, unlocked, out _), "두 번은 안 된다");
        }

        [Test]
        public void EveryModuleRecipeAndItem_IsReachableAndTranslated()
        {
            var all = new HashSet<string>();
            foreach (var t in Tech.All) all.Add(t.Id);
            foreach (ModuleType m in System.Enum.GetValues(typeof(ModuleType)))
            {
                Assert.IsTrue(Tech.ModuleUnlocked(m, all), m.ToString());
                Assert.IsNotNull(ModuleSpec.All[m].Costs, m + " 비용");
            }
            foreach (var r in Recipe.All) if (r.Tech != null) Assert.IsNotNull(Tech.Find(r.Tech), r.Output.ToString());
            var old = Loc.Current;
            try
            {
                Loc.Current = Language.Korean;
                foreach (Resource res in System.Enum.GetValues(typeof(Resource)))
                    Assert.AreNotEqual(ItemInfo.Of(res).Name, Loc.T(ItemInfo.Of(res).Name), res + " 번역");
                foreach (ModuleType m in System.Enum.GetValues(typeof(ModuleType)))
                    Assert.AreNotEqual(ModuleSpec.All[m].Name, Loc.T(ModuleSpec.All[m].Name), m + " 번역");
            }
            finally { Loc.Current = old; }
        }

        [Test]
        public void PackSlots_SwapMerge_AndExtraSlotsSurviveSaves()
        {
            var p = new PlayerState { Name = "A" };
            p.Slots[3] = new Slot { Used = true, Item = Resource.Plate, Kg = 5 };
            p.Slots[15] = new Slot { Used = true, Item = Resource.Plate, Kg = 18 };
            p.Swap(3, 15);
            Assert.AreEqual(20, p.Slots[15].Kg, 1e-9, "같은 물건은 합친다 (한 칸 20개)");
            Assert.AreEqual(3, p.Slots[3].Kg, 1e-9);
            p.Swap(3, 10);
            Assert.IsFalse(p.Slots[3].Used);
            Assert.AreEqual(3, p.Slots[10].Kg, 1e-9);

            var w = new WorldState();
            w.Crew.Add(p); w.Unlocked.Add("silicon"); w.Looted.Add("Moon");
            var back = WorldState.FromBytes(w.ToBytes());
            Assert.AreEqual(20, back.Crew[0].Slots[15].Kg, 1e-9, "가방 칸(9번 이후)도 저장");
            Assert.AreEqual("silicon", back.Unlocked[0]);
            Assert.AreEqual("Moon", back.Looted[0]);
        }

        [Test]
        public void ThrownHook_FliesCatchesDebris_AndReelsIn()
        {
            var shader = UnityEngine.Shader.Find("Universal Render Pipeline/Lit") ?? UnityEngine.Shader.Find("Standard");
            var field = new ProperTime.Demo.DebrisField(new UnityEngine.Material(shader));
            try
            {
                var bodies = new List<ProperTime.Physics.CelestialBody>();
                var looted = new HashSet<string>();
                var ship = new ShipSystems();
                for (int i = 0; i < 40 && field.Items.Count == 0; i++)
                    field.Step(1, 0, double3.zero, double3.zero, null, bodies, true, ship, true, looted);
                Assert.Greater(field.Items.Count, 0);
                var target = field.Items[0];
                target.Pos = new double3(30, 0, 0);
                target.Vel = double3.zero;
                Assert.IsTrue(field.Throw(double3.zero, new double3(1, 0, 0), 1, double3.zero, double3.zero, false, 7));
                Assert.IsFalse(field.Throw(double3.zero, new double3(1, 0, 0), 1, double3.zero, double3.zero, false, 7), "날아가는 중에는 다시 못 던진다");
                string got = null;
                for (int i = 0; i < 400 && got == null; i++)
                    got = field.Step(0.05, 0, double3.zero, double3.zero, null, bodies, true, ship, true, looted);
                Assert.IsNotNull(got, "걸려서 감겨 온다");
                Assert.AreEqual(7, field.HookOwner);
                Assert.AreEqual(ProperTime.Demo.DebrisField.HookState.Idle, field.State);

                // 다른 잔해를 모두 치우고 빈 곳으로 던지면 줄 끝(60 m)에서 돌아온다
                foreach (var it in field.Items) it.Pos = new double3(0, 0, -500);
                Assert.IsTrue(field.Throw(double3.zero, new double3(0, 0, 1), 1, double3.zero, double3.zero, false, 7));
                for (int i = 0; i < 200 && field.State != ProperTime.Demo.DebrisField.HookState.Returning; i++)
                    field.Step(0.05, 0, double3.zero, double3.zero, null, bodies, true, ship, true, looted);
                Assert.AreEqual(ProperTime.Demo.DebrisField.HookState.Returning, field.State);
                Assert.That(math.length(field.HookPos), Is.InRange(59.0, 64.0));
            }
            finally { field.Clear(); }
        }
    }
}
