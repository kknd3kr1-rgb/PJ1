# 게임 안 글과 규칙 대조 (2026-12-27)

세션 4. 도움말, 병종 툴팁·카드, 첫 게임 안내, 연습 미션 글, 스토어 글, 영어 글을 지금 코드 값과 [game-design.md](game-design.md) 1~13장에 맞춰 보았다. 코드를 읽어 대조했고 게임을 돌려 보지는 않았다. 코드 안 글은 고치지 않았다 (커밋을 기다리는 파일이라 담당 세션이 커밋 뒤 고침).

- 줄 번호는 2026-12-27 작업 트리 기준이다. 파일은 모두 `unity/Assets/PJ1/` 아래.
- 코드의 한국어를 고치면 `LangEnglish.cs` 의 왼쪽(열쇠)도 같이 고쳐야 한다.
- **기획 결정 2026-12-27**: 안내는 밭 → 벌목장 → 병영 → … → 저장소 → 적 사령부, 산성 단계는 뺀다. Shift 는 글만 고친다. 1~10번은 패치로 준비했고(`unity/Logs/drafts-session4-text/`, 적용 전), 11번은 화면에 쓰이지 않아 그대로 둔다.

## 1. 꼭 고칠 것 (5건)

| # | 파일:줄 | 지금 글 | 맞는 값 | 근거 |
|---|---|---|---|---|
| 1 | `Simulation/Play/FirstGameGuide.cs:11`, `:151~152` | 밭 짓기 → 병영 짓기 (나무 얻는 법을 알려 주지 않음) | 안내대로만 하면 병영에서 막힌다. 시작 나무 100, 밭 30 + 병영 80 = 110. 밭 다음에 **벌목장(J)** 을 알려야 한다 | 나무는 벌목장에서만 늘어남 `BattlefieldEconomy.cs:715`. 비용 `Economy.cs` BuildingCatalog. 시작 자원 `Economy.cs` StartWood, 3장 |
| 2 | `Simulation/Play/FirstGameGuide.cs:11`, `:156~157` | 산성 짓기 → 저장소 짓기 | 저장소가 먼저여야 한다. 산성은 식량 800, 사령부의 식량 한도는 500 이라 저장소(+500)가 없으면 산성을 지을 수 없다. 나무 300·돌 150 도 들어 채석장(K)이 필요하다 | `Economy.cs:136`(한도 500), `:152`(저장소 +500), `:162`(산성 비용), 한도에서 멈춤 `BattlefieldEconomy.cs:711` |
| 3 | `Presentation/Hud/HelpOverlay.cs:180` (글은 `UnitCatalog.cs` 일꾼, 영어 `LangEnglish.cs:687~689`) | 병종 상성표에 "일꾼 — 건물·길 자리 반경 안에 있으면 저절로 짓는다" 가 보임 | 일꾼은 없앤 병종이라 빼야 한다. 병종은 13가지 | 13-18장. 스킨 화면은 이미 뺌 `MainMenu.cs:674` |
| 4 | `Presentation/Hud/HelpOverlay.cs:56` (영어 `LangEnglish.cs:44`) | Shift + 고르기: 고른 것에 더하기·빼기 | "고른 것에 더하기". 부대원을 Shift 로 눌러 한 명을 빼도 바로 부대째로 다시 넓혀져 빠지지 않는다 | `SelectionController.cs:111~125`, `GameHud.cs:1077~1097` |
| 5 | `Simulation/LangEnglish.cs:51` | Run (each unit at its own top speed) | Sprint (each unit at its own top speed) | 용어집 `docs/glossary-en.md:93` 뛰기 = Sprint. 안내 글(`:742~743`)도 Sprint |

### 1·2번 고치는 방법 (제안)
- 안내 차례: 밭 → **벌목장(새로)** → 병영 → 훈련 → 진형 → 공격 이동 → 뛰기 → **저장소 → 산성** → 적 사령부.
- 벌목장 글: "건설 판에서 벌목장(J)을 고르고, 숲 가까이를 클릭하세요. 병영을 지을 나무를 저절로 모읍니다." / "Choose Lumber Camp (J) in the build panel, then click near a forest. It gathers the wood you need for a Barracks."
- 산성 글: "식량 800·나무 300·돌 150 을 모아 산성(G)을 고르고, 높은 산꼭대기를 클릭하세요. 돌은 산 가까이의 채석장(K)에서 나옵니다." / "Save 800 food, 300 wood and 150 stone, choose Fortress (G), then click a high mountain peak. Stone comes from a Quarry (K) near mountains." 수치와 키는 코드에서 읽어 넣는다.
- 산성은 벌목장 하나(초당 0.5)로 나무 300 을 모으는 데만 10분이다. 첫 판에 너무 길면 산성을 안내에서 빼는 것도 방법이다. **기획에서 정할 것.**
- 차례를 바꾸면 `FirstGameGuideTests.cs` 와 13-9장의 차례도 함께 고친다.
- 글만 고치는 가장 작은 방법: 병영 글에 "나무가 모자라면 숲 가까이에 벌목장(J)을 먼저 지으세요", 산성 글에 "저장소를 먼저 지어야 식량 800 을 모을 수 있습니다" 를 넣는다.

## 2. 틀리지는 않지만 보태면 좋은 것 (6건)

| # | 파일:줄 | 지금 글 | 보탤 내용 | 근거 |
|---|---|---|---|---|
| 6 | `HelpOverlay.cs:61` (영어 `:49`) | 오른쪽 클릭: 이동, 적 위에서는 공격 | 병사는 적 **건물**을 오른쪽 클릭하면 공격이 아니라 이동이다. 건물을 바로 노리는 것은 공성 병기를 함께 골랐을 때뿐. "이동, 적 병사 위에서는 공격" | `SelectionController.cs` CommandAt |
| 7 | `FirstGameGuide.cs:158` (영어 `:749`) | 부대를 모아 사령부를 부수세요 | 6번 때문에 방법이 빠져 있다. "부대를 모아 A 로 공격 이동해 사령부를 부수세요" | 같은 곳. 둘레에 적 병력이 없으면 건물을 침 `UnitUpdateSystem.cs` FindNearestEnemy |
| 8 | `HelpOverlay.cs:88` (영어 `:73`) | 5기 이상 두면 차지하고 | 적이 더 많으면 적이 차지한다. "5기 이상, 적보다 많이 두면" | `StrategicPoints.cs` Holders |
| 9 | `HelpOverlay.cs:84` (영어 `:71`) | 보급 범위 안에서 10초 쉬면 회복 | 회복에는 팀 식량이 든다 (체력 1에 0.05). "식량을 조금 쓰며 회복" | `Economy.cs:260` |
| 10 | `HelpOverlay.cs:99` | 스킬 1~4 (Q·W·E·R) | 지금 있는 스킬은 정찰병의 순찰(Q) 하나. "Q 순찰 (정찰병)" 만 보이면 헷갈리지 않는다 | `UnitSkills.cs:38` |
| 11 | `Simulation/Terrain/TerrainInfo.cs:124~140` | 산·계곡·협곡 설명 | 산의 원거리 피해 15% 감소, 계곡 이동 90%, 협곡 이동 85%·기병 70%, 물줄기의 느려짐·돌격 불가가 빠졌다. 지금은 화면 어디에도 쓰지 않아 급하지 않다 | 같은 파일 `:60~106`. 부르는 곳은 시험뿐 |

## 3. 고친 문서

| 파일 | 앞 | 뒤 | 근거 |
|---|---|---|---|
| `docs/store-text.md:32` | 숲은 화살을 막아 주고 | 숲은 화살 피해를 줄여 주고 | 원거리 피해 ×0.6 `TerrainInfo.cs` |
| `docs/store-text.md:33` | 적의 수레를 부수면 식량을 빼앗습니다 | 실린 식량의 절반을 빼앗습니다 | LootShare 0.5 `BattlefieldSupplyCarts.cs:46` |
| `docs/store-text.md:66` | Forests shield you from arrows | Forests soften arrow fire | 위와 같음 |
| `docs/store-text.md:67` | take their food | take half the food they carry | 위와 같음 |

- `docs/tutorial-missions.md` 는 비용, 시간, 거리, 사거리, 체력 계산을 다시 해 보았고 틀린 곳이 없어 고치지 않았다. 고정 시드는 유니티 확인을 아직 기다린다.
- 스토어의 "편의 기능" 에 색약용 팀 색과 글자 크기를 넣을 수 있다 (ec49312 에 들어감). 틀린 글은 아니라 넣지 않았다.

## 4. 맞는 것으로 확인한 글
- 병종 강점·약점의 배율(1.4, 1.8, 1.6, 2.2, 1.15, 3배, 경갑 60%, 정찰대 1.5배)과 시야. "무엇에 강하다" 같은 말은 새로 싸움을 재서 확인하지 않았다.
- 진형 효과 다섯 가지, 숙련(단계마다 5%), 굶주림(×0.9, ×0.8), 언덕 지킴, 요충지 보너스.
- 건물·훈련·공성·증설·연구·후퇴·보급 수레 툴팁. 거의 모두 수치를 코드에서 바로 읽는다.
- 길 속도, 다리의 물줄기 피해 +15%, 요충지 승리 5분, 자동 저장 5분, 도움말의 단축키.
- 영어 글의 수치는 위에 적은 것 말고는 한국어와 같다.
