using System;
using System.Collections.Generic;
using System.IO;
using ProperTime.Audio;
using ProperTime.Game;
using ProperTime.Player;
using ProperTime.Ship;
using ProperTime.Universe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProperTime.Demo
{
    /// <summary>
    /// 승무원 개인 생존(체력·포만감·수분·우주복 산소), 인벤토리, 망치로 직접 놓는 건설.
    /// 모든 판정은 호스트가 한다: 참가자의 행동은 명령으로 보내고 결과는 스냅샷으로 받는다.
    /// </summary>
    public partial class SolarSystemDemo
    {
        [Header("Build")]
        public Material ghostMaterial;      // ProperTime/Ghost

        /// <summary>지금 지을 수 있는 (연구가 끝난) 모듈 목록</summary>
        private List<ModuleType> Buildables
        {
            get
            {
                var list = new List<ModuleType>();
                foreach (ModuleType t in Enum.GetValues(typeof(ModuleType)))
                    if (Tech.ModuleUnlocked(t, _unlocked)) list.Add(t);
                return list;
            }
        }

        private ModuleType SelectedBuildable
        {
            get { var b = Buildables; _buildChoice = (_buildChoice % b.Count + b.Count) % b.Count; return b[_buildChoice]; }
        }

        /// <summary>모자란 재료를 글로 (예: "금속 판 2/4, 전선 0/2")</summary>
        private string MissingText((Resource res, double amount)[] cost)
        {
            var parts = new List<string>();
            foreach (var (res, amount) in cost)
            {
                double have = Stock.Have(res, Me, _res);
                if (have < amount - 1e-9) parts.Add($"{Loc.T(ItemInfo.Of(res).Name)} {Math.Floor(have)}/{amount}");
            }
            return parts.Count == 0 ? "" : Loc.T("missing") + ": " + string.Join(", ", parts);
        }

        private string CostText((Resource res, double amount)[] cost)
        {
            var parts = new List<string>();
            foreach (var (res, amount) in cost) parts.Add($"{Loc.T(ItemInfo.Of(res).Name)} {ItemInfo.Format(res, amount)}");
            return string.Join(" · ", parts);
        }
        private const float BuildReach = 9f;
        public static readonly Vector3 HabitatDoor = new Vector3(0, ShipLayout.DeckTop, -2.9f);

        private readonly Dictionary<int, PlayerState> _crew = new Dictionary<int, PlayerState>();   // 접속 중인 사람
        private readonly Dictionary<string, PlayerState> _savedCrew = new Dictionary<string, PlayerState>(); // 나간 사람(이름별)
        private int _hookerId;
        private int _hotbar;                 // 0 = 망치
        private int _buildChoice;            // Buildables 번호
        private bool _storageOpen;
        private bool _wasDown;
        private Mesh _cubeMesh;
        private Material _ghostOk, _ghostBad;
        private (bool valid, int2 cell, bool can, string why) _aim;

        private PlayerState Me => StateOf(_localId);

        private PlayerState StateOf(int id)
        {
            if (!_crew.TryGetValue(id, out var s))
            {
                s = new PlayerState { Name = NameOf(id) };
                _crew[id] = s;
            }
            return s;
        }

        /// <summary>호스트: 사람이 들어오면 예전 상태(같은 이름)를 돌려주거나 새로 만든다</summary>
        private void CrewJoined(int id, string name)
        {
            if (_savedCrew.TryGetValue(name, out var old)) { _crew[id] = old; _savedCrew.Remove(name); }
            else _crew[id] = new PlayerState { Name = name };
            _crew[id].Name = name;
        }

        private void CrewLeft(int id)
        {
            if (_crew.TryGetValue(id, out var s)) { _savedCrew[s.Name] = s; _crew.Remove(id); }
        }

        // ================= 호스트: 매 스텝 =================

        private bool IsInside(int id) => _avatars.TryGetValue(id, out var a) && (a.Seated || a.Inside);

        private bool BreathableHere()
        {
            if (_landedOn == null || _landedOn.AtmosphereDensity < 0.5) return false;
            if (_landedOn.Name == "Earth") return true;
            return _landedOn.Metadata is PlanetData p && p.InHabitableZone && p.RetainsNitrogen;
        }

        /// <summary>승무원 개인 생존 진행 (호스트). 거주 모듈 공기를 쓰는 인원도 여기서 정한다</summary>
        private void CrewStep(double dt)
        {
            bool resting = _cruise != null || WarpLevels[_warpIndex] > 10; // 고배속·항해: 모두 거주 모듈 안에서 쉰다
            int cabin = 0;
            foreach (var kv in _players) if (resting || IsInside(kv.Key)) cabin++;
            _res.CabinCrew = cabin;
            _res.Crew = Math.Max(1, _players.Count);

            bool breathable = BreathableHere();
            foreach (var kv in _players)
            {
                var st = StateOf(kv.Key);
                if (resting && !st.Down) st.EatFromStores(_res);
                var c = new PlayerState.Conditions
                {
                    InsidePressurized = resting || IsInside(kv.Key),
                    CabinAirOut = _res.CabinAirOut,
                    BreathableOutside = breathable,
                    Cryosleep = _cruise != null,
                    Pace = _settings.Pace,
                };
                if (st.Tick(dt, c))
                {
                    // 동료가 있으면 살려 줄 시간을 넉넉히
                    st.DownTimer = _players.Count > 1 ? 30 : PlayerState.RespawnSeconds;
                    ShowMessage(_players.Count > 1 ? "{0} passed out — get to them and hold E!" : "{0} passed out!", kv.Value);
                }
                // 쓰러진 사람: 시간이 지나고 거주 모듈에 공기가 있으면 깨어난다
                if (st.Down && st.DownTimer <= 0 && _res.Amount[Resource.Oxygen] > 0.05)
                {
                    st.Respawn();
                    ShowMessage("{0} woke up in the habitat", kv.Value);
                }
            }

            // 전원 쓰러졌고 깨어날 공기도 없으면 끝
            bool allDown = _players.Count > 0;
            foreach (var kv in _players) allDown &= StateOf(kv.Key).Down;
            if (allDown && _res.Amount[Resource.Oxygen] <= 0.05 && !_gameOver)
            {
                _gameOver = true;
                _deathCause = Loc.T("Everyone is down and the habitat has no air");
                _warpIndex = 0;
                _throttle = 0;
            }
        }

        /// <summary>착륙 충격: 모든 승무원이 다친다. 아주 세면 뗏목이 부서진다</summary>
        private void CrashDamage(double damage, string bodyName, double speed)
        {
            foreach (var kv in _players)
            {
                var st = StateOf(kv.Key);
                if (st.Down) continue;
                st.Health = Math.Max(0, st.Health - damage);
                if (st.Health <= 0) st.DownTimer = PlayerState.RespawnSeconds;
            }
            if (speed > 60 && !IsClient)
            {
                _gameOver = true;
                _deathCause = Loc.F("Crashed into {0} at {1} m/s", bodyName, speed.ToString("N0"));
            }
        }

        /// <summary>갈고리로 건진 잔해 → 던진 사람의 인벤토리 (넘치면 배 저장고)</summary>
        private void DistributeHook()
        {
            _hookerId = _debris.HookOwner;
            DistributeContents(_hookerId, _debris.LastHookedLabel, _debris.LastHookedContents);
        }

        /// <summary>건진 것 → 그 사람의 가방 (넘치면 배 저장고)</summary>
        private void DistributeContents(int owner, string label, (Resource res, double kg)[] contents)
        {
            var st = StateOf(owner);
            var parts = new List<string>();
            bool overflow = false;
            foreach (var (res, kg) in contents)
            {
                double got = st.Down ? 0 : st.Add(res, kg);
                if (got < kg - 1e-6) { _res.Add(res, kg - got); overflow = true; }
                parts.Add($"{Loc.T(ItemInfo.Of(res).Name)} {ItemInfo.Format(res, kg)}");
            }
            ShowMessage("{0} hooked {1}: {2}", NameOf(owner), label, string.Join(", ", parts));
            if (overflow) NotifyPlayer(owner, "Inventory full — the rest went to ship storage");
        }

        // ================= 명령 처리 (호스트) =================

        private bool NearDoor(int id) =>
            (_avatars.TryGetValue(id, out var a) && (a.Seated || Vector3.Distance(a.Feet, HabitatDoor) < 2.5f));

        private void CrewCommand(Command c, int from)
        {
            var st = StateOf(from);
            if (st.Down) return;
            switch (c.Type)
            {
                case Cmd.UseItem:
                    st.Use(c.I0);
                    break;
                case Cmd.Refill:
                    if (!NearDoor(from)) return;
                    double need = PlayerState.SuitO2Capacity - st.SuitO2;
                    st.SuitO2 += -_res.Add(Resource.Oxygen, -need);
                    break;
                case Cmd.Deposit:
                    if (!NearStorage(from)) { NotifyPlayer(from, "Go to the habitat door or a crate to use storage"); return; }
                    for (int i = 1; i < PlayerState.SlotCount; i++)
                    {
                        var s = st.Slots[i];
                        if (!s.Used) continue;
                        double put = _res.Add(s.Item, s.Kg);
                        st.Remove(s.Item, put);
                    }
                    break;
                case Cmd.Take:
                {
                    if (!NearStorage(from)) { NotifyPlayer(from, "Go to the habitat door or a crate to use storage"); return; }
                    var r = (Resource)c.I0;
                    double want = Math.Min(c.D, _res.Amount[r]);
                    double got = st.Add(r, want);
                    _res.Add(r, -got);
                    break;
                }
                case Cmd.Place:
                {
                    var type = (ModuleType)c.I0;
                    var cell = new int2(c.V.x, c.V.y);
                    if (!Tech.ModuleUnlocked(type, _unlocked)) { NotifyPlayer(from, "Can't build {0}: {1}", ModuleSpec.All[type].Name, Loc.T("not researched")); return; }
                    if (!_res.CanPlace(type, cell, out string why)) { NotifyPlayer(from, "Can't build {0}: {1}", ModuleSpec.All[type].Name, why); return; }
                    if (!Stock.Pay(ModuleSpec.All[type].Costs, st, _res)) { NotifyPlayer(from, "Can't build {0}: {1}", ModuleSpec.All[type].Name, Loc.T("missing materials")); return; }
                    _res.PlaceAt(type, cell);
                    ShowMessage("{0} built a {1}", NameOf(from), ModuleSpec.All[type].Name);
                    break;
                }
                case Cmd.Demolish:
                {
                    var refund = _res.Demolish(new int2(c.V.x, c.V.y), out string what);
                    if (refund == null) { NotifyPlayer(from, "Nothing to take down here"); return; }
                    foreach (var (res, amount) in refund) Stock.Give(res, amount, st, _res);
                    NotifyPlayer(from, "Took down the {0} (half the materials back)", what);
                    break;
                }
            }
        }

        // ================= 이 PC: 입력 =================

        /// <summary>걷는 중 입력: 단축 칸(1–8), 망치(왼쪽 짓기·오른쪽 철거·휠 종류), 물건 쓰기, 저장고(Tab)</summary>
        private void HotbarInput(Keyboard kb, Mouse mouse)
        {
            if (Me.Down) return;
            var keys = new[] { kb.digit1Key, kb.digit2Key, kb.digit3Key, kb.digit4Key, kb.digit5Key, kb.digit6Key, kb.digit7Key, kb.digit8Key };
            for (int i = 0; i < keys.Length; i++) if (keys[i].wasPressedThisFrame) _hotbar = i;
            if (kb.tabKey.wasPressedThisFrame) _storageOpen = !_storageOpen;
            if (_storageOpen || mouse == null || !FirstPerson) { _aim.valid = false; return; }
            if (DroneInput(mouse)) { _aim.valid = false; return; } // 드론을 조준하면 때리기가 먼저

            if (_hotbar == 0)
            {
                float scroll = mouse.scroll.ReadValue().y;
                int nb = Buildables.Count;
                if (scroll > 0.01f) _buildChoice = (_buildChoice + 1) % nb;
                if (scroll < -0.01f) _buildChoice = (_buildChoice - 1 + nb) % nb;
                UpdateAim();
                if (mouse.leftButton.wasPressedThisFrame && _aim.valid)
                {
                    bool broken = _res.Broken.Contains(_aim.cell);
                    Issue(new Command { Type = broken ? Cmd.Repair : Cmd.Place, I0 = (int)SelectedBuildable, V = new int3(_aim.cell.x, _aim.cell.y, 0) });
                    Sfx(broken ? SoundId.Repair : SoundId.Click);
                }
                if (mouse.rightButton.wasPressedThisFrame && _aim.valid)
                {
                    Issue(new Command { Type = Cmd.Demolish, V = new int3(_aim.cell.x, _aim.cell.y, 0) });
                    Sfx(SoundId.Demolish);
                }
            }
            else
            {
                _aim.valid = false;
                if (mouse.leftButton.wasPressedThisFrame && Me.Slots[_hotbar].Used) Issue(new Command { Type = Cmd.UseItem, I0 = _hotbar });
            }
        }

        /// <summary>시선이 갑판 높이 평면과 만나는 칸 (우주선 기준 좌표)</summary>
        private void UpdateAim()
        {
            Vector3 eye = _walker.Eye;
            Vector3 dir = Quaternion.Euler(_walker.Pitch, _walker.Yaw, 0) * Vector3.forward;
            _aim = default;
            if (dir.y > -0.02f) return;
            float t = (ShipLayout.DeckTop - eye.y) / dir.y;
            if (t > BuildReach) return;
            Vector3 hit = eye + dir * t;
            var cell = new int2(Mathf.FloorToInt(hit.x / ShipModel.CellSize), Mathf.FloorToInt(hit.z / ShipModel.CellSize));
            var type = SelectedBuildable;
            bool can = _res.CanPlace(type, cell, out string why);
            if (can && !Stock.CanPay(ModuleSpec.All[type].Costs, Me, _res))
            {
                can = false;
                why = MissingText(ModuleSpec.All[type].Costs);
            }
            _aim = (true, cell, can, why);
        }

        /// <summary>쓰러졌다 깨어나면 거주 모듈 문 앞에서 시작</summary>
        private void CheckRevive()
        {
            bool down = Me.Down;
            // 시간이 다 돼 거주 모듈에서 깨어났을 때만 옮긴다 (동료가 살려 주면 그 자리에서 일어난다)
            if (_wasDown && !down && Me.Health >= PlayerState.RespawnHealth - 1e-6)
            {
                _seated = false;
                _walker.Position = RespawnSpot();
                _walker.Velocity = Vector3.zero;
                _walker.Grounded = true;
                _walker.OnGround = false;
                _walker.Yaw = 180;
            }
            if (down && _seated) _seated = false;
            _wasDown = down;
        }

        // ================= 화면 =================

        /// <summary>건설 미리보기 (망치를 들고 갑판을 볼 때)</summary>
        private void DrawGhost()
        {
            if (!FirstPerson || _hotbar != 0 || !_aim.valid || _storageOpen) return;
            if (_cubeMesh == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _cubeMesh = go.GetComponent<MeshFilter>().sharedMesh;
                Destroy(go);
                var baseMat = ghostMaterial != null ? ghostMaterial : new Material(Shader.Find("ProperTime/Ghost"));
                _ghostOk = new Material(baseMat); _ghostOk.SetColor("_Color", new Color(0.3f, 1f, 0.45f, 0.35f));
                _ghostBad = new Material(baseMat); _ghostBad.SetColor("_Color", new Color(1f, 0.3f, 0.25f, 0.35f));
            }
            bool deck = SelectedBuildable == ModuleType.DeckPlate;
            Vector3 c = ShipModel.CellCenter(_aim.cell);
            // 갑판 판 미리보기는 기존 판보다 살짝 크고 높게 (같은 면이 겹쳐 깜빡이지 않도록)
            Vector3 size = deck ? new Vector3(2.46f, 0.36f, 2.46f) : new Vector3(2.2f, 1.8f, 2.2f);
            Vector3 center = deck ? c + new Vector3(0, 0.04f, 0) : c + new Vector3(0, 0.15f + size.y * 0.5f, 0);
            var m = _model.Root.localToWorldMatrix * Matrix4x4.TRS(center, Quaternion.identity, size);
            Graphics.RenderMesh(new RenderParams(_aim.can ? _ghostOk : _ghostBad), _cubeMesh, 0, m);
        }

        private static string ItemName(Resource r) => Loc.T(r.ToString());

        private static Color ItemColor(Resource r) { var it = ItemInfo.Of(r); return new Color(it.R, it.G, it.B); }

        // ================= 저장·동기화 =================

        private void WriteCrew(BinaryWriter w)
        {
            w.Write(_crew.Count);
            foreach (var kv in _crew) { w.Write(kv.Key); kv.Value.Write(w); kv.Value.WriteExtra(w); }
        }

        private void ReadCrew(BinaryReader r)
        {
            int n = r.ReadInt32();
            _crew.Clear();
            for (int i = 0; i < n; i++) { int id = r.ReadInt32(); var p = PlayerState.Read(r); p.ReadExtra(r); _crew[id] = p; }
        }

        /// <summary>저장 파일용: 접속 중인 사람 + 나갔던 사람 모두 이름으로</summary>
        private void CaptureCrew(WorldState s)
        {
            s.Crew.Clear();
            foreach (var kv in _savedCrew) s.Crew.Add(kv.Value.Clone());
            foreach (var kv in _crew) s.Crew.Add(kv.Value.Clone());
        }

        private void RestoreCrew(WorldState s)
        {
            _savedCrew.Clear();
            foreach (var p in s.Crew) _savedCrew[p.Name] = p;
        }
    }
}
