using System;
using ProperTime.Audio;
using System.Collections.Generic;
using System.IO;
using System.Net;
using ProperTime.Core;
using ProperTime.Game;
using ProperTime.Net;
using ProperTime.Physics;
using ProperTime.Ship;
using ProperTime.Universe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Steamworks;

namespace ProperTime.Demo
{
    /// <summary>
    /// 멀티플레이·저장 (래프트와 같은 구조):
    ///  · 방을 만든 사람(호스트)의 PC가 세계를 소유한다. 물리·시간·자원·건설은 호스트만 계산한다.
    ///  · 참가자(최대 5명, 합계 6명)는 행동을 "명령"으로 보내고, 호스트가 처리한 결과를 스냅샷으로 받는다.
    ///  · 조종석은 한 명만 (P로 넘겨받는다). 나머지는 갈고리·드릴·건설 같은 선원 일을 한다.
    ///  · 저장은 호스트만. 5분마다 자동 저장. 호스트가 나가면 참가자는 메인 메뉴로 돌아간다.
    /// </summary>
    public partial class SolarSystemDemo
    {
        private enum Menu { None, Main, Connecting, Pause, Settings }

        private enum Cmd : byte { SetWarp, SetTarget, ToggleAutopilot, SetSas, Hook, ToggleDrill, Build, Travel, TakeHelm, UseItem, Refill, Deposit, Take, Place, Demolish, Repair, Craft, Research, MoveSlot, DepositSlot, HitDrone, PullTether, Revive, ShareO2, Grab, Ping }

        private struct Command
        {
            public Cmd Type;
            public int I0, I1;
            public int3 V;
            public bool B;
            public double D;

            public byte[] ToBytes()
            {
                using var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms))
                {
                    w.Write((byte)Type); w.Write(I0); w.Write(I1); WorldState.Write(w, V); w.Write(B); w.Write(D);
                }
                return ms.ToArray();
            }

            public static Command FromBytes(byte[] b)
            {
                using var r = new BinaryReader(new MemoryStream(b));
                return new Command { Type = (Cmd)r.ReadByte(), I0 = r.ReadInt32(), I1 = r.ReadInt32(), V = WorldState.ReadInt3(r), B = r.ReadBoolean(), D = r.ReadDouble() };
            }
        }

        private const float SnapshotInterval = 0.1f;     // 10 Hz
        private const float PilotInputInterval = 1f / 30f;
        private float AutosaveInterval = 300f;           // 5분 (테스트용 -autosave 초)

        private static string s_menuNotice = "";          // 씬을 다시 불러온 뒤 메인 메뉴에 보여 줄 안내
        private static ulong s_pendingLobby;              // 게임 중 스팀 초대를 수락함 → 메뉴로 돌아간 뒤 그 방에 참가

        private INetTransport _net;
        private Menu _menu = Menu.None;
        private int _localId;
        private int _helmId;
        private readonly SortedDictionary<int, string> _players = new SortedDictionary<int, string>();
        private Vector3 _remoteAttitude, _remoteRcs;
        private float _remoteThrottle, _remoteInputTime;
        private Vector3 _rcsInput, _rcsActive;
        private float _snapshotTimer, _pilotInputTimer, _autosaveTimer;
        private bool _helloSent, _gotFirstSnapshot;

        // 메뉴 입력값
        private string _playerName = "Captain", _worldName = "My World", _joinAddress = "127.0.0.1", _menuError = "";
        private bool _openToFriends = true;
        private Vector2 _saveScroll;
        private List<SaveFiles.Info> _saveList;
        private IPAddress _bindAddress;
        private int _port = NetSession.DefaultPort;

        // 명령줄 (테스트용)
        private bool _cmdHost, _cmdJoin, _cmdTest, _cmdTestSent, _cmdSteam, _cmdSettings;
        private Vector2? _cmdLook;
        private bool _cmdSeat, _cmdSandbox, _cmdFloat, _cmdPause, _cmdKeepWindow;
        private string _selfTest;
        private string _cmdJoinAddress, _cmdLoad;

        private bool IsClient => _net != null && !_net.IsHost;
        private bool IsLocalPilot => _localId == _helmId;
        private bool MenuBlocksWorld => _menu == Menu.Main || _menu == Menu.Connecting || (_menu == Menu.Settings && _settingsReturn == Menu.Main);
        private bool UseSteam => SteamService.Initialized && _bindAddress == null;

        // ================= 시작 =================

        private void ReadNetCommandLine(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "-host": _cmdHost = true; break;
                    case "-join": _cmdJoin = true; _cmdJoinAddress = next ?? "127.0.0.1"; break;
                    case "-name": if (next != null) _playerName = next; break;
                    case "-world": if (next != null) _worldName = next; break;
                    case "-load": if (next != null) { _cmdLoad = next; _cmdHost = true; } break;
                    case "-bind": if (next != null && IPAddress.TryParse(next, out var ip)) _bindAddress = ip; break;
                    case "-port": if (next != null && int.TryParse(next, out int port)) _port = port; break;
                    case "-cmdtest": _cmdTest = true; break;
                    case "-steam": _cmdSteam = true; break;
                    case "-look": if (next != null) { var pr = next.Split(','); if (pr.Length == 2 && float.TryParse(pr[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ly) && float.TryParse(pr[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float lp)) _cmdLook = new Vector2(ly, lp); } break;
                    case "-slot": if (next != null && int.TryParse(next, out int sl)) _hotbar = sl; break;
                    case "-pick": if (next != null && int.TryParse(next, out int pk)) _buildChoice = pk; break;
                    case "-storage": _storageOpen = true; break;
                    case "-outside": _outsideView = true; break;
                    case "-seat": _cmdSeat = true; break;
                    case "-sandbox": _cmdSandbox = true; break;
                    case "-float": _cmdFloat = true; break;
                    case "-pause": _cmdPause = true; break;
                    case "-windowed": _cmdKeepWindow = true; break;
                    case "-selftest": if (next != null) _selfTest = next; break;
                    case "-drone": _nextDrone = 2; break;
                    case "-tab": if (next != null && int.TryParse(next, out int tb)) { _invTab = tb; _storageOpen = true; } break;
                    case "-settings": if (next != null && int.TryParse(next, out int tab)) { _settingsTab = tab; _cmdSettings = true; } break;
                    case "-autosave": if (next != null && float.TryParse(next, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sec)) AutosaveInterval = sec; break;
                }
            }
        }

        /// <summary>Awake 끝에서 호출: 인자가 없으면 메인 메뉴, 있으면 바로 시작 (테스트·디버그)</summary>
        private void StartSession()
        {
            var args = Environment.GetCommandLineArgs();
            _autosaveTimer = AutosaveInterval; // 시작하자마자 자동 저장하지 않도록
            SteamService.Init();
            if (!string.IsNullOrWhiteSpace(_settings.PlayerName)) _playerName = _settings.PlayerName;
            else if (SteamService.Initialized && SteamService.PersonaName.Length > 0) _playerName = SteamService.PersonaName;
            ReadNetCommandLine(args);
            if (!_cmdSteam && (_cmdHost || _cmdJoin) && _bindAddress == null && !SteamService.Initialized) { } // IP 모드
            SteamService.JoinLobbyRequested += OnSteamJoinRequested;
            _players[0] = _playerName;

            // 스팀 초대로 들어온 경우: 실행 인자(+connect_lobby) 또는 게임 중 수락 후 메뉴로 돌아온 경우
            var launchLobby = SteamService.Initialized ? SteamService.LaunchLobby() : CSteamID.Nil;
            if (s_pendingLobby != 0 && SteamService.Initialized) { var l = new CSteamID(s_pendingLobby); s_pendingLobby = 0; BeginSteamJoin(l); return; }
            if (launchLobby.IsValid()) { BeginSteamJoin(launchLobby); return; }
            if (_cmdJoin) { BeginJoin(_cmdJoinAddress); StartSelfTest(); return; }
            if (_cmdHost)
            {
                WorldState loaded = null;
                if (_cmdLoad != null)
                {
                    try { loaded = SaveFiles.Load(_cmdLoad); }
                    catch (Exception e) { Debug.LogError($"[ProperTime] Load failed: {e.Message}"); }
                }
                BeginHost(loaded, _openToFriends);
                return;
            }
            // 일반 실행: 메인 메뉴 (세션을 여는 인자가 없으면)
            if (!Array.Exists(args, a => a == "-host" || a == "-join" || a == "-load" || a == "-landed" || a == "+connect_lobby")) _menu = Menu.Main;
        }

        private void BeginHost(WorldState loaded, bool openToFriends)
        {
            if (loaded != null)
            {
                ApplyWorldState(loaded, isLoad: true);
                _worldName = loaded.WorldName;
            }
            _players.Clear();
            _crew.Clear();
            _localId = 0;
            _helmId = 0;
            _players[0] = _playerName;
            _unlocked.Clear(); _looted.Clear();
            if (loaded != null) { RestoreCrew(loaded); RestoreRaft(loaded); }
            CrewJoined(0, _playerName);
            if (openToFriends)
            {
                try
                {
                    if (UseSteam)
                    {
                        _net = SteamTransport.Host(_worldName);
                        Debug.Log($"[ProperTime] Hosting '{_worldName}' through Steam");
                    }
                    else
                    {
                        var tcp = NetSession.StartHost(_port, _bindAddress);
                        _net = tcp;
                        Debug.Log($"[ProperTime] Hosting '{_worldName}' on port {tcp.Port}");
                    }
                }
                catch (Exception e)
                {
                    _net = null;
                    LocalMessage(Loc.F("Could not open the room ({0}). Playing solo.", e.Message));
                }
            }
            _menu = Menu.None;
            _autosaveTimer = AutosaveInterval;
            SpawnWalker(0);
            if (_cmdLook.HasValue) { _walker.Yaw = _cmdLook.Value.x; _walker.Pitch = _cmdLook.Value.y; }
            if (_cmdSeat) _seated = true;
            if (_cmdSandbox) Sandbox();
            if (_cmdPause) _menu = Menu.Pause;
            StartSelfTest();
            if (_cmdFloat)
            {
                _walker.Position = new Vector3(4.6f, ProperTime.Player.ShipLayout.DeckTop, 0.5f);
                _walker.ClipAnchor(Layout);
                _walker.Position = new Vector3(12f, 3f, 2f);
                _walker.Grounded = false;
                _walker.Velocity = Vector3.zero;
            }
            if (_cmdSettings) OpenSettings(Menu.None);
        }

        private void BeginJoin(string address)
        {
            string host = address.Trim();
            int port = _port;
            int colon = host.LastIndexOf(':');
            if (colon > 0 && int.TryParse(host.Substring(colon + 1), out int p)) { port = p; host = host.Substring(0, colon); }
            _net = NetSession.Join(host, port);
            _helloSent = false;
            _gotFirstSnapshot = false;
            _menu = Menu.Connecting;
            Debug.Log($"[ProperTime] Joining {host}:{port} as {_playerName}");
        }

        private void BeginSteamJoin(CSteamID lobby)
        {
            _net = SteamTransport.JoinLobby(lobby);
            _helloSent = false;
            _gotFirstSnapshot = false;
            _menu = Menu.Connecting;
            Debug.Log($"[ProperTime] Joining Steam lobby {lobby.m_SteamID} as {_playerName}");
        }

        /// <summary>스팀 친구 초대 수락: 메뉴에 있으면 바로, 게임 중이면 지금 세계를 떠난 뒤 참가</summary>
        private void OnSteamJoinRequested(CSteamID lobby)
        {
            if (_menu == Menu.Main) { BeginSteamJoin(lobby); return; }
            if (!IsClient && !_gameOver && !_won) SaveGame(auto: true);
            s_pendingLobby = lobby.m_SteamID;
            LeaveToMenu("");
        }

        private void LeaveToMenu(string notice)
        {
            s_menuNotice = notice;
            _net?.Dispose();
            _net = null;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        // ================= 메시지 =================

        /// <summary>이 PC에만 표시</summary>
        private void LocalMessage(string m) { _message = m; _messageTime = Time.time; }

        /// <summary>
        /// 우주선 전체 알림: 호스트(또는 혼자)에서만 의미가 있다 — 모두에게 전한다.
        /// 참가자 쪽 예측 시뮬레이션이 만든 메시지는 무시한다 (호스트가 보낸 알림만 보인다).
        /// </summary>
        private void ShowMessage(string format, params object[] args)
        {
            if (IsClient) return;
            LocalMessage(ToastText(format, Strings(args)));
            _net?.Broadcast(MessageKind.Toast, ToastBytes(format, args));
        }

        private void NotifyPlayer(int id, string format, params object[] args)
        {
            if (id == _localId) LocalMessage(ToastText(format, Strings(args)));
            else _net?.SendTo(id, MessageKind.Toast, ToastBytes(format, args));
        }

        private static string[] Strings(object[] args)
        {
            var s = new string[args?.Length ?? 0];
            for (int i = 0; i < s.Length; i++) s[i] = Convert.ToString(args[i], System.Globalization.CultureInfo.InvariantCulture);
            return s;
        }

        /// <summary>알림 = (영어 형식, 문자열 인자들). 받는 PC가 자기 언어로 번역한다 (인자가 번역 키면 인자도 번역)</summary>
        private static byte[] ToastBytes(string format, object[] args)
        {
            var a = Strings(args);
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms)) { w.Write(format ?? ""); w.Write(a.Length); foreach (var s in a) w.Write(s ?? ""); }
            return ms.ToArray();
        }

        private static string ToastText(string format, string[] args)
        {
            var t = new object[args.Length];
            for (int i = 0; i < args.Length; i++) t[i] = Loc.T(args[i]);
            return Loc.F(format, t);
        }

        private static string ToastFromBytes(byte[] b)
        {
            using var r = new BinaryReader(new MemoryStream(b));
            string f = r.ReadString();
            var a = new string[r.ReadInt32()];
            for (int i = 0; i < a.Length; i++) a[i] = r.ReadString();
            return ToastText(f, a);
        }

        private string NameOf(int id) => _players.TryGetValue(id, out var n) ? n : $"Player {id}";

        // ================= 명령 =================

        /// <summary>행동 요청: 호스트는 바로 실행, 참가자는 호스트에 보낸다</summary>
        private void Issue(Command c)
        {
            if (IsClient) _net.SendToHost(MessageKind.Command, c.ToBytes());
            else ExecuteCommand(c, _localId);
        }

        private void ExecuteCommand(Command c, int from)
        {
            bool pilot = from == _helmId;
            bool navigation = c.Type == Cmd.SetWarp || c.Type == Cmd.SetTarget || c.Type == Cmd.ToggleAutopilot ||
                              c.Type == Cmd.SetSas || c.Type == Cmd.Travel;
            if (navigation && !pilot)
            {
                NotifyPlayer(from, "{0} has the helm. Sit in the cockpit (E) to take it.", NameOf(_helmId));
                return;
            }
            if (_gameOver || _won) return;
            if (StateOf(from).Down) return; // 쓰러진 사람은 아무것도 못 한다

            switch (c.Type)
            {
                case Cmd.UseItem: case Cmd.Refill: case Cmd.Deposit: case Cmd.Take: case Cmd.Place: case Cmd.Demolish:
                    CrewCommand(c, from);
                    break;
                case Cmd.Repair:
                    RepairCommand(new int2(c.V.x, c.V.y), from);
                    break;
                case Cmd.SetWarp:
                    int maxWarp = _cruise != null ? WarpLevels.Length - 1 : MaxSystemWarpIndex;
                    _warpIndex = math.clamp(c.I0, 0, maxWarp);
                    break;
                case Cmd.SetTarget:
                    _targetIndex = ((c.I0 % _system.Bodies.Count) + _system.Bodies.Count) % _system.Bodies.Count;
                    break;
                case Cmd.ToggleAutopilot:
                    if (_autopilot != null) { _autopilot = null; ShowMessage("Autopilot cancelled"); }
                    else StartAutopilot(_system.Bodies[math.clamp(c.I0, 0, _system.Bodies.Count - 1)]);
                    break;
                case Cmd.SetSas:
                    _attitude.Mode = (SasMode)c.I0;
                    break;
                case Cmd.Hook:
                    HookCommand(c, from);
                    break;
                case Cmd.Craft: case Cmd.Research: case Cmd.MoveSlot: case Cmd.DepositSlot: case Cmd.HitDrone:
                    RaftCommand(c, from);
                    break;
                case Cmd.PullTether: case Cmd.Revive: case Cmd.ShareO2: case Cmd.Grab: case Cmd.Ping:
                    CoopCommand(c, from);
                    break;
                case Cmd.ToggleDrill:
                    if (_landedOn == null) NotifyPlayer(from, "Land first to drill.");
                    else
                    {
                        _drilling = !_drilling;
                        if (_drilling) ShowMessage("{0} started the drill — {1}", NameOf(from), _siteInfo);
                        else ShowMessage("{0} stopped the drill", NameOf(from));
                    }
                    break;
                case Cmd.Build:
                    var type = (ModuleType)c.I0;
                    if (_res.CanBuild(type, out string why))
                    {
                        _res.Build(type);
                        ShowMessage("{0} built a {1}", NameOf(from), ModuleSpec.All[type].Name);
                    }
                    else NotifyPlayer(from, "Can't build {0}: {1}", ModuleSpec.All[type].Name, why);
                    break;
                case Cmd.Travel:
                    DoTravel(MakeStarRef(c.B, c.V, c.I0), c.I1, c.D);
                    break;
                case Cmd.TakeHelm:
                    if (_helmId != from)
                    {
                        _helmId = from;
                        _remoteAttitude = _remoteRcs = Vector3.zero;
                        _remoteThrottle = _throttle;
                        ShowMessage("{0} took the helm", NameOf(from));
                    }
                    break;
            }
        }

        private StarRef MakeStarRef(bool isSun, int3 sector, int index)
        {
            if (isSun) return StarCatalog.Sun;
            var star = _galaxy.GetStar(sector, index, out double3 pos);
            return new StarRef { Sector = sector, Index = index, PositionParsec = pos, Star = star };
        }

        /// <summary>지도에서 여행 버튼: 이 PC의 지도를 닫고 명령으로 보낸다</summary>
        private void OnMapTravel(StarRef star, int bodyIndex, double accel)
        {
            if (!IsLocalPilot || !_seated) { LocalMessage(Loc.F("{0} has the helm. Sit in the cockpit (E) to take it.", NameOf(_helmId))); return; }
            if (_map.IsOpen) ToggleMap();
            Issue(new Command { Type = Cmd.Travel, B = star.IsSun, V = star.Sector, I0 = star.Index, I1 = bodyIndex, D = accel });
        }

        // ================= 네트워크 처리 =================

        /// <summary>매 프레임 맨 앞: 받은 메시지 처리. 반환 false면 이번 프레임 세계 진행 안 함</summary>
        private void NetReceive()
        {
            if (_net == null) { SteamService.RunCallbacks(); return; }
            _net.Poll();

            if (IsClient)
            {
                if (_net.State == NetSession.ClientState.Failed)
                {
                    _menuError = Loc.F("Could not join: {0}", _net.Error);
                    _net.Dispose(); _net = null;
                    _menu = Menu.Main;
                    return;
                }
                if (_net.State == NetSession.ClientState.Disconnected)
                {
                    LeaveToMenu(_gotFirstSnapshot ? Loc.T("The host closed the room.") : $"Disconnected: {_net.Error}");
                    return;
                }
                if (_net.State == NetSession.ClientState.Connected && !_helloSent)
                {
                    using var ms = new MemoryStream();
                    using (var w = new BinaryWriter(ms)) { w.Write(NetSession.ProtocolVersion); w.Write(_playerName); }
                    _net.SendToHost(MessageKind.Hello, ms.ToArray());
                    _helloSent = true;
                }
            }
            else
            {
                while (_net.TryPeerEvent(out var e))
                {
                    if (e.Connected) continue; // 이름은 Hello에서 받는다
                    if (_players.TryGetValue(e.Id, out var name))
                    {
                        _players.Remove(e.Id);
                        RemoveAvatar(e.Id);
                        CrewLeft(e.Id);
                        if (_helmId == e.Id) _helmId = _localId;
                        ShowMessage("{0} left the raft", name);
                    }
                }
            }

            while (_net != null && _net.TryReceive(out var m))
            {
                if (IsClient) ClientHandle(m);
                else HostHandle(m);
            }
        }

        private void HostHandle(NetSession.Message m)
        {
            switch (m.Kind)
            {
                case MessageKind.Hello:
                {
                    using var r = new BinaryReader(new MemoryStream(m.Payload));
                    int protocol = r.ReadInt32();
                    string name = r.ReadString();
                    if (protocol != NetSession.ProtocolVersion)
                    {
                        _net.SendTo(m.From, MessageKind.Reject, System.Text.Encoding.UTF8.GetBytes("Game version mismatch — update to the same version as the host."));
                        _net.Kick(m.From);
                        return;
                    }
                    if (string.IsNullOrWhiteSpace(name)) name = $"Player {m.From}";
                    _players[m.From] = name.Length > 20 ? name.Substring(0, 20) : name;
                    CrewJoined(m.From, _players[m.From]);
                    _net.SendTo(m.From, MessageKind.Welcome, BitConverter.GetBytes(m.From));
                    _net.SendTo(m.From, MessageKind.Snapshot, BuildSnapshot());
                    ShowMessage("{0} joined the raft ({1}/{2})", _players[m.From], _players.Count, NetSession.MaxPlayers);
                    break;
                }
                case MessageKind.Command:
                    if (_players.ContainsKey(m.From)) ExecuteCommand(Command.FromBytes(m.Payload), m.From);
                    break;
                case MessageKind.PilotInput:
                    if (m.From != _helmId) return;
                    using (var r = new BinaryReader(new MemoryStream(m.Payload)))
                    {
                        _remoteAttitude = WorldState.ReadVector3(r);
                        _remoteRcs = WorldState.ReadVector3(r);
                        _remoteThrottle = r.ReadSingle();
                    }
                    _remoteInputTime = Time.unscaledTime;
                    break;
                case MessageKind.Avatar:
                    if (_players.ContainsKey(m.From)) ReceiveAvatar(m.From, m.Payload);
                    break;
            }
        }

        private void ClientHandle(NetSession.Message m)
        {
            switch (m.Kind)
            {
                case MessageKind.Welcome:
                    _localId = BitConverter.ToInt32(m.Payload, 0);
                    SpawnWalker(_localId);
                    break;
                case MessageKind.Reject:
                    LeaveToMenu(Loc.F("Join refused: {0}", System.Text.Encoding.UTF8.GetString(m.Payload)));
                    break;
                case MessageKind.Toast:
                    LocalMessage(ToastFromBytes(m.Payload));
                    break;
                case MessageKind.Snapshot:
                    ApplySnapshot(m.Payload);
                    if (_cmdTest && !_cmdTestSent && _gotFirstSnapshot)
                    {
                        // 테스트: 참가자가 조종석을 넘겨받고 모듈을 짓는다
                        _cmdTestSent = true;
                        Issue(new Command { Type = Cmd.TakeHelm });
                        Issue(new Command { Type = Cmd.Build, I0 = (int)ModuleType.Solar });
                    }
                    if (!_gotFirstSnapshot)
                    {
                        _gotFirstSnapshot = true;
                        _menu = Menu.None;
                        LocalMessage(Loc.F("Joined {0} — {1} has the helm", _worldName, NameOf(_helmId)));
                    }
                    break;
            }
        }

        /// <summary>호스트: 주기적으로 스냅샷 방송, 자동 저장</summary>
        private void NetSendAndAutosave()
        {
            if (_net != null && _net.IsHost && _players.Count > 1)
            {
                _snapshotTimer -= Time.unscaledDeltaTime;
                if (_snapshotTimer <= 0)
                {
                    _snapshotTimer = SnapshotInterval;
                    _net.Broadcast(MessageKind.Snapshot, BuildSnapshot());
                }
            }
            if (IsClient && IsLocalPilot)
            {
                _pilotInputTimer -= Time.unscaledDeltaTime;
                if (_pilotInputTimer <= 0)
                {
                    _pilotInputTimer = PilotInputInterval;
                    using var ms = new MemoryStream();
                    using (var w = new BinaryWriter(ms)) { WorldState.Write(w, _pilotAttitude); WorldState.Write(w, _rcsInput); w.Write(_throttle); }
                    _net.SendToHost(MessageKind.PilotInput, ms.ToArray());
                }
            }
            if (!IsClient && !_gameOver && !_won)
            {
                _autosaveTimer -= Time.unscaledDeltaTime;
                if (_autosaveTimer <= 0)
                {
                    _autosaveTimer = AutosaveInterval;
                    SaveGame(auto: true);
                }
            }
        }

        private Vector3 _pilotAttitude;

        // ================= 스냅샷 =================

        private byte[] BuildSnapshot()
        {
            var state = CaptureWorldState().ToBytes();
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms))
            {
                w.Write(state.Length); w.Write(state);
                w.Write(_helmId);
                w.Write(_players.Count);
                foreach (var kv in _players) { w.Write(kv.Key); w.Write(kv.Value); }
                _debris.Write(w);
                WriteAvatars(w);
                WriteCrew(w);
                WriteHazards(w);
                WriteRaft(w);
                WriteCoop(w);
                w.Write(_res.PowerGeneration); w.Write(_res.PowerDemand); w.Write(_res.LastWarning ?? "");
            }
            return ms.ToArray();
        }

        private void ApplySnapshot(byte[] data)
        {
            using var r = new BinaryReader(new MemoryStream(data));
            var state = WorldState.FromBytes(r.ReadBytes(r.ReadInt32()));
            _helmId = r.ReadInt32();
            int n = r.ReadInt32();
            _players.Clear();
            for (int i = 0; i < n; i++) _players[r.ReadInt32()] = r.ReadString();
            ApplyWorldState(state, isLoad: false);
            _worldName = state.WorldName;
            _debris.ApplyRemote(r);
            ReadAvatars(r);
            ReadCrew(r);
            ReadHazards(r);
            ReadRaft(r);
            ReadCoop(r);
            CheckSeat();
            _res.PowerGeneration = r.ReadDouble();
            _res.PowerDemand = r.ReadDouble();
            _res.LastWarning = r.ReadString();
        }

        // ================= 세계 상태 ↔ 게임 =================

        private WorldState CaptureWorldState()
        {
            var s = new WorldState
            {
                WorldName = _worldName, GalaxySeed = galaxySeed,
                Time = _time, ShipClock = _properTime, WarpIndex = _warpIndex,
                StarIsSun = _currentStar.IsSun, StarSector = _currentStar.Sector, StarIndex = _currentStar.Index,
                ShipPos = _shipPos, ShipVel = _shipVel,
                Rotation = _attitude.Rotation, AngularVelocity = _attitude.AngularVelocity,
                SasMode = (int)_attitude.Mode, Throttle = _throttle, Rcs = _rcsActive,
                LandedBody = _landedOn != null ? _system.Bodies.IndexOf(_landedOn) : -1,
                LandedOffset = _landedOffset, TouchdownSpeed = _touchdownSpeed, TouchdownTilt = _touchdownTilt,
                TargetIndex = _targetIndex,
                Battery = _res.BatteryEnergy, DeltaVUsed = _deltaVUsed,
                Drilling = _drilling, DebrisHooked = _debrisHooked,
                GameOver = _gameOver, Won = _won, DeathCause = _deathCause,
            };
            foreach (Resource res in Enum.GetValues(typeof(Resource))) s.Resources[(int)res] = _res.Amount[res];
            s.DeckCells.AddRange(_res.DeckCells);
            foreach (var (cell, type) in _res.Modules) s.Modules.Add((cell, (int)type));
            s.Broken.AddRange(_res.Broken);
            Array.Copy(_objectivesProgress, s.Objectives, Math.Min(_objectivesProgress.Length, s.Objectives.Length));
            foreach (var kv in _players) s.CrewNames.Add(kv.Value);
            CaptureCrew(s);
            CaptureRaft(s);

            if (_autopilot != null)
            {
                s.Autopilot = true;
                s.ApTarget = _system.Bodies.IndexOf(_autopilot.Target);
                s.ApStart = _autopilot.StartTime; s.ApDuration = _autopilot.Duration;
                s.ApOrbitRadius = _autopilot.OrbitRadius; s.ApMaxAccel = _autopilot.MaxAcceleration;
                s.ApP0 = _autopilot.StartPosition; s.ApV0 = _autopilot.StartVelocity;
                s.ApP1 = _autopilot.EndPosition; s.ApV1 = _autopilot.EndVelocity;
            }
            if (_cruise != null)
            {
                s.Cruise = true;
                s.CrIsSun = _cruiseTarget.IsSun; s.CrSector = _cruiseTarget.Sector; s.CrIndex = _cruiseTarget.Index;
                s.CrBody = _cruiseBodyIndex;
                s.CrStart = _cruise.Start; s.CrEnd = _cruise.End; s.CrTargetLocal = _cruiseTargetStarLocal;
                s.CrAccel = _cruise.Acceleration; s.CrStartTime = _cruise.StartTime; s.CrShipClockStart = _cruiseProperStart;
                s.CrMass0 = _cruiseMass0; s.CrAntimatter0 = _cruiseAntimatter0; s.CrArrivalRadius = _cruiseArrivalRadius;
            }
            return s;
        }

        /// <summary>
        /// 상태 적용. isLoad = 저장 파일 불러오기(호스트), 아니면 참가자의 스냅샷 동기화.
        /// 참가자가 조종 중이면 자기 스로틀·조종 입력은 덮어쓰지 않는다 (입력 지연을 없애기 위해).
        /// </summary>
        private void ApplyWorldState(WorldState s, bool isLoad)
        {
            if (s.GalaxySeed != 0 && s.GalaxySeed != galaxySeed)
            {
                galaxySeed = s.GalaxySeed;
                _galaxy = new GalaxyModel(galaxySeed);
                _map = new GalaxyMap(_galaxy, mapPointMaterial) { TravelRequested = OnMapTravel, Quote = CruiseQuote };
            }
            var star = MakeStarRef(s.StarIsSun, s.StarSector, s.StarIndex);
            if (!star.SameAs(_currentStar))
            {
                LoadSystem(star);
                UpdateSky(force: true);
            }

            _time = s.Time;
            _properTime = s.ShipClock;
            _warpIndex = s.WarpIndex;
            _shipPos = s.ShipPos;
            _shipVel = s.ShipVel;
            _attitude.Rotation = s.Rotation;
            _attitude.AngularVelocity = s.AngularVelocity;
            _attitude.Mode = (SasMode)s.SasMode;
            if (isLoad || !IsLocalPilot) _throttle = s.Throttle;
            _rcsActive = s.Rcs;
            _landedOn = s.LandedBody >= 0 && s.LandedBody < _system.Bodies.Count ? _system.Bodies[s.LandedBody] : null;
            _landedOffset = s.LandedOffset;
            _touchdownSpeed = s.TouchdownSpeed;
            _touchdownTilt = s.TouchdownTilt;
            _targetIndex = math.clamp(s.TargetIndex, 0, _system.Bodies.Count - 1);

            foreach (Resource res in Enum.GetValues(typeof(Resource)))
                if ((int)res < s.Resources.Length) _res.Amount[res] = s.Resources[(int)res];
            _res.BatteryEnergy = s.Battery;
            _deltaVUsed = s.DeltaVUsed;
            _res.DeckCells.Clear();
            foreach (var c in s.DeckCells) _res.DeckCells.Add(c);
            _res.Modules.Clear();
            foreach (var (c, t) in s.Modules) _res.Modules.Add((c, (ModuleType)t));
            _res.Broken.Clear();
            foreach (var c in s.Broken) _res.Broken.Add(c);
            _res.Crew = Math.Max(1, IsClient ? _players.Count : _players.Count);

            if (s.Autopilot && s.ApTarget >= 0 && s.ApTarget < _system.Bodies.Count)
            {
                if (_autopilot == null || Math.Abs(_autopilot.StartTime - s.ApStart) > 1e-6)
                    _autopilot = TransferPlan.Restore(_system.Bodies[s.ApTarget], s.ApStart, s.ApDuration, s.ApOrbitRadius,
                                                      s.ApMaxAccel, s.ApP0, s.ApV0, s.ApP1, s.ApV1);
            }
            else _autopilot = null;

            if (s.Cruise)
            {
                if (_cruise == null || Math.Abs(_cruise.StartTime - s.CrStartTime) > 1e-6)
                    _cruise = new RelativisticCruise(s.CrStart, s.CrEnd, s.CrAccel, s.CrStartTime);
                _cruiseTarget = MakeStarRef(s.CrIsSun, s.CrSector, s.CrIndex);
                _cruiseBodyIndex = s.CrBody;
                _cruiseTargetStarLocal = s.CrTargetLocal;
                _cruiseProperStart = s.CrShipClockStart;
                _cruiseMass0 = s.CrMass0;
                _cruiseAntimatter0 = s.CrAntimatter0;
                _cruiseArrivalRadius = s.CrArrivalRadius;
                _cruiseAccel = s.CrAccel;
            }
            else { _cruise = null; _beta = 0; _gamma = 1; }

            _drilling = s.Drilling;
            _debrisHooked = s.DebrisHooked;
            for (int i = 0; i < Math.Min(_objectivesProgress.Length, s.Objectives.Length); i++) _objectivesProgress[i] = s.Objectives[i];
            _gameOver = s.GameOver;
            _won = s.Won;
            _deathCause = s.DeathCause;
            if (isLoad) _debris.Clear();
        }

        // ================= 저장 =================

        private void SaveGame(bool auto)
        {
            if (IsClient) { LocalMessage(Loc.T("Only the host (room owner) can save this world.")); return; }
            try
            {
                SaveFiles.Save(CaptureWorldState());
                LocalMessage(Loc.F(auto ? "Autosaved '{0}'" : "Saved '{0}'", _worldName));
                Debug.Log($"[ProperTime] Saved {SaveFiles.PathFor(_worldName)}");
            }
            catch (Exception e) { LocalMessage(Loc.F("Save failed: {0}", e.Message)); }
        }

        // ================= 메뉴 화면 =================

        // ================= 메뉴 (메인·접속 중·일시정지) =================

        private int _mainPage;   // 0 처음, 1 새 세계, 2 불러오기, 3 참가

        private void DrawMenus(GUIStyle baseStyle)
        {
            if (_menu == Menu.None) return;
            EnsureUiKit();
            var b = baseStyle;
            if (_menu == Menu.Settings)
            {
                Panel(new Rect(0, 0, Screen.width, Screen.height), _settingsReturn == Menu.Main ? 0.6f : 0.5f);
                DrawSettings(baseStyle);
                return;
            }
            if (_menu == Menu.Connecting) { DrawConnecting(b); return; }
            if (_menu == Menu.Pause) { DrawPause(b); return; }
            DrawMainMenu(b);
        }

        private void DrawLogo(GUIStyle b, float x, float y, float size = 1f)
        {
            Stripes(new Rect(x, y, 120 * size, 8 * size));
            GUI.Label(new Rect(x + 128 * size, y - 6 * size, 400, 20 * size), Loc.T("RAFT-CLASS VESSEL · CREW 1–6"), Style(b, (int)(11 * size), UiMuted, TextAnchor.MiddleLeft, true));
            var logo = Style(b, (int)(64 * size), UiCream, TextAnchor.MiddleLeft, true);
            var shadow = Style(b, (int)(64 * size), new Color(0, 0, 0, 0.5f), TextAnchor.MiddleLeft, true);
            GUI.Label(new Rect(x + 4, y + 20 * size + 4, 700, 80 * size), "PROPER TIME", shadow);
            GUI.Label(new Rect(x, y + 20 * size, 700, 80 * size), "PROPER TIME", logo);
            Fill(new Rect(x + 4, y + 98 * size, 380 * size, 4 * size), UiAmber, 2);
            GUI.Label(new Rect(x, y + 106 * size, 700, 26 * size), Loc.T("A raft between the stars — real orbits, real relativity"), Style(b, (int)(15 * size), UiMuted, TextAnchor.MiddleLeft));
        }

        private void DrawMainMenu(GUIStyle b)
        {
            SideShade(0.92f, Mathf.Min(760, Screen.width * 0.6f));
            float lx = 64, ly = Mathf.Max(40, Screen.height * 0.09f);
            DrawLogo(b, lx, ly);

            // 왼쪽: 큰 버튼 목록
            _saveList ??= SaveFiles.List();
            float by = ly + 170, bw = 340, bh = 52, gap = 10;
            GUI.enabled = _saveList.Count > 0;
            string latest = _saveList.Count > 0 ? _saveList[0].WorldName : Loc.T("(no saves yet)");
            if (UiButton(new Rect(lx, by, bw, bh + 8), b, Loc.T("Continue"), Btn.Primary, latest, "01") && _saveList.Count > 0)
            {
                try { var loaded = SaveFiles.Load(_saveList[0].FileName); _players[0] = _playerName; BeginHost(loaded, _openToFriends); }
                catch (Exception ex) { _menuError = Loc.F("Could not load: {0}", ex.Message); }
            }
            GUI.enabled = true;
            by += bh + 8 + gap;
            string[] names = { "New world", "Load a world", "Join a friend", "Settings", "Quit game" };
            for (int i = 0; i < names.Length; i++)
            {
                bool selected = (i == 0 && _mainPage == 1) || (i == 1 && _mainPage == 2) || (i == 2 && _mainPage == 3);
                var r = new Rect(lx + (selected ? 10 : 0), by, bw, bh);
                if (selected) Fill(new Rect(lx - 14, by + 10, 6, bh - 20), UiAmber, 3);
                if (UiButton(r, b, Loc.T(names[i]), i == 4 ? Btn.Ghost : Btn.Secondary, null, $"0{i + 2}"))
                {
                    switch (i)
                    {
                        case 0: _mainPage = 1; break;
                        case 1: _mainPage = 2; _saveList = SaveFiles.List(); break;
                        case 2: _mainPage = 3; break;
                        case 3: OpenSettings(Menu.Main); break;
                        case 4: Application.Quit(); break;
                    }
                }
                by += bh + gap;
            }

            // 알림·오류
            float ny = by + 6;
            if (s_menuNotice.Length > 0) { GUI.Label(new Rect(lx, ny, 520, 22), s_menuNotice, Style(b, 14, UiAmber, TextAnchor.MiddleLeft)); ny += 22; }
            if (_menuError.Length > 0) GUI.Label(new Rect(lx, ny, 560, 22), _menuError, Style(b, 14, UiRed, TextAnchor.MiddleLeft));

            // 아래 왼쪽: 대원 이름표
            var tag = new Rect(lx, Screen.height - 92, 420, 64);
            Fill(tag, UiCard, 10); Outline(tag, UiLine, 1.5f, 10);
            Fill(new Rect(tag.x + 14, tag.y + 14, 36, 36), CrewColors[0], 18);
            GUI.Label(new Rect(tag.x + 14, tag.y + 14, 36, 36), _playerName.Length > 0 ? _playerName.Substring(0, 1).ToUpper() : "?", Style(b, 18, new Color(0.1f, 0.08f, 0.03f), TextAnchor.MiddleCenter, true));
            GUI.Label(new Rect(tag.x + 62, tag.y + 6, 200, 18), Loc.T("Crew name"), Style(b, 11, UiMuted, TextAnchor.MiddleLeft));
            string newName = UiTextField(new Rect(tag.x + 60, tag.y + 24, 200, 30), _playerName, 20);
            if (newName != _playerName) { _playerName = newName; _settings.PlayerName = newName; _settings.Save(); }
            bool steam = SteamService.Initialized;
            var pill = new Rect(tag.x + 272, tag.y + 20, 134, 24);
            Fill(pill, steam ? new Color(0.2f, 0.5f, 0.75f, 0.9f) : new Color(1, 1, 1, 0.1f), 12);
            GUI.Label(pill, steam ? "Steam ● " + Loc.T("online") : Loc.T("Offline (IP)"), Style(b, 11, UiCream, TextAnchor.MiddleCenter, true));
            GUI.Label(new Rect(Screen.width - 260, Screen.height - 30, 244, 20), Loc.T("Development build") + " · v0.4", Style(b, 11, new Color(1, 1, 1, 0.4f), TextAnchor.MiddleRight));

            // 오른쪽 카드
            float cw = Mathf.Min(560, Screen.width - 520), ch = Mathf.Min(520, Screen.height - 160);
            var card = new Rect(Screen.width - cw - 70, Mathf.Max(90, (Screen.height - ch) * 0.5f), cw, ch);
            switch (_mainPage)
            {
                case 1: DrawNewWorldCard(b, card); break;
                case 2: DrawLoadCard(b, card); break;
                case 3: DrawJoinCard(b, card); break;
                default: DrawWelcomeCard(b, card); break;
            }
        }

        private void DrawWelcomeCard(GUIStyle b, Rect card)
        {
            var c = Card(card, b, Loc.T("Ship's log"), "LOG 001");
            float y = c.y + 4;
            var body = Style(b, 14, UiCream, TextAnchor.UpperLeft); body.wordWrap = true;
            GUI.Label(new Rect(c.x, y, c.width, 70), Loc.T("Your raft drifts in low Earth orbit with a week of air. Catch the junk that floats past, build, research — and one day, cross to another star."), body);
            y += 82;
            (string key, string text)[] tips =
            {
                ("F", "Hold and release to throw the hook"), ("Tab", "Pack, crafting and research"),
                ("1", "Hammer: build and repair"), ("R", "Reel in your lifeline"), ("🖱", "Middle click: ping a spot for your crew"),
            };
            GUI.Label(new Rect(c.x, y, c.width, 22), Loc.T("FIRST STEPS"), Style(b, 12, UiAmber, TextAnchor.MiddleLeft, true));
            y += 28;
            foreach (var (key, text) in tips)
            {
                KeyCap(new Rect(c.x, y, key.Length > 2 ? 52 : 36, 28), key == "🖱" ? "M3" : key);
                GUI.Label(new Rect(c.x + 64, y, c.width - 64, 28), Loc.T(text), Style(b, 14, UiCream, TextAnchor.MiddleLeft));
                y += 36;
            }
            y += 6;
            var tip = new Rect(c.x, c.yMax - 64, c.width, 58);
            Fill(tip, new Color(UiTeal.r, UiTeal.g, UiTeal.b, 0.12f), 8);
            var tipStyle = Style(b, 13, UiCream, TextAnchor.MiddleLeft); tipStyle.wordWrap = true;
            GUI.Label(new Rect(tip.x + 14, tip.y, tip.width - 28, tip.height), Loc.T("Co-op: the host owns and saves the world. Up to 6 crew — invite Steam friends from the pause menu."), tipStyle);
        }

        private void DrawNewWorldCard(GUIStyle b, Rect card)
        {
            var c = Card(card, b, Loc.T("New world"), "NEW");
            float y = c.y + 6;
            GUI.Label(new Rect(c.x, y, 200, 20), Loc.T("World name"), Style(b, 12, UiMuted, TextAnchor.MiddleLeft));
            _worldName = UiTextField(new Rect(c.x, y + 22, c.width, 36), _worldName, 32);
            y += 74;
            GUI.Label(new Rect(c.x, y, 300, 24), Loc.F("Let friends join (up to {0} players)", NetSession.MaxPlayers), Style(b, 14, UiCream, TextAnchor.MiddleLeft));
            _openToFriends = UiToggle(new Rect(c.xMax - 50, y, 50, 24), _openToFriends);
            y += 40;
            GUI.Label(new Rect(c.x, y, 300, 20), Loc.T("Survival pace (host)"), Style(b, 12, UiMuted, TextAnchor.MiddleLeft));
            int pace = UiSegment(new Rect(c.x, y + 22, c.width, 34), _settings.SurvivalPace, new[] { Loc.T("Realistic ×1"), "×6", Loc.T("Adventure ×24"), Loc.T("Hard ×60") });
            if (pace != _settings.SurvivalPace) { _settings.SurvivalPace = pace; _settings.Save(); }
            var note = Style(b, 12, UiMuted, TextAnchor.UpperLeft); note.wordWrap = true;
            GUI.Label(new Rect(c.x, y + 62, c.width, 40), Loc.F("Body clock: one day of hunger and thirst takes {0}; the suit lasts {1}.",
                FormatPace(24 * 60 / _settings.Pace), FormatPace(8 * 60 / _settings.Pace)), note);
            if (UiButton(new Rect(c.x, c.yMax - 56, c.width, 52), b, Loc.T("Launch the raft"), Btn.Primary))
            {
                _players[0] = _playerName;
                BeginHost(null, _openToFriends);
            }
        }

        private void DrawLoadCard(GUIStyle b, Rect card)
        {
            var c = Card(card, b, Loc.T("Saved worlds"), $"{_saveList.Count}");
            if (_saveList.Count == 0) { GUI.Label(new Rect(c.x, c.y + 10, c.width, 24), Loc.T("(none yet)"), Style(b, 14, UiMuted, TextAnchor.MiddleLeft)); return; }
            var view = new Rect(c.x, c.y, c.width, c.height);
            float rowH = 70;
            _saveScroll = GUI.BeginScrollView(view, _saveScroll, new Rect(0, 0, c.width - 18, _saveList.Count * rowH));
            for (int i = 0; i < _saveList.Count; i++)
            {
                var info = _saveList[i];
                var r = new Rect(0, i * rowH, c.width - 22, rowH - 8);
                bool hover = r.Contains(Event.current.mousePosition);
                Fill(r, hover ? UiCard2 * new Color(1.3f, 1.3f, 1.3f, 1) : UiCard2, 8);
                if (hover) Fill(new Rect(r.x, r.y + 10, 4, r.height - 20), UiAmber, 2);
                var date = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddSeconds(Math.Min(info.GalaxyTime, 2.5e11));
                GUI.Label(new Rect(r.x + 16, r.y + 6, r.width - 140, 26), info.WorldName, Style(b, 16, UiCream, TextAnchor.MiddleLeft, true));
                GUI.Label(new Rect(r.x + 16, r.y + 32, r.width - 32, 22),
                    $"{(info.AtSun ? "Sol" : Loc.T("other star"))} · {Loc.F("galaxy {0}", date.ToString("yyyy-MM-dd"))} · {Loc.F("saved {0}", info.SavedAt.ToString("MM-dd HH:mm"))}",
                    Style(b, 12, UiMuted, TextAnchor.MiddleLeft));
                GUI.Label(new Rect(r.xMax - 110, r.y, 96, r.height), Loc.T("Load") + "  ›", Style(b, 14, hover ? UiAmber : UiMuted, TextAnchor.MiddleRight, true));
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    Sfx(SoundId.Click, 0.6f);
                    try { var loaded = SaveFiles.Load(info.FileName); _players[0] = _playerName; BeginHost(loaded, _openToFriends); }
                    catch (Exception ex) { _menuError = Loc.F("Could not load: {0}", ex.Message); }
                }
            }
            GUI.EndScrollView();
        }

        private void DrawJoinCard(GUIStyle b, Rect card)
        {
            var c = Card(card, b, Loc.T("Join a friend"), "CO-OP");
            float y = c.y + 4;
            bool steam = SteamService.Initialized;
            var box = new Rect(c.x, y, c.width, 70);
            Fill(box, steam ? new Color(0.2f, 0.5f, 0.75f, 0.18f) : new Color(1f, 0.6f, 0.2f, 0.12f), 8);
            var st = Style(b, 13, UiCream, TextAnchor.MiddleLeft); st.wordWrap = true;
            GUI.Label(new Rect(box.x + 14, box.y, box.width - 28, box.height), steam
                ? Loc.F("Steam: signed in as {0}. Friends join through Steam invites (Shift+Tab, or Invite in the pause menu).", SteamService.PersonaName)
                : Loc.F("Steam unavailable ({0}) — using direct IP connection.", SteamService.InitError), st);
            y += 86;
            GUI.Label(new Rect(c.x, y, 200, 20), Loc.T("Host address"), Style(b, 12, UiMuted, TextAnchor.MiddleLeft));
            _joinAddress = UiTextField(new Rect(c.x, y + 22, c.width - 150, 38), _joinAddress, 64);
            if (UiButton(new Rect(c.xMax - 140, y + 22, 140, 38), b, Loc.T("Join"), Btn.Primary))
            {
                _menuError = ""; s_menuNotice = "";
                BeginJoin(_joinAddress);
            }
            y += 78;
            var help = Style(b, 12, UiMuted, TextAnchor.UpperLeft); help.wordWrap = true;
            GUI.Label(new Rect(c.x, y, c.width, 90),
                Loc.T("The host's world is the one that is played and saved — like Raft.") + "\n\n" +
                Loc.F("Without Steam: on the same Wi-Fi use the host's local address; over the internet the host forwards TCP port {0}.", _port), help);
        }

        private void DrawConnecting(GUIStyle b)
        {
            Panel(new Rect(0, 0, Screen.width, Screen.height), 0.7f);
            var card = new Rect((Screen.width - 460) * 0.5f, Screen.height * 0.35f, 460, 210);
            var c = Card(card, b, _net is SteamTransport ? Loc.T("Joining through Steam…") : Loc.T("Connecting…"), "LINK");
            float t = Time.unscaledTime;
            for (int i = 0; i < 5; i++)
            {
                float a = 0.25f + 0.75f * Mathf.Clamp01(Mathf.Sin(t * 4 - i * 0.6f));
                Fill(new Rect(c.x + i * 22, c.y + 8, 14, 14), new Color(UiAmber.r, UiAmber.g, UiAmber.b, a), 7);
            }
            GUI.Label(new Rect(c.x + 120, c.y + 2, c.width - 120, 26),
                Loc.T(_net?.State == NetSession.ClientState.Connected ? "Connected — waiting for the world" : "Reaching the host"), Style(b, 13, UiMuted, TextAnchor.MiddleLeft));
            if (UiButton(new Rect(c.x, c.yMax - 46, c.width, 44), b, Loc.T("Cancel")))
            {
                _net?.Dispose(); _net = null; _menu = Menu.Main;
            }
        }

        private void DrawPause(GUIStyle b)
        {
            Panel(new Rect(0, 0, Screen.width, Screen.height), 0.35f);
            SideShade(0.85f, Mathf.Min(640, Screen.width * 0.5f));
            float lx = 64, ly = Mathf.Max(40, Screen.height * 0.08f);
            DrawLogo(b, lx, ly, 0.7f);
            bool shared = _net != null && _players.Count > 1;
            float y = ly + 130;
            Fill(new Rect(lx, y, 6, 30), UiAmber, 2);
            GUI.Label(new Rect(lx + 16, y - 2, 400, 34), Loc.T("PAUSED"), Style(b, 26, UiCream, TextAnchor.MiddleLeft, true));
            GUI.Label(new Rect(lx + 16, y + 30, 500, 20), Loc.T(shared ? "Others are still playing — the world keeps running." : "The world is paused."), Style(b, 13, UiMuted, TextAnchor.MiddleLeft));
            y += 70;
            float bw = 340, bh = 50;
            if (UiButton(new Rect(lx, y, bw, bh), b, Loc.T("Resume"), Btn.Primary)) _menu = Menu.None;
            y += bh + 10;
            if (_net is SteamTransport steamHost && steamHost.IsHost)
            {
                if (UiButton(new Rect(lx, y, bw, bh), b, Loc.T("Invite Steam friends"))) steamHost.OpenInviteDialog();
                y += bh + 10;
            }
            GUI.enabled = !IsClient;
            if (UiButton(new Rect(lx, y, bw, bh), b, IsClient ? Loc.T("Save (host only)") : Loc.F("Save '{0}'", _worldName))) SaveGame(auto: false);
            GUI.enabled = true;
            y += bh + 10;
            if (UiButton(new Rect(lx, y, bw, bh), b, Loc.T("Settings"))) OpenSettings(Menu.Pause);
            y += bh + 10;
            if (UiButton(new Rect(lx, y, bw, bh), b, Loc.T(IsClient ? "Leave the raft" : "Quit to main menu"), Btn.Danger))
            {
                if (!IsClient && !_gameOver && !_won) SaveGame(auto: true);
                LeaveToMenu(IsClient ? "" : Loc.F("Saved '{0}'", _worldName));
            }

            float cw = Mathf.Min(480, Screen.width - 500);
            DrawPartyInfo(new Rect(Screen.width - cw - 70, Mathf.Max(90, Screen.height * 0.18f), cw, Mathf.Min(440, Screen.height - 200)), b);
        }

        private void DrawPartyInfo(Rect r, GUIStyle b)
        {
            var c = Card(r, b, Loc.T("Crew"), $"{_players.Count}/{NetSession.MaxPlayers}");
            float y = c.y;
            int i = 0;
            foreach (var kv in _players)
            {
                var row = new Rect(c.x, y, c.width, 48);
                Fill(row, UiCard2, 8);
                Fill(new Rect(row.x + 10, row.y + 10, 28, 28), CrewColors[i++ % CrewColors.Length], 14);
                GUI.Label(new Rect(row.x + 10, row.y + 10, 28, 28), kv.Value.Length > 0 ? kv.Value.Substring(0, 1).ToUpper() : "?", Style(b, 14, new Color(0.1f, 0.08f, 0.03f), TextAnchor.MiddleCenter, true));
                GUI.Label(new Rect(row.x + 50, row.y, 220, row.height), kv.Value + (kv.Key == _localId ? "  " + Loc.T("(you)") : ""), Style(b, 15, UiCream, TextAnchor.MiddleLeft, true));
                float bx = row.xMax - 10;
                void Badge(string text, Color col)
                {
                    var s = Style(b, 11, new Color(0.1f, 0.08f, 0.03f), TextAnchor.MiddleCenter, true);
                    float w = s.CalcSize(new GUIContent(text)).x + 14;
                    bx -= w;
                    Fill(new Rect(bx, row.y + 14, w, 20), col, 10);
                    GUI.Label(new Rect(bx, row.y + 14, w, 20), text, s);
                    bx -= 6;
                }
                if (kv.Key == _helmId) Badge(Loc.T("pilot"), UiTeal);
                if (kv.Key == 0) Badge(Loc.T("host"), UiAmber);
                y += 54;
            }
            for (int k = _players.Count; k < NetSession.MaxPlayers && y + 48 < c.yMax - 50; k++)
            {
                var row = new Rect(c.x, y, c.width, 40);
                Outline(row, new Color(1, 1, 1, 0.08f), 1.5f, 8);
                GUI.Label(row, Loc.T("empty bunk"), Style(b, 12, new Color(1, 1, 1, 0.3f)));
                y += 46;
            }
            var info = Style(b, 12, UiMuted, TextAnchor.MiddleLeft); info.wordWrap = true;
            var foot = new Rect(c.x, c.yMax - 44, c.width, 44);
            if (_net is NetSession tcp && tcp.IsHost)
            {
                var addrs = NetSession.LocalAddresses();
                GUI.Label(foot, Loc.F("Friends join with: {0}", $"{(addrs.Count > 0 ? string.Join("  /  ", addrs) : "IP")}  (port {tcp.Port})"), info);
            }
            else if (_net is SteamTransport st && st.IsHost) GUI.Label(foot, st.ConnectInfo, info);
            else if (_net == null) GUI.Label(foot, Loc.T("Solo world (not open to friends)."), info);
        }

        /// <summary>승무원 이름표</summary>
        private void DrawCrewLabels(GUIStyle baseStyle)
        {
            if (_players.Count <= 1) return;
            var s = new GUIStyle(baseStyle) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
            int slot = 0;
            foreach (var kv in _players)
            {
                int i = slot++;
                if (kv.Key == _localId && FirstPerson) continue; // 1인칭인 나 자신은 이름표 없음
                Vector3 sp = _cam.WorldToScreenPoint(_model.CrewWorldPosition(i));
                if (sp.z <= 0.5f || sp.x < 0 || sp.x > Screen.width || sp.y < 0 || sp.y > Screen.height) continue;
                s.normal.textColor = kv.Key == _localId ? new Color(0.5f, 1f, 0.6f) : Color.white;
                GUI.Label(new Rect(sp.x - 90, Screen.height - sp.y - 22, 180, 18),
                          kv.Value + (kv.Key == _helmId ? $" ({Loc.T("pilot")})" : ""), s);
            }
        }

        private int PilotSlot()
        {
            int slot = 0;
            foreach (var kv in _players) { if (kv.Key == _helmId) return slot; slot++; }
            return 0;
        }

        private void OnDestroyNet()
        {
            SteamService.JoinLobbyRequested -= OnSteamJoinRequested;
            _net?.Dispose();
            _net = null;
        }
    }
}
