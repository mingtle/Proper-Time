using NUnit.Framework;
using ProperTime.Audio;
using ProperTime.Game;
using ProperTime.Player;
using ProperTime.Ship;
using Unity.Mathematics;

namespace ProperTime.Tests
{
    public class HazardTests
    {
        [Test]
        public void BrokenModules_StopWorking_AndSurviveSaves()
        {
            var s = new ShipSystems();
            s.Amount[Resource.Metal] = 1000;
            s.PlaceAt(ModuleType.Solar, new int2(1, 1));
            double before = s.SolarPower(1361);
            s.Broken.Add(new int2(1, 1));
            Assert.AreEqual(0, s.Count(ModuleType.Solar), "고장 난 태양전지판은 발전하지 않는다");
            Assert.AreEqual(1, s.CountBuilt(ModuleType.Solar));
            Assert.Less(s.SolarPower(1361), before);

            var w = new WorldState();
            w.Broken.Add(new int2(1, 1));
            Assert.AreEqual(new int2(1, 1), WorldState.FromBytes(w.ToBytes()).Broken[0]);

            s.Demolish(new int2(1, 1), out _);
            Assert.AreEqual(0, s.Broken.Count, "철거하면 고장 표시도 사라진다");
        }

        [Test]
        public void SurvivalPace_ScalesHungerAndSuit_ButNotSuffocation()
        {
            var p = new PlayerState();
            p.Tick(3600, new PlayerState.Conditions { InsidePressurized = true, Pace = 24 });
            Assert.AreEqual(0, p.Food, 1e-9, "×24: 1시간이면 하루치 배고픔");

            var suit = new PlayerState();
            int seconds = 0;
            while (!suit.Down && seconds < 3600) { suit.Tick(1, new PlayerState.Conditions { Pace = 24 }); seconds++; }
            Assert.That(seconds / 60.0, Is.InRange(20.0, 24.5), "×24: 우주복 8시간 → 20분 + 질식 약 4분");
        }

        [Test]
        public void Sounds_AreSynthesizedWithoutFiles()
        {
            foreach (SoundId id in System.Enum.GetValues(typeof(SoundId)))
                Assert.Greater(SoundBank.Effect(id).samples, 0, id.ToString());
            Assert.Greater(SoundBank.AmbientMusic().length, 20f);
        }
    }
}
