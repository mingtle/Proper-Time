using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Steamworks;

namespace ProperTime.Net
{
    /// <summary>
    /// 스팀 통신: 로비(친구 초대) + Steam Networking Sockets P2P (스팀 중계, 공유기 설정 불필요).
    ///   호스트: 친구 전용 로비를 만들고(최대 6명) P2P 수신 소켓을 연다. 친구는 오버레이 초대로 들어온다.
    ///   참가자: 로비에 들어가 로비 주인(호스트)에게 P2P로 연결한다.
    /// 메시지 = [종류 1바이트][내용]. 모두 신뢰성 있는 순서 보장 전송.
    /// 스팀 콜백은 메인 스레드에서 Poll()로 처리한다.
    /// </summary>
    public sealed class SteamTransport : INetTransport
    {
        public bool IsHost { get; }
        public int LocalId { get; set; }
        public NetSession.ClientState State { get; private set; }
        public string Error { get; private set; }
        public CSteamID Lobby { get; private set; } = CSteamID.Nil;
        public string ConnectInfo => IsHost ? (Lobby.IsValid() ? "Steam lobby (invite friends with Shift+Tab or the Invite button)" : "creating Steam lobby…") : "";

        private readonly Queue<NetSession.Message> _incoming = new Queue<NetSession.Message>();
        private readonly Queue<NetSession.PeerEvent> _events = new Queue<NetSession.PeerEvent>();
        private readonly Dictionary<int, HSteamNetConnection> _peers = new Dictionary<int, HSteamNetConnection>();
        private readonly Dictionary<uint, int> _connToId = new Dictionary<uint, int>();
        private HSteamListenSocket _listen = HSteamListenSocket.Invalid;
        private HSteamNetConnection _server = HSteamNetConnection.Invalid;
        private int _nextId = 1;
        private readonly int _maxPlayers;
        private readonly string _worldName;

        private Callback<SteamNetConnectionStatusChangedCallback_t> _statusChanged;
        private CallResult<LobbyCreated_t> _lobbyCreated;
        private CallResult<LobbyEnter_t> _lobbyEntered;
        private readonly IntPtr[] _recv = new IntPtr[64];

        private SteamTransport(bool host, int maxPlayers, string worldName)
        {
            IsHost = host;
            _maxPlayers = maxPlayers;
            _worldName = worldName;
            _statusChanged = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnStatusChanged);
        }

        // ---------------- 시작 ----------------

        public static SteamTransport Host(string worldName, int maxPlayers = NetSession.MaxPlayers)
        {
            var t = new SteamTransport(true, maxPlayers, worldName) { LocalId = 0, State = NetSession.ClientState.Connected };
            t._listen = SteamNetworkingSockets.CreateListenSocketP2P(0, 0, null);
            t._lobbyCreated = CallResult<LobbyCreated_t>.Create(t.OnLobbyCreated);
            t._lobbyCreated.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, maxPlayers));
            return t;
        }

        public static SteamTransport JoinLobby(CSteamID lobby)
        {
            var t = new SteamTransport(false, NetSession.MaxPlayers, "") { State = NetSession.ClientState.Connecting, Lobby = lobby };
            t._lobbyEntered = CallResult<LobbyEnter_t>.Create(t.OnLobbyEntered);
            t._lobbyEntered.Set(SteamMatchmaking.JoinLobby(lobby));
            return t;
        }

        private void OnLobbyCreated(LobbyCreated_t r, bool ioFailure)
        {
            if (ioFailure || r.m_eResult != EResult.k_EResultOK) { Error = $"Could not create Steam lobby ({r.m_eResult})"; return; }
            Lobby = new CSteamID(r.m_ulSteamIDLobby);
            SteamMatchmaking.SetLobbyData(Lobby, "game", SteamService.LobbyTag);
            SteamMatchmaking.SetLobbyData(Lobby, "world", _worldName ?? "");
            SteamMatchmaking.SetLobbyData(Lobby, "protocol", NetSession.ProtocolVersion.ToString());
            UnityEngine.Debug.Log($"[ProperTime] Steam lobby {Lobby.m_SteamID} created");
        }

        private void OnLobbyEntered(LobbyEnter_t r, bool ioFailure)
        {
            if (ioFailure || r.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                var resp = (EChatRoomEnterResponse)r.m_EChatRoomEnterResponse;
                Error = resp == EChatRoomEnterResponse.k_EChatRoomEnterResponseFull
                    ? $"The raft is full ({_maxPlayers} players max)." : $"Could not enter the lobby ({resp})";
                State = NetSession.ClientState.Failed;
                return;
            }
            Lobby = new CSteamID(r.m_ulSteamIDLobby);
            if (SteamMatchmaking.GetLobbyData(Lobby, "game") != SteamService.LobbyTag)
            {
                Error = "That lobby is not a Proper Time game.";
                State = NetSession.ClientState.Failed;
                return;
            }
            var owner = SteamMatchmaking.GetLobbyOwner(Lobby);
            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID(owner);
            _server = SteamNetworkingSockets.ConnectP2P(ref identity, 0, 0, null);
        }

        // ---------------- 연결 상태 ----------------

        private void OnStatusChanged(SteamNetConnectionStatusChangedCallback_t cb)
        {
            var conn = cb.m_hConn;
            var state = cb.m_info.m_eState;

            if (IsHost)
            {
                switch (state)
                {
                    case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting:
                        if (cb.m_info.m_hListenSocket != _listen) return;
                        if (_peers.Count >= _maxPlayers - 1)
                        {
                            SteamNetworkingSockets.CloseConnection(conn, 0, "full", false);
                            return;
                        }
                        SteamNetworkingSockets.AcceptConnection(conn);
                        break;
                    case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                        if (_connToId.ContainsKey(conn.m_HSteamNetConnection)) return;
                        int id = _nextId++;
                        _peers[id] = conn;
                        _connToId[conn.m_HSteamNetConnection] = id;
                        _events.Enqueue(new NetSession.PeerEvent { Id = id, Connected = true });
                        break;
                    case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                    case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                        if (_connToId.TryGetValue(conn.m_HSteamNetConnection, out int gone))
                        {
                            _connToId.Remove(conn.m_HSteamNetConnection);
                            _peers.Remove(gone);
                            _events.Enqueue(new NetSession.PeerEvent { Id = gone, Connected = false });
                        }
                        SteamNetworkingSockets.CloseConnection(conn, 0, null, false);
                        break;
                }
            }
            else if (conn == _server)
            {
                switch (state)
                {
                    case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                        State = NetSession.ClientState.Connected;
                        break;
                    case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                    case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                        bool wasConnected = State == NetSession.ClientState.Connected;
                        Error = cb.m_info.m_eEndReason == 0 ? "Connection closed" : $"Connection closed (reason {cb.m_info.m_eEndReason})";
                        State = wasConnected ? NetSession.ClientState.Disconnected : NetSession.ClientState.Failed;
                        SteamNetworkingSockets.CloseConnection(conn, 0, null, false);
                        _server = HSteamNetConnection.Invalid;
                        break;
                }
            }
        }

        // ---------------- 송수신 ----------------

        public void Poll()
        {
            SteamService.RunCallbacks();
            if (IsHost) foreach (var kv in _peers) Receive(kv.Value, kv.Key);
            else if (_server != HSteamNetConnection.Invalid) Receive(_server, 0);
        }

        private void Receive(HSteamNetConnection conn, int from)
        {
            int n;
            while ((n = SteamNetworkingSockets.ReceiveMessagesOnConnection(conn, _recv, _recv.Length)) > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    var msg = Marshal.PtrToStructure<SteamNetworkingMessage_t>(_recv[i]);
                    if (msg.m_cbSize >= 1)
                    {
                        var data = new byte[msg.m_cbSize];
                        Marshal.Copy(msg.m_pData, data, 0, msg.m_cbSize);
                        var payload = new byte[data.Length - 1];
                        Buffer.BlockCopy(data, 1, payload, 0, payload.Length);
                        _incoming.Enqueue(new NetSession.Message { From = from, Kind = (MessageKind)data[0], Payload = payload });
                    }
                    SteamNetworkingMessage_t.Release(_recv[i]);
                }
            }
        }

        private static void Send(HSteamNetConnection conn, MessageKind kind, byte[] payload)
        {
            if (conn == HSteamNetConnection.Invalid) return;
            var data = new byte[payload.Length + 1];
            data[0] = (byte)kind;
            Buffer.BlockCopy(payload, 0, data, 1, payload.Length);
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                SteamNetworkingSockets.SendMessageToConnection(conn, handle.AddrOfPinnedObject(), (uint)data.Length,
                                                               Constants.k_nSteamNetworkingSend_Reliable, out _);
            }
            finally { handle.Free(); }
        }

        public void SendToHost(MessageKind kind, byte[] payload) => Send(_server, kind, payload);

        public void SendTo(int id, MessageKind kind, byte[] payload)
        {
            if (_peers.TryGetValue(id, out var c)) Send(c, kind, payload);
        }

        public void Broadcast(MessageKind kind, byte[] payload)
        {
            foreach (var c in _peers.Values) Send(c, kind, payload);
        }

        public void Kick(int id)
        {
            if (!_peers.TryGetValue(id, out var c)) return;
            _peers.Remove(id);
            _connToId.Remove(c.m_HSteamNetConnection);
            SteamNetworkingSockets.CloseConnection(c, 0, "kicked", true);
        }

        public int PeerCount => _peers.Count;
        public bool TryReceive(out NetSession.Message m)
        {
            if (_incoming.Count > 0) { m = _incoming.Dequeue(); return true; }
            m = default;
            return false;
        }
        public bool TryPeerEvent(out NetSession.PeerEvent e) { if (_events.Count > 0) { e = _events.Dequeue(); return true; } e = default; return false; }

        /// <summary>스팀 오버레이의 친구 초대 창을 연다</summary>
        public void OpenInviteDialog()
        {
            if (Lobby.IsValid()) SteamFriends.ActivateGameOverlayInviteDialog(Lobby);
        }

        public void Dispose()
        {
            foreach (var c in _peers.Values) SteamNetworkingSockets.CloseConnection(c, 0, "host left", true);
            _peers.Clear();
            if (_server != HSteamNetConnection.Invalid) SteamNetworkingSockets.CloseConnection(_server, 0, "left", true);
            if (_listen != HSteamListenSocket.Invalid) SteamNetworkingSockets.CloseListenSocket(_listen);
            if (Lobby.IsValid()) SteamMatchmaking.LeaveLobby(Lobby);
            _statusChanged?.Dispose();
            _lobbyCreated?.Dispose();
            _lobbyEntered?.Dispose();
        }
    }
}
