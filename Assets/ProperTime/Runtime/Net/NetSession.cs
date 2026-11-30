using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace ProperTime.Net
{
    public enum MessageKind : byte
    {
        Hello = 1,       // 참가자 → 호스트: 프로토콜 버전, 이름
        Welcome = 2,     // 호스트 → 참가자: 배정된 플레이어 번호
        Reject = 3,      // 호스트 → 참가자: 거절 사유
        Snapshot = 4,    // 호스트 → 모두: 세계 상태
        Command = 5,     // 참가자 → 호스트: 행동 요청
        PilotInput = 6,  // 조종사 → 호스트: 조종 입력
        Toast = 7,       // 호스트 → 모두: 알림 메시지 (번역 가능한 형식 + 인자)
        Avatar = 8,      // 참가자 → 호스트: 내 캐릭터 위치 (갑판 기준)
    }

    /// <summary>
    /// 호스트 권한형(래프트와 같은 구조) 네트워크 연결. TCP + 길이 접두 메시지.
    ///   호스트: 플레이어 0. 최대 MaxPlayers명 (호스트 포함). 초과 접속은 거절.
    ///   참가자: 호스트 하나에만 연결.
    /// 수신은 백그라운드 스레드에서 큐에 쌓고, 게임은 메인 스레드에서 TryReceive로 꺼내 처리한다.
    /// 나중에 스팀 네트워킹(로비·친구 초대)으로 바꿀 때는 이 클래스만 교체하면 된다.
    /// </summary>
    public sealed class NetSession : INetTransport
    {
        public const int DefaultPort = 27515;
        public const int MaxPlayers = 6;
        public const int ProtocolVersion = 1;
        private const int MaxMessageBytes = 8 * 1024 * 1024;

        public struct Message { public int From; public MessageKind Kind; public byte[] Payload; }
        public struct PeerEvent { public int Id; public bool Connected; }
        public enum ClientState { Connecting, Connected, Failed, Disconnected }

        private sealed class Peer
        {
            public int Id;
            public TcpClient Client;
            public NetworkStream Stream;
            public readonly object WriteLock = new object();
            public volatile bool Alive = true;
        }

        public bool IsHost { get; }
        public int LocalId { get; set; }          // 호스트 0, 참가자는 Welcome으로 받는다
        private volatile ClientState _state;
        public ClientState State { get => _state; private set => _state = value; }
        public string ConnectInfo => IsHost ? $"port {Port}" : "";
        public void Poll() { } // TCP는 백그라운드 스레드가 수신한다
        public string Error { get; private set; }
        public int Port { get; private set; }

        private readonly ConcurrentQueue<Message> _incoming = new ConcurrentQueue<Message>();
        private readonly ConcurrentQueue<PeerEvent> _events = new ConcurrentQueue<PeerEvent>();
        private readonly Dictionary<int, Peer> _peers = new Dictionary<int, Peer>();
        private readonly object _peersLock = new object();
        private TcpListener _listener;
        private Peer _server;
        private int _nextId = 1;
        private volatile bool _running = true;

        private NetSession(bool host) { IsHost = host; }

        // ---------------- 시작 ----------------

        /// <summary>방 만들기. bind = null이면 모든 네트워크(친구 접속용), Loopback이면 이 PC만.</summary>
        public static NetSession StartHost(int port = DefaultPort, IPAddress bind = null)
        {
            var s = new NetSession(true) { LocalId = 0, State = ClientState.Connected };
            s._listener = new TcpListener(bind ?? IPAddress.Any, port);
            s._listener.Start();
            s.Port = ((IPEndPoint)s._listener.LocalEndpoint).Port;
            new Thread(s.AcceptLoop) { IsBackground = true, Name = "ProperTime host accept" }.Start();
            return s;
        }

        /// <summary>방 참가 (연결은 백그라운드에서. State로 진행 상황 확인)</summary>
        public static NetSession Join(string host, int port = DefaultPort, int timeoutMs = 5000)
        {
            var s = new NetSession(false) { State = ClientState.Connecting, Port = port };
            Task.Run(() =>
            {
                try
                {
                    var c = new TcpClient { NoDelay = true };
                    var connect = c.ConnectAsync(host, port);
                    if (!connect.Wait(timeoutMs)) throw new TimeoutException($"No answer from {host}:{port}");
                    if (connect.IsFaulted) throw connect.Exception?.InnerException ?? new IOException("Connect failed");
                    s._server = new Peer { Id = 0, Client = c, Stream = c.GetStream() };
                    s.State = ClientState.Connected;
                    s.ReadLoop(s._server);
                }
                catch (Exception e)
                {
                    s.Error = e.InnerException?.Message ?? e.Message;
                    s.State = ClientState.Failed;
                }
            });
            return s;
        }

        // ---------------- 호스트 ----------------

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient c;
                try { c = _listener.AcceptTcpClient(); }
                catch { break; } // 리스너 종료
                c.NoDelay = true;
                var peer = new Peer { Client = c, Stream = c.GetStream() };
                lock (_peersLock)
                {
                    if (_peers.Count >= MaxPlayers - 1)
                    {
                        WriteFrame(peer, MessageKind.Reject, System.Text.Encoding.UTF8.GetBytes($"The raft is full ({MaxPlayers} players max)."));
                        Close(peer);
                        continue;
                    }
                    peer.Id = _nextId++;
                    _peers[peer.Id] = peer;
                }
                _events.Enqueue(new PeerEvent { Id = peer.Id, Connected = true });
                new Thread(() => ReadLoop(peer)) { IsBackground = true, Name = $"ProperTime peer {peer.Id}" }.Start();
            }
        }

        public int PeerCount { get { lock (_peersLock) return _peers.Count; } }

        public List<int> PeerIds { get { lock (_peersLock) return new List<int>(_peers.Keys); } }

        public void Kick(int id)
        {
            Peer p;
            lock (_peersLock) { if (!_peers.TryGetValue(id, out p)) return; _peers.Remove(id); }
            Close(p);
        }

        // ---------------- 송수신 ----------------

        private void ReadLoop(Peer p)
        {
            var header = new byte[4];
            try
            {
                while (_running && p.Alive)
                {
                    ReadExactly(p.Stream, header, 4);
                    int len = BitConverter.ToInt32(header, 0);
                    if (len < 1 || len > MaxMessageBytes) throw new InvalidDataException($"Bad message length {len}");
                    var body = new byte[len];
                    ReadExactly(p.Stream, body, len);
                    var payload = new byte[len - 1];
                    Buffer.BlockCopy(body, 1, payload, 0, len - 1);
                    _incoming.Enqueue(new Message { From = p.Id, Kind = (MessageKind)body[0], Payload = payload });
                }
            }
            catch (Exception e)
            {
                if (!IsHost && _running) Error = e.Message;
            }
            p.Alive = false;
            if (IsHost)
            {
                bool removed;
                lock (_peersLock) removed = _peers.Remove(p.Id);
                if (removed) _events.Enqueue(new PeerEvent { Id = p.Id, Connected = false });
                Close(p);
            }
            else if (_running) State = ClientState.Disconnected;
        }

        private static void ReadExactly(Stream s, byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int n = s.Read(buf, off, count - off);
                if (n <= 0) throw new EndOfStreamException("Connection closed");
                off += n;
            }
        }

        private static void WriteFrame(Peer p, MessageKind kind, byte[] payload)
        {
            if (p == null || !p.Alive) return;
            try
            {
                lock (p.WriteLock)
                {
                    var header = BitConverter.GetBytes(payload.Length + 1);
                    p.Stream.Write(header, 0, 4);
                    p.Stream.WriteByte((byte)kind);
                    p.Stream.Write(payload, 0, payload.Length);
                }
            }
            catch { p.Alive = false; }
        }

        public void SendToHost(MessageKind kind, byte[] payload) => WriteFrame(_server, kind, payload);

        public void SendTo(int id, MessageKind kind, byte[] payload)
        {
            Peer p;
            lock (_peersLock) _peers.TryGetValue(id, out p);
            WriteFrame(p, kind, payload);
        }

        public void Broadcast(MessageKind kind, byte[] payload)
        {
            List<Peer> list;
            lock (_peersLock) list = new List<Peer>(_peers.Values);
            foreach (var p in list) WriteFrame(p, kind, payload);
        }

        public bool TryReceive(out Message m) => _incoming.TryDequeue(out m);
        public bool TryPeerEvent(out PeerEvent e) => _events.TryDequeue(out e);

        // ---------------- 종료 ----------------

        private static void Close(Peer p)
        {
            if (p == null) return;
            p.Alive = false;
            try { p.Stream?.Close(); } catch { }
            try { p.Client?.Close(); } catch { }
        }

        public void Dispose()
        {
            _running = false;
            try { _listener?.Stop(); } catch { }
            Close(_server);
            List<Peer> list;
            lock (_peersLock) { list = new List<Peer>(_peers.Values); _peers.Clear(); }
            foreach (var p in list) Close(p);
        }

        /// <summary>이 PC의 LAN IP 주소 목록 (친구에게 알려 줄 주소)</summary>
        public static List<string> LocalAddresses()
        {
            var list = new List<string>();
            try
            {
                foreach (var a in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) list.Add(a.ToString());
            }
            catch { }
            return list;
        }
    }
}
