using System;
using System.Collections.Generic;
using System.IO;
using ProperTime.Audio;
using ProperTime.Game;
using ProperTime.Player;
using ProperTime.Ship;
using ProperTime.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProperTime.Demo
{
    /// <summary>
    /// 협동: 혼자서는 못 하는 일을 만든다.
    ///   · 생명줄 — 갑판을 떠나면 가장자리 고리에 줄이 걸린다. R로 스스로 천천히 감고, 동료가 고리 옆에서 E를 누르고 있으면 빠르게 끌어 준다
    ///   · 우주복 추진기 — 떠 있을 때 Space로 바라보는 쪽으로 이동, 손이 닿는 잔해는 E로 직접 잡는다
    ///   · 살리기 — 쓰러진 동료 옆에서 E를 2.5초 누르면 깨어난다 (소지품을 잃지 않는다)
    ///   · 산소 나누기 — 우주복 산소가 부족한 동료 옆에서 E를 누르고 있으면 내 산소를 나눠 준다
    ///   · 핑 — 마우스 가운데 버튼으로 위치를 찍어 모두에게 보여 준다
    /// 판정은 호스트가 하고, 줄 당김은 스냅샷으로 당겨지는 사람에게 전해진다.
    /// </summary>
    public partial class SolarSystemDemo
    {
        private enum CoopAction { None, Pull, Revive, ShareO2, Grab }

        private int _coopTarget = -1;            // 동료 id 또는 잔해 id
        private CoopAction _coopAction;
        private float _holdTime, _sendTimer;
        private readonly Dictionary<int, float> _pulledUntil = new Dictionary<int, float>(); // 호스트: 당겨지는 사람
        private readonly HashSet<int> _pulled = new HashSet<int>();                         // 스냅샷으로 받은 목록
        private readonly List<Transform> _ropes = new List<Transform>();

        private struct Ping { public int Owner; public bool Local; public Vector3 LocalPos; public double3 World; public float Time; }
        private readonly List<Ping> _pings = new List<Ping>();
        public const float PingLife = 10f, ReviveSeconds = 2.5f, ShareSeconds = 1.2f;

        private static readonly Color[] CrewColors =
        {
            new Color(0.95f, 0.45f, 0.1f), new Color(0.2f, 0.55f, 0.95f), new Color(0.3f, 0.8f, 0.35f),
            new Color(0.9f, 0.25f, 0.3f), new Color(0.85f, 0.75f, 0.2f), new Color(0.65f, 0.35f, 0.85f),
        };

        private Color CrewColor(int id)
        {
            int slot = 0;
            foreach (var kv in _players) { if (kv.Key == id) break; slot++; }
            return CrewColors[slot % CrewColors.Length];
        }

        private Vector3 LocalToWorldUnity(Vector3 local) => _model.Root.TransformPoint(local);
        private double3 LocalToWorld(Vector3 local) => _shipPos + WorldSpace.FromUnity(_model.Root.rotation * local);

        // ================= 이 PC: 입력 =================

        /// <summary>걷는 중 매 프레임: 줄 감기·추진기·동료 돕기·핑</summary>
        private void CoopWalkerInput(Keyboard kb, float dt)
        {
            var layout = Layout;
            // 스스로 감기 (R) / 동료가 당겨 줌 (스냅샷)
            if (_pulled.Contains(_localId)) _walker.Reel(DeckWalker.CrewPullSpeed, dt, layout);
            else if (kb.rKey.isPressed) _walker.Reel(DeckWalker.SelfReelSpeed, dt, layout);
            // 우주복 추진기
            if (_walker.Floating && kb.spaceKey.isPressed && _cam != null) _walker.Thrust(_model.Root.InverseTransformDirection(_cam.transform.forward), dt); // 걷기는 우주선 기준 좌표

            FindCoopTarget();
            if (_coopTarget < 0 || !kb.eKey.isPressed) { _holdTime = 0; return; }
            _holdTime += dt;
            _sendTimer -= dt;
            switch (_coopAction)
            {
                case CoopAction.Pull:
                    if (_sendTimer <= 0) { Issue(new Command { Type = Cmd.PullTether, I0 = _coopTarget }); _sendTimer = 0.15f; }
                    break;
                case CoopAction.Revive:
                    if (_holdTime >= ReviveSeconds) { Issue(new Command { Type = Cmd.Revive, I0 = _coopTarget }); _holdTime = -10; Sfx(SoundId.Chime); }
                    break;
                case CoopAction.ShareO2:
                    if (_holdTime >= ShareSeconds) { Issue(new Command { Type = Cmd.ShareO2, I0 = _coopTarget }); _holdTime = -10; Sfx(SoundId.Click); }
                    break;
                case CoopAction.Grab:
                    if (kb.eKey.wasPressedThisFrame) { Issue(new Command { Type = Cmd.Grab, I0 = _coopTarget }); Sfx(SoundId.HookCatch, 0.7f); }
                    break;
            }
        }

        /// <summary>지금 E로 도울 수 있는 대상 (가까운 순: 쓰러진 동료 → 줄 당기기 → 산소 → 손에 닿는 잔해)</summary>
        private void FindCoopTarget()
        {
            _coopTarget = -1; _coopAction = CoopAction.None;
            if (_seated || Me.Down) return;
            Vector3 me = _walker.Position;
            float best = float.MaxValue;
            foreach (var kv in _avatars)
            {
                if (kv.Key == _localId || !_players.ContainsKey(kv.Key)) continue;
                var a = kv.Value;
                var st = _crew.TryGetValue(kv.Key, out var cs) ? cs : null;
                float d = Vector3.Distance(me, a.Feet);
                if (st != null && st.Down && d < 2.6f && d < best) { best = d; _coopTarget = kv.Key; _coopAction = CoopAction.Revive; continue; }
                if (a.Floating && !_walker.Floating && Vector3.Distance(me, a.Anchor) < 3.5f && _coopAction != CoopAction.Revive)
                { best = Vector3.Distance(me, a.Anchor); _coopTarget = kv.Key; _coopAction = CoopAction.Pull; continue; }
                if (st != null && !st.Down && d < 2.6f && st.SuitO2 < PlayerState.SuitO2Capacity * 0.6 && Me.SuitO2 > PlayerState.SuitO2Capacity * 0.35
                    && _coopAction == CoopAction.None)
                { _coopTarget = kv.Key; _coopAction = CoopAction.ShareO2; }
            }
            if (_coopAction != CoopAction.None || !_walker.Floating) return;
            // 떠 있을 때: 손이 닿는 잔해 (3 m)
            double3 myWorld = LocalToWorld(_walker.Position + Vector3.up * 1.2f);
            foreach (var it in _debris.Items)
            {
                if (it == _debris.Hooked) continue;
                double d = math.distance(it.Pos, myWorld) - it.Size;
                if (d < 3 && d < best) { best = (float)d; _coopTarget = it.Id; _coopAction = CoopAction.Grab; }
            }
        }

        private void PingInput(Mouse mouse)
        {
            if (mouse == null || !mouse.middleButton.wasPressedThisFrame || _cam == null) return;
            var aimed = AimedDebris(out _);
            var c = new Command { Type = Cmd.Ping };
            if (aimed != null) { c.I0 = aimed.Id; }
            else
            {
                // 갑판 평면과 만나는 곳, 없으면 앞쪽 30 m (우주선 기준)
                Vector3 eye = _model.Root.InverseTransformPoint(_cam.transform.position);
                Vector3 dir = _model.Root.InverseTransformDirection(_cam.transform.forward);
                float t = dir.y < -0.02f ? (ShipLayout.DeckTop - eye.y) / dir.y : 30f;
                Vector3 p = eye + dir * Mathf.Min(t, 60f);
                c.B = true;
                c.V = new int3((int)(p.x * 100), (int)(p.y * 100), (int)(p.z * 100));
            }
            Issue(c);
        }

        // ================= 호스트: 명령 =================

        private void CoopCommand(Command c, int from)
        {
            if (!_avatars.TryGetValue(from, out var me)) return;
            var st = StateOf(from);
            switch (c.Type)
            {
                case Cmd.PullTether:
                    if (_avatars.TryGetValue(c.I0, out var t) && t.Floating && !me.Floating && Vector3.Distance(me.Feet, t.Anchor) < 4.5f)
                        _pulledUntil[c.I0] = Time.time + 0.4f;
                    break;
                case Cmd.Revive:
                {
                    if (!_avatars.TryGetValue(c.I0, out var tp) || Vector3.Distance(me.Feet, tp.Feet) > 3.2f) return;
                    var target = StateOf(c.I0);
                    if (!target.Down) return;
                    target.Health = PlayerState.ReviveHealth; target.DownTimer = 0;
                    target.SuitO2 = Math.Max(target.SuitO2, PlayerState.SuitO2Capacity * 0.25);
                    ShowMessage("{0} revived {1}!", NameOf(from), NameOf(c.I0));
                    break;
                }
                case Cmd.ShareO2:
                {
                    if (!_avatars.TryGetValue(c.I0, out var tp) || Vector3.Distance(me.Feet, tp.Feet) > 3.2f) return;
                    var target = StateOf(c.I0);
                    double cap = PlayerState.SuitO2Capacity;
                    double give = Math.Min(Math.Min(cap * 0.25, st.SuitO2 - cap * 0.2), cap - target.SuitO2);
                    if (give <= 0) return;
                    st.SuitO2 -= give; target.SuitO2 += give;
                    NotifyPlayer(c.I0, "{0} shared oxygen with you", NameOf(from));
                    break;
                }
                case Cmd.Grab:
                {
                    double3 hand = LocalToWorld(me.Feet + Vector3.up * 1.2f);
                    var it = _debris.Items.Find(x => x.Id == c.I0);
                    if (it == null || it == _debris.Hooked || math.distance(it.Pos, hand) - it.Size > 4) return;
                    _debris.TakeByHand(it);
                    _hookerId = from;
                    DistributeContents(from, it.Label, it.Contents);
                    _debrisHooked++;
                    if (it.Station != null) { _looted.Add(it.Station); ShowMessage("Derelict station at {0} salvaged — a data core for research!", it.Station); }
                    break;
                }
                case Cmd.Ping:
                {
                    _pings.RemoveAll(p => p.Owner == from);
                    var ping = new Ping { Owner = from, Time = Time.time };
                    if (c.B) { ping.Local = true; ping.LocalPos = new Vector3(c.V.x, c.V.y, c.V.z) / 100f; }
                    else
                    {
                        var it = _debris.Items.Find(x => x.Id == c.I0);
                        if (it == null) return;
                        ping.World = it.Pos;
                    }
                    _pings.Add(ping);
                    break;
                }
            }
        }

        /// <summary>호스트: 오래된 당김·핑 정리</summary>
        private void CoopStep()
        {
            _pulled.Clear();
            foreach (var kv in _pulledUntil) if (kv.Value > Time.time) _pulled.Add(kv.Key);
            _pings.RemoveAll(p => Time.time - p.Time > PingLife);
        }

        // ================= 동기화 =================

        private void WriteCoop(BinaryWriter w)
        {
            w.Write(_pulled.Count); foreach (var id in _pulled) w.Write(id);
            w.Write(_pings.Count);
            foreach (var p in _pings)
            {
                w.Write(p.Owner); w.Write(p.Local); WorldState.Write(w, p.LocalPos); WorldState.Write(w, p.World); w.Write(Time.time - p.Time);
            }
        }

        private void ReadCoop(BinaryReader r)
        {
            _pulled.Clear();
            int n = r.ReadInt32(); for (int i = 0; i < n; i++) _pulled.Add(r.ReadInt32());
            int before = _pings.Count;
            _pings.Clear();
            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                _pings.Add(new Ping { Owner = r.ReadInt32(), Local = r.ReadBoolean(), LocalPos = WorldState.ReadVector3(r), World = WorldState.ReadDouble3(r), Time = Time.time - r.ReadSingle() });
            if (_pings.Count > before) Sfx(SoundId.Chime, 0.5f);
        }

        // ================= 그리기 =================

        /// <summary>생명줄: 떠 있는 승무원마다 고리에서 허리까지</summary>
        private void RenderLifelines()
        {
            int used = 0;
            foreach (var kv in _avatars)
            {
                var a = kv.Value;
                if (!a.Floating || !_players.ContainsKey(kv.Key)) continue;
                Vector3 from = LocalToWorldUnity(a.Anchor);
                Vector3 to = kv.Key == _localId && FirstPerson
                    ? _cam.transform.position - _cam.transform.up * 0.6f
                    : LocalToWorldUnity(a.Feet + Vector3.up * 1.0f);
                if (used >= _ropes.Count)
                {
                    var t = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
                    Destroy(t.GetComponent<Collider>());
                    var m = new Material(shipMaterial) { color = new Color(1f, 0.75f, 0.2f) };
                    m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(0.4f, 0.25f, 0.05f));
                    t.GetComponent<MeshRenderer>().sharedMaterial = m;
                    _ropes.Add(t);
                }
                var rope = _ropes[used++];
                rope.gameObject.SetActive(true);
                Vector3 d = to - from;
                rope.position = (from + to) * 0.5f;
                rope.rotation = Quaternion.FromToRotation(Vector3.up, d);
                rope.localScale = new Vector3(0.05f, d.magnitude * 0.5f, 0.05f);
            }
            for (int i = used; i < _ropes.Count; i++) _ropes[i].gameObject.SetActive(false);
        }

        private string CoopPrompt(out string key)
        {
            key = "E";
            if (_coopTarget < 0) return null;
            switch (_coopAction)
            {
                case CoopAction.Revive: return Loc.F("Hold: revive {0}", NameOf(_coopTarget));
                case CoopAction.Pull: return Loc.F("Hold: haul in {0}'s lifeline", NameOf(_coopTarget));
                case CoopAction.ShareO2: return Loc.F("Hold: share oxygen with {0}", NameOf(_coopTarget));
                case CoopAction.Grab:
                    var it = _debris.Items.Find(x => x.Id == _coopTarget);
                    return it != null ? Loc.F("Grab {0}", Loc.T(it.Label)) : null;
            }
            return null;
        }

        private void DrawHoldRing()
        {
            float need = _coopAction == CoopAction.Revive ? ReviveSeconds : _coopAction == CoopAction.ShareO2 ? ShareSeconds : 0;
            if (need <= 0 || _holdTime <= 0) return;
            float f = Mathf.Clamp01(_holdTime / need);
            var r = new Rect(Screen.width * 0.5f - 22, Screen.height * 0.5f - 22, 44, 44);
            var prev = GUI.color;
            GUI.color = new Color(1, 1, 1, 0.2f); GUI.DrawTexture(r, _ringBg);
            GUI.color = HudAccent; GUI.DrawTexture(r, _ringFill[Mathf.RoundToInt(f * (_ringFill.Length - 1))]);
            GUI.color = prev;
        }

        private void DrawLifelineHud(GUIStyle b)
        {
            if (!_walker.Floating || _seated) return;
            float d = Vector3.Distance(_walker.Position, _walker.Anchor);
            float f = Mathf.Clamp01(d / DeckWalker.TetherLength);
            float w = 260, x = (Screen.width - w) * 0.5f, y = Screen.height * 0.5f + 84;
            RoundBox(new Rect(x - 8, y - 26, w + 16, 52), new Color(0, 0, 0, 0.45f));
            string state = _pulled.Contains(_localId) ? Loc.T("A crewmate is hauling you in!")
                         : _walker.Reeling ? Loc.T("Reeling in…") : Loc.T("Lifeline: R reel in · Space suit thruster");
            ShadowLabel(new Rect(x, y - 24, w, 20), state, Style(b, 13, _pulled.Contains(_localId) ? new Color(0.5f, 1f, 0.6f) : HudText));
            RoundBox(new Rect(x, y, w, 10), new Color(1, 1, 1, 0.12f));
            RoundBox(new Rect(x, y, w * f, 10), f > 0.9f ? HudBad : HudAccent);
            ShadowLabel(new Rect(x, y + 10, w, 16), $"{d:0.0} / {DeckWalker.TetherLength:0} m", Style(b, 11, HudDim));
        }

        private void DrawPings(GUIStyle b)
        {
            foreach (var p in _pings)
            {
                Vector3 world = p.Local ? LocalToWorldUnity(p.LocalPos) : WorldSpace.ToUnity(p.World - _shipPos);
                Vector3 sp = _cam.WorldToScreenPoint(world);
                float age = Time.time - p.Time;
                float a = Mathf.Clamp01((PingLife - age) * 0.8f);
                var c = CrewColor(p.Owner); c.a = a;
                Vector2 pos;
                bool on = sp.z > 0 && sp.x > 0 && sp.x < Screen.width && sp.y > 0 && sp.y < Screen.height;
                if (on) pos = new Vector2(sp.x, Screen.height - sp.y);
                else
                {
                    Vector2 cc = new Vector2(Screen.width, Screen.height) * 0.5f;
                    Vector2 v = new Vector2(sp.x, sp.y) - cc; if (sp.z <= 0) v = -v;
                    float k = Mathf.Min((cc.x - 40) / Mathf.Max(Mathf.Abs(v.x), 1e-3f), (cc.y - 40) / Mathf.Max(Mathf.Abs(v.y), 1e-3f));
                    Vector2 e = cc + v * k; pos = new Vector2(e.x, Screen.height - e.y);
                }
                float pulse = 1 + 0.25f * Mathf.Sin(age * 8f);
                var m = GUI.matrix;
                GUIUtility.RotateAroundPivot(45, pos);
                RoundBox(new Rect(pos.x - 9 * pulse, pos.y - 9 * pulse, 18 * pulse, 18 * pulse), c);
                RoundBox(new Rect(pos.x - 4, pos.y - 4, 8, 8), new Color(1, 1, 1, a));
                GUI.matrix = m;
                float dist = Vector3.Distance(_cam.transform.position, world);
                ShadowLabel(new Rect(pos.x - 80, pos.y + 12, 160, 18), $"{NameOf(p.Owner)} · {dist:0} m", Style(b, 12, new Color(1, 1, 1, a), TextAnchor.MiddleCenter, true));
            }
        }

        /// <summary>팀 상태 (오른쪽 위): 동료마다 이름·체력·산소·상태</summary>
        private void DrawTeamPanel(GUIStyle b)
        {
            if (_players.Count <= 1) return;
            float w = 230, x = Screen.width - w - 16, y = 52;
            foreach (var kv in _players)
            {
                if (kv.Key == _localId) continue;
                var st = _crew.TryGetValue(kv.Key, out var cs) ? cs : null;
                _avatars.TryGetValue(kv.Key, out var a);
                var r = new Rect(x, y, w, 46);
                RoundBox(r, new Color(0.03f, 0.05f, 0.08f, 0.6f));
                RoundBox(new Rect(r.x, r.y, 5, r.height), CrewColor(kv.Key));
                string state = st != null && st.Down ? Loc.T("DOWN — revive!")
                             : a.Seated ? (kv.Key == _helmId ? Loc.T("at the helm") : Loc.T("inside"))
                             : a.Floating ? (_pulled.Contains(kv.Key) ? Loc.T("being hauled in") : Loc.T("on a lifeline"))
                             : Loc.T("on deck");
                bool alarm = st != null && (st.Down || st.Health < 0.3 || st.SuitO2 < PlayerState.SuitO2Capacity * 0.2);
                ShadowLabel(new Rect(r.x + 14, r.y + 3, w - 20, 20), kv.Value, Style(b, 13, HudText, TextAnchor.MiddleLeft, true));
                ShadowLabel(new Rect(r.x + 14, r.y + 3, w - 24, 20), state, Style(b, 11, alarm ? HudBad : HudDim, TextAnchor.MiddleRight));
                if (st != null)
                {
                    float bw = (w - 34) * 0.5f;
                    MiniBar(new Rect(r.x + 14, r.y + 28, bw, 7), (float)st.Health, new Color(0.35f, 0.9f, 0.4f));
                    MiniBar(new Rect(r.x + 20 + bw, r.y + 28, bw, 7), (float)(st.SuitO2 / PlayerState.SuitO2Capacity), new Color(0.55f, 0.92f, 1f));
                }
                y += 52;
            }
        }

        private void MiniBar(Rect r, float v, Color c)
        {
            RoundBox(r, new Color(1, 1, 1, 0.12f));
            if (v > 0.01f) RoundBox(new Rect(r.x, r.y, r.width * Mathf.Clamp01(v), r.height), v < 0.25f ? HudBad : c);
        }
    }
}
