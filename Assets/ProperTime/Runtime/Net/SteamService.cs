using System;
using Steamworks;
using UnityEngine;

namespace ProperTime.Net
{
    /// <summary>
    /// 스팀 연결 관리: 초기화, 콜백 처리, 친구 초대로 들어온 참가 요청.
    /// 개발 중에는 Valve 테스트 앱 ID 480 (steam_appid.txt). 스팀 출시 등록 후 실제 앱 ID로 바꾼다.
    /// 스팀이 꺼져 있거나 설치되지 않았으면 Initialized = false → 게임은 IP 직접 접속으로 동작한다.
    /// </summary>
    public static class SteamService
    {
        public const uint DevAppId = 480;
        public const string LobbyTag = "ProperTime"; // 테스트 앱 480은 여러 게임이 같이 쓰므로 로비에 표시

        public static bool Initialized { get; private set; }
        public static string PersonaName { get; private set; } = "";
        public static string InitError { get; private set; } = "";

        /// <summary>친구 초대 수락(게임 실행 중) 또는 실행 인자(+connect_lobby)로 들어온 로비</summary>
        public static event Action<CSteamID> JoinLobbyRequested;

        private static Callback<GameLobbyJoinRequested_t> _joinRequested;
        private static bool _tried;

        public static bool Init()
        {
            if (_tried) return Initialized;
            _tried = true;
            try
            {
                if (!Packsize.Test()) { InitError = "Steamworks packsize mismatch"; return false; }
                if (!DllCheck.Test()) { InitError = "Steamworks DLL mismatch"; return false; }
                Initialized = SteamAPI.Init();
                if (!Initialized) { InitError = "Steam is not running (or not logged in)"; return false; }
                PersonaName = SteamFriends.GetPersonaName();
                SteamNetworkingUtils.InitRelayNetworkAccess(); // 스팀 중계망: 공유기 설정 없이 P2P 연결
                _joinRequested = Callback<GameLobbyJoinRequested_t>.Create(r => JoinLobbyRequested?.Invoke(r.m_steamIDLobby));
                Debug.Log($"[ProperTime] Steam ready as '{PersonaName}' (app {SteamUtils.GetAppID()})");
                Application.quitting += Shutdown;
            }
            catch (Exception e)
            {
                Initialized = false;
                InitError = e is DllNotFoundException ? "steam_api64.dll not found" : e.Message;
            }
            if (!Initialized) Debug.Log($"[ProperTime] Steam unavailable: {InitError} — using direct IP multiplayer");
            return Initialized;
        }

        public static void RunCallbacks()
        {
            if (Initialized) SteamAPI.RunCallbacks();
        }

        public static void Shutdown()
        {
            if (!Initialized) return;
            Initialized = false;
            SteamAPI.Shutdown();
        }

        /// <summary>게임이 꺼진 상태에서 초대를 수락하면 스팀이 "+connect_lobby (id)"로 실행한다</summary>
        public static CSteamID LaunchLobby()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "+connect_lobby" && ulong.TryParse(args[i + 1], out ulong id)) return new CSteamID(id);
            return CSteamID.Nil;
        }
    }
}
