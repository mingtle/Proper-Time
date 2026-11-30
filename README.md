# Proper Time

실제 물리 법칙이 적용된 우주에서 뗏목 같은 우주선을 키워 가며 별과 별 사이를 건너는 생존 게임.

- 수천억 개의 별과 행성을 시드로 계산하는 절차적 은하 (실제 별 분포·진화 통계 기반)
- 실제 태양계 (NASA JPL 궤도 요소, IAU 자전 모델)
- 케플러 궤도, 뉴턴 중력, 대기 저항, 로켓 방정식
- 특수상대성이론: 1 g 항해의 시간 지연, 광행차, 도플러 효과
- 생존: 산소·물·식량(NASA 생명 유지 자료), 전력, 채굴, 건설

## 개발 환경
- Unity 6000.3.29f1 (URP)
- 데모 씬: `Assets/Scenes/SolarSystemDemo.unity` (메뉴 **Proper Time ▸ Create Demo Scene**으로 다시 만들 수 있다)

## 빌드·테스트
```powershell
powershell -File Tools/testbuild.ps1          # EditMode 테스트 + 윈도우 빌드
powershell -File Tools/testbuild.ps1 -SkipBuild
powershell -File Tools/capture.ps1 -Name shot -GameArgs "-landon Moon"   # 실행 화면 캡처
```

## 조작
| 키 | 동작 |
|---|---|
| W/S A/D, Q/E | 기울이기, 회전 |
| Shift/Ctrl, Z, X | 스로틀 올리기/내리기, 최대, 끄기 |
| T, 1–8 | SAS 켜기/끄기, 자세 유지 모드 |
| `[` `]`, G | 목표 천체 선택, 자동 조종 |
| F, H, B | 잔해 갈고리, 드릴, 건설 |
| M, Tab | 은하 지도, 지도 범위 |
| `.` `,` | 시간 가속 |
