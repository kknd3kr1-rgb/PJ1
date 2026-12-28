# 유니티 이전 계획 (사용자 결정 2026-12-14)

## 결정
- 엔진을 Godot 4 (.NET) 에서 **Unity 6 LTS + DOTS** 로 옮긴다. 이유: 앞으로 팀당 2,000기 이상, 전체 수만 기로 커지고 시스템이 복잡해질 예정이다. 그래서 ECS·Job·Burst 와 대규모 GPU 인스턴싱 자료가 많은 유니티 DOTS 가 유리하다.
- 작업 PC: 지금 PC. 성능 측정은 원격 데스크톱 영향을 받으므로 최종 성능 판단은 사용자 PC 에서 한다.
- Godot 버전(`game/`)은 바로 삭제한다. 필요하면 git 기록(커밋 2c6094d 까지)에서 되살린다.
- 게임 규칙은 DOTS(ECS) 로 **다시 설계**한다. 지금 `core/`(순수 C#)와 `tests/PJ1.Core.Tests`(248개)는 규칙·수치·동작의 **기준(명세)** 으로 남긴다. 해당 규칙이 유니티로 옮겨지고 같은 내용의 테스트가 통과하면 지운다.

## 폴더 구조 (목표)
- `unity/` = 유니티 프로젝트
  - `Assets/PJ1/Simulation/`: ECS 컴포넌트(IComponentData)·시스템(ISystem, Burst)·순수 계산 함수. 규칙 계산은 `Unity.Mathematics` 만 쓰는 정적 함수로 분리해 테스트하기 쉽게 한다.
  - `Assets/PJ1/Presentation/`: 렌더링(Entities Graphics / 인스턴싱), 지형·숲, 카메라, 입력, UI·미니맵.
  - `Assets/PJ1/Tests/EditMode`, `Tests/PlayMode`: Unity Test Framework (NUnit).
- `core/`, `tests/`: 옮기는 동안 명세로만 둔다 (새 기능은 여기에 넣지 않는다).
- `docs/`: 설계 문서는 그대로 쓴다 (game-design.md, steam-requirements.md, asset-credits.md).

## 현재 환경 (2026-12-14 설치)
- Unity 에디터 6000.3.30f1 (Unity 6.3 LTS): `C:\Program Files\Unity\Hub\Editor\6000.3.30f1\Editor\Unity.exe`. Personal 라이선스, 에디터 약관은 사용자 동의로 처리했다.
- Unity CLI 1.3.0: `C:\Users\user\UnityCLI\bin\unity.exe` (사용 분석 끔). Unity Hub 4.0.3.
- 프로젝트: `unity/` (URP 3D 템플릿, Unity Cloud 연결 없음).
- 패키지: Entities 1.5.0, Entities Graphics 1.5.0, Burst 1.8.31, Collections 2.7.1, Mathematics 1.3.3, Test Framework 1.6.0, Input System 1.20.1, URP 17.3.0, Cinemachine 3.1.8. Visual Scripting·Collab·Multiplayer Center 는 뺐다.

## 명령
- 테스트 (EditMode): `unity\` 에서 `C:\Users\user\UnityCLI\bin\unity.exe test . --mode EditMode -o <결과.xml>` → NUnit XML 의 `total/passed/failed` 를 본다.
- 에디터 메서드 실행: `unity run` 은 `-quit` 을 붙여 비동기 작업(패키지 추가 등)이 끝나기 전에 닫힌다. 그런 작업은 `Unity.exe -batchmode -nographics -projectPath <unity 폴더> -executeMethod <메서드> -logFile <로그>` 로 직접 실행하고, 메서드가 끝날 때 `EditorApplication.Exit` 을 부른다.
- 두 번째 실행 줄 (사용자 결정 2026-12-25): 복사본 `unity-2\` (git 에 안 올림, `.git/info/exclude`, Defender 예외 등록됨)는 기획·밸런스 세션이 돌린다. 돌리기 전 맞추기: `robocopy unity\Assets unity-2\Assets /MIR` (Packages·ProjectSettings 도 같이). 시험: `Unity.exe -batchmode -nographics -projectPath unity-2 -runTests -testPlatform EditMode -testFilter <이름> -testResults <xml> -logFile <로그>`. 동시에 두 개까지(메모리 15GB), 성능 측정은 혼자 돌 때만.
- 초안 여러 개를 한 번에 시험·촬영: `python tools/bench/drafts/batch.py prepare --name <이름>` 뒤 `run <이름>` (유니티를 한 번만 켠다. 설명 tools/bench/drafts/README.md).
- 패키지 추가·제거: `Assets/PJ1/Editor/PackageSetup.cs` 의 목록을 고치고 위 방식으로 `PJ1.EditorTools.PackageSetup.Run` 실행.
- 주의: 패키지 설치 중 `EPERM ... rename` 이 나면 파일 잠금(백신 등)에 의한 일시 오류다. 그대로 다시 실행하면 된다.

## 단계
1. **설치** (완료): Unity Hub, Unity CLI, Unity 6.3 LTS 에디터, 계정·Personal 라이선스, 약관.
2. **골격** (완료): URP 프로젝트, DOTS 패키지, `Simulation`(Position·MoveOrder·MoveRules·MoveSystem, 고정 틱 1/60초), EditMode 테스트 2개(1만 기 이동 포함) 명령줄 통과. game/ 삭제.
3. **시험 제작 (성능 확인)** (완료): 공간 격자 + 이동·근접 전투, 10만 기 틱 평균 4.67ms (아래 결과).
4. **규칙 옮기기** (core 명세 순서대로, 각 단계마다 기존 테스트 내용을 유니티 테스트로 옮겨 통과 확인):
   - 지형(TerrainMap·MapGenerator·실제 지형 가져오기), 병종·능력치, 전투 계산 — **완료 (2026-12-15)**: `Simulation/Terrain`(TerrainInfo·TerrainTable, TerrainMap, 잡용 TerrainGrid, Pathfinder, MapGenerator, RealTerrainImport, TestMaps), `Simulation/Combat`(UnitStats·UnitType, UnitCatalog 13병종, CombatRules). 계산은 문자열 없는 struct + 정적 함수라 Burst 잡에서 바로 쓴다. 같은 시드면 core 와 똑같은 맵이 나온다(맵 해시 8개 일치) — 이를 위해 시드 난수(LegacyRandom)와 4갈래 우선순위 큐를 .NET 구현 그대로 옮겼다. EditMode 144개 통과. 남은 것: 1:1 결투 상성 테스트(CombatTests 의 Duel)·숲 은신·요충지 시야 보너스는 이동·전투 시스템과 함께 옮긴다.
   - 이동·흐름장·대열·밀어내기, 투사체 — **완료 (2026-12-15)**: `Simulation/Movement`(FlowField: Burst 다익스트라·NextWaypoint·비용 한도, Formation), `Simulation/Units`(UnitCore·Facing·UnitMotion·UnitOrder·IncomingDamage·Projectile 컴포넌트, UnitMovement 규칙, 시스템 6개: 틱 시작 → 명령 이동 → 투사체 → 피해 적용 → 밀어내기 → 죽은 유닛 제거), `Simulation/Battlefield.cs`(core GameWorld 자리: World·지형 사본·흐름장 모음·피해 목록을 갖고 Spawn·IssueMove·Stop·FireProjectile·Tick). 흐름장은 잡으로 만들고 항상 명령 20틱 뒤에 붙인다(결정성). 피해는 (대상, 공격자 팀·순번, 양) 순으로, 밀어내기는 (같은 팀 먼저, 팀, 순번) 순으로 더해 병렬 순서와 무관하게 같은 결과. 기존 성능 시험용 BattleSystem·Fighter 는 그래픽 데모·벤치마크가 쓰므로 그대로 둠 (새 시스템은 Battlefield 의 World 에서만 돈다). EditMode 169개 통과.
   - 전투 판단 — **완료 (2026-12-15)**: 대상 찾기(8m 격자, 고리 탐색, 동점은 팀 안 순번)·추격(직선/추격 흐름장, 5초 진척 없으면 포기·10초 무시)·사거리·근접/원거리 공격(돌격, 화살 예약)·반격·아군 반응·공격·공격 이동·순찰. `Simulation/Combat`(UnitTargeting·UnitCombatRules), `Units/UnitUpdateSystem`(유닛 판단 병렬 잡), 피해 시스템에 반격·아군 반응. 한 틱 순서: 틱 시작 → 격자 → 유닛 판단 → 투사체 → 피해·반격 → 밀어내기 → 제거. core 와 다른 점 2가지(병렬 처리 때문): ① 같은 틱에 여러 궁병이 쏠 때 "날아가는 피해"는 틱 시작 값으로 본다 ② 추격 흐름장은 요청 다음 틱에 만든다(틱당 1개). 1:1 결투 상성 9종 core 와 같은 결과, 같은 전투 두 번 → 같은 결과. EditMode 193개 통과. 남은 것: Battlefield 기준 벤치마크 다시 재기, 그래픽 데모를 Battlefield 로 바꾸기.
   - 시야·전장의 안개, 부대·프리셋 — **완료 (2026-12-15)**: `Simulation/Vision/VisionMap`(팀별 미탐색·탐색됨·보임, 같은 칸 유닛은 가장 넓은 시야 하나로 칠함, Burst 잡으로 팀마다 병렬, `Battlefield.VisionOf`·10틱마다 갱신), `Simulation/Squads`(SquadPreset·SquadRoster·SquadPresetLibrary, 유닛은 Entity, 병종은 UnitCore.TypeId). 프리셋 JSON 은 JsonUtility 로 `{"Presets":[…]}` 로 쓰고 core 의 맨 배열 형식도 읽는다. EditMode 205개 통과.
   - AI (TeamAi), 정찰 자동 탐색, 요충지·주둔 보너스, 적 목격, 숲 은신 — **완료 (2026-12-15)**: `Simulation/Scouting`(StrategicPoints·ForestStealth·EnemySightings·ScoutExplorer·TeamAi, Battlefield 의 주둔 판정 30틱·은신 갱신 10틱). 은신·주둔 상태는 컴포넌트 `UnitStealth`·`UnitStrategy`; 은신은 대상 찾기 격자에 "못 보는 팀" 비트로 넣어 병렬 대상 찾기에서 거른다. 주둔 보너스는 유닛 판단(시야·받는 피해)과 시야 잡(시야)에 반영. AI·정찰·목격은 몇 틱에 한 번만 돌므로 관리 코드로 두고 `Battlefield.Units()`(유닛 사본 목록, 상태가 바뀔 때만 다시 만듦)를 읽는다. 유닛 순서는 UnitCore.Id(만든 순서). core 와 다른 점: 숨은 정찰대 주변 적은 틱 시작 격자로 찾고 지금 위치로 거리를 잰다. EditMode 245개 통과. **규칙 옮기기 끝** — core/·tests/ 는 이제 지워도 된다 (사용자 확인 후).
5. **화면 옮기기**: 쿼터뷰 직교 카메라(오른쪽 끌기 회전 — 2026-12-16 Q/E 에서 바꿈, 휠 줌인만), 회화풍 지형·숲(CC0 텍스처, docs/asset-credits.md), 선 캐릭터, 미니맵, HUD·카드. (그래픽 세션)
6. **자동 테스트**: 드래그 선택 → 우클릭 이동 → 도착 등 기존 AutoTest 단계를 PlayMode 테스트 또는 `-executeMethod` 자동 테스트로 옮긴다. — 1차 완료 (2026-12-16): `Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.PlayAutoTest.Run -logFile 로그` (창 없음, 1600×900 렌더 텍스처 카메라). 화면↔지면 왕복 → 드래그 선택(200기) → 클릭 선택 → 우클릭 이동 → 도착(무리 중심 3m 안) → 공격 이동·정지를 확인하고 로그에 `[autotest] 통과/실패`, 종료 코드 0/1. 플레이어 빌드: `-executeMethod PJ1.EditorTools.PlayerBuild.Windows -out 폴더/PJ1.exe`.
7. **정리**: core/·tests/ 삭제, CLAUDE.md·메모리의 도구 경로 갱신. — core/·tests/ 삭제 **완료 (2026-12-16)**: 밸런스 표 생성기는 `Tests/EditMode/BalanceTables.cs` 로 옮김 (PJ1_WRITE_TABLES=1 일 때만 docs/tables 를 다시 만듦), 문서 경로는 Simulation 쪽으로 갱신.

## 성능 시험 결과 (2026-12-16, 전체 규칙)
- 조건:
  - 측정 대상: `Battlefield.Tick()` 한 틱의 계산만 (화면 그리기 제외). 실제 게임과 같은 전체 규칙: 이동 흐름장·추격 흐름장·밀어내기·대상 찾기·공격·투사체·피해·시야
  - 시나리오: 512칸(1024m) 생성 맵(시드 12345), 4팀이 가운데를 둘러싸고 약 12m 간격으로 선 뒤 모두 맵 가운데로 공격 이동. 병종은 게임처럼 고르게 섞음. 게임 시간 10초(600틱), 맞닿은 면부터 바로 교전
  - 실행 환경: 에디터 batchmode, Burst 동기 컴파일, 안전 검사 끔, 작업 스레드 15개
  - PC: Ryzen 7 5825U, 원격 데스크톱 세션
- 측정 도구: `Assets/PJ1/Editor/Benchmark.cs` (`-executeMethod PJ1.EditorTools.Benchmark.Run`, 로그의 `[Benchmark]` 줄). 단계별 시간은 `Battlefield.Profile` 로 잰다 (8,000기·100,000기)

| 유닛 수 | 틱 평균 | 틱 최대 | 60틱/초 기준 여유 |
|---|---|---|---|
| 8,000 | 1.54ms | 23.33ms (20틱째, 이동 흐름장 붙이는 틱) | 91% |
| 20,000 | 3.67ms | 37.23ms (첫 틱) | 78% |
| 50,000 | 9.45ms | 141.77ms (첫 틱) | 43% |
| 100,000 | 19.98ms | 339.22ms (첫 틱) | -20% |

- 단계별 틱 평균 (100,000기): 유닛 판단·이동 6.6ms, 피해 5.7ms, 밀어내기 4.5ms, 격자 1.9ms, 시야·은신 1.7ms, 틱 시작 0.9ms, 나머지 0.5ms 미만.
- 밀어내기 격자 키(`SeparationSystem.CellKey`)를 고쳐 100,000기 41ms → 20ms 가 됐다. 키 `y*65536+x` 를 그대로 쓰면 해시 맵이 낮은 비트로 버킷을 골라 같은 x 열의 칸이 한 버킷에 몰렸다 (밀어내기 29.5ms → 4.5ms). 결과(남은 유닛 수)는 고치기 전과 같다.
- 목표(최대 8,000기)는 여유 91%. 큰 첫 틱(새 월드의 해시 맵·버퍼 늘리기)의 순간 지연은 남은 과제.
- 흐름장을 붙이는 틱 (8,000기, 이동 명령 20틱 뒤): 표의 20틱째 최대는 벤치마크가 틱을 쉬지 않고 돌려서 흐름장 잡이 끝나기 전에 기다린 시간이 대부분이다. 실제 게임처럼 틱 사이 16.7ms 를 두면 기다림 0ms. 그 틱의 남은 적용 비용(유닛별 직선 확인 다시 흩기)은 유닛마다 EntityManager 를 부르던 것을 배열 + Burst 잡으로 바꿔 9.3ms → 1.3ms (비용 배열 옮겨 담기 0.8ms 포함), 그 틱 전체 11.7ms → 3.4ms. 결과는 같다.
- 비교용 최소 전투(`Battle.cs` BattleSystem: 8m 격자·근접 전투만): 8,000기 0.37ms, 20,000기 0.83ms, 50,000기 2.01ms, 100,000기 3.84ms.

## 유닛 3D 모델 그리기 성능 (2026-12-17, 테스트 세션)
- 조건: 그래픽 세션의 로우폴리 3D 모델(units.bytes, LOD 3단계)을 실제 유닛 셰이더로 1920×1080 렌더 텍스처에 그려 GPU 가 끝날 때까지 기다린 한 장 시간. 4팀×14병종(메시 56개 = 그리기 호출 56번)을 섞고 걷기·공격 자세 섞음. 8장씩 3번 재서 가장 빠른 묶음. 그래픽 장치 AMD Radeon 내장(Ryzen 7 5825U), D3D12, 원격 데스크톱 세션이라 값이 흔들린다 (같은 경우도 ±50%) — 규모만 본다.
- 측정 도구: `Assets/PJ1/Editor/UnitPerfProbe.cs` (`-executeMethod PJ1.EditorTools.UnitPerfProbe.Run -- -out 폴더 -zoom 60`, `-nographics` 빼고). batchmode 는 프레임이 넘어가지 않아 한 실행에서 너무 많이 그리면 D3D12 장치가 멈추므로 줌(60·36·12)마다 따로 실행한다. `-compare` 는 줌별 LOD0·1·2 비교 그림.
- 유닛당 평균 삼각형: LOD0 7,848 · LOD1 1,729 · LOD2 559. 메시 만들기(메시 56개, 같은 스킨은 함께 씀): LOD0 0.43초 · LOD1 0.36초 · LOD2 0.05초.

| LOD | 유닛 수 | 그리기 (ms) |
|---|---|---|
| 0 | 400 / 800 / 1,000 / 2,000 | 6 / 9 / 11~14 / 22 |
| 1 | 1,000 / 2,500 / 4,000 / 8,000 | 2~3 / 5 / 8~14 / 23 |
| 2 | 1,000 / 4,000 / 8,000 | 1.5~3 / 4~12 / 4~7 |

- 결론: 유닛 그리기에 한 프레임 약 6ms 를 쓴다고 보면 지금 LOD 기준(`UnitRenderer`: 1m 가 40px 이상이고 화면 안 400기 이하면 LOD0, 15px 이상이고 2,500기 이하면 LOD1, 나머지 LOD2)이 맞다. 바꾸지 않음. 기본 화면(줌 60, 1m=9px)은 늘 LOD2 라 8,000기도 약 4~7ms.
- 눈으로 본 차이: 1m=30px 에서 LOD1 은 LOD0 과 거의 같다. LOD2 는 회색 투구·갑옷이 옅은 살구색으로 바뀌고 보병의 팀 파랑이 약해진다 → 그래픽 세션에 전달 (굽기·줄이기 쪽 색 문제로 보임).

## 지켜야 할 기준 (CLAUDE.md 목표 그대로)
- 모든 쌍을 도는 계산(O(n²)) 금지. 공간 격자·흐름장을 쓰고, 유닛별 GameObject 는 쓰지 않는다 (엔티티 + 인스턴싱).
- 결정적 결과: 같은 입력이면 같은 결과가 나와야 한다 (병렬 처리 순서와 무관하게. 지금 core 처럼 동점 처리 규칙을 둔다).
- 기능 추가 때는 그 기능만 테스트한다. 전투 끝까지 돌리는 테스트는 밸런스 조정 때만 한다.
