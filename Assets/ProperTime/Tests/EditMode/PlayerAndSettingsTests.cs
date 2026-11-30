using System.Text.RegularExpressions;
using NUnit.Framework;
using ProperTime.Game;
using ProperTime.Player;
using ProperTime.Ship;
using UnityEngine;

namespace ProperTime.Tests
{
    public class PlayerAndSettingsTests
    {
        private static ShipLayout Deck(bool landed = false) => ShipLayout.From(new ShipSystems(), landed);

        private static void Run(DeckWalker w, float seconds, Vector2 move, Vector3 g, ShipLayout l, bool jumpFirst = false)
        {
            int steps = Mathf.RoundToInt(seconds / 0.01f);
            for (int i = 0; i < steps; i++) w.Step(0.01f, move, jumpFirst && i == 0, false, g, l);
        }

        [Test]
        public void Walker_WalksAtWalkingSpeed_AndStopsAtObstacles()
        {
            var w = new DeckWalker { Position = new Vector3(-3.5f, ShipLayout.DeckTop, 4f) };
            var l = Deck();
            Run(w, 1f, new Vector2(1, 0), new Vector3(0, -9.81f, 0), l);   // 오른쪽으로 1초
            Assert.AreEqual(-3.5f + DeckWalker.WalkSpeed, w.Position.x, 0.25f);
            Assert.IsTrue(w.Grounded);

            // 거주 모듈 쪽(뒤)으로 계속 걸어도 벽을 통과하지 않는다
            var w2 = new DeckWalker { Position = new Vector3(0f, ShipLayout.DeckTop, 4f) };
            Run(w2, 3f, new Vector2(0, -1), new Vector3(0, -9.81f, 0), l);
            Assert.Greater(w2.Position.z, 2.6f - 0.01f, "조종석 유리 앞에서 멈춘다");
        }

        [Test]
        public void Walker_JumpHeight_FollowsGravity()
        {
            // 같은 점프 속도라도 달(1.62)에서는 지구(9.81)보다 같은 높이를 더 오래 머문다 — 높이는 설계상 같다
            foreach (float g in new[] { 9.81f, 1.62f })
            {
                var w = new DeckWalker();
                float maxY = 0;
                w.Step(0.001f, Vector2.zero, true, false, new Vector3(0, -g, 0), Deck());
                for (int i = 0; i < 4000 && !w.Grounded; i++)
                {
                    w.Step(0.002f, Vector2.zero, false, false, new Vector3(0, -g, 0), Deck());
                    maxY = Mathf.Max(maxY, w.Position.y - ShipLayout.DeckTop);
                }
                Assert.AreEqual(DeckWalker.JumpHeight, maxY, 0.05f, $"g = {g}");
                Assert.IsTrue(w.Grounded, "다시 갑판에 착지");
            }
        }

        [Test]
        public void Walker_ZeroG_MagbootsHoldAtDeckEdge_JumpFloatsAndTetherHolds()
        {
            var l = Deck();
            var w = new DeckWalker { Position = new Vector3(4.5f, ShipLayout.DeckTop, 0f) };
            Run(w, 2f, new Vector2(1, 0), Vector3.zero, l);  // 무중력에서 갑판 끝을 향해 걸어도
            Assert.IsTrue(w.Grounded, "자석 부츠가 붙잡는다");
            Assert.LessOrEqual(w.Position.x, 5.0f + 0.01f);

            // 무중력 점프: 떠올라 계속 멀어지다가 안전줄 15 m에서 멈춘다
            var f = new DeckWalker { Position = new Vector3(0, ShipLayout.DeckTop, 4f) };
            Run(f, 30f, Vector2.zero, Vector3.zero, l, jumpFirst: true);
            Assert.IsFalse(f.Grounded);
            Assert.LessOrEqual(f.Position.magnitude, DeckWalker.TetherLength + 0.6f);
            Assert.Greater(f.Position.y, 5f, "떠올랐다");
        }

        [Test]
        public void Walker_UnderThrust_FallsOffEdge_AndLandsOnGroundWhenLanded()
        {
            var l = Deck(landed: true);
            var w = new DeckWalker { Position = new Vector3(4.6f, ShipLayout.DeckTop, 0f) };
            Run(w, 0.15f, new Vector2(1, 0), new Vector3(0, -9.81f, 0), l);  // 가장자리까지 걷고 (걷기 4.2 m/s)
            Run(w, 1.5f, Vector2.zero, new Vector3(0, -9.81f, 0), l);        // 떨어지기를 기다린다
            Assert.IsTrue(w.OnGround, "갑판 밖으로 떨어져 지면에 선다");
            Assert.AreEqual(l.GroundY, w.Position.y, 0.01f);
            Assert.IsTrue(w.NearLadder());
            w.ClimbToDeck();
            Assert.IsTrue(w.Grounded && !w.OnGround);
            Assert.IsTrue(l.OnDeck(w.Position));
        }

        [Test]
        public void Loc_KoreanTranslationsKeepPlaceholders()
        {
            var old = Loc.Current;
            try
            {
                Loc.Current = Language.Korean;
                foreach (var en in Loc.Keys)
                {
                    var ko = Loc.T(en);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(ko), en);
                    // 영어 원문의 {0} {1} ... 이 번역에도 그대로 있어야 한다
                    foreach (Match m in Regex.Matches(en, @"\{\d+\}"))
                        StringAssert.Contains(m.Value, ko, $"'{en}' 번역에 {m.Value} 누락");
                }
                Assert.AreEqual("체력", Loc.T("Health"));
                Assert.AreEqual("홍길동님이 뗏목에 탔습니다 (2/6)", Loc.F("{0} joined the raft ({1}/{2})", "홍길동", 2, 6));
                Assert.AreEqual("untranslated text", Loc.T("untranslated text"));
                Assert.AreEqual("braces {not format}", Loc.F("braces {not format}"));
                Loc.Current = Language.English;
                Assert.AreEqual("Health", Loc.T("Health"));
            }
            finally { Loc.Current = old; }
        }

        [Test]
        public void Settings_RoundTripAndSanitize()
        {
            var s = new GameSettings { Language = Language.English, RenderScale = 7f, FieldOfView = 20f, FrameLimit = 77, MouseSensitivity = 9f };
            var back = JsonUtility.FromJson<GameSettings>(JsonUtility.ToJson(s.Sanitize()));
            Assert.AreEqual(Language.English, back.Language);
            Assert.AreEqual(2f, back.RenderScale);
            Assert.AreEqual(50f, back.FieldOfView);
            Assert.AreEqual(0, back.FrameLimit, "목록에 없는 프레임 제한은 '제한 없음'으로");
            Assert.AreEqual(3f, back.MouseSensitivity);
        }
    }
}
