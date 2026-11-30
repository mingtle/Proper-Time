using System;

namespace ProperTime.Net
{
    /// <summary>
    /// 게임이 쓰는 통신 방식. 구현: NetSession (IP 직접 접속, TCP) / SteamTransport (스팀 로비·P2P 중계).
    /// 게임 코드는 이 인터페이스만 쓰므로 접속 방식에 상관없이 똑같이 동작한다.
    /// </summary>
    public interface INetTransport : IDisposable
    {
        bool IsHost { get; }
        int LocalId { get; set; }
        NetSession.ClientState State { get; }
        string Error { get; }
        /// <summary>친구에게 알려 줄 접속 정보 (UI 표시용)</summary>
        string ConnectInfo { get; }
        int PeerCount { get; }
        /// <summary>매 프레임 호출 (스팀은 콜백·수신을 여기서 처리)</summary>
        void Poll();
        void SendToHost(MessageKind kind, byte[] payload);
        void SendTo(int id, MessageKind kind, byte[] payload);
        void Broadcast(MessageKind kind, byte[] payload);
        void Kick(int id);
        bool TryReceive(out NetSession.Message m);
        bool TryPeerEvent(out NetSession.PeerEvent e);
    }
}
