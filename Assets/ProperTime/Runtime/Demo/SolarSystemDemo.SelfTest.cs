using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ProperTime.Player;
using ProperTime.Ship;
using ProperTime.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProperTime.Demo
{
    /// <summary>
    /// 실제 빌드에서 키·마우스를 눌러 보는 자동 시험 (-selftest solo | host | client).
    /// 운영체제 입력이 아니라 Input System에 가상 키보드·마우스 상태를 넣는다 → 게임의 진짜 입력 코드가 그대로 돈다.
    /// 결과는 Builds/Windows/selftest_&lt;이름&gt;.txt 와 스크린샷으로 남는다.
    /// </summary>
    public partial class SolarSystemDemo
    {
        private readonly HashSet<Key> _tKeys = new HashSet<Key>();
        private Keyboard _vKeyboard;
        private Mouse _vMouse;
        private bool _tLmb, _tRmb, _tMmb;
        private readonly StringBuilder _tLog = new StringBuilder();
        private int _tPass, _tFail;
        private string _tDir;

        private void StartSelfTest()
        {
            if (string.IsNullOrEmpty(_selfTest)) return;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            Application.runInBackground = true;
            // 사람이 쓰는 진짜 키보드·마우스는 끄고, 시험 전용 가상 장치만 쓴다 (서로 섞이지 않게)
            foreach (var dev in InputSystem.devices.ToArray())
                if (dev is Keyboard || dev is Pointer) InputSystem.DisableDevice(dev);
            _vKeyboard = InputSystem.AddDevice<Keyboard>("SelfTestKeyboard");
            _vMouse = InputSystem.AddDevice<Mouse>("SelfTestMouse");
            _vKeyboard.MakeCurrent();
            _vMouse.MakeCurrent();
            _tDir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            StartCoroutine(_selfTest == "host" ? HostTest() : _selfTest == "client" ? ClientTest() : SoloTest());
        }

        /// <summary>매 프레임 끝: 누르고 있는 키·버튼을 가상 장치 상태로 넣는다 (다음 프레임에 게임이 읽는다)</summary>
        private void SelfTestLateUpdate()
        {
            if (string.IsNullOrEmpty(_selfTest)) return;
            if (_vKeyboard != null)
            {
                var ks = new KeyboardState();
                foreach (var k in _tKeys) ks.Set(k, true);
                InputSystem.QueueStateEvent(_vKeyboard, ks);
            }
            if (_vMouse != null)
            {
                var ms = new MouseState();
                ms = ms.WithButton(MouseButton.Left, _tLmb).WithButton(MouseButton.Right, _tRmb).WithButton(MouseButton.Middle, _tMmb);
                InputSystem.QueueStateEvent(_vMouse, ms);
            }
        }

        private void Check(string name, bool ok, string detail = "")
        {
            if (ok) _tPass++; else _tFail++;
            string line = $"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  — " + detail : "")}";
            _tLog.AppendLine(line);
            Debug.Log("[SelfTest] " + line);
            File.WriteAllText(Path.Combine(_tDir, $"selftest_{_selfTest}.txt"), _tLog.ToString() + $"\n{_tPass} passed, {_tFail} failed\n");
        }

        private void Shot(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(_tDir, $"selftest_{_selfTest}_{name}.png"));

        private IEnumerator Wait(float s) { float t = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < t) yield return null; }

        /// <summary>키를 잠깐 눌렀다 뗀다</summary>
        /// <summary>최소 몇 프레임은 이어서 (프레임이 느려도 눌림이 빠지지 않게)</summary>
        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        private IEnumerator Tap(Key k, float hold = 0.12f) { _tKeys.Add(k); yield return Frames(3); yield return Wait(hold); _tKeys.Remove(k); yield return Frames(3); yield return Wait(0.15f); }
        private IEnumerator Click(int button, float hold = 0.1f)
        {
            if (button == 0) _tLmb = true; else if (button == 1) _tRmb = true; else _tMmb = true;
            yield return Frames(3);
            yield return Wait(hold);
            _tLmb = _tRmb = _tMmb = false;
            yield return Frames(3);
            yield return Wait(0.2f);
        }

        private void Teleport(Vector3 local, float yaw, float pitch)
        {
            _walker.Position = local; _walker.Velocity = Vector3.zero;
            _walker.Grounded = true; _walker.OnGround = false; _walker.AnchorSet = false;
            _walker.Yaw = yaw; _walker.Pitch = pitch;
            _seated = false; _outsideView = false;
        }

        /// <summary>눈에서 (우주선 기준) 한 점을 바라보게 한다</summary>
        private void LookAtLocal(Vector3 local)
        {
            Vector3 d = local - _walker.Eye;
            _walker.Yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            _walker.Pitch = -Mathf.Asin(Mathf.Clamp(d.y / d.magnitude, -1, 1)) * Mathf.Rad2Deg;
        }

        // ================= 혼자 =================

        private IEnumerator SoloTest()
        {
            yield return Wait(5);
            Check("game started", _menu == Menu.None && !_gameOver, $"menu={_menu}");
            Check("window fits the monitor", Screen.width <= Screen.currentResolution.width && Screen.height <= Screen.currentResolution.height,
                  $"{Screen.width}x{Screen.height} {Screen.fullScreenMode} on {Screen.currentResolution.width}x{Screen.currentResolution.height}");

            // 걷기 W
            float fps = 0; for (int i = 0; i < 30; i++) { yield return null; fps += Time.unscaledDeltaTime; }
            _tLog.AppendLine($"(frame time {fps / 30 * 1000:0} ms)");
            Teleport(new Vector3(-3.5f, ShipLayout.DeckTop, 3.8f), 90, 0);
            Vector3 p0 = _walker.Position;
            _tKeys.Add(Key.W); yield return Frames(3); yield return Wait(0.5f);
            float walkV = new Vector2(_walker.Velocity.x, _walker.Velocity.z).magnitude;
            _tKeys.Remove(Key.W); yield return Wait(0.3f);
            Check("W walks forward at walking speed", _walker.Position.x > p0.x + 1 && Mathf.Abs(walkV - DeckWalker.WalkSpeed) < 0.3f, $"{walkV:0.0} m/s");
            Teleport(new Vector3(-4f, ShipLayout.DeckTop, -4f), 0, 0);
            _tKeys.Add(Key.W); _tKeys.Add(Key.LeftShift); yield return Frames(3); yield return Wait(0.4f);
            float runV = new Vector2(_walker.Velocity.x, _walker.Velocity.z).magnitude;
            _tKeys.Clear(); yield return Wait(0.3f);
            Check("Shift + W runs", Mathf.Abs(runV - DeckWalker.RunSpeed) < 0.4f, $"{runV:0.0} m/s");

            // Tab 가방
            yield return Tap(Key.Tab); Check("Tab opens the pack", _storageOpen); Shot("tab");
            yield return Tap(Key.Tab); Check("Tab closes the pack", !_storageOpen);

            // 망치: 1번 → 갑판 밖 빈 칸을 보고 클릭 → 갑판 판이 생긴다 → 오른쪽 클릭으로 철거
            Me.Add(Resource.Plate, 8);
            Teleport(new Vector3(4.4f, ShipLayout.DeckTop, 1.2f), 90, 0);
            yield return Tap(Key.Digit1);
            _buildChoice = Buildables.IndexOf(ModuleType.DeckPlate);
            LookAtLocal(ShipModel.CellCenter(new int2(2, 0)) + new Vector3(0, ShipLayout.DeckTop, 0));
            yield return Wait(0.3f);
            int deck0 = _res.DeckCells.Count;
            Check("hammer aims at an empty cell", _aim.valid && _aim.cell.Equals(new int2(2, 0)) && _aim.can, $"aim={_aim.cell} can={_aim.can} {_aim.why}");
            Shot("hammer");
            yield return Click(0); yield return Wait(0.4f);
            Check("left click builds a deck plate", _res.DeckCells.Count == deck0 + 1, $"{deck0} → {_res.DeckCells.Count}");
            yield return Click(1); yield return Wait(0.4f);
            Check("right click takes it down", _res.DeckCells.Count == deck0, $"→ {_res.DeckCells.Count}");

            // 먹기: 2번 칸에 식량 → 클릭
            Me.Food = 0.5; Me.Slots[1] = new Slot { Used = true, Item = Resource.Food, Kg = 2 }; // 2번 키 = 두 번째 칸
            yield return Tap(Key.Digit2);
            yield return Click(0); yield return Wait(0.3f);
            Check("click eats food from the hotbar", Me.Food > 0.6, $"food {Me.Food:0.00}");
            yield return Tap(Key.Digit1);

            // 핑: 가운데 버튼
            LookAtLocal(new Vector3(0, ShipLayout.DeckTop, 0));
            yield return Click(2); yield return Wait(0.4f);
            Check("middle click places a ping", _pings.Count > 0, $"pings {_pings.Count}");

            // 조종석: E 앉기, V 일어나기
            Teleport(ShipLayout.CockpitStand + new Vector3(0, 0, 0.3f), 180, 0);
            yield return Wait(0.2f);
            yield return Tap(Key.E); Check("E at the cockpit sits down", _seated);
            yield return Tap(Key.V); Check("V stands up", !_seated);

            // 갈고리: 가까운 잔해를 기다렸다가 조준, F 길게 → 떼기
            float until = Time.realtimeSinceStartup + 40;
            DebrisField.Item target = null;
            while (Time.realtimeSinceStartup < until)
            {
                foreach (var it in _debris.Items)
                    if (it.Kind != DebrisField.Kind.Derelict && math.distance(it.Pos, _shipPos) < 45) { target = it; break; }
                if (target != null) break;
                yield return null;
            }
            Check("debris drifts within reach", target != null, target != null ? $"{math.distance(target.Pos, _shipPos):0} m" : "none in 40 s");
            if (target != null)
            {
                Teleport(new Vector3(0, ShipLayout.DeckTop, 3.8f), 0, 0);
                int hooked0 = _debrisHooked;
                // 움직이는 잔해: 날아가는 동안 이동할 만큼 앞을 겨눈다 (사람도 그렇게 던진다)
                Vector3 Lead()
                {
                    double d = math.distance(target.Pos, _shipPos);
                    double3 ahead = target.Pos + (target.Vel - _shipVel) * (d / 50.0);
                    return _model.Root.InverseTransformPoint(WorldSpace.ToUnity(ahead - _shipPos));
                }
                for (int i = 0; i < 20; i++) { LookAtLocal(Lead()); yield return null; }
                _tKeys.Add(Key.F);
                yield return Frames(3);
                for (float t = 0; t < 0.6f; t += Time.unscaledDeltaTime) { LookAtLocal(Lead()); yield return null; }
                Check("holding F charges the throw", _hookCharge > 0.3f, $"charge {_hookCharge:0.00}");
                _tKeys.Remove(Key.F);
                yield return Wait(0.3f);
                Check("releasing F throws the hook", _debris.State != DebrisField.HookState.Idle, $"state {_debris.State}");
                Shot("hook");
                float t1 = Time.realtimeSinceStartup + 15;
                double closest = double.MaxValue;
                while (Time.realtimeSinceStartup < t1 && _debrisHooked == hooked0)
                {
                    if (_debris.State == DebrisField.HookState.Flying && _debris.Items.Contains(target)) closest = Math.Min(closest, math.distance(_debris.HookPos, target.Pos));
                    yield return null;
                }
                float aimErr = Vector3.Angle(_cam.transform.forward, target.Visual != null ? target.Visual.position - _cam.transform.position : Vector3.forward);
                Check("the hook catches and reels in the debris", _debrisHooked > hooked0, $"hooked {_debrisHooked - hooked0}, state {_debris.State}, closest pass {closest:0.0} m (catch {3 + target.Size:0.0} m)");
            }

            // 갑판 밖으로 뛰기 → 생명줄 → Space 추진기 → R 감기
            Teleport(new Vector3(4.7f, ShipLayout.DeckTop, 0.5f), 90, -10);
            yield return Wait(0.2f);
            _tKeys.Add(Key.W); yield return Tap(Key.Space, 0.1f);
            yield return Wait(1.2f); _tKeys.Remove(Key.W);
            Check("Space jumps off the deck in zero-g", _walker.Floating, $"pos {_walker.Position}");
            Check("lifeline clips to the deck edge", _walker.AnchorSet && Layout.OnDeck(_walker.Anchor), $"anchor {_walker.Anchor}");
            _walker.Velocity = Vector3.zero;
            float v0 = 0;
            _walker.Yaw = 90; _walker.Pitch = 0;
            _tKeys.Add(Key.Space); yield return Wait(0.8f); _tKeys.Remove(Key.Space);
            float v1 = _walker.Velocity.magnitude;
            Check("holding Space fires the suit thruster", v1 > v0 + 0.3f || Mathf.Abs(v1 - DeckWalker.SuitMaxSpeed) < 0.05f, $"{v0:0.0} → {v1:0.0} m/s (max {DeckWalker.SuitMaxSpeed})");
            yield return Wait(4f);
            float far = Vector3.Distance(_walker.Position, _walker.Anchor);
            Shot("lifeline");
            _tKeys.Add(Key.R);
            float t2 = Time.realtimeSinceStartup + 30;
            while (Time.realtimeSinceStartup < t2 && _walker.Floating) yield return null;
            _tKeys.Remove(Key.R);
            Check("holding R reels you back onto the deck", !_walker.Floating && Layout.OnDeck(_walker.Position), $"from {far:0.0} m in {30 - (t2 - Time.realtimeSinceStartup):0.0} s");

            // 드론: 오게 하고, 다가가서 클릭
            _nextDrone = 0.1;
            float t3 = Time.realtimeSinceStartup + 30;
            while (Time.realtimeSinceStartup < t3 && _drone != Drone.Cutting) yield return null;
            Check("drone arrives and starts cutting", _drone == Drone.Cutting);
            if (_drone == Drone.Cutting)
            {
                Vector3 hover = _dronePos;
                Vector3 stand = ShipModel.CellCenter(_droneCell) + new Vector3(0, ShipLayout.DeckTop, 0);
                Teleport(stand, 0, 0);
                for (int i = 0; i < 12 && _drone == Drone.Cutting; i++)
                {
                    LookAtLocal(_droneModel != null ? _model.Root.InverseTransformPoint(_droneModel.position) : hover);
                    yield return null;
                    if (i == 0) Shot("drone");
                    yield return Click(0, 0.08f);
                    yield return Wait(0.2f);
                }
                Check("clicking the drone drives it off", _drone == Drone.Fleeing || _drone == Drone.None, $"state {_drone}, hp {_droneHp:0}");
            }

            _tLog.AppendLine($"\nDONE {_tPass} passed, {_tFail} failed");
            Check("self test finished", true);
            yield return Wait(1);
            Application.Quit();
        }

        // ================= 둘이: 호스트(Captain)가 참가자(Mate)를 돕는다 =================

        private int OtherId() { foreach (var kv in _players) if (kv.Key != _localId) return kv.Key; return -1; }

        private IEnumerator HostTest()
        {
            float until = Time.realtimeSinceStartup + 40;
            while (OtherId() < 0 && Time.realtimeSinceStartup < until) yield return null;
            int mate = OtherId();
            Check("a crewmate joined", mate >= 0);
            if (mate < 0) { Application.Quit(); yield break; }
            yield return Wait(3);

            // 1) 동료가 갑판 밖으로 떠나면 → 고리 옆에서 E를 누르고 있어 끌어 준다
            float t0 = Time.realtimeSinceStartup + 25;
            while (Time.realtimeSinceStartup < t0 && !(_avatars.TryGetValue(mate, out var a0) && a0.Floating)) yield return null;
            Check("host sees the crewmate floating on a lifeline", _avatars[mate].Floating, $"anchor {_avatars[mate].Anchor}");
            yield return Wait(3); // 멀리 떠내려가게
            var anchor = _avatars[mate].Anchor;
            Teleport(anchor + new Vector3(-0.8f, 0, 0), 90, 0);
            LookAtLocal(_avatars[mate].Feet + Vector3.up);
            yield return Wait(0.3f);
            Check("prompt offers to haul the lifeline", _coopAction == CoopAction.Pull && _coopTarget == mate, $"action {_coopAction}");
            Shot("pull");
            _tKeys.Add(Key.E);
            float t1 = Time.realtimeSinceStartup + 20;
            while (Time.realtimeSinceStartup < t1 && _avatars[mate].Floating) yield return null;
            _tKeys.Remove(Key.E);
            Check("holding E hauls the crewmate back aboard", !_avatars[mate].Floating, $"took {20 - (t1 - Time.realtimeSinceStartup):0.0} s");
            yield return Wait(1);

            // 2) 동료가 쓰러진다 (시험용) → 옆에서 E 2.5초 → 살아난다
            var st = StateOf(mate);
            st.Health = 0; st.DownTimer = 30;
            yield return Wait(1);
            Teleport(_avatars[mate].Feet + new Vector3(1.2f, 0, 0), -90, 30);
            yield return Wait(0.3f);
            Check("prompt offers to revive", _coopAction == CoopAction.Revive, $"action {_coopAction}");
            Shot("revive");
            _tKeys.Add(Key.E); yield return Wait(3f); _tKeys.Remove(Key.E);
            yield return Wait(0.5f);
            Check("holding E for 2.5 s revives the crewmate", !StateOf(mate).Down, $"health {StateOf(mate).Health:0.00}");

            // 3) 산소가 부족한 동료에게 나눠 주기
            StateOf(mate).SuitO2 = PlayerState.SuitO2Capacity * 0.2;
            Me.SuitO2 = PlayerState.SuitO2Capacity;
            yield return Wait(0.5f);
            double before = StateOf(mate).SuitO2;
            Check("prompt offers to share oxygen", _coopAction == CoopAction.ShareO2, $"action {_coopAction}");
            _tKeys.Add(Key.E); yield return Wait(1.6f); _tKeys.Remove(Key.E);
            yield return Wait(0.5f);
            Check("holding E shares suit oxygen", StateOf(mate).SuitO2 > before + 0.01, $"{before / PlayerState.SuitO2Capacity:P0} → {StateOf(mate).SuitO2 / PlayerState.SuitO2Capacity:P0}");

            // 4) 핑이 동료에게도 간다 (참가자 쪽에서 확인)
            LookAtLocal(new Vector3(0, ShipLayout.DeckTop, -3));
            yield return Click(2);
            yield return Wait(12);
            _tLog.AppendLine($"\nDONE {_tPass} passed, {_tFail} failed");
            Check("host test finished", true);
            yield return Wait(2);
            Application.Quit();
        }

        private IEnumerator ClientTest()
        {
            float until = Time.realtimeSinceStartup + 40;
            while (_menu != Menu.None && Time.realtimeSinceStartup < until) yield return null;
            yield return Wait(4);
            // 갑판 끝에서 뛰어 떠내려간다
            Teleport(new Vector3(4.7f, ShipLayout.DeckTop, -1.2f), 90, -10);
            yield return Wait(0.2f);
            _tKeys.Add(Key.W); yield return Tap(Key.Space, 0.1f); yield return Wait(0.6f); _tKeys.Remove(Key.W);
            _walker.Velocity += new Vector3(2f, 0, 0);
            Check("client floats off on a lifeline", _walker.Floating && _walker.AnchorSet);
            float t0 = Time.realtimeSinceStartup + 30;
            bool sawPull = false;
            while (Time.realtimeSinceStartup < t0 && _walker.Floating) { sawPull |= _pulled.Contains(_localId); yield return null; }
            Check("client is told it is being hauled in", sawPull);
            Check("client lands back on the deck", !_walker.Floating && Layout.OnDeck(_walker.Position));
            // 쓰러짐 → 살아남 (호스트가 처리), 핑 받기
            float t1 = Time.realtimeSinceStartup + 25;
            bool wasDown = false;
            while (Time.realtimeSinceStartup < t1) { wasDown |= Me.Down; if (wasDown && !Me.Down) break; yield return null; }
            Check("client sees itself go down and get revived", wasDown && !Me.Down);
            float t2 = Time.realtimeSinceStartup + 15;
            while (Time.realtimeSinceStartup < t2 && _pings.Count == 0) yield return null;
            Check("client sees the host's ping", _pings.Count > 0);
            if (_pings.Count > 0) { yield return null; Shot("ping"); }
            _tLog.AppendLine($"\nDONE {_tPass} passed, {_tFail} failed");
            Check("client test finished", true);
            yield return Wait(2);
            Application.Quit();
        }
    }
}
