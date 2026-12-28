# 스팀 도전과제 기획안

2026-12-26, 세션 6.

> **결정 (사용자 2026-12-26, "18개 넣기 (추천안대로)")**: 새로 세야 하는 13·14 를 뺀 18개. 전투 연습은 20번만. 5번은 20명 이상 부대. 15~17 은 econ7 뒤 확정(지금은 임시값).
> **나눔**: 판정·기록 = 세션 6, 목록 화면·알림 = 세션 7, 스팀으로 알리기 = 세션 5.
> **코드** (게임 폴더 저장 전, 초안 unity/Logs/drafts-session6/achievements): 이름·조건·수치는 `Achievements.cs` 한 곳, 판 감시 `AchievementWatcher.cs`, 기록 파일 `AchievementStore.cs` (저장 폴더. 스팀 계정마다 `achievements-계정번호.json`, 스팀이 없으면 `achievements.json`. 첫 계정만 스팀 없이 쌓은 기록을 복사해 옴). 한 판 합계는 `TeamStats` 에 넣어 판과 함께 저장(저장 형식 번호 +1). 6번은 본 게임이 승패로 끝날 때만 더한다 (중간에 더하면 불러오기로 거듭 셀 수 있음). 자동 시험·관전·성능 측정 판에서는 주지 않는다.

- 이름과 말은 스토어 글([store-text.md](store-text.md))에 맞췄다 (사령부 headquarters, 저장소 storehouse, 산성 fortress, 성채 citadel, 요충지 key point).
- 숫자는 모두 임시값이다. AI 끼리 붙인 기록(unity/Logs/balance-ai-econ3·4.md)의 규모를 보고 잡았고, 사람이 해 본 기록은 아직 없다.
- 난이도: ★ 첫 몇 판, ★★ 익숙해지면, ★★★ 노려야 함, ★★★★ 끝까지 하는 사람.
- 판정: **있음** = 지금 값을 읽기만 하면 됨 / **조금** = 지금 있는 값·사건을 화면 쪽에서 지켜보며 더하면 됨 / **새로** = 시뮬레이션이 새로 세야 함.

## 1. 후보 20개

| # | 이름 (한 / 영) | 조건 | 숨김 | 난이도 | 판정 |
|---|---|---|---|---|---|
| **처음 하기** | | | | | |
| 1 | 대열을 갖춰라 / Form Up | 부대 진형을 처음 바꾼다 | | ★ | 조금 |
| 2 | 첫 승리 / First Victory | 본 게임에서 이긴다 (난이도 상관없음, "처음 하기" 포함) | | ★ | 있음 |
| **경제** | | | | | |
| 3 | 들판의 곡창 / Breadbasket | 완성된 성채 하나의 목책 안에 완성된 밭 3개를 둔다 | | ★★ | 조금 |
| 4 | 갈고닦은 군대 / Honed to Perfection | 한 판에서 보병·기병·궁병 연구를 모두 2단계까지 마친다 | | ★★★ | 있음 |
| **전투** | | | | | |
| 5 | 역전의 부대 / Battle-Hardened | 부대 하나를 숙련 3단계로 키운다 | | ★★ | 있음 |
| 6 | 전장의 지배자 / Master of the Field | 본 게임에서 적 5,000기를 쓰러뜨린다 (모든 판 합계, 진행 막대) | | ★★★★ | 조금 |
| **전략: 정찰·보급** | | | | | |
| 7 | 눈을 가리다 / Blind the Enemy | 한 판에서 적 정찰병 10기를 잡는다 | | ★★ | 조금 |
| 8 | 끊어진 보급로 / Severed Supply | 한 판에서 식량을 실은 적 수레 5대를 부순다 | | ★★★ | 조금 |
| 9 | 이어진 보급망 / Lifeline | 사령부와 이어진 보급 거점(사령부·저장소·산성·성채)을 한꺼번에 7곳 갖는다 | | ★★ | 있음 |
| **전략: 요충지·언덕·산성** | | | | | |
| 10 | 길목의 주인 / Holding the Keys | 요충지 점령으로 이긴다 (게임 설정에서 켠 판) | | ★★★ | 있음 |
| 11 | 물러서지 않는 언덕 / Hold the Hill | 한 판에서 언덕 지킴 보너스를 받는 병사가 적 50기를 쓰러뜨린다 | | ★★★ | 조금 |
| 12 | 구름 위의 성 / Castle in the Clouds | 산성을 3단계까지 증설한다 | | ★★ | 조금 |
| 13 | 성문을 부수고 / Breach the Walls | 충차나 투석기의 마지막 타격으로 적의 산성이나 성채를 무너뜨린다 | | ★★★ | 새로 |
| 14 | 빈 성의 새 주인 / Under New Management | 지키는 병력이 없는 적의 산성이나 성채를 빼앗는다 | 숨김 | ★★★ | 새로 |
| **AI 난이도** | | | | | |
| 15 | 호적수 / Worthy Opponent | 보통 AI 하나 이상이 있고 쉬움 AI 가 없는 본 게임에서 이긴다 | | ★★ | 있음 |
| 16 | 노련한 지휘관 / Seasoned Commander | 모든 AI 가 어려움인 본 게임에서 이긴다 | | ★★★ | 있음 |
| 17 | 사면초가 / Against All Odds | 어려움 AI 세 팀을 상대로 본 게임에서 이긴다 | | ★★★★ | 있음 |
| 18 | 아직 끝나지 않았다 / Not Over Yet | 사령부를 모두 잃은 뒤 다시 세워 이긴다 | 숨김 | ★★★★ | 조금 |
| **대규모** | | | | | |
| 19 | 구름 같은 대군 / A Mighty Host | 본 게임에서 전투 병력 500기를 한꺼번에 거느린다 | | ★★★ | 있음 |
| 20 | 팔천의 전장 / Eight Thousand Strong | 네 팀이 2,000기씩 싸우는 전투 연습에서 적 1,000기를 쓰러뜨린다 | | ★★ | 있음 |

난이도 분포: ★ 2개, ★★ 7개, ★★★ 8개, ★★★★ 3개. 15·16 은 어려운 쪽을 이기면 쉬운 쪽도 함께 준다 (보통 이상이면 15 도 열림).

## 2. 판정에 쓸 값

"나" = `PlaySession.PlayerTeam`. **본 게임** = `PlaySession.UnitsPerTeam == 0` (전투 연습은 0 보다 크다). 이긴 판 = `Battlefield.GameOver` 이고 `Battlefield.Winner` 가 나.

| # | 읽을 값 | 비고 |
|---|---|---|
| 1 | `Squad.Formation`, `SquadRoster.ArmyFormation` | 바뀐 순간을 봐야 함. 첫 게임 안내의 `FormationChanged` 와 같은 방법 |
| 2 | `GameOver`, `Winner`, `UnitsPerTeam` | |
| 3 | `BuildingsOf`, `BuildingOf` 의 종류·완성·반경과 위치 | 밭 중심이 목책 반경 안인지 계산. 같은 계산이 `InPlainFort` 에 있음 (공개 아님) |
| 4 | `TeamEconomy.ResearchOf(무리)` 가 셋 다 2 | |
| 5 | `Squad.Veterancy == 3` | 부대가 작을수록 필요한 처치 수가 적음 (인원 × 3). 부대 인원 20기 이상 조건을 붙일지 정해야 함 |
| 6 | 판이 끝날 때 `TeamStats.Kills` | 판을 넘는 합계는 스팀 통계(정수)에 저장. 4장 ① 참고 |
| 7 | `DeadThisTick` 의 `TypeId`, `Killer` | 한 판 합계를 새로 들고 있어야 함 |
| 8 | `DeadThisTick` 의 `CartLoad > 0`, `Killer` | 위와 같음 |
| 9 | `SupplySourcesOf(나).Count` | |
| 10 | 이긴 판이고 `PointVictoryOn`, `PointLeader` 가 나, `PointHeldSeconds >= 300` | |
| 11 | `DeadThisTick` 의 `Killer` 가 가진 `UnitStrategy.HillGuard` | 언덕 지킴은 R37 시험 대기 중. 규칙이 바뀌면 함께 고침 |
| 12 | `BuildingOf` 의 종류·완성·`Level` | 빼앗은 산성도 셈 |
| 13 | 없음 | `DestroyedBuildingsThisTick` 에는 **누가 부쉈는지가 없다.** 건물 피해에 마지막 타격 유닛을 적어야 함 |
| 14 | 없음 | `FortressesCaptured` 는 **모든 팀 합계**라 쓸 수 없다. 팀별 점령 수가 필요 |
| 15~17 | `PlaySession.Ais` 의 `Difficulty`, `Teams` | 난이도는 저장 파일에도 들어 있음 |
| 18 | `DefeatCountdown(나)` 이 값을 가진 적이 있음 + 이긴 판 | 한 번이라도 있었는지 기억해야 함. 짓는 중인 사령부도 "있음"으로 침 |
| 19 | `TeamStats.PeakArmy` | 30초마다 재므로 늦게 열릴 수 있음 |
| 20 | `UnitsPerTeam == 2000`, `Teams == 4`, `TeamStats.Kills` | |

정리: 있음 10개(2·4·5·9·10·15·16·17·19·20), 조금 8개(1·3·6·7·8·11·12·18), 새로 2개(13·14).

## 3. 넣게 되면 알아 둘 것

- **저장·불러오기**: 7·8·11·18 의 한 판 합계는 지금 저장 파일에 없다. 저장하지 않으면 불러온 판에서 0 부터 다시 센다. `TeamStats` 에 넣어 함께 저장하는 것이 깔끔하지만 저장 형식 번호가 올라가고, 지금은 번호가 다른 옛 저장을 못 연다. 그래서 출시 전에 넣는 편이 싸다.
- **진 팀의 병력은 처치로 세지 않는다**: 패배한 팀은 유닛이 한꺼번에 사라지는데, 마지막 타격이 없어 `Kills` 에 들어가지 않는다. 6·20 이 부풀지 않는다.
- **죽인 유닛이 먼저 죽으면** 집계에서 빠지는 일이 있다 (날아가던 화살 등). 숫자 조건에는 영향이 작다.
- **구조**: 시뮬레이션은 그대로 두고, `Battlefield.Ticked` 를 듣는 감시자 하나가 조건을 보고 스팀에 알리는 방식이 맞다 (첫 게임 안내 `FirstGameGuide` 와 같은 모양). 13·14 만 시뮬레이션을 고친다.
- 스팀 연결(세션 5)은 지금 도전과제를 뺀 상태다. 시험용 앱 번호 480 으로는 우리 도전과제를 만들 수 없으니 앱 번호를 받은 뒤 확인한다.

### 스팀 규격 (공식 문서, 2026-12-26 확인)
일부는 문서 요약으로 읽었으므로 등록할 때 화면에서 다시 확인한다.
- 처음에는 **100개까지**. 프로필 기능 기준을 넘으면 늘어난다. 20개는 여유가 있다.
- 아이콘은 하나에 2장(땄을 때·못 땄을 때), 정사각형, PNG 256×256 권장(최소 64×64). 못 땄을 때 그림은 흑백으로 자동으로 만들 수 있다 → 그림은 20장만 그리면 된다.
- "숨김"은 이제 **스포일러(Spoiler)** 라고 부른다. 따기 전에는 이름과 설명이 가려지고, 스토어의 도전과제 칸에도 나오지 않는다.
- 설정한 언어마다 이름이 있어야 한다.
- 진행 막대는 통계 값을 연결해야 나온다 (6번).
- 출시 뒤 지우면 이미 딴 사람에게서도 사라진다. 지우지 말고 보관 처리한다. → **처음에 적게 넣고 늘리는 편이 안전하다.**
- 출처: [만드는 순서](https://partner.steamgames.com/doc/features/achievements/ach_guide), [통계와 도전과제](https://partner.steamgames.com/doc/features/achievements), [프로필 기능](https://partner.steamgames.com/doc/marketing/profile)

## 4. 사용자가 정할 것 (2026-12-26 모두 추천안대로 정함)
1. **전투 연습에서도 줄지.** 추천: 20번만 주고 나머지는 본 게임만. 연습은 시작부터 병력이 많아 1·5·6·7·8·11 이 너무 쉽게 열린다.
2. **난이도 도전과제(15~17)를 언제 확정할지.** 한때(econ4) 쉬움이 보통과 어려움을 4판 모두 이겼고, 본진 방어를 고친 뒤(econ6) 이 뒤집힘은 사라졌다. 다만 보통 대 어려움은 1승 1패라 차이가 아직 뚜렷하지 않다. 고친 AI 를 지도 3개로 다시 재는 econ7 이 남아 있으니, 그 결과로 "어려움이 정말 더 어려운지" 본 뒤 확정하는 것을 추천한다.
   - **확정 (2026-12-26, 세션 5, 기획·밸런스가 맡김)**: 15~17 은 지금 조건 그대로, "그 난이도의 상대에게 이긴다"만 본다. 시간·병력 조건은 붙이지 않는다.
   - 근거: econ7(AI 끼리 18판)에서 쉬움은 12판 중 2판만 이겼고, 보통 대 어려움은 2승 3패(1판 안 끝남)였다. 판 수가 적어 보통과 어려움의 차이는 갈리지 않는다. 조건을 더 까다롭게 할 근거도, 순서를 바꿀 근거도 없다.
   - "몇 분 안에 이기기"를 넣지 않은 까닭: 끝난 판이 12.7~55.0분으로 넓게 퍼졌고, AI 끼리의 길이라 사람이 이기는 데 걸리는 시간을 알려 주지 않는다. 사람이 해 본 기록이 생기면 다시 볼 수 있다.
   - 나중에 어려움 AI 를 고쳐도 조건과 문구는 그대로 쓸 수 있다. 다만 어려움이 보통보다 뚜렷이 어려워지기 전까지 16 의 난이도 ★★★ 는 추정이다.
3. **5번에 최소 인원을 붙일지.** 추천: 20기 이상. 없으면 5명짜리 부대가 적 15기만 잡아도 열린다.
4. **첫 출시에 몇 개 넣을지.** 추천: "새로" 2개(13·14)를 뺀 18개로 시작하고, 나머지는 업데이트 때 더한다.

## 5. 일부러 뺀 것
- 뒤에서 치기: 맞은 유닛 목록(`RearHitThisTick`)만 있고 누가 쳤는지 없어 새로 세야 한다. 나중 후보.
- 식량·나무·돌을 얼마 모으기: 값은 있지만 오래 틀어 두기만 해도 열린다.
- 져야 하거나, 우리 병력을 일부러 버려야 하는 것. 몇 시간 이상 켜 두기.
- 멀티플레이: 첫 출시에 없다.

## 6. 스팀 파트너 사이트에 등록할 표

2026-12-26, 세션 5. 앱 번호가 생긴 뒤 **사람이** 파트너 사이트에 넣는다. 사용자 결정(18개)에 따라 13·14 는 뺐다.

- **API 이름은 게임 코드의 정의 목록과 글자까지 같아야 한다.** 등록하고 나면 바꾸지 않는다. 이름과 설명은 정의 목록(`Achievements.All`)에서 그대로 뽑았다. 코드의 문구를 고치면 이 표도 함께 고친다.
- 15~17 의 조건은 지금 그대로 확정했다 (4장 2번).
- 설명은 한 줄로 짧게 썼다. 두 언어 모두 사용자가 읽고 고치기 전이다.

| # | API 이름 | 이름 (한) | 설명 (한) | 이름 (영) | 설명 (영) | 숨김 |
|---|---|---|---|---|---|---|
| 1 | `FORM_UP` | 대열을 갖춰라 | 부대의 진형을 바꾼다. | Form Up | Change a squad's formation. | |
| 2 | `FIRST_VICTORY` | 첫 승리 | 본 게임에서 이긴다. | First Victory | Win a main game. | |
| 3 | `BREADBASKET` | 들판의 곡창 | 성채 하나의 목책 안에 밭 3개를 둔다. | Breadbasket | Have 3 farms inside the palisade of one citadel. | |
| 4 | `HONED_TO_PERFECTION` | 갈고닦은 군대 | 한 판에서 보병·기병·궁병 연구를 모두 마친다. | Honed to Perfection | Complete all infantry, cavalry and archer research in one game. | |
| 5 | `BATTLE_HARDENED` | 역전의 부대 | 20명 이상인 부대를 숙련 3단계로 키운다. | Battle-Hardened | Raise a squad of 20 or more soldiers to veteran level 3. | |
| 6 | `MASTER_OF_THE_FIELD` | 전장의 지배자 | 끝까지 마친 본 게임을 모두 더해 적 5,000명을 쓰러뜨린다. | Master of the Field | Defeat 5,000 enemies in total across completed main games. | |
| 7 | `BLIND_THE_ENEMY` | 눈을 가리다 | 한 판에서 적 정찰병 10명을 잡는다. | Blind the Enemy | Defeat 10 enemy scouts in one game. | |
| 8 | `SEVERED_SUPPLY` | 끊어진 보급로 | 한 판에서 식량을 실은 적 수레 5대를 부순다. | Severed Supply | Destroy 5 enemy carts carrying food in one game. | |
| 9 | `LIFELINE` | 이어진 보급망 | 사령부와 이어진 보급 거점을 한꺼번에 7곳 갖는다. | Lifeline | Hold 7 supply points linked to your headquarters at once. | |
| 10 | `HOLDING_THE_KEYS` | 길목의 주인 | 요충지를 점령해 이긴다. | Holding the Keys | Win by holding key points. | |
| 11 | `HOLD_THE_HILL` | 물러서지 않는 언덕 | 한 판에서 언덕을 지키는 병사들이 적 50명을 쓰러뜨린다. | Hold the Hill | Have soldiers guarding a hill defeat 50 enemies in one game. | |
| 12 | `CASTLE_IN_THE_CLOUDS` | 구름 위의 성 | 산성을 3단계까지 증설한다. | Castle in the Clouds | Upgrade a fortress to level 3. | |
| 15 | `WORTHY_OPPONENT` | 호적수 | 모든 상대가 보통 이상인 본 게임에서 이긴다. | Worthy Opponent | Win a main game where every opponent is Normal or harder. | |
| 16 | `SEASONED_COMMANDER` | 노련한 지휘관 | 모든 상대가 어려움 이상인 본 게임에서 이긴다. | Seasoned Commander | Win a main game where every opponent is Hard or harder. | |
| 17 | `AGAINST_ALL_ODDS` | 사면초가 | 어려움 이상인 상대 세 팀과 겨룬 본 게임에서 이긴다. | Against All Odds | Win a main game against three opponents on Hard or harder. | |
| 18 | `NOT_OVER_YET` | 아직 끝나지 않았다 | 사령부를 모두 잃은 뒤 다시 세워 이긴다. | Not Over Yet | Lose every headquarters, rebuild and win. | 숨김 |
| 19 | `A_MIGHTY_HOST` | 구름 같은 대군 | 본 게임에서 전투 병력 500명을 한꺼번에 거느린다. | A Mighty Host | Command 500 combat troops at once in a main game. | |
| 20 | `EIGHT_THOUSAND_STRONG` | 팔천의 전장 | 네 팀이 2,000명씩 싸우는 전투 연습에서 적 1,000명을 쓰러뜨린다. | Eight Thousand Strong | Defeat 1,000 enemies in a battle practice with four teams of 2,000. | |

- **"매우 어려움"이 들어가면 고칠 글** (2026-12-27): 판정은 매우 어려움도 어려움으로 센다 (`AchievementWatcher`). 16·17 의 조건을 "어려움 이상" / "Hard or harder" 로 고친다. 코드와 이 표를 함께 고친다. → 2026-12-28 표를 코드(ai-hard-ach)와 같은 글로 고침.

### 다른 칸에 넣을 값
| 칸 | 값 |
|---|---|
| 설정하는 쪽 (Set By) | 모두 Client |
| 보이기 (Visibility) | 18 만 Spoiler, 나머지는 Visible |
| 진행 통계 (Progress Stat) | 6 만: 통계 `KILLS_TOTAL` (정수, 기본값 0, 늘기만 함), 범위 0~5000 |
| 한국어·영어 | 두 언어 모두 채운다. 편집기의 언어 고르기나 번역 CSV (`api_name`, `field`, 언어별 칸). 한국어 칸의 언어 코드는 문서에서 찾지 못했으니 내보낸 CSV 에서 확인 |

- 저장한 뒤 **게시(Publish)** 까지 해야 게임에서 이름을 찾을 수 있다. 게시 전에는 게임 로그에 "스팀에 없음"이 나온다.
- 스토어의 지원 기능 "스팀 도전과제"는 게시한 뒤에 켠다. 이름은 언어마다, 아이콘은 도전과제마다 있어야 한다.

### 아이콘 (그래픽 몫)
- 18장. 정사각형 PNG 256×256 (최소 64×64, 더 크면 256×256 으로 줄어듦). 딴 뒤 그림은 색이 있는 그림.
- 따기 전 그림은 흑백. 스팀이 자동으로 만들 수 있어 따로 그리지 않아도 된다.
- **만듦 (2026-12-26, 그래픽)**: `python -I tools/achievements/icons.py unity/Logs/AchievementIcons` 로 언제든 다시 만든다 (git 밖). `steam/` = 등록용 256×256 (`FORM_UP_ACHIEVED.png`·`FORM_UP_UNACHIEVED.png`, 스팀 문서의 이름 규칙이라 한꺼번에 올리면 도전과제에 맞춰짐), `game/` = 게임 안 목록용 128×128 (`form_up.png`, 못 딴 것은 `form_up_off.png`), `sheet.png` = 한눈에 보기.
- 이름과 그림 모두 모든 연령이 볼 수 있어야 한다 (피·시체 없이).
- 게임 안 도전과제 화면(세션 7)과 같은 그림을 쓴다. 등록용 36장(18개 × 2)은 이름이 6장 표와 모두 맞고 256×256 인 것을 확인했다 (세션 5).

### 한꺼번에 등록하기 (준비됨 2026-12-27, 세션 5)
편집기의 가져오기·내보내기(Bulk Import/Export)에 CSV 2개와 아이콘 36장을 끌어 놓으면 18개가 한 번에 만들어진다. 파일은 `tools/achievements/register.py` 가 코드에서 뽑고, 문서 표·아이콘과 어긋나면 만들지 않는다. 아직 스팀에 올려 본 적은 없다.
1. 통계 `KILLS_TOTAL` 을 먼저 만든다 (정수, 기본값 0, 늘기만 함).
2. 도전과제 편집기의 언어 설정에 영어·한국어를 넣고, 가져오기·내보내기에서 번역 CSV 틀을 내려받는다.
3. `python -I tools/achievements/icons.py unity/Logs/AchievementIcons` 로 아이콘을 만든다.
4. `python -I tools/achievements/register.py unity/Logs/AchievementSteam --icons unity/Logs/AchievementIcons/steam --app 앱번호 --template 내려받은_번역.csv` 를 돌린다. 한국어 칸 이름은 틀에서 읽는다 (문서에 없어서, 틀 없이 돌리면 `koreana` 로 적는다).
5. 만들어진 폴더의 파일을 모두 끌어 놓고, 미리보기에서 18개·숨김 1개·진행 막대 1개를 본 뒤 저장하고 게시한다 (사용자 허락).

### 게임이 스팀에 알리는 방식
- 방향은 게임 → 스팀 하나. 게임에서 따면 바로 알리고, 시작할 때 게임에는 있는데 스팀에 없는 것을 올린다. 스팀에만 있는 것은 게임 기록에 옮기지 않는다.
- 스팀이 없거나 시험용 번호 480 이면 아무것도 보내지 않는다. 보내지 못하면 1분 뒤 다시 보낸다.
- **계정마다 기록을 나눈다** (기획·밸런스 2026-12-26): 스팀으로 켜면 `achievements-<스팀 계정 번호>.json`, 스팀 없이 켜면 `achievements.json`. 스팀 계정으로 처음 켰을 때 계정 파일이 하나도 없으면 `achievements.json` 을 한 번 복사해 온다 (첫 계정만). 다른 계정은 빈 기록에서 시작한다.

출처 (2026-12-26 확인, 일부는 요약으로 읽음): [만드는 순서](https://partner.steamgames.com/doc/features/achievements/ach_guide), [ISteamUserStats](https://partner.steamgames.com/doc/api/ISteamUserStats)
