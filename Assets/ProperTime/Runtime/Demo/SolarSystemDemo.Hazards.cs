using System;
using System.IO;
using ProperTime.Audio;
using ProperTime.Core;
using ProperTime.Game;
using ProperTime.Physics;
using ProperTime.Player;
using ProperTime.Ship;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.Demo
{
    /// <summary>
    /// 위험 (래프트의 상어 역할):
    ///  · 태양 양성자 폭풍(SPE): 플레어 관측 → 양성자 도착까지 경고 시간 → 몇 분간 강한 방사선.
    ///    갑판(우주복)에 있으면 피폭, 조종석·거주 모듈 안은 차폐. 별에서 멀수록 약하고(1/d²),
    ///    행성 자기권 안의 낮은 궤도(지구 저궤도 등)에서는 크게 줄어든다.
    ///  · 미소 운석: 우주에서 모듈에 구멍을 낸다 → 고장(작동 정지). 망치로 금속 20 kg을 들여 고친다.
    /// 빈도는 생존 속도 배율을 따르고(×24에서 플레어 약 30분, 운석 약 15분마다), 고배속·항해 중에는 운석이 오지 않는다.
    /// </summary>
    public partial class SolarSystemDemo
    {
        private enum Flare : byte { None, Warning, Storm }

        public const double RepairMetal = 20;
        private const double FlareWarningSeconds = 90, FlareStormSeconds = 240;

        private Flare _flare;
        private double _flareTimer, _flareIntensity;
        private double _nextFlare = -1, _nextMeteor = -1;
        private string _hazardWarning = "";
        private DeterministicRandom _hazardRng = new DeterministicRandom((ulong)Environment.TickCount);

        private double PaceScale => 24.0 / Math.Max(_settings.Pace, 1);

        private double NextInterval(double meanMinutes) => -Math.Log(1 - _hazardRng.NextDouble() * 0.999) * meanMinutes * 60 * PaceScale;

        /// <summary>호스트: 실제 시간 기준으로 위험을 진행 (dtReal = 화면 프레임 시간)</summary>
        private void HazardStep(double dtReal, double dtGame)
        {
            if (_gameOver || _won) return;
            if (_nextFlare < 0) _nextFlare = NextInterval(30);
            if (_nextMeteor < 0) _nextMeteor = NextInterval(15);
            bool resting = _cruise != null || WarpLevels[_warpIndex] > 10;

            // ---- 태양 양성자 폭풍 ----
            switch (_flare)
            {
                case Flare.None:
                    _nextFlare -= dtReal;
                    if (_nextFlare <= 0)
                    {
                        _flare = Flare.Warning;
                        _flareTimer = FlareWarningSeconds;
                        _flareIntensity = FlareDoseFactor() * _hazardRng.Range(0.6, 1.4);
                        ShowMessage("Solar flare detected! Protons arrive in {0} s — get into the cockpit or the habitat", FlareWarningSeconds.ToString("0"));
                        _nextFlare = NextInterval(30);
                    }
                    break;
                case Flare.Warning:
                    _flareTimer -= dtReal;
                    if (_flareTimer <= 0) { _flare = Flare.Storm; _flareTimer = FlareStormSeconds; ShowMessage("Proton storm! Stay shielded"); }
                    break;
                case Flare.Storm:
                    _flareTimer -= dtReal;
                    // 차폐 없이 약 2분 맞으면 쓰러질 선량 (1 AU, 자기권 밖). 안에 있으면 0
                    double rate = _flareIntensity / 120.0;
                    foreach (var kv in _players)
                    {
                        var st = StateOf(kv.Key);
                        if (st.Down || resting || IsInside(kv.Key)) continue;
                        st.Health -= rate * dtReal;
                        st.LastWarning = "Radiation! Get inside";
                        if (st.Health <= 0) { st.Health = 0; st.DownTimer = PlayerState.RespawnSeconds; ShowMessage("{0} passed out!", kv.Value); }
                    }
                    if (_flareTimer <= 0) { _flare = Flare.None; ShowMessage("The proton storm has passed"); }
                    break;
            }

            // ---- 미소 운석 ----
            bool inSpace = _landedOn == null && _airDensity < 1e-6;
            if (inSpace && !resting && _res.Modules.Count > 0)
            {
                _nextMeteor -= dtReal;
                if (_nextMeteor <= 0)
                {
                    _nextMeteor = NextInterval(15);
                    var candidates = _res.Modules.FindAll(m => !_res.Broken.Contains(m.cell));
                    if (candidates.Count > 0)
                    {
                        var hit = candidates[_hazardRng.RangeInt(0, candidates.Count)];
                        _res.Broken.Add(hit.cell);
                        _res.Version++;
                        _meteorFlash = 1f;
                        Sfx(SoundId.MeteorHit);
                        ShowMessage("Micrometeoroid strike! {0} is damaged — repair it with the hammer", ModuleSpec.All[hit.type].Name);
                    }
                }
            }
            _hazardWarning = _flare == Flare.Warning ? Loc.F("Solar flare: protons arrive in {0} s — get inside!", Math.Ceiling(_flareTimer))
                           : _flare == Flare.Storm ? Loc.F("Proton storm: {0} s left — stay inside", Math.Ceiling(_flareTimer)) : "";
        }

        private float _meteorFlash;

        /// <summary>플레어 세기: 별빛 세기(1/d², 별의 광도)에 비례, 행성 자기권 안 낮은 궤도면 10%</summary>
        private double FlareDoseFactor()
        {
            var star = _system.Bodies[0];
            double lum = star.Metadata is Universe.StarData sd ? sd.Luminosity : 1.0;
            double d = math.distance(_shipPos, star.GetPosition(_time)) / Constants.AU;
            double f = Math.Min(4, lum / Math.Max(d * d, 0.05));
            var reference = _system.FindDominantBody(_shipPos, _time);
            bool magnetosphere = reference.Name == "Earth" || reference.Name == "Jupiter" || reference.Name == "Saturn" ||
                                 (reference.Metadata is Universe.PlanetData p && (p.Type == Universe.PlanetType.GasGiant || p.RetainsNitrogen));
            if (magnetosphere && math.distance(_shipPos, reference.GetPosition(_time)) < reference.Radius * 3) f *= 0.1;
            return f;
        }

        /// <summary>망치로 고장 난 모듈 고치기 (호스트)</summary>
        private void RepairCommand(int2 cell, int from)
        {
            if (!_res.Broken.Contains(cell)) return;
            var st = StateOf(from);
            if (st.Count(Resource.Metal) + _res.Amount[Resource.Metal] < RepairMetal)
            {
                NotifyPlayer(from, "Need {0} kg metal to repair", RepairMetal.ToString("0"));
                return;
            }
            double fromPack = st.Remove(Resource.Metal, RepairMetal);
            _res.Add(Resource.Metal, -(RepairMetal - fromPack));
            _res.Broken.Remove(cell);
            _res.Version++;
            ShowMessage("{0} repaired a module", NameOf(from));
        }

        private void WriteHazards(BinaryWriter w)
        {
            w.Write((byte)_flare); w.Write(_flareTimer); w.Write(_hazardWarning ?? ""); w.Write(_meteorFlash);
        }

        private void ReadHazards(BinaryReader r)
        {
            _flare = (Flare)r.ReadByte(); _flareTimer = r.ReadDouble(); _hazardWarning = r.ReadString();
            float flash = r.ReadSingle();
            if (flash > _meteorFlash + 0.5f) Sfx(SoundId.MeteorHit);
            _meteorFlash = Math.Max(_meteorFlash, flash);
        }

        private void DrawHazards(GUIStyle baseStyle)
        {
            if (_meteorFlash > 0)
            {
                Panel(new Rect(0, 0, Screen.width, Screen.height), 0.35f * _meteorFlash);
                _meteorFlash = Mathf.Max(0, _meteorFlash - Time.deltaTime * 1.5f);
            }
            if (_hazardWarning.Length == 0) return;
            var s = new GUIStyle(baseStyle) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            s.normal.textColor = _flare == Flare.Storm ? new Color(1f, 0.35f, 0.9f) : new Color(1f, 0.8f, 0.3f);
            Panel(new Rect(Screen.width * 0.5f - 360, 180, 720, 30), 0.6f);
            GUI.Label(new Rect(0, 180, Screen.width, 30), _hazardWarning, s);
        }
    }
}
