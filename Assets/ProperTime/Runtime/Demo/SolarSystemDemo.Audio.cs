using System.Collections.Generic;
using ProperTime.Audio;
using ProperTime.Game;
using ProperTime.Ship;
using UnityEngine;

namespace ProperTime.Demo
{
    /// <summary>소리 재생: 엔진·RCS·바람·음악(반복), 효과음(한 번), 경보음. 음량은 설정을 따른다.</summary>
    public partial class SolarSystemDemo
    {
        private AudioSource _engineSrc, _rcsSrc, _windSrc, _musicSrc, _sfxSrc, _alarmSrc;
        private readonly Dictionary<SoundId, AudioClip> _clips = new Dictionary<SoundId, AudioClip>();
        private float _stepDistance;
        private Vector3 _lastStepPos;
        private int _lastHookedCount, _lastModuleHash;
        private float _alarmCooldown;

        private AudioSource MakeSource(AudioClip clip, bool loop)
        {
            var s = _cam.gameObject.AddComponent<AudioSource>();
            s.clip = clip;
            s.loop = loop;
            s.playOnAwake = false;
            s.spatialBlend = 0;
            if (loop) { s.volume = 0; s.Play(); }
            return s;
        }

        private void CreateAudio()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _engineSrc = MakeSource(SoundBank.EngineLoop(), true);
            _rcsSrc = MakeSource(SoundBank.RcsLoop(), true);
            _windSrc = MakeSource(SoundBank.WindLoop(), true);
            _musicSrc = MakeSource(SoundBank.AmbientMusic(), true);
            _sfxSrc = MakeSource(null, false);
            _alarmSrc = MakeSource(SoundBank.Effect(SoundId.Alarm), false);
            foreach (SoundId id in System.Enum.GetValues(typeof(SoundId))) _clips[id] = SoundBank.Effect(id);
            Debug.Log($"[ProperTime] Audio synthesized ({sw.ElapsedMilliseconds} ms)");
        }

        private float Fx => _settings.MasterVolume * _settings.EffectsVolume;

        /// <summary>효과음 한 번</summary>
        private void Sfx(SoundId id, float volume = 1f)
        {
            if (_sfxSrc == null || !_clips.TryGetValue(id, out var clip)) return;
            _sfxSrc.PlayOneShot(clip, volume * Fx);
        }

        private void UpdateAudio()
        {
            if (_engineSrc == null) return;
            bool inWorld = !MenuBlocksWorld;
            float master = _settings.MasterVolume;

            // 음악: 메뉴에서는 조금 크게, 게임 중에는 배경으로
            _musicSrc.volume = master * _settings.MusicVolume * (inWorld ? 0.35f : 0.6f);

            // 엔진: 스로틀에 비례, 피치도 조금 올라간다 (선체를 타고 오는 진동이라 조종석이 가장 크다)
            float throttle = inWorld ? _throttle : 0;
            float near = _seated ? 1f : 0.6f;
            _engineSrc.volume = Mathf.Lerp(_engineSrc.volume, Fx * throttle * 0.7f * near, Time.deltaTime * 6f);
            _engineSrc.pitch = 0.8f + 0.4f * throttle;

            float rcs = inWorld ? _rcsActive.magnitude : 0;
            _rcsSrc.volume = Mathf.Lerp(_rcsSrc.volume, Fx * rcs * 0.35f, Time.deltaTime * 12f);

            // 바람: 숨 쉴 수 있는 대기에 착륙해 있을 때만 (공기가 있어야 소리가 전달된다)
            bool air = inWorld && _landedOn != null && _landedOn.AtmosphereDensity > 0.3;
            _windSrc.volume = Mathf.Lerp(_windSrc.volume, air ? Fx * 0.25f : 0, Time.deltaTime * 2f);

            if (!inWorld) return;

            // 발소리: 부츠가 갑판을 딛는 진동 (약 1.6 m마다)
            if (!_seated && _walker.Grounded)
            {
                _stepDistance += Vector3.Distance(_walker.Position, _lastStepPos);
                if (_stepDistance > 1.6f) { _stepDistance = 0; Sfx(SoundId.Footstep, 0.5f); }
            }
            _lastStepPos = _walker.Position;

            // 갈고리로 건짐 · 건설·철거 (상태 변화로 감지 → 멀티플레이에서 모두 듣는다)
            if (_debrisHooked > _lastHookedCount) Sfx(SoundId.HookCatch);
            _lastHookedCount = _debrisHooked;
            int hash = _res.ContentHash;
            if (_lastModuleHash != 0 && hash != _lastModuleHash) Sfx(SoundId.Build, 0.8f);
            _lastModuleHash = hash;

            // 경보: 위험할 때 2초마다
            _alarmCooldown -= Time.deltaTime;
            bool danger = (!Me.Down && Me.LastWarning.Length > 0) || _res.CabinAirOut || _hazardWarning.Length > 0;
            if (danger && _alarmCooldown <= 0)
            {
                _alarmSrc.volume = Fx * 0.35f;
                _alarmSrc.Play();
                _alarmCooldown = 2.5f;
            }
        }
    }
}
