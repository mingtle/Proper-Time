using System;
using ProperTime.Audio;
using ProperTime.Game;
using ProperTime.Ship;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.Demo
{
    /// <summary>
    /// 처음 몇 분의 안내: 한 단계씩 할 일을 보여 주고, 해내면 다음 단계로 넘어간다.
    /// 모두 끝내면 설정의 "튜토리얼 안내"가 꺼진다 (설정에서 다시 켤 수 있다).
    /// </summary>
    public partial class SolarSystemDemo
    {
        private int _tutStep;
        private float _tutStepTime;
        private Vector3 _tutStart;
        private int _tutModules = -1;
        private bool _tutStorage, _tutMap;

        private static readonly (string title, string body)[] TutorialSteps =
        {
            ("Walk the deck", "WASD to walk, mouse to look. Magnetic boots keep you on the deck."),
            ("Catch debris", "Debris drifts past the raft. Aim at it, hold F and release to throw the hook."),
            ("Check your pack", "Press Tab to see what you caught."),
            ("Build something", "Hold the hammer (1), aim at the deck, scroll to pick a module, click to build."),
            ("Take the helm", "Walk to the glass cockpit at the front and press E to sit down."),
            ("Look at the galaxy", "Press M to open the galaxy map. Every dot is a real star you can fly to."),
        };

        private void TutorialUpdate()
        {
            if (!_settings.Tutorial || _tutStep >= TutorialSteps.Length || Me.Down) return;
            if (_tutModules < 0) { _tutModules = _res.Modules.Count; _tutStart = _walker.Position; _tutStepTime = Time.time; }
            if (_storageOpen) _tutStorage = true;
            if (_map.IsOpen) _tutMap = true;

            bool done = _tutStep switch
            {
                0 => Vector3.Distance(_walker.Position, _tutStart) > 3f,
                1 => _debrisHooked > 0 || _debris.Hooked != null,
                2 => _tutStorage,
                3 => _res.Modules.Count > _tutModules,
                4 => _seated,
                5 => _tutMap,
                _ => true,
            };
            if (!done) return;
            _tutStep++;
            _tutStepTime = Time.time;
            Sfx(SoundId.Chime);
            if (_tutStep >= TutorialSteps.Length)
            {
                LocalMessage(Loc.T("Tutorial complete — the raft is yours. (Hints can be turned back on in Settings)"));
                _settings.Tutorial = false;
                _settings.Save();
            }
        }

        private void DrawTutorial(GUIStyle baseStyle)
        {
            if (!_settings.Tutorial || _tutStep >= TutorialSteps.Length || _map.IsOpen || Me.Down) return;
            var (title, body) = TutorialSteps[_tutStep];
            if (_storageOpen && _tutStep != 2) return;
            EnsureHudTextures();
            float w = 460, x = 16, y = 52;
            float fade = Mathf.Clamp01((Time.time - _tutStepTime) * 3f);
            RoundBox(new Rect(x, y, w, 66), new Color(0, 0, 0, 0.5f * fade));
            RoundBox(new Rect(x, y, 5, 66), new Color(0.45f, 0.85f, 1f, fade));
            var t = Style(baseStyle, 15, new Color(0.55f, 0.9f, 1f, fade), TextAnchor.MiddleLeft, true);
            ShadowLabel(new Rect(x + 16, y + 6, w - 28, 22), Loc.F("Tutorial {0}/{1}: {2}", _tutStep + 1, TutorialSteps.Length, Loc.T(title)), t);
            var b = Style(baseStyle, 13, new Color(0.92f, 0.94f, 0.98f, fade), TextAnchor.UpperLeft);
            b.wordWrap = true;
            GUI.Label(new Rect(x + 16, y + 30, w - 28, 36), Loc.T(body), b);
        }
    }
}
