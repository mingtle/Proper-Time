using System;
using ProperTime.Audio;
using UnityEngine;

namespace ProperTime.Demo
{
    /// <summary>
    /// 화면 부품 모음 — "손으로 만든 우주 뗏목" 느낌:
    /// 어두운 남색 판에 따뜻한 크림색 글자, 호박색 강조, 판 가장자리의 노란 경고 줄무늬, 모서리에 붙인 테이프.
    /// 모든 그림은 실행 중에 만든다 (외부 이미지 없음).
    /// </summary>
    public partial class SolarSystemDemo
    {
        private static readonly Color UiInk = new Color(0.05f, 0.07f, 0.11f, 0.97f);
        private static readonly Color UiCard = new Color(0.09f, 0.11f, 0.16f, 0.96f);
        private static readonly Color UiCard2 = new Color(0.13f, 0.16f, 0.22f, 0.96f);
        private static readonly Color UiLine = new Color(1f, 1f, 1f, 0.09f);
        private static readonly Color UiCream = new Color(0.97f, 0.93f, 0.85f);
        private static readonly Color UiMuted = new Color(0.66f, 0.7f, 0.78f);
        private static readonly Color UiAmber = new Color(1f, 0.74f, 0.28f);
        private static readonly Color UiTeal = new Color(0.3f, 0.82f, 0.86f);
        private static readonly Color UiRed = new Color(1f, 0.4f, 0.32f);
        private static readonly Color UiTape = new Color(0.86f, 0.8f, 0.64f, 0.55f);

        private Texture2D _stripes;
        private int _sliderDrag;

        private void EnsureUiKit()
        {
            EnsureHudTextures();
            if (_stripes != null) return;
            const int n = 32;
            _stripes = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    bool band = ((x + y) / 8) % 2 == 0;
                    px[y * n + x] = band ? new Color32(255, 190, 70, 255) : new Color32(25, 28, 36, 255);
                }
            _stripes.SetPixels32(px);
            _stripes.Apply();
        }

        // ---------------- 기본 도형 ----------------

        private static void Fill(Rect r, Color c, float radius = 8)
        {
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, 0, radius);
        }

        private static void Outline(Rect r, Color c, float width = 1.5f, float radius = 8)
        {
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, width, radius);
        }

        private void Stripes(Rect r)
        {
            GUI.DrawTextureWithTexCoords(r, _stripes, new Rect(0, 0, r.width / 32f, r.height / 32f));
        }

        /// <summary>판 모서리에 붙인 테이프 (살짝 기울어진 반투명 띠)</summary>
        private static void Tape(Vector2 center, float angle, float w = 70, float h = 20)
        {
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, center);
            Fill(new Rect(center.x - w / 2, center.y - h / 2, w, h), UiTape, 2);
            GUI.matrix = m;
        }

        /// <summary>카드: 바탕 + 테두리 + 위쪽 경고 줄무늬 + 제목 + 작은 번호표 + 모서리 테이프</summary>
        private Rect Card(Rect r, GUIStyle b, string title, string tag = null, bool tape = true)
        {
            Fill(new Rect(r.x + 4, r.y + 6, r.width, r.height), new Color(0, 0, 0, 0.35f), 12); // 그림자
            Fill(r, UiCard, 12);
            Outline(r, UiLine, 1.5f, 12);
            float top = r.y;
            if (title != null)
            {
                var strip = new Rect(r.x + 18, r.y + 16, 6, 26);
                Fill(strip, UiAmber, 2);
                GUI.Label(new Rect(r.x + 34, r.y + 12, r.width - 140, 34), title, Style(b, 22, UiCream, TextAnchor.MiddleLeft, true));
                if (tag != null)
                {
                    var t = Style(b, 11, new Color(0.1f, 0.08f, 0.03f), TextAnchor.MiddleCenter, true);
                    float tw = t.CalcSize(new GUIContent(tag)).x + 16;
                    var tr = new Rect(r.xMax - tw - 18, r.y + 18, tw, 20);
                    Fill(tr, UiAmber, 4);
                    GUI.Label(tr, tag, t);
                }
                Stripes(new Rect(r.x + 18, r.y + 54, r.width - 36, 3));
                top = r.y + 66;
            }
            if (tape)
            {
                Tape(new Vector2(r.x + 26, r.y + 2), -14);
                Tape(new Vector2(r.xMax - 26, r.yMax - 2), -14);
            }
            return new Rect(r.x + 24, top, r.width - 48, r.yMax - top - 18);
        }

        // ---------------- 조작 부품 ----------------

        private enum Btn { Primary, Secondary, Ghost, Danger }

        /// <summary>버튼: 마우스를 올리면 밝아지고 살짝 오른쪽으로 밀린다. key = 단축키 표시</summary>
        private bool UiButton(Rect r, GUIStyle b, string text, Btn kind = Btn.Secondary, string sub = null, string number = null)
        {
            bool enabled = GUI.enabled;
            bool hover = enabled && r.Contains(Event.current.mousePosition);
            if (hover) r.x += 3;
            Color bg = kind switch
            {
                Btn.Primary => hover ? new Color(1f, 0.82f, 0.42f) : UiAmber,
                Btn.Danger => hover ? new Color(0.55f, 0.2f, 0.18f, 0.95f) : new Color(0.4f, 0.15f, 0.14f, 0.9f),
                Btn.Ghost => hover ? new Color(1, 1, 1, 0.1f) : new Color(1, 1, 1, 0.0f),
                _ => hover ? UiCard2 * new Color(1.35f, 1.35f, 1.35f, 1) : UiCard2,
            };
            if (!enabled) bg = new Color(1, 1, 1, 0.05f);
            Fill(r, bg, 8);
            if (kind != Btn.Primary) Outline(r, hover ? new Color(UiAmber.r, UiAmber.g, UiAmber.b, 0.7f) : UiLine, 1.5f, 8);
            if (hover && kind != Btn.Primary) Fill(new Rect(r.x, r.y + 8, 4, r.height - 16), UiAmber, 2);
            Color fg = !enabled ? new Color(1, 1, 1, 0.3f) : kind == Btn.Primary ? new Color(0.12f, 0.09f, 0.03f) : UiCream;
            float tx = r.x + (number != null ? 54 : 16);
            if (number != null)
                GUI.Label(new Rect(r.x + 14, r.y, 36, r.height), number, Style(b, 13, kind == Btn.Primary ? fg : UiAmber, TextAnchor.MiddleLeft, true));
            if (sub == null)
                GUI.Label(new Rect(tx, r.y, r.width - (tx - r.x) - 10, r.height), text, Style(b, 16, fg, number != null ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter, true));
            else
            {
                GUI.Label(new Rect(tx, r.y + 6, r.width - (tx - r.x) - 10, r.height * 0.5f), text, Style(b, 16, fg, TextAnchor.MiddleLeft, true));
                GUI.Label(new Rect(tx, r.y + r.height * 0.5f, r.width - (tx - r.x) - 10, r.height * 0.42f), sub,
                          Style(b, 11, kind == Btn.Primary ? new Color(0.25f, 0.2f, 0.1f) : UiMuted, TextAnchor.UpperLeft));
            }
            bool click = GUI.Button(r, GUIContent.none, GUIStyle.none);
            if (click) Sfx(SoundId.Click, 0.6f);
            return click;
        }

        /// <summary>알약 모양 켜기/끄기</summary>
        private bool UiToggle(Rect r, bool value)
        {
            var sw = new Rect(r.x, r.y + (r.height - 24) * 0.5f, 46, 24);
            Fill(sw, value ? UiTeal : new Color(1, 1, 1, 0.15f), 12);
            Fill(new Rect(value ? sw.xMax - 21 : sw.x + 3, sw.y + 3, 18, 18), UiCream, 9);
            if (GUI.Button(new Rect(r.x, r.y, Mathf.Max(r.width, 46), r.height), GUIContent.none, GUIStyle.none)) { Sfx(SoundId.Click, 0.5f); return !value; }
            return value;
        }

        /// <summary>여러 개 중 하나 (가로로 붙은 칸)</summary>
        private int UiSegment(Rect r, int value, string[] options)
        {
            if (options.Length == 0) return value;
            Fill(r, new Color(1, 1, 1, 0.06f), 8);
            float w = r.width / options.Length;
            int result = value;
            var st = Style(GUI.skin.label, options.Length > 4 ? 11 : 13, UiCream, TextAnchor.MiddleCenter, true);
            for (int i = 0; i < options.Length; i++)
            {
                var c = new Rect(r.x + i * w + 2, r.y + 2, w - 4, r.height - 4);
                bool sel = i == value, hover = c.Contains(Event.current.mousePosition);
                if (sel) Fill(c, UiAmber, 6);
                else if (hover) Fill(c, new Color(1, 1, 1, 0.08f), 6);
                st.normal.textColor = sel ? new Color(0.12f, 0.09f, 0.03f) : UiCream;
                GUI.Label(c, options[i], st);
                if (GUI.Button(c, GUIContent.none, GUIStyle.none) && i != value) { result = i; Sfx(SoundId.Click, 0.5f); }
            }
            return result;
        }

        /// <summary>끌어서 바꾸는 막대 (손잡이가 둥근 슬라이더)</summary>
        private float UiSlider(Rect r, float value, float min, float max)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var track = new Rect(r.x, r.y + r.height * 0.5f - 4, r.width, 8);
            float f = Mathf.InverseLerp(min, max, value);
            Fill(track, new Color(1, 1, 1, 0.14f), 4);
            Fill(new Rect(track.x, track.y, track.width * f, track.height), UiTeal, 4);
            var knob = new Rect(track.x + track.width * f - 10, r.y + r.height * 0.5f - 10, 20, 20);
            Fill(knob, UiCream, 10);
            var e = Event.current;
            if (e.type == EventType.MouseDown && r.Contains(e.mousePosition)) { GUIUtility.hotControl = id; _sliderDrag = id; e.Use(); }
            if (GUIUtility.hotControl == id && (e.type == EventType.MouseDrag || e.type == EventType.MouseDown))
            {
                value = Mathf.Lerp(min, max, Mathf.InverseLerp(track.x, track.xMax, e.mousePosition.x));
                e.Use();
            }
            if (GUIUtility.hotControl == id && e.type == EventType.MouseUp) { GUIUtility.hotControl = 0; e.Use(); }
            return value;
        }

        private string UiTextField(Rect r, string value, int max)
        {
            bool focus = r.Contains(Event.current.mousePosition);
            Fill(r, new Color(0, 0, 0, 0.35f), 8);
            Outline(r, focus ? new Color(UiAmber.r, UiAmber.g, UiAmber.b, 0.8f) : UiLine, 1.5f, 8);
            var st = new GUIStyle(GUI.skin.textField) { fontSize = 15, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(12, 12, 0, 0) };
            st.normal.background = st.focused.background = st.hover.background = st.active.background = null;
            st.normal.textColor = st.focused.textColor = st.hover.textColor = UiCream;
            return GUI.TextField(r, value, max, st);
        }

        /// <summary>키 모양 (조작법 표에 쓴다)</summary>
        private void KeyCap(Rect r, string key)
        {
            Fill(new Rect(r.x, r.y + 2, r.width, r.height), new Color(0, 0, 0, 0.4f), 5);
            Fill(r, UiCard2, 5);
            Outline(r, new Color(1, 1, 1, 0.25f), 1.5f, 5);
            GUI.Label(r, key, Style(GUI.skin.label, 12, UiCream, TextAnchor.MiddleCenter, true));
        }

        /// <summary>왼쪽이 어두운 그라데이션 (메뉴 글자가 배경 위에서도 읽히도록)</summary>
        private static Texture2D _shade;

        private static void SideShade(float alpha, float width)
        {
            if (_shade == null)
            {
                _shade = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                for (int i = 0; i < 256; i++)
                {
                    float t = i / 255f;
                    _shade.SetPixel(i, 0, new Color(0.02f, 0.03f, 0.06f, Mathf.SmoothStep(1f, 0f, t)));
                }
                _shade.Apply();
            }
            var prev = GUI.color;
            GUI.color = new Color(1, 1, 1, alpha);
            GUI.DrawTexture(new Rect(0, 0, width, Screen.height), _shade, ScaleMode.StretchToFill, true);
            GUI.color = prev;
        }
    }
}
