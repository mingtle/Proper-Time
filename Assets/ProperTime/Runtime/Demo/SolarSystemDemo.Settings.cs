using System;
using ProperTime.Audio;
using System.Collections.Generic;
using ProperTime.Game;
using ProperTime.World;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ProperTime.Demo
{
    /// <summary>설정 화면(언어·그래픽·조작·게임)과 적용. 설정은 이 PC에 저장된다.</summary>
    public partial class SolarSystemDemo
    {
        private GameSettings _settings;
        private Bloom _bloom;
        private Menu _settingsReturn = Menu.Main;
        private int _settingsTab;
        private Font _uiFont;
        private Resolution[] _resolutions;
        private double _appliedStarMagnitude = double.NaN;

        private void LoadSettings()
        {
            _settings = GameSettings.Load();
            Loc.Current = _settings.Language;
        }

        /// <summary>설정 적용 (켤 때, 그리고 설정 화면에서 바꿀 때마다)</summary>
        private void ApplySettings()
        {
            var s = _settings.Sanitize();
            Loc.Current = s.Language;

            if (s.QualityLevel >= 0 && s.QualityLevel < QualitySettings.names.Length && QualitySettings.GetQualityLevel() != s.QualityLevel)
                QualitySettings.SetQualityLevel(s.QualityLevel, true);
            QualitySettings.vSyncCount = s.VSync ? 1 : 0;
            Application.targetFrameRate = s.FrameLimit > 0 ? s.FrameLimit : -1;

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.renderScale = s.RenderScale;
            if (_bloom != null) _bloom.active = s.Bloom;
            if (_sunLight != null) _sunLight.shadows = s.Shadows ? LightShadows.Soft : LightShadows.None;
            if (_cam != null) _cam.fieldOfView = s.FieldOfView;

            PlanetTerrainRenderer.SplitFactor = GameSettings.TerrainSplit[s.TerrainDetail];
            PlanetTerrainRenderer.ScatterMultiplier = GameSettings.ScatterMultiplier[s.TerrainDetail];

            double mag = GameSettings.StarMagnitudes[s.StarDensity];
            if (!mag.Equals(_appliedStarMagnitude))
            {
                bool first = double.IsNaN(_appliedStarMagnitude);
                _appliedStarMagnitude = mag;
                starfieldMagnitudeLimit = mag;
                if (!first && _sky != null) UpdateSky(force: true);
            }
            AutosaveInterval = s.AutosaveMinutes > 0 ? s.AutosaveMinutes * 60f : float.PositiveInfinity;

            if (Application.isEditor || Array.IndexOf(Environment.GetCommandLineArgs(), "-windowed") >= 0) return; // 시험 캡처용: 창 그대로
            var native = Screen.currentResolution;
            int w = s.ResolutionWidth, h = s.ResolutionHeight;
            if (w <= 0 || h <= 0)
            {
                if (s.DisplayMode == FullScreenMode.Windowed) { w = native.width * 4 / 5; h = native.height * 4 / 5; } // 창: 화면의 80%
                else { w = native.width; h = native.height; }                                                  // 전체 화면: 모니터 해상도
            }
            if (s.DisplayMode == FullScreenMode.Windowed) { w = Math.Min(w, native.width); h = Math.Min(h, native.height - 60); } // 화면보다 크지 않게
            if (Screen.width != w || Screen.height != h || Screen.fullScreenMode != s.DisplayMode)
            {
                Screen.SetResolution(w, h, s.DisplayMode);
                Debug.Log($"[ProperTime] Display {s.DisplayMode} {w}x{h} (monitor {native.width}x{native.height})");
            }
        }

        /// <summary>한글이 나오는 UI 글꼴 (윈도우 기본 '맑은 고딕')</summary>
        private void EnsureUiFont()
        {
            if (_uiFont == null)
                _uiFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Segoe UI", "Arial" }, 16);
            GUI.skin.font = _uiFont;
        }

        private void OpenSettings(Menu returnTo)
        {
            _settingsReturn = returnTo;
            _menu = Menu.Settings;
        }

        private static string FormatPace(double minutes) =>
            minutes >= 120 ? Loc.F("{0} h", (minutes / 60).ToString("0.#")) : Loc.F("{0} min", minutes.ToString("0"));

        // ---------------- 설정 화면 ----------------

        private void DrawSettings(GUIStyle baseStyle)
        {
            EnsureUiKit();
            var b = baseStyle;
            var s = _settings;
            bool changed = false;
            float w = Mathf.Min(980, Screen.width - 60), h = Mathf.Min(640, Screen.height - 60);
            var box = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            var inner = Card(box, b, Loc.T("SETTINGS"), "CFG");

            // 왼쪽 탭
            string[] tabs = { Loc.T("Language"), Loc.T("Graphics"), Loc.T("Controls"), Loc.T("Game"), Loc.T("Audio") };
            string[] nums = { "A", "B", "C", "D", "E" };
            float tx = inner.x, ty = inner.y + 4, tw = 190;
            for (int i = 0; i < tabs.Length; i++)
            {
                var r = new Rect(tx, ty + i * 50, tw, 42);
                bool sel = i == _settingsTab, hover = r.Contains(Event.current.mousePosition);
                Fill(r, sel ? UiAmber : hover ? new Color(1, 1, 1, 0.08f) : new Color(1, 1, 1, 0.03f), 8);
                GUI.Label(new Rect(r.x + 14, r.y, 20, r.height), nums[i], Style(b, 12, sel ? new Color(0.12f, 0.09f, 0.03f) : UiAmber, TextAnchor.MiddleLeft, true));
                GUI.Label(new Rect(r.x + 38, r.y, r.width - 40, r.height), tabs[i], Style(b, 15, sel ? new Color(0.12f, 0.09f, 0.03f) : UiCream, TextAnchor.MiddleLeft, true));
                if (GUI.Button(r, GUIContent.none, GUIStyle.none) && !sel) { _settingsTab = i; Sfx(SoundId.Click, 0.5f); }
            }

            // 오른쪽 내용
            float x = inner.x + tw + 30, y = inner.y + 4, cwid = inner.xMax - x;
            float lw = Mathf.Min(220, cwid * 0.38f), ctl = cwid - lw;
            Fill(new Rect(x - 16, inner.y, 1.5f, inner.height - 50), UiLine, 0);

            void Row(string text)
            {
                GUI.Label(new Rect(x, y, lw, 34), Loc.T(text), Style(b, 14, UiCream, TextAnchor.MiddleLeft));
                Fill(new Rect(x, y + 40, cwid, 1), new Color(1, 1, 1, 0.04f), 0);
            }
            int Choice(string text, int value, string[] options)
            {
                Row(text);
                int v = UiSegment(new Rect(x + lw, y + 2, ctl, 30), value, options);
                y += 46;
                if (v != value) changed = true;
                return v;
            }
            bool Toggle(string text, bool value)
            {
                Row(text);
                bool v = UiToggle(new Rect(x + lw, y + 5, 50, 24), value);
                GUI.Label(new Rect(x + lw + 58, y, 100, 34), Loc.T(v ? "On" : "Off"), Style(b, 13, v ? UiTeal : UiMuted, TextAnchor.MiddleLeft, true));
                y += 46;
                if (v != value) changed = true;
                return v;
            }
            float Slider(string text, float value, float min, float max, string shown)
            {
                Row(text);
                float v = UiSlider(new Rect(x + lw, y + 2, ctl - 80, 30), value, min, max);
                GUI.Label(new Rect(x + lw + ctl - 70, y, 70, 34), shown, Style(b, 13, UiCream, TextAnchor.MiddleRight, true));
                y += 46;
                if (Math.Abs(v - value) > 1e-4f) changed = true;
                return v;
            }
            void Note(string text, float hgt = 40)
            {
                var n = Style(b, 12, UiMuted, TextAnchor.UpperLeft); n.wordWrap = true;
                GUI.Label(new Rect(x, y, cwid, hgt), text, n);
                y += hgt;
            }

            switch (_settingsTab)
            {
                case 0:
                    s.Language = (Language)Choice("Language", (int)s.Language, new[] { "English", "한국어" });
                    Note(Loc.T("Units: metric (SI)"));
                    break;

                case 1:
                {
                    var q = QualitySettings.names;
                    int curQ = s.QualityLevel >= 0 ? s.QualityLevel : QualitySettings.GetQualityLevel();
                    s.QualityLevel = Choice("Quality preset", curQ, q);
                    _resolutions ??= Screen.resolutions;
                    var resList = new List<(int w, int h)>();
                    foreach (var r in _resolutions) if (!resList.Exists(e => e.w == r.width && e.h == r.height)) resList.Add((r.width, r.height));
                    if (resList.Count > 4) resList = resList.GetRange(resList.Count - 4, 4);
                    var resNames = new List<string>();
                    foreach (var r in resList) resNames.Add($"{r.w}×{r.h}");
                    int curRes = resList.FindIndex(r => r.w == (s.ResolutionWidth > 0 ? s.ResolutionWidth : Screen.width) && r.h == (s.ResolutionHeight > 0 ? s.ResolutionHeight : Screen.height));
                    if (resList.Count > 0)
                    {
                        int pick = Choice("Resolution", Math.Max(curRes, -1), resNames.ToArray());
                        if (pick >= 0 && pick != curRes) { s.ResolutionWidth = resList[pick].w; s.ResolutionHeight = resList[pick].h; }
                    }
                    var modes = new[] { FullScreenMode.ExclusiveFullScreen, FullScreenMode.FullScreenWindow, FullScreenMode.Windowed };
                    s.DisplayMode = modes[Choice("Display mode", Math.Max(0, Array.IndexOf(modes, s.DisplayMode)), new[] { Loc.T("Fullscreen"), Loc.T("Borderless"), Loc.T("Windowed") })];
                    var fl = new List<string>();
                    foreach (int f in GameSettings.FrameLimits) fl.Add(f == 0 ? "∞" : f.ToString());
                    s.FrameLimit = GameSettings.FrameLimits[Choice("Frame limit", Array.IndexOf(GameSettings.FrameLimits, s.FrameLimit), fl.ToArray())];
                    s.RenderScale = Mathf.Round(Slider("Render scale", s.RenderScale, 0.5f, 2f, $"{s.RenderScale * 100:0}%") * 20f) / 20f;
                    s.FieldOfView = Mathf.Round(Slider("Field of view", s.FieldOfView, 50f, 100f, $"{s.FieldOfView:0}°"));
                    s.TerrainDetail = Choice("Terrain detail", s.TerrainDetail, new[] { Loc.T("Low"), Loc.T("Medium"), Loc.T("High") });
                    s.StarDensity = Choice("Stars in the sky", s.StarDensity, new[] { Loc.T("Fewer"), Loc.T("Naked eye"), Loc.T("More") });
                    // 켜기/끄기 셋은 한 줄에
                    Row("Visual effects");
                    float ex = x + lw;
                    foreach (var (name, get, set) in new (string, Func<bool>, Action<bool>)[]
                    {
                        ("VSync", () => s.VSync, v => s.VSync = v), ("Shadows", () => s.Shadows, v => s.Shadows = v), ("Bloom", () => s.Bloom, v => s.Bloom = v),
                    })
                    {
                        bool v0 = get();
                        bool v1 = UiToggle(new Rect(ex, y + 5, 50, 24), v0);
                        GUI.Label(new Rect(ex + 54, y, 90, 34), Loc.T(name), Style(b, 12, UiCream, TextAnchor.MiddleLeft));
                        if (v1 != v0) { set(v1); changed = true; }
                        ex += Mathf.Max(130, ctl / 3);
                    }
                    y += 46;
                    break;
                }

                case 2:
                {
                    s.MouseSensitivity = Mathf.Round(Slider("Mouse sensitivity", s.MouseSensitivity, 0.2f, 3f, $"{s.MouseSensitivity:0.0}×") * 10f) / 10f;
                    s.InvertY = Toggle("Invert mouse Y", s.InvertY);
                    (string k, string what)[] keys =
                    {
                        ("WASD", "Walk"), ("Shift", "Run"), ("Space", "Jump · suit thruster when floating"), ("E", "Use · help a crewmate (hold)"),
                        ("F", "Hold and release to throw the hook"), ("R", "Reel in your lifeline"), ("Tab", "Pack, crafting and research"),
                        ("1–8", "Hotbar (1 = hammer)"), ("M3", "Ping a spot for your crew"), ("M", "Galaxy map"), ("C", "Outside view"), ("F1", "Controls"),
                    };
                    float colW = cwid * 0.5f;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        float kx = x + (i % 2) * colW, ky = y + (i / 2) * 36;
                        KeyCap(new Rect(kx, ky + 3, 58, 26), keys[i].k);
                        GUI.Label(new Rect(kx + 68, ky, colW - 72, 32), Loc.T(keys[i].what), Style(b, 12, UiCream, TextAnchor.MiddleLeft));
                    }
                    y += (keys.Length + 1) / 2 * 36;
                    break;
                }

                case 3:
                {
                    s.ShowHelp = Toggle("Show controls help", s.ShowHelp);
                    s.ShowObjectives = Toggle("Show objectives", s.ShowObjectives);
                    s.Tutorial = Toggle("Tutorial hints", s.Tutorial);
                    var au = new List<string>();
                    foreach (int m in GameSettings.AutosaveChoices) au.Add(m == 0 ? Loc.T("Off") : Loc.F("{0} min", m));
                    s.AutosaveMinutes = GameSettings.AutosaveChoices[Choice("Autosave (host)", Array.IndexOf(GameSettings.AutosaveChoices, s.AutosaveMinutes), au.ToArray())];
                    s.SurvivalPace = Choice("Survival pace (host)", s.SurvivalPace, new[] { Loc.T("Realistic ×1"), "×6", Loc.T("Adventure ×24"), Loc.T("Hard ×60") });
                    Note(Loc.F("Body clock: one day of hunger and thirst takes {0}; the suit lasts {1}.", FormatPace(24 * 60 / s.Pace), FormatPace(8 * 60 / s.Pace)));
                    break;
                }

                case 4:
                    s.MasterVolume = Mathf.Round(Slider("Master volume", s.MasterVolume, 0f, 1f, $"{s.MasterVolume * 100:0}%") * 20f) / 20f;
                    s.MusicVolume = Mathf.Round(Slider("Music", s.MusicVolume, 0f, 1f, $"{s.MusicVolume * 100:0}%") * 20f) / 20f;
                    s.EffectsVolume = Mathf.Round(Slider("Effects", s.EffectsVolume, 0f, 1f, $"{s.EffectsVolume * 100:0}%") * 20f) / 20f;
                    Note(Loc.T("Space is silent: what you hear travels through your boots and the hull. All sounds are synthesized by the game."), 60);
                    break;
            }

            if (changed) { ApplySettings(); s.Save(); }

            GUI.Label(new Rect(inner.x, inner.yMax - 40, 400, 40), Loc.T("Settings are saved on this PC."), Style(b, 12, UiMuted, TextAnchor.MiddleLeft));
            if (UiButton(new Rect(inner.xMax - 180, inner.yMax - 46, 180, 44), b, Loc.T("Back"), Btn.Primary))
            {
                s.Save();
                _menu = _settingsReturn;
            }
        }
    }
}
