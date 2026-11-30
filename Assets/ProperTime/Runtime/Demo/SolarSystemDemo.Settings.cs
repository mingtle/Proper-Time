using System;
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

            if (Application.isEditor) return;
            if (s.ResolutionWidth > 0 && s.ResolutionHeight > 0)
            {
                if (Screen.width != s.ResolutionWidth || Screen.height != s.ResolutionHeight || Screen.fullScreenMode != s.DisplayMode)
                    Screen.SetResolution(s.ResolutionWidth, s.ResolutionHeight, s.DisplayMode);
            }
            else if (Screen.fullScreenMode != s.DisplayMode) Screen.fullScreenMode = s.DisplayMode;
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

        // ---------------- 설정 화면 ----------------

        private void DrawSettings(GUIStyle baseStyle)
        {
            var s = _settings;
            bool changed = false;
            float w = Mathf.Min(760, Screen.width - 40), h = Mathf.Min(620, Screen.height - 40);
            var box = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            Panel(box, 0.9f);
            var title = new GUIStyle(baseStyle) { fontSize = 24, fontStyle = FontStyle.Bold };
            GUI.Label(new Rect(box.x + 20, box.y + 14, 400, 34), Loc.T("SETTINGS"), title);

            string[] tabs = { Loc.T("Language"), Loc.T("Graphics"), Loc.T("Controls"), Loc.T("Game") };
            _settingsTab = GUI.Toolbar(new Rect(box.x + 20, box.y + 56, w - 40, 32), _settingsTab, tabs, new GUIStyle(GUI.skin.button) { fontSize = 15 });

            var label = new GUIStyle(baseStyle) { fontSize = 15 };
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 12 };
            float x = box.x + 30, y = box.y + 106, lw = 230, cw = w - 60 - lw;

            void Row(string text) { GUI.Label(new Rect(x, y, lw, 28), Loc.T(text), label); }
            int Choice(string text, int value, string[] options)
            {
                Row(text);
                int v = GUI.Toolbar(new Rect(x + lw, y, cw, 28), value, options, btn);
                y += 40;
                if (v != value) changed = true;
                return v;
            }
            bool Toggle(string text, bool value)
            {
                Row(text);
                bool v = GUI.Toggle(new Rect(x + lw, y + 4, cw, 24), value, "  " + Loc.T(value ? "On" : "Off"));
                y += 40;
                if (v != value) changed = true;
                return v;
            }
            float Slider(string text, float value, float min, float max, string shown)
            {
                Row(text);
                float v = GUI.HorizontalSlider(new Rect(x + lw, y + 9, cw - 90, 20), value, min, max);
                GUI.Label(new Rect(x + lw + cw - 80, y, 80, 28), shown, label);
                y += 40;
                if (Math.Abs(v - value) > 1e-4f) changed = true;
                return v;
            }

            switch (_settingsTab)
            {
                case 0: // 언어
                    s.Language = (Language)Choice("Language", (int)s.Language, new[] { "English", "한국어" });
                    var note = new GUIStyle(label) { fontSize = 13, wordWrap = true };
                    note.normal.textColor = new Color(0.7f, 0.75f, 0.8f);
                    GUI.Label(new Rect(x, y, w - 60, 40), Loc.T("Units: metric (SI)"), note);
                    break;

                case 1: // 그래픽
                {
                    var q = QualitySettings.names;
                    int curQ = s.QualityLevel >= 0 ? s.QualityLevel : QualitySettings.GetQualityLevel();
                    s.QualityLevel = Choice("Quality preset", curQ, q);

                    _resolutions ??= Screen.resolutions;
                    var resNames = new List<string>();
                    var resList = new List<(int w, int h)>();
                    foreach (var r in _resolutions)
                    {
                        if (resList.Exists(e => e.w == r.width && e.h == r.height)) continue;
                        resList.Add((r.width, r.height));
                    }
                    if (resList.Count > 5) resList = resList.GetRange(resList.Count - 5, 5); // 큰 해상도 5개
                    foreach (var r in resList) resNames.Add($"{r.w}×{r.h}");
                    int curRes = resList.FindIndex(r => r.w == (s.ResolutionWidth > 0 ? s.ResolutionWidth : Screen.width)
                                                      && r.h == (s.ResolutionHeight > 0 ? s.ResolutionHeight : Screen.height));
                    if (resList.Count > 0)
                    {
                        int pick = Choice("Resolution", Math.Max(curRes, -1), resNames.ToArray());
                        if (pick >= 0 && pick != curRes) { s.ResolutionWidth = resList[pick].w; s.ResolutionHeight = resList[pick].h; }
                    }
                    var modes = new[] { FullScreenMode.ExclusiveFullScreen, FullScreenMode.FullScreenWindow, FullScreenMode.Windowed };
                    int curMode = Math.Max(0, Array.IndexOf(modes, s.DisplayMode));
                    s.DisplayMode = modes[Choice("Display mode", curMode, new[] { Loc.T("Fullscreen"), Loc.T("Borderless"), Loc.T("Windowed") })];
                    s.VSync = Toggle("VSync", s.VSync);
                    var fl = new List<string>();
                    foreach (int f in GameSettings.FrameLimits) fl.Add(f == 0 ? Loc.T("Unlimited") : f.ToString());
                    s.FrameLimit = GameSettings.FrameLimits[Choice("Frame limit", Array.IndexOf(GameSettings.FrameLimits, s.FrameLimit), fl.ToArray())];
                    s.RenderScale = Mathf.Round(Slider("Render scale", s.RenderScale, 0.5f, 2f, $"{s.RenderScale * 100:0}%") * 20f) / 20f;
                    s.Shadows = Toggle("Shadows", s.Shadows);
                    s.Bloom = Toggle("Bloom", s.Bloom);
                    s.FieldOfView = Mathf.Round(Slider("Field of view", s.FieldOfView, 50f, 100f, $"{s.FieldOfView:0}°"));
                    s.TerrainDetail = Choice("Terrain detail", s.TerrainDetail, new[] { Loc.T("Low"), Loc.T("Medium"), Loc.T("High") });
                    s.StarDensity = Choice("Stars in the sky", s.StarDensity, new[] { Loc.T("Fewer"), Loc.T("Naked eye"), Loc.T("More") });
                    break;
                }

                case 2: // 조작
                {
                    s.MouseSensitivity = Mathf.Round(Slider("Mouse sensitivity", s.MouseSensitivity, 0.2f, 3f, $"{s.MouseSensitivity:0.0}×") * 10f) / 10f;
                    s.InvertY = Toggle("Invert mouse Y", s.InvertY);
                    Row("Keys");
                    y += 30;
                    var keys = new GUIStyle(label) { fontSize = 14, wordWrap = true };
                    keys.normal.textColor = new Color(0.82f, 0.86f, 0.92f);
                    foreach (var line in new[]
                    {
                        "On foot: WASD move · Shift run · Space jump · mouse look · E use · C outside view · 1–8 hotbar · Tab inventory",
                        "At the helm: W/S A/D tilt · Q/E spin · Shift/Ctrl throttle · Z full · X cut · V stand up",
                        "RCS: I/K J/L U/O · SAS: T, 1–8 · target [ ] · autopilot G · warp . ,",
                        "Crew: F hook · H drill · M galaxy map · Esc menu · hammer (slot 1): LMB build, RMB take down, wheel change",
                    })
                    {
                        GUI.Label(new Rect(x + 10, y, w - 80, 44), Loc.T(line), keys);
                        y += 46;
                    }
                    break;
                }

                case 3: // 게임
                {
                    s.ShowHelp = Toggle("Show controls help", s.ShowHelp);
                    s.ShowObjectives = Toggle("Show objectives", s.ShowObjectives);
                    var au = new List<string>();
                    foreach (int m in GameSettings.AutosaveChoices) au.Add(m == 0 ? Loc.T("Off") : Loc.F("Every {0} min", m));
                    s.AutosaveMinutes = GameSettings.AutosaveChoices[Choice("Autosave (host)", Array.IndexOf(GameSettings.AutosaveChoices, s.AutosaveMinutes), au.ToArray())];
                    break;
                }
            }

            if (changed) { ApplySettings(); s.Save(); }

            var foot = new GUIStyle(label) { fontSize = 12 };
            foot.normal.textColor = new Color(0.6f, 0.65f, 0.7f);
            GUI.Label(new Rect(box.x + 20, box.yMax - 40, 400, 24), Loc.T("Settings are saved on this PC."), foot);
            if (GUI.Button(new Rect(box.xMax - 180, box.yMax - 48, 160, 34), Loc.T("Back"), btn))
            {
                s.Save();
                _menu = _settingsReturn;
            }
        }
    }
}
