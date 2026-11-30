using NUnit.Framework;
using ProperTime.Player;
using ProperTime.Ship;
using UnityEngine;

namespace ProperTime.Tests
{
    public class LifelineTests
    {
        private static ShipLayout Deck() => ShipLayout.From(new ShipSystems(), false);

        private static DeckWalker JumpOff(ShipLayout l)
        {
            // 갑판 가장자리 근처에서 무중력 점프 + 바깥쪽으로 밀기
            var w = new DeckWalker { Position = new Vector3(4.5f, ShipLayout.DeckTop, 0) };
            w.Step(0.02f, Vector2.zero, true, false, Vector3.zero, l);
            w.Velocity = new Vector3(2.5f, 0.8f, 0);
            for (int i = 0; i < 50; i++) w.Step(0.02f, Vector2.zero, false, false, Vector3.zero, l);
            return w;
        }

        [Test]
        public void LeavingTheDeck_ClipsTheLifelineToTheNearestEdge()
        {
            var l = Deck();
            var w = JumpOff(l);
            Assert.IsTrue(w.Floating);
            Assert.IsTrue(w.AnchorSet);
            Assert.IsTrue(l.OnDeck(w.Anchor), "고리는 갑판 위");
            Assert.Greater(w.Anchor.x, 3.0f, "뛰어내린 가장자리 쪽에 걸린다");
        }

        [Test]
        public void Lifeline_StopsYouAt25m()
        {
            var l = Deck();
            var w = JumpOff(l);
            w.Velocity = new Vector3(3, 0, 0);
            for (int i = 0; i < 1500; i++) w.Step(0.02f, Vector2.zero, false, false, Vector3.zero, l);
            Assert.LessOrEqual(Vector3.Distance(w.Position, w.Anchor), DeckWalker.TetherLength + 0.6f);
        }

        [Test]
        public void ReelingIn_BringsYouBackOntoTheDeck_FasterWhenACrewmatePulls()
        {
            var l = Deck();
            float Time(float speed)
            {
                var w = JumpOff(l);
                w.Velocity = new Vector3(3, 0, 0);
                for (int i = 0; i < 300; i++) w.Step(0.02f, Vector2.zero, false, false, Vector3.zero, l); // 멀리 떠내려간다
                float t = 0;
                while (w.Floating && t < 60) { w.Reel(speed, 0.02f, l); w.Step(0.02f, Vector2.zero, false, false, Vector3.zero, l); t += 0.02f; }
                Assert.IsFalse(w.Floating, "갑판에 다시 붙는다");
                Assert.IsTrue(l.OnDeck(w.Position));
                return t;
            }
            float self = Time(DeckWalker.SelfReelSpeed), crew = Time(DeckWalker.CrewPullSpeed);
            Assert.Less(crew, self * 0.5f, $"동료가 당기면 두 배 넘게 빠르다 (혼자 {self:0.0}s, 동료 {crew:0.0}s)");
        }

        [Test]
        public void SuitThruster_IsGentleAndCapped()
        {
            var l = Deck();
            var w = JumpOff(l);
            for (int i = 0; i < 500; i++) w.Thrust(Vector3.forward, 0.02f);
            Assert.LessOrEqual(w.Velocity.magnitude, DeckWalker.SuitMaxSpeed + 1e-4f);
        }
    }
}
