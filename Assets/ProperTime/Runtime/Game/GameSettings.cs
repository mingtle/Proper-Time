using System;
using UnityEngine;

namespace ProperTime.Game
{
    /// <summary>
    /// 플레이어 설정. 이 PC에 저장된다 (PlayerPrefs, JSON). 세계 저장 파일과는 별개.
    /// </summary>
    [Serializable]
    public sealed class GameSettings
    {
        private const string Key = "ProperTime.Settings.v1";

        // 언어
        public Language Language = Language.Korean;
        // 그래픽
        public int QualityLevel = -1;          // -1 = 프로젝트 기본
        public int ResolutionWidth, ResolutionHeight; // 0 = 현재 그대로
        public FullScreenMode DisplayMode = FullScreenMode.FullScreenWindow; // 기본: 테두리 없는 전체 화면 (모니터 해상도)
        public int Version;                    // 설정 형식 (2: 기본 화면을 전체 화면으로 바꿈)
        public const int CurrentVersion = 2;
        public bool VSync = true;
        public int FrameLimit = 0;             // 0 = 제한 없음
        public float RenderScale = 1f;         // 0.5 ~ 2
        public bool Shadows = true;
        public bool Bloom = true;
        public float FieldOfView = 70f;        // 50 ~ 100
        public int TerrainDetail = 1;          // 0 낮음 · 1 보통 · 2 높음
        public int StarDensity = 1;            // 0 적게 · 1 맨눈 · 2 많이
        // 조작
        public float MouseSensitivity = 1f;    // 0.2 ~ 3
        public bool InvertY;
        // 게임
        public bool ShowHelp = true;
        public bool ShowObjectives = true;
        public int AutosaveMinutes = 5;        // 0 = 끔
        public int SurvivalPace = 2;           // PaceChoices 번호 (호스트 설정이 적용된다)
        public bool Tutorial = true;
        public float MasterVolume = 0.8f, MusicVolume = 0.5f, EffectsVolume = 0.8f;
        public string PlayerName = "";

        public static readonly int[] FrameLimits = { 0, 30, 60, 120, 144, 240 };
        public static readonly int[] AutosaveChoices = { 0, 1, 5, 10 };
        public static readonly double[] PaceChoices = { 1, 6, 24, 60 };
        public double Pace => PaceChoices[Mathf.Clamp(SurvivalPace, 0, PaceChoices.Length - 1)];
        public static readonly double[] StarMagnitudes = { 5.5, 6.5, 7.5 };
        public static readonly double[] TerrainSplit = { 1.5, 2.2, 3.2 };
        public static readonly float[] ScatterMultiplier = { 0.4f, 1f, 1.6f };

        public static GameSettings Load()
        {
            try
            {
                if (PlayerPrefs.HasKey(Key))
                {
                    var s = JsonUtility.FromJson<GameSettings>(PlayerPrefs.GetString(Key));
                    if (s != null)
                    {
                        // 예전 기본값(1600×900 창)은 작은 노트북 화면보다 커서 잘렸다 → 한 번만 전체 화면으로 옮긴다
                        if (s.Version < 2 && s.DisplayMode == FullScreenMode.Windowed && s.ResolutionWidth == 0)
                            s.DisplayMode = FullScreenMode.FullScreenWindow;
                        s.Version = CurrentVersion;
                        return s.Sanitize();
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning($"[ProperTime] Settings reset ({e.Message})"); }
            return new GameSettings { Version = CurrentVersion };
        }

        public void Save()
        {
            PlayerPrefs.SetString(Key, JsonUtility.ToJson(Sanitize()));
            PlayerPrefs.Save();
        }

        public GameSettings Sanitize()
        {
            RenderScale = Mathf.Clamp(RenderScale, 0.5f, 2f);
            FieldOfView = Mathf.Clamp(FieldOfView, 50f, 100f);
            MouseSensitivity = Mathf.Clamp(MouseSensitivity, 0.2f, 3f);
            TerrainDetail = Mathf.Clamp(TerrainDetail, 0, 2);
            SurvivalPace = Mathf.Clamp(SurvivalPace, 0, PaceChoices.Length - 1);
            MasterVolume = Mathf.Clamp01(MasterVolume); MusicVolume = Mathf.Clamp01(MusicVolume); EffectsVolume = Mathf.Clamp01(EffectsVolume);
            StarDensity = Mathf.Clamp(StarDensity, 0, 2);
            if (Array.IndexOf(FrameLimits, FrameLimit) < 0) FrameLimit = 0;
            if (Array.IndexOf(AutosaveChoices, AutosaveMinutes) < 0) AutosaveMinutes = 5;
            if (PlayerName != null && PlayerName.Length > 20) PlayerName = PlayerName.Substring(0, 20);
            return this;
        }
    }
}
