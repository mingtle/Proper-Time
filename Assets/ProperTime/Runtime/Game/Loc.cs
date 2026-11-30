using System.Collections.Generic;
using System.Globalization;

namespace ProperTime.Game
{
    public enum Language { English = 0, Korean = 1 }

    /// <summary>
    /// 번역: 영어 원문을 키로 쓴다 (원문이 곧 기본값). 번역이 없으면 영어 그대로 보인다.
    /// 숫자·단위가 들어가는 문장은 {0} 형식 문자열로 등록한다.
    /// 멀티플레이 알림도 (형식, 인자)로 보내서 받는 사람의 언어로 표시된다.
    /// </summary>
    public static class Loc
    {
        public static Language Current = Language.English;

        public static string T(string en)
        {
            if (Current == Language.Korean && en != null && Korean.TryGetValue(en, out var ko)) return ko;
            return en;
        }

        public static string F(string en, params object[] args)
        {
            if (args == null || args.Length == 0) return T(en);
            try { return string.Format(CultureInfo.CurrentCulture, T(en), args); }
            catch (System.FormatException) { return string.Format(CultureInfo.CurrentCulture, en, args); }
        }

        /// <summary>HUD 왼쪽 열 맞춤: 한글은 영문 두 글자 폭으로 계산해 공백을 채운다</summary>
        public static string Label(string en, int width = 13)
        {
            string t = T(en);
            int w = 0;
            foreach (char c in t) w += c >= 0x1100 ? 2 : 1;
            return t + new string(' ', System.Math.Max(1, width - w));
        }

        public static IEnumerable<string> Keys => Korean.Keys;

        private static readonly Dictionary<string, string> Korean = new Dictionary<string, string>
        {
            // ---- 개인 생존·인벤토리·건설 ----
            ["Hammer"] = "망치",
            ["Suit O2"] = "우주복 산소",
            ["Oxygen"] = "산소",
            ["Water"] = "물",
            ["Food"] = "식량",
            ["Metal"] = "금속",
            ["Hydrogen"] = "수소",
            ["Antimatter"] = "반물질",
            ["SHIP STORAGE"] = "배 저장고",
            ["Hammer: {0} ({1} kg metal) · wheel: change · LMB build · RMB take down"] = "망치: {0} (금속 {1}kg) · 휠: 바꾸기 · 왼쪽 클릭 짓기 · 오른쪽 클릭 철거",
            ["LMB eat"] = "왼쪽 클릭: 먹기",
            ["LMB drink"] = "왼쪽 클릭: 마시기",
            ["LMB refill suit"] = "왼쪽 클릭: 우주복 산소 채우기",
            ["You passed out"] = "정신을 잃었습니다",
            ["Waking up in the habitat in {0} s (your items are lost)"] = "{0}초 뒤 거주 모듈에서 깨어납니다 (소지품은 잃습니다)",
            ["The habitat has no air — someone must bring oxygen"] = "거주 모듈에 공기가 없습니다 — 누군가 산소를 가져와야 합니다",
            ["INVENTORY & SHIP STORAGE  (Tab to close)"] = "인벤토리 & 배 저장고  (Tab으로 닫기)",
            ["Go to the habitat door to use storage"] = "저장고는 거주 모듈 문 앞에서 쓸 수 있습니다",
            ["Your pack"] = "내 가방",
            ["Ship storage"] = "배 저장고",
            ["Eat"] = "먹기",
            ["Drink"] = "마시기",
            ["Breathe"] = "충전",
            ["Put everything in storage"] = "전부 저장고에 넣기",
            ["Take {0} kg"] = "{0}kg 꺼내기",
            ["Refill suit oxygen"] = "우주복 산소 채우기",
            ["The deck is in vacuum: your suit holds 8 hours of oxygen. Hooked debris goes into your pack; building uses metal from your pack first, then ship storage."] =
                "갑판은 진공입니다: 우주복 산소는 8시간분입니다. 갈고리로 건진 것은 내 가방으로 들어오고, 건설은 가방의 금속을 먼저 쓰고 모자라면 배 저장고에서 씁니다.",
            ["[E] Storage & refill suit"] = "[E] 저장고 · 우주복 산소 채우기",
            ["{0} passed out!"] = "{0}님이 쓰러졌습니다!",
            ["{0} woke up in the habitat"] = "{0}님이 거주 모듈에서 깨어났습니다",
            ["Everyone is down and the habitat has no air"] = "모두 쓰러졌고 거주 모듈에 공기가 없습니다",
            ["Crashed into {0} at {1} m/s"] = "{0}에 {1}m/s로 추락해 뗏목이 부서졌습니다",
            ["{0} hooked {1}: {2}"] = "{0}님이 {1}을(를) 건졌습니다: {2}",
            ["Inventory full — the rest went to ship storage"] = "가방이 가득 차서 나머지는 배 저장고로 갔습니다",
            ["{0} took down a {1} (+{2} kg metal)"] = "{0}님이 {1}을(를) 철거했습니다 (금속 +{2}kg)",
            ["Nothing to take down here"] = "여기에는 철거할 것이 없습니다",
            ["already a deck plate here"] = "이미 갑판이 있습니다",
            ["must touch the deck"] = "갑판에 붙여야 합니다",
            ["too far from the core"] = "중심에서 너무 멉니다",
            ["needs a deck plate"] = "갑판 위에 지어야 합니다",
            ["habitat is here"] = "거주 모듈 자리입니다",
            ["slot occupied"] = "이미 다른 모듈이 있습니다",
            ["Suit oxygen empty — suffocating!"] = "우주복 산소가 없습니다 — 질식 중!",
            ["Suit oxygen low — refill at the habitat door or the cockpit"] = "우주복 산소 부족 — 거주 모듈 문이나 조종석에서 채우세요",
            ["Habitat out of oxygen!"] = "거주 모듈 산소가 바닥났습니다!",
            ["NO OXYGEN — suffocating!"] = "산소 없음 — 질식 중!",
            ["Out of water — dehydrating!"] = "물이 없습니다 — 탈수 중!",
            ["Out of food — starving!"] = "식량이 없습니다 — 굶주리는 중!",
            ["Power shortage — modules throttled"] = "전력 부족 — 모듈 출력 저하",
            ["Out of hydrogen propellant!"] = "수소 추진제가 없습니다!",
            ["Build a Water recycler and an Electrolyzer (hammer, slot 1)"] = "물 재활용기와 전기분해 장치 짓기 (망치, 1번 칸)",
            ["On foot: WASD move · Shift run · Space jump · mouse look · E use · C outside view · 1–8 hotbar · Tab inventory"] =
                "걸을 때: WASD 이동 · Shift 달리기 · Space 점프 · 마우스 시점 · E 사용 · C 외부 시점 · 1–8 단축 칸 · Tab 인벤토리",
            ["Crew: F hook · H drill · M galaxy map · Esc menu · hammer (slot 1): LMB build, RMB take down, wheel change"] =
                "선원: F 갈고리 · H 드릴 · M 은하 지도 · Esc 메뉴 · 망치(1번 칸): 왼쪽 클릭 짓기, 오른쪽 클릭 철거, 휠 바꾸기",
            // ---- 메인 메뉴 ----
            ["A raft between the stars — real orbits, real relativity"] = "별 사이의 뗏목 — 실제 궤도, 실제 상대성이론",
            ["Your name"] = "이름",
            ["HOST A RAFT (you own and save the world)"] = "뗏목 만들기 (세계를 소유하고 저장합니다)",
            ["World name"] = "세계 이름",
            ["Let friends join (up to {0} players)"] = "친구 참가 허용 (최대 {0}명)",
            ["New world"] = "새 세계",
            ["Saved worlds"] = "저장된 세계",
            ["(none yet)"] = "(아직 없음)",
            ["JOIN A FRIEND'S RAFT"] = "친구의 뗏목에 참가",
            ["Host address"] = "호스트 주소",
            ["Join by address"] = "주소로 참가",
            ["Settings"] = "설정",
            ["Quit game"] = "게임 종료",
            ["galaxy {0}"] = "은하 날짜 {0}",
            ["saved {0}"] = "저장 {0}",
            ["other star"] = "다른 별",
            ["Steam: signed in as {0}. Friends join through Steam invites (Shift+Tab, or Invite in the pause menu)."] =
                "스팀: {0}(으)로 로그인됨. 친구는 스팀 초대(Shift+Tab 또는 일시정지 메뉴의 초대)로 참가합니다.",
            ["Steam unavailable ({0}) — using direct IP connection."] = "스팀을 사용할 수 없음 ({0}) — IP 직접 접속을 사용합니다.",
            ["Without Steam: on the same Wi-Fi use the host's local address; over the internet the host forwards TCP port {0}."] =
                "스팀 없이: 같은 와이파이에서는 호스트의 내부 주소로, 인터넷에서는 호스트가 TCP {0}번 포트를 열어야 합니다.",
            ["The host's world is the one that is played and saved — like Raft."] = "래프트처럼, 호스트의 세계에서 함께 플레이하고 호스트가 저장합니다.",
            ["Connecting…"] = "접속 중…",
            ["Connected — waiting for the world"] = "연결됨 — 세계를 받는 중",
            ["Reaching the host"] = "호스트에 연결하는 중",
            ["Joining through Steam…"] = "스팀으로 참가하는 중…",
            ["Cancel"] = "취소",
            ["Could not join: {0}"] = "참가할 수 없음: {0}",
            ["Could not load: {0}"] = "불러올 수 없음: {0}",

            // ---- 일시정지 ----
            ["PAUSED"] = "일시정지",
            ["Others are still playing — the world keeps running."] = "다른 사람이 플레이 중이라 세계는 계속 흐릅니다.",
            ["The world is paused."] = "세계가 멈췄습니다.",
            ["Resume"] = "계속하기",
            ["Save (host only)"] = "저장 (호스트만)",
            ["Save '{0}'"] = "'{0}' 저장",
            ["Leave the raft"] = "뗏목에서 나가기",
            ["Quit to main menu"] = "메인 메뉴로",
            ["Invite Steam friends"] = "스팀 친구 초대",
            ["CREW {0}/{1}  ·  world '{2}'"] = "승무원 {0}/{1}  ·  세계 '{2}'",
            ["host"] = "호스트",
            ["crew"] = "선원",
            ["pilot"] = "조종사",
            ["(you)"] = "(나)",
            ["Friends join with: {0}"] = "친구 접속 정보: {0}",
            ["Solo world (not open to friends)."] = "혼자 하는 세계 (친구 참가 꺼짐).",

            // ---- 설정 ----
            ["SETTINGS"] = "설정",
            ["Language"] = "언어",
            ["Graphics"] = "그래픽",
            ["Controls"] = "조작",
            ["Game"] = "게임",
            ["Back"] = "뒤로",
            ["Quality preset"] = "화질 단계",
            ["Resolution"] = "해상도",
            ["Display mode"] = "화면 모드",
            ["Fullscreen"] = "전체 화면",
            ["Borderless"] = "테두리 없는 창",
            ["Windowed"] = "창 모드",
            ["VSync"] = "수직 동기화",
            ["Frame limit"] = "프레임 제한",
            ["Unlimited"] = "제한 없음",
            ["Render scale"] = "렌더 배율",
            ["Shadows"] = "그림자",
            ["Bloom"] = "빛 번짐",
            ["Field of view"] = "시야각",
            ["Terrain detail"] = "지형 디테일",
            ["Low"] = "낮음",
            ["Medium"] = "보통",
            ["High"] = "높음",
            ["Stars in the sky"] = "하늘의 별",
            ["Fewer"] = "적게",
            ["Naked eye"] = "맨눈 수준",
            ["More"] = "많이",
            ["Mouse sensitivity"] = "마우스 감도",
            ["Invert mouse Y"] = "마우스 상하 반전",
            ["Show controls help"] = "조작 도움말 표시",
            ["Show objectives"] = "목표 표시",
            ["Autosave (host)"] = "자동 저장 (호스트)",
            ["Off"] = "끔",
            ["On"] = "켬",
            ["Every {0} min"] = "{0}분마다",
            ["Units: metric (SI)"] = "단위: 미터법 (SI)",
            ["Keys"] = "조작 키",
            ["Settings are saved on this PC."] = "설정은 이 PC에 저장됩니다.",
            ["On foot: WASD move · Shift run · Space jump · mouse look · E use · C outside view"] =
                "걸을 때: WASD 이동 · Shift 달리기 · Space 점프 · 마우스 시점 · E 사용 · C 외부 시점",
            ["At the helm: W/S A/D tilt · Q/E spin · Shift/Ctrl throttle · Z full · X cut · V stand up"] =
                "조종석: W/S A/D 기울이기 · Q/E 회전 · Shift/Ctrl 스로틀 · Z 최대 · X 끄기 · V 일어나기",
            ["RCS: I/K J/L U/O · SAS: T, 1–8 · target [ ] · autopilot G · warp . ,"] =
                "RCS: I/K J/L U/O · SAS: T, 1–8 · 목표 [ ] · 자동 조종 G · 시간 가속 . ,",
            ["Crew: F hook · H drill · B build · M galaxy map · Esc menu"] =
                "선원: F 갈고리 · H 드릴 · B 건설 · M 은하 지도 · Esc 메뉴",

            // ---- HUD ----
            ["Galaxy date"] = "은하 날짜",
            ["Ship clock"] = "우주선 시계",
            ["Time warp"] = "시간 가속",
            ["System"] = "항성계",
            ["Crew"] = "승무원",
            ["Reference"] = "기준 천체",
            ["Body"] = "천체",
            ["Position"] = "위치",
            ["Altitude"] = "고도",
            ["Distance"] = "거리",
            ["Speed"] = "속도",
            ["Gravity"] = "중력",
            ["Orbit"] = "궤도",
            ["Throttle"] = "스로틀",
            ["SAS"] = "SAS",
            ["Δv used"] = "사용한 Δv",
            ["Target"] = "목표",
            ["Terrain LOD"] = "지형 LOD",
            ["Drive"] = "추진",
            ["Lorentz γ"] = "로렌츠 γ",
            ["ETA"] = "도착 예정",
            ["Air"] = "공기",
            ["pilot {0}"] = "조종사 {0}",
            ["Health"] = "체력",
            ["Battery"] = "배터리",
            ["sustained"] = "자급",
            ["(cryosleep)"] = "(동면)",
            ["OBJECTIVES"] = "목표",
            ["Mass {0} t (dry {1} t) · solar flux {2} W/m²"] = "질량 {0}t (빈 무게 {1}t) · 햇빛 {2} W/m²",
            ["In magnetosphere: harvesting antimatter ×{0}"] = "자기권 안: 반물질 수집 중 ×{0}",
            ["DRILLING · "] = "드릴 가동 · ",
            ["Landed · H to drill · "] = "착륙 · H 드릴 · ",
            ["Reeling in {0}..."] = "{0} 끌어오는 중...",
            ["Debris: {0} {1} m"] = "잔해: {0} {1}m",
            [" — press F to hook!"] = " — F로 갈고리!",

            // ---- 걷기 ----
            ["On foot"] = "도보",
            ["At the helm"] = "조종 중",
            ["Apparent gravity {0} g"] = "겉보기 중력 {0} g",
            ["magnetic boots holding you to the deck"] = "자석 부츠로 갑판에 붙어 있음",
            ["floating — the tether will pull you back"] = "떠다니는 중 — 안전줄이 끌어당깁니다",
            ["standing on the ground"] = "지면에 서 있음",
            ["[E] Sit at the helm"] = "[E] 조종석에 앉기",
            ["[E] Climb the ladder"] = "[E] 사다리 오르기",
            ["[V] Stand up"] = "[V] 일어나기",
            ["Tether taut!"] = "안전줄이 팽팽합니다!",

            // ---- 목표 ----
            ["Hook 3 pieces of orbital debris (F) — {0}/3"] = "궤도 잔해 3개 갈고리로 회수 (F) — {0}/3",
            ["Build a Water recycler and an Electrolyzer (B)"] = "물 재활용기와 전기분해 장치 짓기 (B)",
            ["Fly to the Moon ([ ] + G) and land near a pole (lat > 75°)"] = "달로 가서 ([ ] + G) 극지방(위도 75° 이상)에 착륙",
            ["Mine ice (H) until you hold 1,000 kg of water"] = "얼음을 캐서 (H) 물 1,000kg 모으기",
            ["Build an Antimatter trap; harvest 5 t near Jupiter or Saturn"] = "반물질 트랩을 짓고 목성이나 토성 근처에서 5톤 모으기",
            ["Open the galaxy map (M) and travel to another star"] = "은하 지도(M)를 열고 다른 별로 여행",
            ["Land on a habitable-zone world with nitrogen air"] = "생명가능지대의 질소 대기 행성에 착륙",

            // ---- 건설 ----
            ["BUILD — metal {0} kg · free deck slots: {1}  (B to close)"] = "건설 — 금속 {0}kg · 빈 갑판 칸: {1}  (B로 닫기)",
            ["{0}  ({1})   {2} kg metal · +{3} t"] = "{0}  ({1})   금속 {2}kg · +{3}t",
            ["needs {0} kg metal"] = "금속 {0}kg 필요",
            ["no free deck plate — expand the deck"] = "빈 갑판 칸 없음 — 갑판을 넓히세요",
            ["Deck plate"] = "갑판 판",
            ["Solar array"] = "태양전지판",
            ["Water recycler"] = "물 재활용기",
            ["Electrolyzer"] = "전기분해 장치",
            ["Hydroponics bay"] = "수경 재배실",
            ["LH₂ tank"] = "액체수소 탱크",
            ["Fission reactor"] = "핵분열 원자로",
            ["Antimatter trap"] = "반물질 트랩",
            ["2.4 m deck section. More room for modules."] = "2.4m 갑판 판. 모듈을 지을 자리가 늘어납니다.",
            ["40 m² GaAs cells, 30% efficient: 16 kW at 1 AU (falls as 1/d²)."] = "40m² 갈륨비소 전지, 효율 30%: 1AU에서 16kW (거리 제곱에 반비례).",
            ["200 kWh Li-ion (170 Wh/kg). Rides through night and shadow."] = "200kWh 리튬이온 (170Wh/kg). 밤과 그림자를 버팁니다.",
            ["Recovers 90% of used water (ISS WRS-class)."] = "쓴 물의 90%를 회수 (국제우주정거장급).",
            ["Water → O2 + H2 fuel, 5.5 kWh per kg. Up to 100 kg/h with 550 kW — runs on spare power only."] =
                "물 → 산소 + 수소 연료, kg당 5.5kWh. 550kW면 시간당 100kg — 남는 전력으로만 돌아갑니다.",
            ["Grows 1.2 kg food/day, also makes 0.6 kg O₂/day."] = "하루 식량 1.2kg, 산소 0.6kg 생산.",
            ["+20 t liquid hydrogen capacity."] = "액체수소 저장량 +20t.",
            ["500 kWe reactor (Prometheus-class). Works anywhere."] = "500kW 원자로 (프로메테우스급). 어디서나 작동합니다.",
            ["Magnetic scoop + Penning trap. Harvests antiprotons inside gas-giant magnetospheres."] =
                "자기 수집기 + 페닝 트랩. 가스 행성 자기권에서 반양성자를 모읍니다.",

            // ---- 끝 화면 ----
            ["A NEW HOME"] = "새로운 고향",
            ["THE RAFT IS SILENT"] = "뗏목이 조용해졌다",
            ["Start over"] = "다시 시작",
            ["Back to the main menu"] = "메인 메뉴로",
            ["You landed on {0}, a habitable-zone world with nitrogen air."] = "생명가능지대의 질소 대기 행성 {0}에 착륙했습니다.",
            ["Cause: {0}"] = "원인: {0}",
            ["Galaxy time elapsed: {0} years   ·   your own age gain: {1} years"] = "흐른 은하 시간: {0}년   ·   내가 먹은 나이: {1}년",
            ["Distance from the Sun: {0} light years   ·   raft: {1} deck plates, {2} modules"] = "태양에서의 거리: {0}광년   ·   뗏목: 갑판 {1}칸, 모듈 {2}개",

            // ---- 알림 (멀티플레이로 전달되는 형식) ----
            ["{0} joined the raft ({1}/{2})"] = "{0}님이 뗏목에 탔습니다 ({1}/{2})",
            ["{0} left the raft"] = "{0}님이 뗏목에서 내렸습니다",
            ["{0} took the helm"] = "{0}님이 조종석에 앉았습니다",
            ["{0} threw the hook!"] = "{0}님이 갈고리를 던졌습니다!",
            ["{0} built a {1}"] = "{0}님이 {1}을(를) 지었습니다",
            ["{0} started the drill — {1}"] = "{0}님이 드릴을 켰습니다 — {1}",
            ["{0} stopped the drill"] = "{0}님이 드릴을 껐습니다",
            ["{0} has the helm. Sit in the cockpit (E) to take it."] = "{0}님이 조종 중입니다. 조종석(E)에 앉으면 넘겨받습니다.",
            ["Land first to drill."] = "드릴은 착륙한 뒤에 쓸 수 있습니다.",
            ["No debris nearby"] = "근처에 잔해가 없습니다",
            ["Nearest debris {0} m — hook reaches {1} m"] = "가장 가까운 잔해 {0}m — 갈고리는 {1}m까지 닿습니다",
            ["Hooked {0}: {1}"] = "{0} 회수: {1}",
            ["Can't build {0}: {1}"] = "{0}을(를) 지을 수 없음: {1}",
            ["Autosaved '{0}'"] = "'{0}' 자동 저장됨",
            ["Saved '{0}'"] = "'{0}' 저장됨",
            ["Save failed: {0}"] = "저장 실패: {0}",
            ["Only the host (room owner) can save this world."] = "이 세계는 호스트(방장)만 저장할 수 있습니다.",
            ["Autopilot cancelled"] = "자동 조종 취소",
            ["The host closed the room."] = "호스트가 방을 닫았습니다.",
            ["Join refused: {0}"] = "참가 거절: {0}",
            ["Joined {0} — {1} has the helm"] = "{0}에 참가 — {1}님이 조종 중",
            ["Liftoff"] = "이륙",
            ["Touchdown on {0}: {1} m/s, tilt {2}°"] = "{0} 착륙: {1}m/s, 기울기 {2}°",
            ["CRASH on {0}: {1} m/s, tilt {2}°"] = "{0}에 추락: {1}m/s, 기울기 {2}°",
            ["Could not open the room ({0}). Playing solo."] = "방을 열 수 없음 ({0}). 혼자 플레이합니다.",
            ["supply capsule"] = "보급 캡슐",
            ["satellite fragment"] = "위성 파편",
            ["spent rocket stage piece"] = "로켓 단 잔해",
            ["ice chunk"] = "얼음 덩어리",
            ["rock fragment"] = "암석 파편",
            ["{0} kg {1}"] = "{1} {0}kg",
        };
    }
}
