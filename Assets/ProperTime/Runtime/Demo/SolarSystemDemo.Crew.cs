using System;
using System.Collections.Generic;
using System.IO;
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

        private static readonly ModuleType[] Buildables =
        {
            ModuleType.DeckPlate, ModuleType.Solar, ModuleType.Battery, ModuleType.Recycler, ModuleType.Electrolyzer,
            ModuleType.Hydroponics, ModuleType.Tank, ModuleType.Reactor, ModuleType.AntimatterTrap,
        };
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

        private bool IsInside(int id) => _avatars.TryGetValue(id, out var a) && a.Seated;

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
                };
                if (st.Tick(dt, c)) ShowMessage("{0} passed out!", kv.Value);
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
            var st = StateOf(_hookerId);
            var parts = new List<string>();
            bool overflow = false;
            foreach (var (res, kg) in _debris.LastHookedContents)
            {
                double got = st.Down ? 0 : st.Add(res, kg);
                if (got < kg - 1e-6) { _res.Add(res, kg - got); overflow = true; }
                parts.Add(Loc.F("{0} kg {1}", kg.ToString("N0"), Loc.T(res.ToString())));
            }
            ShowMessage("{0} hooked {1}: {2}", NameOf(_hookerId), _debris.LastHookedLabel, string.Join(", ", parts));
            if (overflow) NotifyPlayer(_hookerId, "Inventory full — the rest went to ship storage");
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
                    if (!NearDoor(from)) { NotifyPlayer(from, "Go to the habitat door to use storage"); return; }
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
                    if (!NearDoor(from)) { NotifyPlayer(from, "Go to the habitat door to use storage"); return; }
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
                    if (!_res.CanPlace(type, cell, out string why)) { NotifyPlayer(from, "Can't build {0}: {1}", ModuleSpec.All[type].Name, why); return; }
                    double cost = ModuleSpec.All[type].MetalCost;
                    if (st.Count(Resource.Metal) + _res.Amount[Resource.Metal] < cost - 1e-6)
                    {
                        NotifyPlayer(from, "Can't build {0}: {1}", ModuleSpec.All[type].Name, Loc.F("needs {0} kg metal", cost.ToString("N0")));
                        return;
                    }
                    double fromPack = st.Remove(Resource.Metal, cost);
                    _res.Add(Resource.Metal, -(cost - fromPack));
                    _res.PlaceAt(type, cell);
                    ShowMessage("{0} built a {1}", NameOf(from), ModuleSpec.All[type].Name);
                    break;
                }
                case Cmd.Demolish:
                {
                    double refund = _res.Demolish(new int2(c.V.x, c.V.y), out string what);
                    if (refund < 0) { NotifyPlayer(from, "Nothing to take down here"); return; }
                    double back = st.Add(Resource.Metal, refund);
                    _res.Add(Resource.Metal, refund - back);
                    ShowMessage("{0} took down a {1} (+{2} kg metal)", NameOf(from), what, refund.ToString("N0"));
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
            if (_storageOpen || mouse == null) return;

            if (_hotbar == 0)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (scroll > 0.01f) _buildChoice = (_buildChoice + 1) % Buildables.Length;
                if (scroll < -0.01f) _buildChoice = (_buildChoice - 1 + Buildables.Length) % Buildables.Length;
                UpdateAim();
                if (mouse.leftButton.wasPressedThisFrame && _aim.valid)
                    Issue(new Command { Type = Cmd.Place, I0 = (int)Buildables[_buildChoice], V = new int3(_aim.cell.x, _aim.cell.y, 0) });
                if (mouse.rightButton.wasPressedThisFrame && _aim.valid)
                    Issue(new Command { Type = Cmd.Demolish, V = new int3(_aim.cell.x, _aim.cell.y, 0) });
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
            var type = Buildables[_buildChoice];
            bool can = _res.CanPlace(type, cell, out string why);
            double cost = ModuleSpec.All[type].MetalCost;
            if (can && Me.Count(Resource.Metal) + _res.Amount[Resource.Metal] < cost - 1e-6)
            {
                can = false;
                why = Loc.F("needs {0} kg metal", cost.ToString("N0"));
            }
            _aim = (true, cell, can, why);
        }

        /// <summary>쓰러졌다 깨어나면 거주 모듈 문 앞에서 시작</summary>
        private void CheckRevive()
        {
            bool down = Me.Down;
            if (_wasDown && !down)
            {
                _seated = false;
                _walker.Position = HabitatDoor + new Vector3(0, 0, -0.5f);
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
            bool deck = Buildables[_buildChoice] == ModuleType.DeckPlate;
            Vector3 c = ShipModel.CellCenter(_aim.cell);
            // 갑판 판 미리보기는 기존 판보다 살짝 크고 높게 (같은 면이 겹쳐 깜빡이지 않도록)
            Vector3 size = deck ? new Vector3(2.46f, 0.36f, 2.46f) : new Vector3(2.2f, 1.8f, 2.2f);
            Vector3 center = deck ? c + new Vector3(0, 0.04f, 0) : c + new Vector3(0, 0.15f + size.y * 0.5f, 0);
            var m = _model.Root.localToWorldMatrix * Matrix4x4.TRS(center, Quaternion.identity, size);
            Graphics.RenderMesh(new RenderParams(_aim.can ? _ghostOk : _ghostBad), _cubeMesh, 0, m);
        }

        private static string ItemName(Resource r) => Loc.T(r.ToString());

        private static Color ItemColor(Resource r) => r switch
        {
            Resource.Metal => new Color(0.7f, 0.7f, 0.72f), Resource.Water => new Color(0.35f, 0.6f, 1f),
            Resource.Food => new Color(0.95f, 0.72f, 0.3f), Resource.Oxygen => new Color(0.55f, 0.85f, 1f),
            _ => Color.white,
        };

        /// <summary>단축 칸 + 개인 상태 막대 (화면 아래)</summary>
        private void DrawCrewHud(GUIStyle baseStyle)
        {
            if (_seated) return;
            var me = Me;
            float slotW = 74, gap = 6, total = PlayerState.SlotCount * (slotW + gap) - gap;
            float x0 = (Screen.width - total) * 0.5f, y0 = Screen.height - 120;
            var small = new GUIStyle(baseStyle) { fontSize = 11, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            for (int i = 0; i < PlayerState.SlotCount; i++)
            {
                var r = new Rect(x0 + i * (slotW + gap), y0, slotW, 52);
                Panel(r, i == _hotbar ? 0.8f : 0.45f);
                if (i == _hotbar)
                {
                    var prev = GUI.color; GUI.color = new Color(1f, 0.85f, 0.4f, 0.9f);
                    GUI.DrawTexture(new Rect(r.x, r.yMax - 3, r.width, 3), Texture2D.whiteTexture);
                    GUI.color = prev;
                }
                GUI.Label(new Rect(r.x + 3, r.y + 1, 14, 14), (i + 1).ToString(), new GUIStyle(small) { alignment = TextAnchor.UpperLeft });
                string text;
                var s = new GUIStyle(small);
                if (i == 0) { text = Loc.T("Hammer"); s.normal.textColor = new Color(1f, 0.85f, 0.5f); }
                else if (me.Slots[i].Used)
                {
                    text = $"{ItemName(me.Slots[i].Item)}\n{me.Slots[i].Kg:0.##} kg";
                    s.normal.textColor = ItemColor(me.Slots[i].Item);
                }
                else text = "";
                GUI.Label(new Rect(r.x + 2, r.y + 8, r.width - 4, r.height - 8), text, s);
            }

            // 개인 상태
            float by = y0 - 26, bw = 150;
            void Bar(float bx, string label, double v, Color c)
            {
                Panel(new Rect(bx, by, bw, 20), 0.5f);
                var prev = GUI.color; GUI.color = c;
                GUI.DrawTexture(new Rect(bx + 2, by + 2, (float)((bw - 4) * Math.Max(0, Math.Min(1, v))), 16), Texture2D.whiteTexture);
                GUI.color = prev;
                GUI.Label(new Rect(bx, by, bw, 20), $"{Loc.T(label)} {v * 100:0}%", new GUIStyle(small) { fontSize = 12 });
            }
            float bx0 = (Screen.width - (4 * bw + 3 * 8)) * 0.5f;
            Bar(bx0, "Health", me.Health, me.Health > 0.4 ? new Color(0.3f, 0.75f, 0.35f) : new Color(0.85f, 0.25f, 0.2f));
            Bar(bx0 + (bw + 8), "Food", me.Food, new Color(0.8f, 0.6f, 0.25f));
            Bar(bx0 + 2 * (bw + 8), "Water", me.Water, new Color(0.25f, 0.5f, 0.9f));
            Bar(bx0 + 3 * (bw + 8), "Suit O2", me.SuitO2 / PlayerState.SuitO2Capacity, new Color(0.45f, 0.75f, 0.95f));

            // 망치: 고른 모듈·비용·판정
            if (_hotbar == 0 && FirstPerson)
            {
                var type = Buildables[_buildChoice];
                var spec = ModuleSpec.All[type];
                string line = Loc.F("Hammer: {0} ({1} kg metal) · wheel: change · LMB build · RMB take down", Loc.T(spec.Name), spec.MetalCost.ToString("N0"));
                if (_aim.valid && !_aim.can) line += "  —  " + _aim.why;
                var hs = new GUIStyle(baseStyle) { fontSize = 14, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                hs.normal.textColor = _aim.valid && !_aim.can ? new Color(1f, 0.55f, 0.45f) : new Color(1f, 0.9f, 0.6f);
                Panel(new Rect(Screen.width * 0.5f - 420, by - 30, 840, 24), 0.5f);
                GUI.Label(new Rect(0, by - 30, Screen.width, 24), line, hs);
            }
            else if (_hotbar > 0 && me.Slots[_hotbar].Used && FirstPerson)
            {
                var item = me.Slots[_hotbar].Item;
                string verb = item == Resource.Food ? "LMB eat" : item == Resource.Water ? "LMB drink" : item == Resource.Oxygen ? "LMB refill suit" : "";
                if (verb.Length > 0)
                {
                    var hs = new GUIStyle(baseStyle) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
                    GUI.Label(new Rect(0, by - 28, Screen.width, 22), Loc.T(verb), hs);
                }
            }

            if (me.LastWarning.Length > 0 && !me.Down)
            {
                var warn = new GUIStyle(baseStyle) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                warn.normal.textColor = new Color(1f, 0.4f, 0.3f);
                GUI.Label(new Rect(0, 128, Screen.width, 24), "!! " + Loc.T(me.LastWarning), warn);
            }

            if (me.Down)
            {
                Panel(new Rect(0, 0, Screen.width, Screen.height), 0.7f);
                var big = new GUIStyle(baseStyle) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                big.normal.textColor = new Color(1f, 0.45f, 0.35f);
                GUI.Label(new Rect(0, Screen.height * 0.4f, Screen.width, 40), Loc.T("You passed out"), big);
                string sub = me.DownTimer > 0 ? Loc.F("Waking up in the habitat in {0} s (your items are lost)", Math.Ceiling(me.DownTimer))
                                              : Loc.T("The habitat has no air — someone must bring oxygen");
                GUI.Label(new Rect(0, Screen.height * 0.4f + 46, Screen.width, 26), sub, new GUIStyle(baseStyle) { fontSize = 16, alignment = TextAnchor.MiddleCenter });
            }
        }

        /// <summary>인벤토리·배 저장고 (Tab, 또는 거주 모듈 문에서 E)</summary>
        private void DrawStorage(GUIStyle baseStyle)
        {
            if (!_storageOpen) return;
            var me = Me;
            bool near = _seated || Vector3.Distance(_walker.Position, HabitatDoor) < 2.5f;
            var box = new Rect(Screen.width * 0.5f - 330, Screen.height * 0.5f - 230, 660, 400);
            Panel(box, 0.88f);
            var title = new GUIStyle(baseStyle) { fontSize = 18, fontStyle = FontStyle.Bold };
            var label = new GUIStyle(baseStyle) { fontSize = 14 };
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 13 };
            GUI.Label(new Rect(box.x + 16, box.y + 10, 620, 26), Loc.T("INVENTORY & SHIP STORAGE  (Tab to close)"), title);
            if (!near)
            {
                var n = new GUIStyle(label); n.normal.textColor = new Color(1f, 0.7f, 0.4f);
                GUI.Label(new Rect(box.x + 16, box.y + 38, 620, 22), Loc.T("Go to the habitat door to use storage"), n);
            }

            float y = box.y + 66;
            GUI.Label(new Rect(box.x + 16, y, 300, 22), Loc.T("Your pack"), new GUIStyle(label) { fontStyle = FontStyle.Bold });
            GUI.Label(new Rect(box.x + 340, y, 300, 22), Loc.T("Ship storage"), new GUIStyle(label) { fontStyle = FontStyle.Bold });
            y += 26;
            float py = y;
            for (int i = 1; i < PlayerState.SlotCount; i++)
            {
                var s = me.Slots[i];
                string text = s.Used ? $"{i + 1}.  {ItemName(s.Item)}  {s.Kg:0.##} kg" : $"{i + 1}.  —";
                var ls = new GUIStyle(label); if (s.Used) ls.normal.textColor = ItemColor(s.Item);
                GUI.Label(new Rect(box.x + 16, py, 200, 22), text, ls);
                if (s.Used && (s.Item == Resource.Food || s.Item == Resource.Water || s.Item == Resource.Oxygen) &&
                    GUI.Button(new Rect(box.x + 220, py, 90, 22), Loc.T(s.Item == Resource.Food ? "Eat" : s.Item == Resource.Water ? "Drink" : "Breathe"), btn))
                    Issue(new Command { Type = Cmd.UseItem, I0 = i });
                py += 26;
            }
            GUI.enabled = near;
            if (GUI.Button(new Rect(box.x + 16, py + 8, 294, 32), Loc.T("Put everything in storage"), btn)) Issue(new Command { Type = Cmd.Deposit });

            float sy = y;
            var takes = new[] { (Resource.Food, 1.0), (Resource.Water, 2.5), (Resource.Oxygen, 0.5), (Resource.Metal, 100.0) };
            foreach (var (r, kg) in takes)
            {
                var ls = new GUIStyle(label); ls.normal.textColor = ItemColor(r);
                GUI.Label(new Rect(box.x + 340, sy, 180, 22), $"{ItemName(r)}  {_res.Amount[r]:N1} kg", ls);
                if (GUI.Button(new Rect(box.x + 530, sy, 110, 22), Loc.F("Take {0} kg", kg.ToString("0.#")), btn))
                    Issue(new Command { Type = Cmd.Take, I0 = (int)r, D = kg });
                sy += 30;
            }
            if (GUI.Button(new Rect(box.x + 340, sy + 8, 300, 32), Loc.T("Refill suit oxygen"), btn)) Issue(new Command { Type = Cmd.Refill });
            GUI.enabled = true;

            var help = new GUIStyle(label) { fontSize = 12, wordWrap = true };
            help.normal.textColor = new Color(0.7f, 0.75f, 0.82f);
            GUI.Label(new Rect(box.x + 16, box.yMax - 46, 628, 40),
                Loc.T("The deck is in vacuum: your suit holds 8 hours of oxygen. Hooked debris goes into your pack; building uses metal from your pack first, then ship storage."), help);
        }

        // ================= 저장·동기화 =================

        private void WriteCrew(BinaryWriter w)
        {
            w.Write(_crew.Count);
            foreach (var kv in _crew) { w.Write(kv.Key); kv.Value.Write(w); }
        }

        private void ReadCrew(BinaryReader r)
        {
            int n = r.ReadInt32();
            _crew.Clear();
            for (int i = 0; i < n; i++) { int id = r.ReadInt32(); _crew[id] = PlayerState.Read(r); }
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
