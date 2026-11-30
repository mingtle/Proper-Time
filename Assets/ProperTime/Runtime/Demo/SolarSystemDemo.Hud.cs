using System;
using ProperTime.Core;
using ProperTime.Net;
using ProperTime.Game;
using ProperTime.Physics;
using ProperTime.Player;
using ProperTime.Ship;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProperTime.Demo
{
    /// <summary>
    /// 래프트처럼 단순한 화면:
    ///   · 왼쪽 아래: 동그란 생존 게이지 4개 (체력·식량·물·우주복 산소)
    ///   · 가운데 아래: 단축 칸, 그 위에 든 물건 이름
    ///   · 가운데: 작은 조준점과 상호작용 안내 ("E  조종석에 앉기")
    ///   · 왼쪽 위: 지금 할 목표 한 줄
    ///   · 조종석에 앉으면: 왼쪽 아래 계기판 (속도·고도·추력·연료·목표)
    /// 자세한 물리 수치는 F3, 조작 전체는 F1.
    /// </summary>
    public partial class SolarSystemDemo
    {
        private bool _detailHud, _helpOpen;
        private Texture2D[] _ringFill;
        private Texture2D _ringBg, _round, _dot;

        private static readonly Color HudText = new Color(0.96f, 0.97f, 1f);
        private static readonly Color HudDim = new Color(0.72f, 0.77f, 0.84f);
        private static readonly Color HudAccent = new Color(1f, 0.84f, 0.38f);
        private static readonly Color HudBad = new Color(1f, 0.38f, 0.3f);

        private void HudKeys(Keyboard kb)
        {
            if (kb.f1Key.wasPressedThisFrame) _helpOpen = !_helpOpen;
            if (kb.f3Key.wasPressedThisFrame) _detailHud = !_detailHud;
        }

        // ---------------- 그림 재료 (실행 중 생성) ----------------

        private void EnsureHudTextures()
        {
            if (_ringFill != null) return;
            const int N = 96, Steps = 40;
            _ringFill = new Texture2D[Steps + 1];
            for (int k = 0; k <= Steps; k++) _ringFill[k] = MakeRing(N, k / (float)Steps);
            _ringBg = MakeRing(N, 1f);
            _round = MakeRounded(32, 7);
            _dot = MakeDisc(16);
        }

        private static Texture2D NewTex(int n) => new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

        /// <summary>도넛 모양, 12시 방향부터 시계 방향으로 fill만큼 채움</summary>
        private static Texture2D MakeRing(int n, float fill)
        {
            var t = NewTex(n);
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f, outer = n * 0.5f - 1, inner = outer - n * 0.13f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - c, dy = y - c, r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(outer - r + 0.5f) * Mathf.Clamp01(r - inner + 0.5f);
                    float ang = Mathf.Repeat(Mathf.Atan2(dx, dy) / (2 * Mathf.PI), 1f); // 0 = 위, 시계 방향
                    if (ang > fill) a = 0;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply();
            return t;
        }

        private static Texture2D MakeDisc(int n)
        {
            var t = NewTex(n);
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f, R = n * 0.5f - 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(R - r) * 255));
                }
            t.SetPixels32(px);
            t.Apply();
            return t;
        }

        private static Texture2D MakeRounded(int n, int radius)
        {
            var t = NewTex(n);
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float qx = Mathf.Max(radius - x, x - (n - 1 - radius), 0), qy = Mathf.Max(radius - y, y - (n - 1 - radius), 0);
                    float d = Mathf.Sqrt(qx * qx + qy * qy);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(radius - d + 0.5f) * 255));
                }
            t.SetPixels32(px);
            t.Apply();
            return t;
        }

        private void RoundBox(Rect r, Color c)
        {
            var prev = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, _round, ScaleMode.StretchToFill, true, 0, c, 0, 8);
            GUI.color = prev;
        }

        private static GUIStyle Style(GUIStyle b, int size, Color color, TextAnchor anchor = TextAnchor.MiddleCenter, bool bold = false)
        {
            var s = new GUIStyle(b) { fontSize = size, alignment = anchor, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, wordWrap = false, richText = false };
            s.normal.textColor = color;
            return s;
        }

        /// <summary>그림자 있는 글자 (어떤 배경에서도 읽히도록)</summary>
        private static void ShadowLabel(Rect r, string text, GUIStyle s)
        {
            var c = s.normal.textColor;
            s.normal.textColor = new Color(0, 0, 0, 0.75f * c.a);
            GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), text, s);
            s.normal.textColor = c;
            GUI.Label(r, text, s);
        }

        // ---------------- 전체 ----------------

        private void DrawHud(GUIStyle b)
        {
            EnsureHudTextures();
            if (_detailHud) DrawDetailPanels(b);
            DrawStatusStrip(b);
            DrawGoalLine(b);
            DrawDebrisHud(b);
            DrawPings(b);
            DrawCenter(b);
            DrawHoldRing();
            DrawHookCharge(b);
            DrawLifelineHud(b);
            DrawTeamPanel(b);
            DrawDroneHud(b);
            if (_seated) DrawHelmPanel(b);
            else { DrawVitals(b); DrawHotbar(b); }
            DrawWarnings(b);
            DrawToast(b);
            DrawKeyHint(b);
            if (_helpOpen) DrawHelpOverlay(b);
        }

        // ---------------- 왼쪽 위: 목표 한 줄 ----------------

        private void DrawGoalLine(GUIStyle b)
        {
            if (_detailHud || !_settings.ShowObjectives) return;
            if (_settings.Tutorial && _tutStep < TutorialSteps.Length) return; // 튜토리얼이 대신 안내
            string goal = null;
            foreach (var (text, done) in _objectives) if (!done) { goal = Loc.T(text); break; }
            if (goal == null) return;
            var s = Style(b, 15, HudText, TextAnchor.MiddleLeft);
            float w = Mathf.Min(s.CalcSize(new GUIContent(goal)).x + 64, Screen.width * 0.5f);
            RoundBox(new Rect(16, 52, w, 34), new Color(0, 0, 0, 0.45f));
            RoundBox(new Rect(16, 52, 5, 34), HudAccent);
            ShadowLabel(new Rect(30, 52, 60, 34), Loc.T("Goal"), Style(b, 13, HudAccent, TextAnchor.MiddleLeft, true));
            ShadowLabel(new Rect(30 + 44, 52, w - 54, 34), goal, s);
        }

        // ---------------- 가운데: 조준점·상호작용 ----------------

        private void DrawCenter(GUIStyle b)
        {
            if (!FirstPerson || _storageOpen || Me.Down) return;
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            var prev = GUI.color;
            GUI.color = new Color(1, 1, 1, 0.85f);
            GUI.DrawTexture(new Rect(cx - 3, cy - 3, 6, 6), _dot);
            GUI.color = prev;

            string key = null, action = CoopPrompt(out key);
            if (action != null) { }
            else if (NearHabitatDoor()) { key = "E"; action = Loc.T("Storage & refill suit"); }
            else if (_walker.NearCockpit()) { key = "E"; action = Loc.T("Sit at the helm"); }
            else if (_walker.NearLadder()) { key = "E"; action = Loc.T("Climb the ladder"); }
            else
            {
                var aimed = AimedDebris(out double d);
                if (aimed != null && _debris.State == DebrisField.HookState.Idle)
                {
                    bool reach = d <= (Me.Has(Resource.TitaniumHook) ? DebrisField.TitaniumRope : DebrisField.BasicRope);
                    key = reach ? "F" : null;
                    action = Loc.T(aimed.Label) + $"  {d:N0} m" + (reach ? "  · " + Loc.T("hold to throw") : "  — " + Loc.T("too far"));
                }
                if (_debris.Hooked != null) { key = null; action = Loc.F("Reeling in {0}...", Loc.T(_debris.Hooked.Label)); }
            }
            if (action != null) Prompt(b, key, action, cy + 34);
            if (_walker.Tethered) ShadowLabel(new Rect(0, cy + 70, Screen.width, 24), Loc.T("Tether taut!"), Style(b, 16, HudBad, TextAnchor.MiddleCenter, true));
        }

        private void Prompt(GUIStyle b, string key, string action, float y)
        {
            var s = Style(b, 17, HudText, TextAnchor.MiddleLeft, true);
            float tw = s.CalcSize(new GUIContent(action)).x;
            float kw = key != null ? 30 : 0, w = kw + (key != null ? 10 : 0) + tw + 24;
            float x = (Screen.width - w) * 0.5f;
            RoundBox(new Rect(x, y, w, 34), new Color(0, 0, 0, 0.5f));
            if (key != null)
            {
                RoundBox(new Rect(x + 8, y + 4, kw, 26), HudAccent);
                GUI.Label(new Rect(x + 8, y + 4, kw, 26), key, Style(b, 16, new Color(0.1f, 0.08f, 0.02f), TextAnchor.MiddleCenter, true));
            }
            ShadowLabel(new Rect(x + 12 + kw + (key != null ? 6 : 0), y, tw + 8, 34), action, s);
        }

        // ---------------- 잔해: 작은 표시, 조준하면 이름 ----------------

        /// <summary>조준점 가까이(약 7°) 보이는 잔해, 없으면 null</summary>
        private DebrisField.Item AimedDebris(out double distance)
        {
            distance = 0;
            if (_cam == null) return null;
            DebrisField.Item best = null;
            float bestAngle = 7f;
            foreach (var it in _debris.Items)
            {
                if (it.Visual == null || it == _debris.Hooked) continue;
                float a = Vector3.Angle(_cam.transform.forward, it.Visual.position - _cam.transform.position);
                if (a < bestAngle) { bestAngle = a; best = it; }
            }
            if (best == null && _seated)
            {
                best = _debris.Nearest(_shipPos, out distance); // 조종석에서는 가장 가까운 것
                return best;
            }
            if (best != null) distance = math.distance(best.Pos, _shipPos);
            return best;
        }

        private void DrawDebrisHud(GUIStyle b)
        {
            if (_storageOpen) return;
            var aimed = AimedDebris(out _);
            DebrisField.Item nearestOff = null;
            double nearestOffD = double.MaxValue;
            foreach (var it in _debris.Items)
            {
                if (it.Visual == null) continue;
                double d = math.distance(it.Pos, _shipPos);
                Vector3 sp = _cam.WorldToScreenPoint(it.Visual.position);
                bool on = sp.z > 0 && sp.x > 0 && sp.x < Screen.width && sp.y > 0 && sp.y < Screen.height;
                if (!on) { if (d < nearestOffD) { nearestOffD = d; nearestOff = it; } continue; }
                bool reach = d <= DebrisField.HookRange;
                float x = sp.x, y = Screen.height - sp.y;
                var prev = GUI.color;
                GUI.color = reach ? new Color(0.45f, 1f, 0.6f, 0.95f) : new Color(1f, 1f, 1f, 0.55f);
                float r = it == aimed ? 9 : 5;
                GUI.DrawTexture(new Rect(x - r, y - r, 2 * r, 2 * r), it == aimed ? _ringBg : _dot);
                GUI.color = prev;
                if (it != aimed) ShadowLabel(new Rect(x - 40, y + 6, 80, 16), $"{d:N0} m", Style(b, 11, reach ? new Color(0.6f, 1f, 0.7f) : HudDim));
            }
            // 화면 밖: 가장 가까운 것 하나만, 가장자리에 화살표
            if (nearestOff != null && nearestOffD < 300)
            {
                Vector3 sp = _cam.WorldToScreenPoint(nearestOff.Visual.position);
                Vector2 c = new Vector2(Screen.width, Screen.height) * 0.5f;
                Vector2 v = new Vector2(sp.x, sp.y) - c;
                if (sp.z <= 0) v = -v;
                if (v.sqrMagnitude < 1) v = Vector2.down;
                float k = Mathf.Min((c.x - 50) / Mathf.Max(Mathf.Abs(v.x), 1e-3f), (c.y - 50) / Mathf.Max(Mathf.Abs(v.y), 1e-3f));
                Vector2 e = c + v * k;
                float ang = Mathf.Atan2(-v.y, v.x) * Mathf.Rad2Deg;
                var m = GUI.matrix;
                GUIUtility.RotateAroundPivot(ang, new Vector2(e.x, Screen.height - e.y));
                ShadowLabel(new Rect(e.x - 12, Screen.height - e.y - 14, 24, 28), "➤", Style(b, 20, new Color(0.45f, 1f, 0.6f)));
                GUI.matrix = m;
                ShadowLabel(new Rect(e.x - 40, Screen.height - e.y + 12, 80, 16), $"{nearestOffD:N0} m", Style(b, 11, new Color(0.6f, 1f, 0.7f)));
            }
        }

        // ---------------- 왼쪽 아래: 동그란 생존 게이지 ----------------

        private void DrawVitals(GUIStyle b)
        {
            var me = Me;
            float size = 62, gap = 14, x = 24, y = Screen.height - size - 40;
            Fill(new Rect(x - 12, y - 30, 4 * size + 3 * gap + 24, size + 64), new Color(0.03f, 0.05f, 0.08f, 0.45f), 14);
            double o2 = me.SuitO2 / PlayerState.SuitO2Capacity;
            Gauge(b, new Rect(x, y, size, size), me.Health, 0, new Color(0.4f, 0.92f, 0.45f), me.Health < 0.3);
            Gauge(b, new Rect(x + (size + gap), y, size, size), me.Food, 1, new Color(1f, 0.68f, 0.25f), me.Food < 0.2);
            Gauge(b, new Rect(x + 2 * (size + gap), y, size, size), me.Water, 2, new Color(0.32f, 0.66f, 1f), me.Water < 0.2);
            Gauge(b, new Rect(x + 3 * (size + gap), y, size, size), o2, 3, new Color(0.55f, 0.92f, 1f), o2 < 0.2);

            float g = _walker.ApparentG / 9.80665f;
            string state = _walker.OnGround ? Loc.T("On the ground")
                         : _walker.Floating ? Loc.T("Floating — tether attached")
                         : g < 0.05f ? Loc.T("Zero-g · magnetic boots") : Loc.F("{0} g", g.ToString("0.00"));
            ShadowLabel(new Rect(x, y - 26, 300, 20), state, Style(b, 12, HudDim, TextAnchor.MiddleLeft));
        }

        /// <summary>동그란 게이지: 테두리가 채워지고 가운데에 그림 (0 하트, 1 식량, 2 물방울, 3 산소 방울), 아래에 숫자</summary>
        private void Gauge(GUIStyle b, Rect r, double value, int icon, Color color, bool low)
        {
            float v = Mathf.Clamp01((float)value);
            float pulse = low ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 5f)) : 1f;
            Color c = low ? HudBad : color;
            var prev = GUI.color;
            GUI.color = new Color(0.02f, 0.03f, 0.05f, 0.75f);
            GUI.DrawTexture(new Rect(r.x + 5, r.y + 5, r.width - 10, r.height - 10), _dot);
            GUI.color = new Color(1, 1, 1, 0.14f);
            GUI.DrawTexture(r, _ringBg);
            GUI.color = new Color(c.r, c.g, c.b, pulse);
            GUI.DrawTexture(r, _ringFill[Mathf.RoundToInt(v * (_ringFill.Length - 1))]);
            GUI.color = prev;
            DrawIcon(icon, r.center, 22, new Color(c.r, c.g, c.b, 0.95f));
            ShadowLabel(new Rect(r.x - 6, r.yMax + 1, r.width + 12, 18), $"{v * 100:0}", Style(b, 12, HudText, TextAnchor.MiddleCenter, true));
        }

        /// <summary>작은 그림을 도형으로 그린다 (외부 아이콘 없음)</summary>
        private void DrawIcon(int icon, Vector2 c, float s, Color col)
        {
            var m = GUI.matrix;
            switch (icon)
            {
                case 0: // 하트: 원 두 개 + 45° 돌린 네모
                    Fill(new Rect(c.x - s * 0.5f, c.y - s * 0.42f, s * 0.55f, s * 0.55f), col, s * 0.28f);
                    Fill(new Rect(c.x - s * 0.05f, c.y - s * 0.42f, s * 0.55f, s * 0.55f), col, s * 0.28f);
                    GUIUtility.RotateAroundPivot(45, new Vector2(c.x, c.y + s * 0.02f));
                    Fill(new Rect(c.x - s * 0.3f, c.y - s * 0.28f, s * 0.6f, s * 0.6f), col, 2);
                    break;
                case 1: // 식량: 사과 (원 + 잎 + 꼭지)
                    Fill(new Rect(c.x - s * 0.45f, c.y - s * 0.32f, s * 0.9f, s * 0.8f), col, s * 0.4f);
                    Fill(new Rect(c.x - s * 0.04f, c.y - s * 0.55f, s * 0.08f, s * 0.3f), col, 1);
                    GUIUtility.RotateAroundPivot(-30, new Vector2(c.x + s * 0.18f, c.y - s * 0.42f));
                    Fill(new Rect(c.x + s * 0.04f, c.y - s * 0.5f, s * 0.3f, s * 0.14f), col, s * 0.07f);
                    break;
                case 2: // 물방울: 원 + 위로 뾰족한 네모
                    Fill(new Rect(c.x - s * 0.36f, c.y - s * 0.12f, s * 0.72f, s * 0.72f), col, s * 0.36f);
                    GUIUtility.RotateAroundPivot(45, new Vector2(c.x, c.y));
                    Fill(new Rect(c.x - s * 0.25f, c.y - s * 0.25f, s * 0.5f, s * 0.5f), col, 2);
                    break;
                default: // 산소: 큰 방울 + 작은 방울 두 개 (테두리)
                    Outline(new Rect(c.x - s * 0.45f, c.y - s * 0.2f, s * 0.6f, s * 0.6f), col, 2.5f, s * 0.3f);
                    Outline(new Rect(c.x + s * 0.12f, c.y - s * 0.5f, s * 0.36f, s * 0.36f), col, 2f, s * 0.18f);
                    Fill(new Rect(c.x + s * 0.2f, c.y + s * 0.15f, s * 0.2f, s * 0.2f), col, s * 0.1f);
                    break;
            }
            GUI.matrix = m;
        }

        /// <summary>위쪽 상태 막대: 날짜·시간, 대원 수, 거주 모듈 공기, 배터리, 연료</summary>
        private void DrawStatusStrip(GUIStyle b)
        {
            if (_detailHud) return;
            double days = _properTime / 86400.0;
            int day = (int)days + 1;
            var tod = TimeSpan.FromSeconds((days - Math.Floor(days)) * 86400);
            double air = _res.DaysLeft(Resource.Oxygen);
            double bat = _res.BatteryEnergy / Math.Max(_res.BatteryCapacity, 1);
            double dv = _res.MainEngineDeltaV;
            var items = new (string text, Color dot)[]
            {
                (Loc.F("Day {0} · {1}", day, $"{tod.Hours:00}:{tod.Minutes:00}"), UiAmber),
                (Loc.F("Crew {0}/{1}", _players.Count, NetSession.MaxPlayers), UiTeal),
                (Loc.F("Air {0}", double.IsInfinity(air) ? "∞" : air > 99 ? "99+ d" : $"{air:0.0} d"), air < 1 ? HudBad : air < 3 ? HudAccent : new Color(0.45f, 0.9f, 0.5f)),
                (Loc.F("Power {0}", $"{bat * 100:0}%"), bat < 0.15 ? HudBad : bat < 0.4 ? HudAccent : new Color(0.45f, 0.9f, 0.5f)),
                (Loc.F("Fuel Δv {0}", $"{dv / 1000:0.0} km/s"), dv < 500 ? HudBad : new Color(0.6f, 0.85f, 1f)),
            };
            var st = Style(b, 12, HudText, TextAnchor.MiddleLeft, true);
            float total = 0;
            foreach (var it in items) total += st.CalcSize(new GUIContent(it.text)).x + 34;
            float x = (Screen.width - total) * 0.5f, y = 12;
            Fill(new Rect(x - 8, y, total + 16, 28), new Color(0.03f, 0.05f, 0.08f, 0.55f), 14);
            foreach (var it in items)
            {
                float w = st.CalcSize(new GUIContent(it.text)).x;
                Fill(new Rect(x + 8, y + 10, 8, 8), it.dot, 4);
                GUI.Label(new Rect(x + 22, y, w + 4, 28), it.text, st);
                x += w + 34;
            }
        }

        // ---------------- 가운데 아래: 단축 칸 ----------------

        private static string ItemShort(Resource r) => r == Resource.Oxygen ? "O₂" : r == Resource.Hydrogen ? "H₂" : Loc.T(ItemInfo.Of(r).Name);

        private void DrawHotbar(GUIStyle b)
        {
            var me = Me;
            int n = PlayerState.HotbarCount;
            float slot = 62, gap = 6, total = n * slot + (n - 1) * gap;
            float x0 = (Screen.width - total) * 0.5f, y0 = Screen.height - slot - 22;
            RoundBox(new Rect(x0 - 8, y0 - 8, total + 16, slot + 16), new Color(0, 0, 0, 0.5f));
            for (int i = 0; i < n; i++)
            {
                var r = new Rect(x0 + i * (slot + gap), y0, slot, slot);
                bool sel = i == _hotbar;
                if (sel) RoundBox(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), HudAccent);
                RoundBox(r, sel ? new Color(0.2f, 0.22f, 0.26f, 0.97f) : new Color(0.14f, 0.15f, 0.18f, 0.9f));
                GUI.Label(new Rect(r.x + 5, r.y + 2, 16, 14), (i + 1).ToString(), Style(b, 10, HudDim, TextAnchor.UpperLeft));
                if (i == 0)
                {
                    DrawHammerIcon(new Rect(r.x + 14, r.y + 10, r.width - 28, r.height - 22));
                    GUI.Label(new Rect(r.x, r.yMax - 16, r.width, 14), Loc.T("Hammer"), Style(b, 10, HudText));
                }
                else if (me.Slots[i].Used)
                {
                    var it = me.Slots[i];
                    var c = ItemColor(it.Item);
                    RoundBox(new Rect(r.x + 14, r.y + 10, r.width - 28, r.height - 28), c);
                    var ts = Style(b, 10, new Color(0.08f, 0.08f, 0.1f), TextAnchor.MiddleCenter, true); ts.wordWrap = true;
                    GUI.Label(new Rect(r.x + 12, r.y + 10, r.width - 24, r.height - 28), ItemShort(it.Item), ts);
                    ShadowLabel(new Rect(r.x, r.yMax - 17, r.width - 5, 15), it.Kg >= 10 ? $"{it.Kg:0}" : $"{it.Kg:0.#}", Style(b, 11, HudText, TextAnchor.MiddleRight, true));
                }
            }

            // 들고 있는 것: 이름과 할 수 있는 일
            string title, sub = "";
            Color subColor = HudDim;
            if (!FirstPerson) title = "";
            else if (_hotbar == 0)
            {
                var spec = ModuleSpec.All[SelectedBuildable];
                title = Loc.T("Hammer") + " · " + Loc.T(spec.Name);
                if (_aim.valid && _res.Broken.Contains(_aim.cell)) { sub = Loc.F("Click to repair · {0} kg metal", RepairMetal.ToString("0")); subColor = HudAccent; }
                else
                {
                    sub = CostText(spec.Costs) + "  ·  " + Loc.T("scroll to change · right-click to take down");
                    if (_aim.valid && !_aim.can) { sub = _aim.why; subColor = _aim.why == Loc.T("already a deck plate here") ? HudDim : HudBad; }
                }
            }
            else if (me.Slots[_hotbar].Used)
            {
                var it = me.Slots[_hotbar].Item;
                title = Loc.T(ItemInfo.Of(it).Name);
                sub = it == Resource.Food ? Loc.T("Click to eat") : it == Resource.Water ? Loc.T("Click to drink") : it == Resource.Oxygen ? Loc.T("Click to refill suit")
                    : it == Resource.TitaniumHook ? Loc.T("Carry it: hook reaches 110 m and reels twice as fast")
                    : it == Resource.StunBaton ? Loc.T("Carry it: hits drones 2.5× harder") : Loc.T("Material — craft with Tab");
            }
            else title = "";
            if (title.Length > 0 && !_storageOpen)
            {
                ShadowLabel(new Rect(0, y0 - 50, Screen.width, 22), title, Style(b, 16, HudText, TextAnchor.MiddleCenter, true));
                ShadowLabel(new Rect(0, y0 - 30, Screen.width, 20), sub, Style(b, 13, subColor, TextAnchor.MiddleCenter, true));
            }
        }

        private void DrawHammerIcon(Rect r)
        {
            var prev = GUI.color;
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(-35, r.center);
            GUI.color = new Color(0.62f, 0.44f, 0.26f);
            GUI.DrawTexture(new Rect(r.center.x - 3, r.y + 4, 6, r.height - 4), Texture2D.whiteTexture);
            GUI.color = new Color(0.78f, 0.8f, 0.84f);
            GUI.DrawTexture(new Rect(r.center.x - 11, r.y, 22, 10), _round);
            GUI.matrix = m;
            GUI.color = prev;
        }

        // ---------------- 조종석 계기판 ----------------

        private void DrawHelmPanel(GUIStyle b)
        {
            float w = 330, h = 176, x = 18, y = Screen.height - h - 18;
            RoundBox(new Rect(x, y, w, h), new Color(0.03f, 0.05f, 0.08f, 0.72f));
            var lab = Style(b, 12, HudDim, TextAnchor.MiddleLeft);
            var val = Style(b, 16, HudText, TextAnchor.MiddleLeft, true);
            float ly = y + 10;
            void Row(string label, string value)
            {
                GUI.Label(new Rect(x + 14, ly, 90, 22), label, lab);
                GUI.Label(new Rect(x + 100, ly, w - 110, 22), value, val);
                ly += 24;
            }
            var reference = _system.FindDominantBody(_shipPos, _time);
            reference.GetState(_time, out double3 rp, out double3 rv);
            double alt = math.length(_shipPos - rp) - reference.Radius;
            double speed = math.length(_shipVel - rv);
            if (_cruise != null)
            {
                Row(Loc.T("Speed"), $"{_beta:N4} c");
                Row(Loc.T("Destination"), _cruiseTarget.Name);
            }
            else
            {
                Row(Loc.T("Near"), reference.Name + (_landedOn != null ? "  · " + Loc.T("landed") : ""));
                Row(Loc.T("Altitude"), FormatDistance(alt));
                Row(Loc.T("Speed"), $"{speed:N0} m/s");
            }
            // 추력 막대
            GUI.Label(new Rect(x + 14, ly, 90, 22), Loc.T("Throttle"), lab);
            var bar = new Rect(x + 100, ly + 6, w - 170, 10);
            RoundBox(bar, new Color(1, 1, 1, 0.12f));
            if (_throttle > 0.001f) RoundBox(new Rect(bar.x, bar.y, bar.width * _throttle, bar.height), HudAccent);
            GUI.Label(new Rect(bar.xMax + 8, ly, 60, 22), $"{_throttle * 100:0}%", val);
            ly += 24;
            // 연료
            double dv = _res.MainEngineDeltaV;
            GUI.Label(new Rect(x + 14, ly, 90, 22), Loc.T("Fuel"), lab);
            var fb = new Rect(x + 100, ly + 6, w - 170, 10);
            float ff = (float)math.saturate(_res.Amount[Resource.Hydrogen] / Math.Max(_res.Capacity(Resource.Hydrogen), 1));
            RoundBox(fb, new Color(1, 1, 1, 0.12f));
            if (ff > 0.002f) RoundBox(new Rect(fb.x, fb.y, fb.width * ff, fb.height), ff < 0.15f ? HudBad : new Color(0.6f, 0.85f, 1f));
            GUI.Label(new Rect(fb.xMax + 8, ly, 80, 22), $"Δv {dv / 1000:0.0}k", Style(b, 12, HudText, TextAnchor.MiddleLeft, true));
            ly += 24;
            var target = _system.Bodies[_targetIndex];
            Row(Loc.T("Target"), target == reference ? target.Name : $"{target.Name} · {FormatDistance(math.distance(target.GetPosition(_time), _shipPos) - target.Radius)}");

            string hint = _autopilot != null ? Loc.T("Autopilot engaged · G to cancel")
                : Loc.T("W/S A/D tilt · Shift/Ctrl throttle · IJKL drift · [ ] target · G fly there · V stand up");
            ShadowLabel(new Rect(0, Screen.height - 34, Screen.width, 22), hint, Style(b, 13, HudDim));
        }

        // ---------------- 경고·알림 ----------------

        private void DrawWarnings(GUIStyle b)
        {
            string w = !Me.Down && Me.LastWarning.Length > 0 ? Loc.T(Me.LastWarning)
                     : _res.LastWarning.Length > 0 ? Loc.T(_res.LastWarning) : null;
            float y = 96;
            string drone = DroneBanner();
            if (drone.Length > 0) { CenterBanner(b, drone, HudBad, y); y += 40; }
            if (_hazardWarning.Length > 0)
            {
                var c = _flare == Flare.Storm ? new Color(1f, 0.35f, 0.9f) : HudAccent;
                CenterBanner(b, _hazardWarning, c, y);
                y += 40;
            }
            if (w != null) CenterBanner(b, w, HudBad, y);
            if (_meteorFlash > 0)
            {
                Panel(new Rect(0, 0, Screen.width, Screen.height), 0.35f * _meteorFlash);
                _meteorFlash = Mathf.Max(0, _meteorFlash - Time.deltaTime * 1.5f);
            }
        }

        private void CenterBanner(GUIStyle b, string text, Color color, float y)
        {
            var s = Style(b, 16, color, TextAnchor.MiddleCenter, true);
            float w = s.CalcSize(new GUIContent(text)).x + 40;
            RoundBox(new Rect((Screen.width - w) * 0.5f, y, w, 32), new Color(0, 0, 0, 0.55f));
            ShadowLabel(new Rect(0, y, Screen.width, 32), text, s);
        }

        private void DrawToast(GUIStyle b)
        {
            float age = Time.time - _messageTime;
            if (age > 5 || _message.Length == 0) return;
            float a = Mathf.Clamp01((5 - age) * 2f);
            var s = Style(b, 15, new Color(1f, 1f, 1f, a), TextAnchor.MiddleCenter);
            float w = Mathf.Min(s.CalcSize(new GUIContent(_message)).x + 36, Screen.width - 40);
            float y = Screen.height * 0.22f;
            RoundBox(new Rect((Screen.width - w) * 0.5f, y, w, 30), new Color(0.05f, 0.07f, 0.1f, 0.6f * a));
            ShadowLabel(new Rect(0, y, Screen.width, 30), _message, s);
        }

        private void DrawKeyHint(GUIStyle b)
        {
            if (!_settings.ShowHelp || _helpOpen) return;
            string t = Loc.T("Tab pack · M map · F1 controls · Esc menu");
            ShadowLabel(new Rect(Screen.width - 520, Screen.height - 28, 504, 20), t, Style(b, 12, new Color(1, 1, 1, 0.55f), TextAnchor.MiddleRight));
        }

        private void DrawHelpOverlay(GUIStyle b)
        {
            (string key, string what)[] rows =
            {
                ("WASD · Shift · Space", "Walk · run · jump"),
                ("E", "Use: sit at the helm, storage door, ladder"),
                ("F", "Hold F, release to throw the hook"),
                ("R", "Reel in your lifeline"),
                ("Space (floating)", "Suit thruster"),
                ("E (hold, near a crewmate)", "Revive · haul lifeline · share oxygen"),
                ("Middle click", "Ping a spot for your crew"),
                ("1 – 8", "Hotbar (1 = hammer)"),
                ("Hammer: click · right-click · wheel", "Build · take down · change module"),
                ("Tab", "Your pack and ship storage"),
                ("H · C", "Drill (when landed) · outside view"),
                
                ("At the helm: W/S A/D · Q/E", "Tilt · spin"),
                ("Shift / Ctrl · Z / X", "Throttle up/down · full / cut"),
                ("I K J L U O", "Drift thrusters (RCS)"),
                ("[ ]  ·  G", "Choose target · fly there (autopilot)"),
                ("M", "Galaxy map"),
                ("F3", "Detailed flight data"),
                ("Esc", "Menu · save · settings"),
            };
            float w = 640, h = 64 + rows.Length * 26, x = (Screen.width - w) * 0.5f, y = (Screen.height - h) * 0.5f;
            RoundBox(new Rect(x, y, w, h), new Color(0.03f, 0.05f, 0.08f, 0.9f));
            GUI.Label(new Rect(x + 24, y + 12, w, 30), Loc.T("Controls  (F1 to close)"), Style(b, 18, HudText, TextAnchor.MiddleLeft, true));
            float ly = y + 50;
            foreach (var (key, what) in rows)
            {
                GUI.Label(new Rect(x + 24, ly, 260, 24), Loc.T(key), Style(b, 13, HudAccent, TextAnchor.MiddleLeft, true));
                GUI.Label(new Rect(x + 290, ly, w - 310, 24), Loc.T(what), Style(b, 13, HudText, TextAnchor.MiddleLeft));
                ly += 26;
            }
        }

        private void DrawDownScreen(GUIStyle b)
        {
            var me = Me;
            if (!me.Down) return;
            Panel(new Rect(0, 0, Screen.width, Screen.height), 0.7f);
            ShadowLabel(new Rect(0, Screen.height * 0.4f, Screen.width, 40), Loc.T("You passed out"), Style(b, 30, HudBad, TextAnchor.MiddleCenter, true));
            if (_players.Count > 1 && me.DownTimer > 0)
                ShadowLabel(new Rect(0, Screen.height * 0.4f + 76, Screen.width, 24), Loc.T("A crewmate can revive you — you keep your items"), Style(b, 15, new Color(0.5f, 1f, 0.6f)));
            string sub = me.DownTimer > 0 ? Loc.F("Waking up in the habitat in {0} s (your items are lost)", Math.Ceiling(me.DownTimer))
                                          : Loc.T("The habitat has no air — someone must bring oxygen");
            ShadowLabel(new Rect(0, Screen.height * 0.4f + 46, Screen.width, 26), sub, Style(b, 16, HudText));
        }

        // ---------------- F3: 자세한 수치 (예전 화면) ----------------

        private void DrawDetailPanels(GUIStyle b)
        {
            var date = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddSeconds(Math.Min(_time, 2.5e11));
            string text =
                $"{Loc.Label("Galaxy date")}{date:yyyy-MM-dd HH:mm:ss}   ({_fps:N0} fps)\n" +
                $"{Loc.Label("Ship clock")}{_properTime / Constants.JulianYear:N4} yr\n" +
                $"{Loc.Label("Time warp")}x{WarpLevels[_warpIndex]:N0}\n" +
                $"{Loc.Label("System")}{_currentStar.Name}\n\n";
            text += _cruise != null ? CruiseText() : FlightText();
            var style = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = false };
            style.normal.textColor = Color.white;
            Panel(new Rect(10, 60, 560, 390));
            GUI.Label(new Rect(18, 64, 550, 390), text, style);
            DrawSurvivalPanel(b);
        }
    }
}
