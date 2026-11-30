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
    /// 래프트식 핵심 고리: 갈고리 던지기 → 재료 → 제작·연구 → 건설, 그리고 뗏목을 갉아먹는 청소 드론.
    /// 판정은 모두 호스트. 참가자는 명령을 보내고 스냅샷으로 결과를 받는다.
    /// </summary>
    public partial class SolarSystemDemo
    {
        private readonly HashSet<string> _unlocked = new HashSet<string>();
        private readonly HashSet<string> _looted = new HashSet<string>();

        // ================= 갈고리 =================

        private float _hookCharge = -1;     // F를 누르고 있는 동안 0 → 1
        private Transform _rope, _hookHead;

        private void HookInput(Keyboard kb)
        {
            if (kb.fKey.wasPressedThisFrame && _debris.State == DebrisField.HookState.Idle) _hookCharge = 0;
            if (_hookCharge >= 0 && kb.fKey.isPressed) _hookCharge = Mathf.Min(1f, _hookCharge + Time.unscaledDeltaTime / 0.9f);
            if (_hookCharge >= 0 && kb.fKey.wasReleasedThisFrame)
            {
                Vector3 dir = _cam.transform.forward;
                double3 w = WorldSpace.FromUnity(dir);
                Issue(new Command { Type = Cmd.Hook, D = Math.Max(_hookCharge, 0.15f),
                                    V = new int3((int)(w.x * 10000), (int)(w.y * 10000), (int)(w.z * 10000)) });
                Sfx(SoundId.HookThrow);
                _hookCharge = -1;
            }
        }

        /// <summary>던지는 손의 위치 (우주선 기준)</summary>
        private Vector3 HandLocal(int id)
        {
            if (_avatars.TryGetValue(id, out var a))
                return a.Seated ? ShipLayout.CockpitSeat + new Vector3(0, 0.6f, 0.6f) : a.Feet + new Vector3(0, 1.35f, 0);
            return ShipLayout.CockpitStand + new Vector3(0, 1.35f, 0);
        }

        private void HookCommand(Command c, int from)
        {
            if (_debris.State != DebrisField.HookState.Idle) return;
            var st = StateOf(from);
            double3 dir = new double3(c.V.x, c.V.y, c.V.z) / 10000.0;
            double3 hand = _shipPos + WorldSpace.FromUnity(_model.Root.rotation * HandLocal(from));
            _debris.Throw(hand, dir, c.D, _shipPos, _shipVel, st.Has(Resource.TitaniumHook), from);
        }

        private void RenderHook(double3 focus)
        {
            if (_rope == null)
            {
                _rope = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
                Destroy(_rope.GetComponent<Collider>());
                _rope.GetComponent<MeshRenderer>().sharedMaterial = new Material(shipMaterial) { color = new Color(0.9f, 0.85f, 0.7f) };
                _hookHead = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
                Destroy(_hookHead.GetComponent<Collider>());
                _hookHead.GetComponent<MeshRenderer>().sharedMaterial = new Material(shipMaterial) { color = new Color(0.75f, 0.78f, 0.82f) };
                _hookHead.localScale = Vector3.one * 0.35f;
            }
            bool on = _debris.State != DebrisField.HookState.Idle;
            _rope.gameObject.SetActive(on);
            _hookHead.gameObject.SetActive(on);
            if (!on) return;
            Vector3 a = _debris.HookOwner == _localId && FirstPerson
                ? _cam.transform.position + _cam.transform.right * 0.25f - _cam.transform.up * 0.3f
                : _model.Root.TransformPoint(HandLocal(_debris.HookOwner));
            Vector3 b = WorldSpace.ToUnity(_debris.HookPos - focus);
            Vector3 d = b - a;
            _rope.position = (a + b) * 0.5f;
            _rope.rotation = Quaternion.FromToRotation(Vector3.up, d);
            _rope.localScale = new Vector3(0.04f, d.magnitude * 0.5f, 0.04f);
            _hookHead.position = b;
        }

        private void DrawHookCharge(GUIStyle b)
        {
            if (_hookCharge < 0) return;
            float w = 160, x = (Screen.width - w) * 0.5f, y = Screen.height * 0.5f + 22;
            RoundBox(new Rect(x, y, w, 8), new Color(0, 0, 0, 0.5f));
            RoundBox(new Rect(x, y, w * _hookCharge, 8), Color.Lerp(new Color(0.5f, 0.9f, 1f), HudAccent, _hookCharge));
        }

        // ================= 청소 드론 (래프트의 상어) =================

        private enum Drone : byte { None, Approach, Cutting, Fleeing }
        private Drone _drone;
        private Vector3 _dronePos, _droneVelLocal;
        private int2 _droneCell;
        private float _droneHp, _droneTimer, _droneFlash;
        private double _nextDrone = -1;
        private Transform _droneModel, _droneSpark;
        private float _hitCooldown;
        public const float DroneMaxHp = 100, DroneCutSeconds = 25, DroneReach = 5f;

        private static readonly int2[] Dirs4 = { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) };

        private bool PickDroneTarget(out int2 cell, out Vector3 outward)
        {
            var edges = new List<(int2 c, int2 d)>();
            foreach (var c in _res.DeckCells)
                foreach (var d in Dirs4)
                    if (!_res.DeckCells.Contains(c + d)) edges.Add((c, d));
            cell = default; outward = Vector3.forward;
            if (edges.Count == 0) return false;
            // 기본 갑판이 아닌 판(직접 지은 것)을 먼저 노린다
            var built = edges.FindAll(e => !ShipSystems.IsBaseCell(e.c));
            var list = built.Count > 0 && _hazardRng.NextDouble() < 0.75 ? built : edges;
            var pick = list[_hazardRng.RangeInt(0, list.Count)];
            cell = pick.c;
            outward = new Vector3(pick.d.x, 0, pick.d.y);
            return true;
        }

        private Vector3 DroneHover(int2 cell)
        {
            Vector3 outward = Vector3.zero;
            foreach (var d in Dirs4) if (!_res.DeckCells.Contains(cell + d)) { outward = new Vector3(d.x, 0, d.y); break; }
            return ShipModel.CellCenter(cell) + outward * 1.7f + new Vector3(0, 0.9f, 0);
        }

        /// <summary>호스트: 드론 진행 (실제 시간 기준)</summary>
        private void DroneStep(float dt)
        {
            bool inSpace = _landedOn == null && _cruise == null && WarpLevels[_warpIndex] <= 10;
            if (_nextDrone < 0) _nextDrone = 180 + NextInterval(4); // 처음 3분은 조용히
            switch (_drone)
            {
                case Drone.None:
                    if (!inSpace || _gameOver || _won) return;
                    _nextDrone -= dt;
                    if (_nextDrone > 0) return;
                    _nextDrone = NextInterval(4);
                    if (!PickDroneTarget(out _droneCell, out var outward)) return;
                    _dronePos = ShipModel.CellCenter(_droneCell) + outward * 45 + new Vector3(0, 8, 0);
                    _droneHp = DroneMaxHp;
                    _drone = Drone.Approach;
                    ShowMessage("A scavenger drone is coming for the raft! Hit it with the hammer");
                    break;
                case Drone.Approach:
                {
                    Vector3 target = DroneHover(_droneCell);
                    Vector3 to = target - _dronePos;
                    _droneVelLocal = to.normalized * Mathf.Min(6f, to.magnitude * 2f);
                    _dronePos += _droneVelLocal * dt;
                    if (to.magnitude < 0.3f) { _drone = Drone.Cutting; _droneTimer = DroneCutSeconds; }
                    if (!inSpace) _drone = Drone.Fleeing;
                    break;
                }
                case Drone.Cutting:
                    _droneTimer -= dt;
                    _dronePos = DroneHover(_droneCell) + new Vector3(0, Mathf.Sin(Time.time * 7f) * 0.05f, 0);
                    if (!inSpace) { _drone = Drone.Fleeing; break; }
                    if (_droneTimer <= 0)
                    {
                        DroneBite(_droneCell);
                        // 다음 먹잇감으로
                        if (PickDroneTarget(out _droneCell, out _)) { _drone = Drone.Approach; }
                        else _drone = Drone.Fleeing;
                    }
                    break;
                case Drone.Fleeing:
                    _dronePos += (_dronePos.normalized + Vector3.up * 0.3f) * 10f * dt;
                    if (_dronePos.magnitude > 80) _drone = Drone.None;
                    break;
            }
        }

        /// <summary>드론이 자른다: 모듈이 있으면 고장 내고, 직접 지은 판이면 떼어 가고, 기본 갑판이면 금속을 훔친다</summary>
        private void DroneBite(int2 cell)
        {
            foreach (var m in _res.Modules)
                if (m.cell.Equals(cell))
                {
                    if (_res.Broken.Add(cell)) { _res.Version++; ShowMessage("The drone wrecked the {0}!", ModuleSpec.All[m.type].Name); }
                    return;
                }
            if (!ShipSystems.IsBaseCell(cell) && _res.Demolish(cell, out _) != null)
            {
                ShowMessage("The drone cut away a deck plate!");
                return;
            }
            double stolen = -_res.Add(Resource.Metal, -30);
            ShowMessage("The drone stole {0} kg of metal from the hull", stolen.ToString("0"));
        }

        private void HitDroneCommand(int from)
        {
            if (_drone != Drone.Approach && _drone != Drone.Cutting) return;
            if (!_avatars.TryGetValue(from, out var a) || Vector3.Distance(a.Feet + Vector3.up * 1.2f, _dronePos) > DroneReach + 1) return;
            var st = StateOf(from);
            float dmg = st.Has(Resource.StunBaton) ? 50 : 20;
            _droneHp -= dmg;
            _droneFlash = 1;
            // 맞으면 잠깐 밀려난다 (자르기 시간이 조금 늘어난다)
            if (_drone == Drone.Cutting) _droneTimer = Mathf.Min(DroneCutSeconds, _droneTimer + 4);
            if (_droneHp > 0) return;
            _drone = Drone.Fleeing;
            Stock.Give(Resource.Electronics, 2, st, _res);
            Stock.Give(Resource.Copper, 3, st, _res);
            Stock.Give(Resource.Metal, 15, st, _res);
            ShowMessage("{0} drove off the drone! (+scrap electronics, copper, metal)", NameOf(from));
        }

        /// <summary>참가자 쪽 입력: 드론을 조준하고 클릭하면 때린다</summary>
        private bool DroneAimed()
        {
            if (_drone != Drone.Approach && _drone != Drone.Cutting || _droneModel == null) return false;
            Vector3 to = _droneModel.position - _cam.transform.position;
            return to.magnitude < DroneReach && Vector3.Angle(_cam.transform.forward, to) < 14f;
        }

        private bool DroneInput(Mouse mouse)
        {
            _hitCooldown -= Time.deltaTime;
            if (!DroneAimed()) return false;
            if (mouse.leftButton.wasPressedThisFrame && _hitCooldown <= 0)
            {
                Issue(new Command { Type = Cmd.HitDrone });
                Sfx(SoundId.MeteorHit, 0.6f);
                _hitCooldown = 0.35f;
            }
            return true;
        }

        private void RenderDrone()
        {
            if (_droneModel == null)
            {
                var root = new GameObject("Scavenger Drone").transform;
                Material M(Color c, float s, float m, bool glow = false)
                {
                    var mat = new Material(shipMaterial) { color = c };
                    mat.SetFloat("_Smoothness", s); mat.SetFloat("_Metallic", m);
                    if (glow) { mat.EnableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", c * 3f); }
                    return mat;
                }
                var body = M(new Color(0.2f, 0.21f, 0.23f), 0.6f, 0.8f);
                var eye = M(new Color(1f, 0.15f, 0.1f), 0.9f, 0f, true);
                var yellow = M(new Color(0.95f, 0.7f, 0.1f), 0.4f, 0f);
                Transform P(PrimitiveType t, Vector3 p, Vector3 s, Material m, Quaternion? r = null)
                {
                    var go = GameObject.CreatePrimitive(t);
                    Destroy(go.GetComponent<Collider>());
                    go.GetComponent<MeshRenderer>().sharedMaterial = m;
                    go.transform.SetParent(root, false);
                    go.transform.localPosition = p; go.transform.localScale = s; go.transform.localRotation = r ?? Quaternion.identity;
                    return go.transform;
                }
                P(PrimitiveType.Sphere, Vector3.zero, new Vector3(0.9f, 0.6f, 0.9f), body);
                P(PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.95f, 0.05f, 0.95f), yellow);
                P(PrimitiveType.Sphere, new Vector3(0, 0.05f, 0.42f), Vector3.one * 0.22f, eye);
                for (int i = 0; i < 4; i++)
                {
                    var dir = Quaternion.Euler(0, 45 + i * 90, 0) * Vector3.forward;
                    P(PrimitiveType.Cube, dir * 0.6f, new Vector3(0.08f, 0.06f, 0.5f), body, Quaternion.LookRotation(dir));
                    P(PrimitiveType.Cylinder, dir * 0.85f + Vector3.up * 0.06f, new Vector3(0.45f, 0.01f, 0.45f), yellow);
                }
                P(PrimitiveType.Cube, new Vector3(0, -0.35f, 0.3f), new Vector3(0.08f, 0.5f, 0.08f), body, Quaternion.Euler(30, 0, 0));
                _droneSpark = P(PrimitiveType.Sphere, new Vector3(0, -0.6f, 0.45f), Vector3.one * 0.18f, M(new Color(1f, 0.8f, 0.4f), 0.9f, 0, true));
                root.SetParent(_model.Root, false);
                _droneModel = root;
            }
            bool on = _drone != Drone.None;
            _droneModel.gameObject.SetActive(on);
            if (!on) return;
            _droneModel.localPosition = Vector3.Lerp(_droneModel.localPosition, _dronePos, 0.5f);
            Vector3 look = _drone == Drone.Cutting ? ShipModel.CellCenter(_droneCell) - _dronePos : _droneVelLocal;
            look.y = 0;
            if (look.sqrMagnitude > 1e-4f) _droneModel.localRotation = Quaternion.Slerp(_droneModel.localRotation, Quaternion.LookRotation(look), 0.2f);
            _droneSpark.gameObject.SetActive(_drone == Drone.Cutting && Mathf.Repeat(Time.time * 13f, 1f) > 0.4f);
            float flash = _droneFlash;
            _droneModel.localScale = Vector3.one * (1f + 0.25f * flash);
            _droneFlash = Mathf.Max(0, _droneFlash - Time.deltaTime * 4f);
        }

        private string DroneBanner() => _drone switch
        {
            Drone.Approach => Loc.T("Scavenger drone approaching!"),
            Drone.Cutting => Loc.F("Drone cutting the deck — hit it! ({0} s)", Mathf.CeilToInt(_droneTimer)),
            _ => "",
        };

        private void DrawDroneHud(GUIStyle b)
        {
            if (_drone != Drone.Approach && _drone != Drone.Cutting || _droneModel == null) return;
            Vector3 sp = _cam.WorldToScreenPoint(_droneModel.position + _droneModel.up * 0.8f);
            if (sp.z <= 0) return;
            float x = sp.x, y = Screen.height - sp.y, w = 70;
            RoundBox(new Rect(x - w / 2, y - 6, w, 7), new Color(0, 0, 0, 0.6f));
            RoundBox(new Rect(x - w / 2, y - 6, w * Mathf.Clamp01(_droneHp / DroneMaxHp), 7), HudBad);
            if (DroneAimed()) Prompt(b, Loc.T("Click"), Loc.T("Hit the drone"), Screen.height * 0.5f + 34);
        }

        // ================= 제작·연구·가방 명령 (호스트) =================

        private bool NearStorage(int id)
        {
            if (!_avatars.TryGetValue(id, out var a)) return false;
            if (a.Seated || Vector3.Distance(a.Feet, HabitatDoor) < 2.5f) return true;
            foreach (var (cell, type) in _res.Modules)
                if (type == ModuleType.Crate && Vector3.Distance(a.Feet, ShipModel.CellCenter(cell)) < 2.8f) return true;
            return false;
        }

        private void RaftCommand(Command c, int from)
        {
            var st = StateOf(from);
            switch (c.Type)
            {
                case Cmd.Craft:
                {
                    if (c.I0 < 0 || c.I0 >= Recipe.All.Count) return;
                    var r = Recipe.All[c.I0];
                    int made = 0;
                    for (int i = 0; i < Math.Max(1, c.I1); i++)
                    {
                        if (!Stock.Craft(r, st, _res, _unlocked, out string why)) { if (made == 0) NotifyPlayer(from, "Can't craft: {0}", why); break; }
                        made++;
                    }
                    break;
                }
                case Cmd.Research:
                {
                    if (c.I0 < 0 || c.I0 >= Tech.All.Count) return;
                    var t = Tech.All[c.I0];
                    if (Stock.Research(t, st, _res, _unlocked, out string why)) ShowMessage("{0} researched {1}!", NameOf(from), t.Name);
                    else NotifyPlayer(from, "Can't research: {0}", why);
                    break;
                }
                case Cmd.MoveSlot:
                    st.Swap(c.I0, c.I1);
                    break;
                case Cmd.DepositSlot:
                {
                    if (!NearStorage(from)) { NotifyPlayer(from, "Go to the habitat door or a crate to use storage"); return; }
                    if (c.I0 <= 0 || c.I0 >= PlayerState.SlotCount || !st.Slots[c.I0].Used) return;
                    var s = st.Slots[c.I0];
                    double put = _res.Add(s.Item, s.Kg);
                    st.Slots[c.I0].Kg -= put;
                    if (st.Slots[c.I0].Kg <= 1e-9) st.Slots[c.I0] = default;
                    break;
                }
                case Cmd.HitDrone:
                    HitDroneCommand(from);
                    break;
            }
        }

        // ================= 동기화·저장 =================

        private void WriteRaft(BinaryWriter w)
        {
            w.Write(_unlocked.Count); foreach (var u in _unlocked) w.Write(u);
            w.Write(_looted.Count); foreach (var l in _looted) w.Write(l);
            w.Write((byte)_drone); WorldState.Write(w, _dronePos); w.Write(_droneHp); w.Write(_droneTimer);
            w.Write(_droneCell.x); w.Write(_droneCell.y); w.Write(_droneFlash);
        }

        private void ReadRaft(BinaryReader r)
        {
            _unlocked.Clear(); int n = r.ReadInt32(); for (int i = 0; i < n; i++) _unlocked.Add(r.ReadString());
            _looted.Clear(); n = r.ReadInt32(); for (int i = 0; i < n; i++) _looted.Add(r.ReadString());
            _drone = (Drone)r.ReadByte(); var p = WorldState.ReadVector3(r);
            _droneVelLocal = (p - _dronePos) * 10f; _dronePos = p;
            _droneHp = r.ReadSingle(); _droneTimer = r.ReadSingle();
            _droneCell = new int2(r.ReadInt32(), r.ReadInt32());
            float f = r.ReadSingle(); if (f > _droneFlash + 0.5f) Sfx(SoundId.MeteorHit, 0.6f); _droneFlash = Math.Max(_droneFlash, f);
        }

        private void CaptureRaft(WorldState s)
        {
            s.Unlocked.Clear(); s.Unlocked.AddRange(_unlocked);
            s.Looted.Clear(); s.Looted.AddRange(_looted);
        }

        private void RestoreRaft(WorldState s)
        {
            _unlocked.Clear(); foreach (var u in s.Unlocked) _unlocked.Add(u);
            _looted.Clear(); foreach (var l in s.Looted) _looted.Add(l);
            _drone = Drone.None;
        }

        /// <summary>시험용: 모든 연구, 재료 넉넉히, 갑판을 넓히고 작업대·장식 몇 개</summary>
        private void Sandbox()
        {
            foreach (var t in Tech.All) _unlocked.Add(t.Id);
            foreach (Resource r in Enum.GetValues(typeof(Resource)))
                if (ItemInfo.Of(r).Category == ItemCategory.Material || ItemInfo.Of(r).Category == ItemCategory.Part) _res.Add(r, 200);
            _res.Add(Resource.DataCore, 2);
            for (int x = -2; x <= 1; x++) _res.PlaceAt(ModuleType.DeckPlate, new int2(x, 2));
            _res.PlaceAt(ModuleType.CraftingBench, new int2(-2, -1));
            _res.PlaceAt(ModuleType.ResearchTable, new int2(1, 1));
            _res.PlaceAt(ModuleType.Lamp, new int2(1, 2));
            _res.PlaceAt(ModuleType.Bed, new int2(-2, -2));
            _res.PlaceAt(ModuleType.Crate, new int2(1, -2));
            _res.PlaceAt(ModuleType.PlantPot, new int2(-2, 2));
            _res.PlaceAt(ModuleType.Table, new int2(-1, 2));
            _res.PlaceAt(ModuleType.Chair, new int2(0, 2));
            var me = StateOf(_localId);
            me.Add(Resource.Plate, 12); me.Add(Resource.Wire, 6); me.Add(Resource.Food, 2); me.Add(Resource.Titanium, 8);
        }

        /// <summary>깨어나는 곳: 침대가 있으면 침대 옆, 없으면 거주 모듈 문 앞</summary>
        private Vector3 RespawnSpot()
        {
            foreach (var (cell, type) in _res.Modules)
                if (type == ModuleType.Bed && !_res.Broken.Contains(cell))
                    return ShipModel.CellCenter(cell) + new Vector3(0, ShipLayout.DeckTop, 1.0f);
            return HabitatDoor + new Vector3(0, 0, -0.5f);
        }
    }
}
