using System;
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

        private enum Cmd : byte { SetWarp, SetTarget, ToggleAutopilot, SetSas, Hook, ToggleDrill, Build, Travel, TakeHelm, UseItem, Refill, Deposit, Take, Place, Demolish }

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
            if (_cmdJoin) { BeginJoin(_cmdJoinAddress); return; }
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
            if (args.Length <= 1 || (args.Length == 2 && args[1] == "-steam")) _menu = Menu.Main; // 일반 실행: 메인 메뉴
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
            if (loaded != null) RestoreCrew(loaded);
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
                    if (_debris.TryHook(_shipPos)) { _hookerId = from; ShowMessage("{0} threw the hook!", NameOf(from)); }
                    else
                    {
                        var n = _debris.Nearest(_shipPos, out double d);
                        if (n == null) NotifyPlayer(from, "No debris nearby");
                        else NotifyPlayer(from, "Nearest debris {0} m — hook reaches {1} m", d.ToString("N0"), DebrisField.HookRange.ToString("N0"));
                    }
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
            Array.Copy(_objectivesProgress, s.Objectives, Math.Min(_objectivesProgress.Length, s.Objectives.Length));
            foreach (var kv in _players) s.CrewNames.Add(kv.Value);
            CaptureCrew(s);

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

        private void DrawMenus(GUIStyle baseStyle)
        {
            if (_menu == Menu.None) return;
            if (_menu == Menu.Settings)
            {
                Panel(new Rect(0, 0, Screen.width, Screen.height), _settingsReturn == Menu.Main ? 0.85f : 0.55f);
                DrawSettings(baseStyle);
                return;
            }
            Panel(new Rect(0, 0, Screen.width, Screen.height), _menu == Menu.Pause ? 0.55f : 0.8f);
            var title = new GUIStyle(baseStyle) { fontSize = 42, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            var sub = new GUIStyle(baseStyle) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            sub.normal.textColor = new Color(0.7f, 0.75f, 0.85f);
            var label = new GUIStyle(baseStyle) { fontSize = 14 };
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 15 };
            var field = new GUIStyle(GUI.skin.textField) { fontSize = 15 };
            float cx = Screen.width * 0.5f;

            if (_menu == Menu.Connecting)
            {
                GUI.Label(new Rect(0, Screen.height * 0.4f, Screen.width, 40),
                          _net is SteamTransport ? Loc.T("Joining through Steam…") : Loc.T("Connecting…"), new GUIStyle(title) { fontSize = 26 });
                GUI.Label(new Rect(0, Screen.height * 0.4f + 46, Screen.width, 24),
                          Loc.T(_net?.State == NetSession.ClientState.Connected ? "Connected — waiting for the world" : "Reaching the host"), sub);
                if (GUI.Button(new Rect(cx - 80, Screen.height * 0.4f + 90, 160, 34), Loc.T("Cancel"), btn))
                {
                    _net?.Dispose(); _net = null; _menu = Menu.Main;
                }
                return;
            }

            if (_menu == Menu.Pause)
            {
                GUI.Label(new Rect(0, 80, Screen.width, 50), Loc.T("PAUSED"), new GUIStyle(title) { fontSize = 32 });
                bool shared = _net != null && _players.Count > 1;
                GUI.Label(new Rect(0, 126, Screen.width, 22), Loc.T(shared ? "Others are still playing — the world keeps running." : "The world is paused."), sub);
                float y = 166;
                if (GUI.Button(new Rect(cx - 150, y, 300, 38), Loc.T("Resume"), btn)) _menu = Menu.None;
                y += 46;
                if (_net is SteamTransport steamHost && steamHost.IsHost)
                {
                    if (GUI.Button(new Rect(cx - 150, y, 300, 38), Loc.T("Invite Steam friends"), btn)) steamHost.OpenInviteDialog();
                    y += 46;
                }
                GUI.enabled = !IsClient;
                if (GUI.Button(new Rect(cx - 150, y, 300, 38), IsClient ? Loc.T("Save (host only)") : Loc.F("Save '{0}'", _worldName), btn)) SaveGame(auto: false);
                GUI.enabled = true;
                y += 46;
                if (GUI.Button(new Rect(cx - 150, y, 300, 38), Loc.T("Settings"), btn)) OpenSettings(Menu.Pause);
                y += 46;
                if (GUI.Button(new Rect(cx - 150, y, 300, 38), Loc.T(IsClient ? "Leave the raft" : "Quit to main menu"), btn))
                {
                    if (!IsClient && !_gameOver && !_won) SaveGame(auto: true);
                    LeaveToMenu(IsClient ? "" : Loc.F("Saved '{0}'", _worldName));
                }
                y += 58;
                DrawPartyInfo(new Rect(cx - 280, y, 560, 230), label);
                return;
            }

            // ---- 메인 메뉴 ----
            GUI.Label(new Rect(0, 46, Screen.width, 60), "PROPER TIME", title);
            GUI.Label(new Rect(0, 104, Screen.width, 22), Loc.T("A raft between the stars — real orbits, real relativity"), sub);
            float noticeY = 130;
            if (s_menuNotice.Length > 0)
            {
                var n = new GUIStyle(sub) { fontSize = 15 }; n.normal.textColor = new Color(1f, 0.8f, 0.4f);
                GUI.Label(new Rect(0, noticeY, Screen.width, 22), s_menuNotice, n);
                noticeY += 22;
            }
            if (_menuError.Length > 0)
            {
                var e = new GUIStyle(sub) { fontSize = 15 }; e.normal.textColor = new Color(1f, 0.45f, 0.35f);
                GUI.Label(new Rect(0, noticeY, Screen.width, 22), _menuError, e);
            }

            float top = 186, colW = 400, gap = 30;
            float leftX = cx - colW - gap * 0.5f, rightX = cx + gap * 0.5f;
            GUI.Label(new Rect(leftX, top, 120, 24), Loc.T("Your name"), label);
            string newName = GUI.TextField(new Rect(leftX + 120, top - 2, colW - 120, 28), _playerName, 20, field);
            if (newName != _playerName) { _playerName = newName; _settings.PlayerName = newName; _settings.Save(); }

            // 왼쪽: 새 세계 / 저장된 세계 (호스트)
            float y2 = top + 44;
            GUI.Label(new Rect(leftX, y2, colW, 24), Loc.T("HOST A RAFT (you own and save the world)"), new GUIStyle(label) { fontStyle = FontStyle.Bold });
            y2 += 28;
            GUI.Label(new Rect(leftX, y2, 120, 24), Loc.T("World name"), label);
            _worldName = GUI.TextField(new Rect(leftX + 120, y2 - 2, colW - 120, 28), _worldName, 32, field);
            y2 += 34;
            _openToFriends = GUI.Toggle(new Rect(leftX, y2, colW, 24), _openToFriends, "  " + Loc.F("Let friends join (up to {0} players)", NetSession.MaxPlayers));
            y2 += 32;
            if (GUI.Button(new Rect(leftX, y2, colW, 38), Loc.T("New world"), btn))
            {
                _players[0] = _playerName;
                BeginHost(null, _openToFriends);
            }
            y2 += 50;
            GUI.Label(new Rect(leftX, y2, colW, 22), Loc.T("Saved worlds"), label);
            y2 += 24;
            _saveList ??= SaveFiles.List();
            var view = new Rect(leftX, y2, colW, Screen.height - y2 - 90);
            var content = new Rect(0, 0, colW - 20, Math.Max(_saveList.Count * 40, 30));
            _saveScroll = GUI.BeginScrollView(view, _saveScroll, content);
            if (_saveList.Count == 0) GUI.Label(new Rect(4, 4, colW, 22), Loc.T("(none yet)"), label);
            for (int i = 0; i < _saveList.Count; i++)
            {
                var info = _saveList[i];
                var date = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddSeconds(Math.Min(info.GalaxyTime, 2.5e11));
                string text = $"{info.WorldName}   ·   {Loc.F("galaxy {0}", date.ToString("yyyy-MM-dd"))}   ·   {(info.AtSun ? "Sol" : Loc.T("other star"))}   ·   {Loc.F("saved {0}", info.SavedAt.ToString("MM-dd HH:mm"))}";
                if (GUI.Button(new Rect(0, i * 40, content.width, 36), text, new GUIStyle(btn) { fontSize = 12, alignment = TextAnchor.MiddleLeft }))
                {
                    try
                    {
                        var loaded = SaveFiles.Load(info.FileName);
                        _players[0] = _playerName;
                        BeginHost(loaded, _openToFriends);
                    }
                    catch (Exception ex) { _menuError = Loc.F("Could not load: {0}", ex.Message); }
                }
            }
            GUI.EndScrollView();

            // 오른쪽: 참가
            float y3 = top + 44;
            GUI.Label(new Rect(rightX, y3, colW, 24), Loc.T("JOIN A FRIEND'S RAFT"), new GUIStyle(label) { fontStyle = FontStyle.Bold });
            y3 += 30;
            var help = new GUIStyle(label) { fontSize = 13, wordWrap = true };
            help.normal.textColor = new Color(0.75f, 0.78f, 0.85f);
            var steamStyle = new GUIStyle(help) { fontSize = 14 };
            steamStyle.normal.textColor = SteamService.Initialized ? new Color(0.55f, 0.85f, 1f) : new Color(1f, 0.75f, 0.45f);
            string steamLine = SteamService.Initialized
                ? Loc.F("Steam: signed in as {0}. Friends join through Steam invites (Shift+Tab, or Invite in the pause menu).", SteamService.PersonaName)
                : Loc.F("Steam unavailable ({0}) — using direct IP connection.", SteamService.InitError);
            GUI.Label(new Rect(rightX, y3, colW, 60), steamLine, steamStyle);
            y3 += 66;
            GUI.Label(new Rect(rightX, y3, 120, 24), Loc.T("Host address"), label);
            _joinAddress = GUI.TextField(new Rect(rightX + 120, y3 - 2, colW - 120, 28), _joinAddress, 64, field);
            y3 += 40;
            if (GUI.Button(new Rect(rightX, y3, colW, 38), Loc.T("Join by address"), btn))
            {
                _menuError = "";
                s_menuNotice = "";
                BeginJoin(_joinAddress);
            }
            y3 += 52;
            GUI.Label(new Rect(rightX, y3, colW, 120),
                Loc.T("The host's world is the one that is played and saved — like Raft.") + "\n" +
                Loc.F("Without Steam: on the same Wi-Fi use the host's local address; over the internet the host forwards TCP port {0}.", _port), help);

            // 아래: 설정 · 종료
            float by = Screen.height - 70;
            if (GUI.Button(new Rect(cx - 210, by, 200, 40), Loc.T("Settings"), btn)) OpenSettings(Menu.Main);
            if (GUI.Button(new Rect(cx + 10, by, 200, 40), Loc.T("Quit game"), btn)) Application.Quit();
        }

        private void DrawPartyInfo(Rect r, GUIStyle label)
        {
            Panel(r, 0.5f);
            float y = r.y + 8;
            var bold = new GUIStyle(label) { fontStyle = FontStyle.Bold };
            GUI.Label(new Rect(r.x + 12, y, r.width, 22), Loc.F("CREW {0}/{1}  ·  world '{2}'", _players.Count, NetSession.MaxPlayers, _worldName), bold);
            y += 26;
            foreach (var kv in _players)
            {
                string role = Loc.T(kv.Key == 0 ? "host" : "crew") + (kv.Key == _helmId ? ", " + Loc.T("pilot") : "") + (kv.Key == _localId ? "  " + Loc.T("(you)") : "");
                GUI.Label(new Rect(r.x + 20, y, r.width, 20), $"{kv.Value}   — {role}", label);
                y += 20;
            }
            y += 6;
            var wrap = new GUIStyle(label) { wordWrap = true };
            if (_net is NetSession tcp && tcp.IsHost)
            {
                var addrs = NetSession.LocalAddresses();
                GUI.Label(new Rect(r.x + 12, y, r.width - 20, 44),
                    Loc.F("Friends join with: {0}", $"{(addrs.Count > 0 ? string.Join("  /  ", addrs) : "IP")}  (port {tcp.Port})"), wrap);
            }
            else if (_net is SteamTransport st && st.IsHost)
                GUI.Label(new Rect(r.x + 12, y, r.width - 20, 44), st.ConnectInfo, wrap);
            else if (_net == null)
                GUI.Label(new Rect(r.x + 12, y, r.width - 20, 22), Loc.T("Solo world (not open to friends)."), label);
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
