using System;
using System.Collections.Generic;
using System.IO;
using ProperTime.Game;
using ProperTime.Net;
using ProperTime.Physics;
using ProperTime.Player;
using ProperTime.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProperTime.Demo
{
    /// <summary>
    /// 1인칭: 갑판 위를 걸어 다니다 조종석에 앉으면(E) 우주선을 조종한다 (V로 일어난다).
    /// 다른 승무원의 위치는 20 Hz로 호스트에 보내고, 호스트는 스냅샷으로 모두에게 나눠 준다.
    /// </summary>
    public partial class SolarSystemDemo
    {
        private struct AvatarPose
        {
            public Vector3 Feet;
            public float Yaw;
            public bool Seated;
            public bool Inside;   // 조종석 또는 거주 모듈 안 (여압·방사선 차폐)
            public bool Floating; // 갑판을 떠나 생명줄에 매달려 있다
            public Vector3 Anchor; // 생명줄 고리 (우주선 기준)
        }

        private const float AvatarInterval = 0.05f;

        private readonly DeckWalker _walker = new DeckWalker();
        private bool _seated;
        private bool _outsideView;
        private ShipLayout _layout;
        private int _layoutHash = int.MinValue;
        private bool _layoutLanded;
        private float _avatarTimer;
        private readonly Dictionary<int, AvatarPose> _avatars = new Dictionary<int, AvatarPose>();
        private readonly List<(Vector3, float, bool)> _poseBuffer = new List<(Vector3, float, bool)>();
        private double3 _thrustTotal; // 이번 프레임 우주선에 걸린 비중력 가속도 (추력) [m/s², 물리 좌표]

        private bool FirstPerson => !_seated && !_outsideView && !_map.IsOpen;

        private ShipLayout Layout
        {
            get
            {
                bool landed = _landedOn != null;
                int h = _res.ContentHash;
                if (_layout == null || h != _layoutHash || landed != _layoutLanded)
                {
                    _layout = ShipLayout.From(_res, landed);
                    _layoutHash = h;
                    _layoutLanded = landed;
                }
                return _layout;
            }
        }

        /// <summary>
        /// 우주선 기준 겉보기 중력. 착륙 중이면 천체 중력(땅이 받쳐 준다),
        /// 아니면 자유낙하 중이라 추력의 반대 방향만 느낀다 (엔진을 끄면 무중력).
        /// </summary>
        private Vector3 ApparentGravityLocal()
        {
            double3 a = _landedOn != null
                ? GravityIntegrator.Acceleration(_shipPos, _time, _system.Bodies)
                : -_thrustTotal;
            if (math.lengthsq(a) < 1e-12) return Vector3.zero;
            return Quaternion.Inverse(_attitude.Rotation) * WorldSpace.ToUnity(a);
        }

        private void UpdateWalker(Keyboard kb, Mouse mouse)
        {
            if (kb == null) return;
            if (kb.cKey.wasPressedThisFrame) _outsideView = !_outsideView;

            // 시점 (커서 잠금 상태에서 마우스로)
            if (mouse != null && !_outsideView && !_storageOpen)
            {
                Vector2 d = mouse.delta.ReadValue() * (0.12f * _settings.MouseSensitivity);
                _walker.Yaw += d.x;
                _walker.Pitch = Mathf.Clamp(_walker.Pitch + (_settings.InvertY ? d.y : -d.y), -85f, 85f);
            }

            Vector2 move = Vector2.zero;
            if (!_outsideView)
            {
                if (kb.wKey.isPressed) move.y += 1;
                if (kb.sKey.isPressed) move.y -= 1;
                if (kb.dKey.isPressed) move.x += 1;
                if (kb.aKey.isPressed) move.x -= 1;
            }
            bool jump = !_outsideView && kb.spaceKey.wasPressedThisFrame && !_walker.Floating;
            bool run = kb.leftShiftKey.isPressed;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            bool wasGrounded = _walker.Grounded;
            Vector3 before = _walker.Position;
            _walker.Step(dt, move, jump, run, ApparentGravityLocal(), Layout);
            if (wasGrounded && !_walker.Grounded && !_walker.OnGround)
                Debug.Log($"[ProperTime] Walker left the deck: {before} -> {_walker.Position}, g={ApparentGravityLocal()}, jump={jump}");
            CoopWalkerInput(kb, dt);

            if (kb.eKey.wasPressedThisFrame && _coopTarget < 0)
            {
                if (NearHabitatDoor())
                {
                    _storageOpen = true;
                    Issue(new Command { Type = Cmd.Refill });
                }
                else if (_walker.NearCockpit())
                {
                    _seated = true;
                    _outsideView = false;
                    if (!IsLocalPilot) Issue(new Command { Type = Cmd.TakeHelm });
                }
                else if (_walker.NearLadder()) _walker.ClimbToDeck();
            }
        }

        /// <summary>처음 나타나는 자리: 플레이어마다 다른 갑판 가장자리, 뗏목 중심(조종석)을 바라본다</summary>
        private void SpawnWalker(int id)
        {
            Vector3[] spots = { new Vector3(-2.6f, 0, 4.2f), new Vector3(-3.6f, 0, 3.0f), new Vector3(3.6f, 0, 3.8f),
                                new Vector3(-3.8f, 0, -3.8f), new Vector3(3.8f, 0, -3.8f), new Vector3(0, 0, -4.4f) };
            var p = spots[Math.Abs(id) % spots.Length];
            _walker.Position = new Vector3(p.x, ShipLayout.DeckTop, p.z);
            _walker.Velocity = Vector3.zero;
            _walker.Grounded = true;
            _walker.OnGround = false;
            _walker.Yaw = Mathf.Atan2(-p.x, -p.z) * Mathf.Rad2Deg;
            _walker.Pitch = 12f;
        }

        private bool NearHabitatDoor() => !_walker.OnGround && Vector3.Distance(_walker.Position, HabitatDoor) < 2.0f;

        private void StandUp()
        {
            _seated = false;
            _walker.Position = ShipLayout.CockpitStand;
            _walker.Velocity = Vector3.zero;
            _walker.Grounded = true;
            _walker.OnGround = false;
            _walker.Yaw = 0;
        }

        /// <summary>조종석을 다른 사람이 가져가면 일어난다</summary>
        private void CheckSeat()
        {
            if (_seated && !IsLocalPilot) StandUp();
        }

        /// <summary>1인칭 카메라: 우주선 회전 × 캐릭터 시점</summary>
        private bool PlaceFirstPersonCamera()
        {
            if (!FirstPerson) return false;
            Vector3 eye = _attitude.Rotation * _walker.Eye;
            var rot = _attitude.Rotation * Quaternion.Euler(_walker.Pitch, _walker.Yaw, 0);
            _cam.transform.SetPositionAndRotation(eye, rot);
            _sky.position = eye;
            return true;
        }

        private void UpdateCursor()
        {
            bool lockIt = FirstPerson && _menu == Menu.None && !_buildMenu && !_storageOpen && !_gameOver && !_won && !Me.Down;
            Cursor.lockState = lockIt ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !lockIt;
        }

        // ---------------- 승무원 위치 동기화 ----------------

        private AvatarPose LocalPose() => new AvatarPose
        {
            Feet = _seated ? ShipLayout.CockpitSeat - new Vector3(0, 0.45f, 0) : _walker.Position,
            Yaw = _seated ? 0 : _walker.Yaw,
            Seated = _seated,
            Inside = _seated || (_storageOpen && NearHabitatDoor()),
            Floating = !_seated && _walker.Floating,
            Anchor = _walker.Anchor,
        };

        private void SendAvatar()
        {
            _avatars[_localId] = LocalPose();
            if (!IsClient) return;
            _avatarTimer -= Time.unscaledDeltaTime;
            if (_avatarTimer > 0) return;
            _avatarTimer = AvatarInterval;
            var p = LocalPose();
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms)) { WorldState.Write(w, p.Feet); w.Write(p.Yaw); w.Write(p.Seated); w.Write(p.Inside); w.Write(p.Floating); WorldState.Write(w, p.Anchor); }
            _net.SendToHost(MessageKind.Avatar, ms.ToArray());
        }

        private void ReceiveAvatar(int from, byte[] payload)
        {
            using var r = new BinaryReader(new MemoryStream(payload));
            _avatars[from] = new AvatarPose { Feet = WorldState.ReadVector3(r), Yaw = r.ReadSingle(), Seated = r.ReadBoolean(), Inside = r.ReadBoolean(), Floating = r.ReadBoolean(), Anchor = WorldState.ReadVector3(r) };
        }

        private void WriteAvatars(BinaryWriter w)
        {
            w.Write(_avatars.Count);
            foreach (var kv in _avatars) { w.Write(kv.Key); WorldState.Write(w, kv.Value.Feet); w.Write(kv.Value.Yaw); w.Write(kv.Value.Seated); w.Write(kv.Value.Inside); w.Write(kv.Value.Floating); WorldState.Write(w, kv.Value.Anchor); }
        }

        private void ReadAvatars(BinaryReader r)
        {
            int n = r.ReadInt32();
            var mine = _avatars.TryGetValue(_localId, out var me) ? me : LocalPose();
            _avatars.Clear();
            for (int i = 0; i < n; i++)
            {
                int id = r.ReadInt32();
                _avatars[id] = new AvatarPose { Feet = WorldState.ReadVector3(r), Yaw = r.ReadSingle(), Seated = r.ReadBoolean(), Inside = r.ReadBoolean(), Floating = r.ReadBoolean(), Anchor = WorldState.ReadVector3(r) };
            }
            _avatars[_localId] = mine; // 내 위치는 내 것이 가장 최신
        }

        /// <summary>승무원 모형 배치. 1인칭인 나 자신은 숨긴다 (외부 시점·조종 중이면 보인다)</summary>
        private void UpdateCrewModels()
        {
            _poseBuffer.Clear();
            foreach (var kv in _players)
            {
                if (!_avatars.TryGetValue(kv.Key, out var p)) p = new AvatarPose { Feet = new Vector3(0, ShipLayout.DeckTop, 4), Yaw = 0 };
                bool visible = kv.Key != _localId || !FirstPerson;
                _poseBuffer.Add((p.Feet, p.Yaw, visible));
            }
            _model.SetCrewPoses(_poseBuffer);
            int slot = 0;
            foreach (var kv in _players) _model.SetCrewLying(slot++, _crew.TryGetValue(kv.Key, out var cs) && cs.Down);
        }

        private void RemoveAvatar(int id) => _avatars.Remove(id);

        // ---------------- 걷기 HUD ----------------

        private void DrawWalkerHud(GUIStyle baseStyle)
        {
            var s = new GUIStyle(baseStyle) { fontSize = 15, alignment = TextAnchor.MiddleCenter };
            float cx = Screen.width * 0.5f;
            if (FirstPerson)
            {
                // 조준점
                GUI.Label(new Rect(cx - 10, Screen.height * 0.5f - 12, 20, 24), "+", new GUIStyle(s) { fontSize = 18 });
                string prompt = NearHabitatDoor() ? Loc.T("[E] Storage & refill suit")
                              : _walker.NearCockpit() ? Loc.T("[E] Sit at the helm") : _walker.NearLadder() ? Loc.T("[E] Climb the ladder") : "";
                if (prompt.Length > 0)
                {
                    var p = new GUIStyle(s) { fontSize = 18, fontStyle = FontStyle.Bold };
                    p.normal.textColor = new Color(1f, 0.9f, 0.5f);
                    GUI.Label(new Rect(0, Screen.height * 0.5f + 30, Screen.width, 26), prompt, p);
                }
            }
            if (_seated)
            {
                var p = new GUIStyle(s) { fontSize = 14 };
                p.normal.textColor = new Color(0.8f, 0.9f, 1f);
                GUI.Label(new Rect(0, Screen.height - 30, Screen.width, 22), Loc.T("[V] Stand up"), p);
                return;
            }
            float g = _walker.ApparentG / 9.80665f;
            string state = _walker.OnGround ? Loc.T("standing on the ground")
                         : !_walker.Grounded ? Loc.T("floating — the tether will pull you back")
                         : g < 0.05f ? Loc.T("magnetic boots holding you to the deck") : "";
            var st = new GUIStyle(s) { fontSize = 14, fontStyle = FontStyle.Bold };
            st.normal.textColor = new Color(0.85f, 0.93f, 1f);
            Panel(new Rect(cx - 330, Screen.height - 34, 660, 28), 0.55f);
            GUI.Label(new Rect(0, Screen.height - 33, Screen.width, 26),
                Loc.F("Apparent gravity {0} g", g.ToString("0.00")) + (state.Length > 0 ? "  ·  " + state : ""), st);
            if (_walker.Tethered)
            {
                var t = new GUIStyle(s) { fontSize = 16, fontStyle = FontStyle.Bold };
                t.normal.textColor = new Color(1f, 0.5f, 0.3f);
                GUI.Label(new Rect(0, Screen.height * 0.5f + 60, Screen.width, 24), Loc.T("Tether taut!"), t);
            }
        }
    }
}
