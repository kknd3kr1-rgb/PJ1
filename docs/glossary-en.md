# 영어 용어집

2026-12-27, 세션 7. 게임 화면·스토어·도전과제에서 같은 것을 늘 같은 영어로 부르기 위한 표다. 사용자가 고치기 전의 **초안**이다.

## 쓰는 규칙
- 스토어 글([store-text.md](store-text.md))과 도전과제(`Achievements.cs`)에 이미 쓴 말을 그대로 따른다. 스팀에 도전과제를 등록한 뒤에는 이 표의 말을 바꿀 때 그쪽도 함께 바꾼다.
- 이름은 낱말마다 첫 글자를 크게(Lumber Camp), 설명 글은 문장처럼(첫 글자만 크게, 마침표) 쓴다.
- 미국식 철자(armor, color), 숫자는 1,000 처럼 쉼표.
- 단위: 초 = `s`, 미터 = `m`, "3기·3명" 은 뒤에 말이 필요하면 `3 soldiers`, 카드처럼 좁으면 숫자만.
- 명령·버튼은 동사로 시작한다 (Build, Train, Retreat).
- 다른 게임에만 있는 고유 이름은 쓰지 않는다. RTS 에서 두루 쓰는 말(attack-move, rally point)은 쓴다.

## 게임에 들어가는 자리
- 화면 글은 코드에 한국어로 쓰고 `Lang.T("…")` 로 감싼다. 값을 끼우면 `Lang.F($"…")`. 영어는 `Simulation/LangEnglish.cs` 의 표에 적는다.
- 한국어가 같아도 영어가 갈리면 쓰임을 붙인다: `Lang.T("창", "window")` ↔ 표의 `"창|window"`.
- 표에 빠진 글은 화면에 한국어로 나오고, `LangTests` 가 찾아 준다.

## 병종
| 한국어 | 영어 | 여러 명 | 비고 |
|---|---|---|---|
| 창병 | Spearman | Spearmen | |
| 검병 | Swordsman | Swordsmen | |
| 단검병 | Daggerman | Daggermen | |
| 망치병 | Hammerman | Hammermen | |
| 정찰병 | Scout | Scouts | |
| 궁병 | Archer | Archers | |
| 장궁병 | Longbowman | Longbowmen | |
| 석궁병 | Crossbowman | Crossbowmen | |
| 기병(검) | Sword Cavalry | Sword Cavalry | |
| 창기병 | Lancer | Lancers | |
| 기마궁수 | Horse Archer | Horse Archers | |
| 중갑기병 | Heavy Cavalry | Heavy Cavalry | |
| 기병 정찰대 | Mounted Scout | Mounted Scouts | 한 병종의 이름이라 party 를 붙이지 않음 |
| 일꾼 | Worker | Workers | |
| 충차 | Ram | Rams | |
| 투석기 | Catapult | Catapults | |
| 보급 수레 | Supply Cart | Supply Carts | 스토어 글처럼 앞에 나왔으면 cart |

갈래: 보병 Infantry · 기병 Cavalry · 궁병(갈래) Archers · 공성 병기 Siege Engines · 병력 Troops · 전투 병력 Combat Troops · 경갑 Light Armor · 중장갑 Heavy Armor · 방패 Shield

## 건물과 짓기
| 한국어 | 영어 | 비고 |
|---|---|---|
| 사령부 | Headquarters | 단수·복수 같음. 좁은 칸은 HQ |
| 밭 | Farm | |
| 벌목장 | Lumber Camp | |
| 채석장 | Quarry | |
| 일꾼 숙소·숙소 | Lodge | |
| 병영 | Barracks | |
| 기마병영 | Stable | |
| 저장소 | Storehouse | |
| 산성 | Fortress | 높은 산에 짓는 성 |
| 평야 성채·성채 | Citadel | 들판에 짓는 성. 산성(Fortress)과 섞어 쓰지 않는다. 처음 말 Stronghold 는 작은 화면 단추에서 잘려 2026-12-27 바꿈 |
| 목책 | Palisade | |
| 성문 | Gate | |
| 다리 | Bridge | |
| 흙길·흙도로 | Dirt Road | 한국어 두 이름이 같은 것 |
| 돌길·포장도로 | Paved Road | 한국어 두 이름이 같은 것 |
| 본진 | Base | |
| 건설 판 | Build Panel | |
| 증설 | Upgrade | |
| 짓는 시간 | Build Time | |
| 훈련·훈련 시간 | Train · Training Time | |
| 대기열 | Queue | |
| 연구 | Research | |
| 정찰 훈련 | Scout Training | |

## 자원과 보급
| 한국어 | 영어 | 비고 |
|---|---|---|
| 식량 / 나무 / 돌 | Food / Wood / Stone | |
| 비용 | Cost | |
| 보급 | Supply | |
| 보급 범위 | Supply Range | |
| 보급망·보급로 | Supply Lines | |
| 보급 거점 | Supply Point | 요충지(Key Point)와 다름 |
| 보급 경로 | Supply Route | 수레가 다니는 길을 직접 정하는 것 |
| 보급망에서 끊김 | Cut Off from Supply | |
| 굶주림 / 심한 굶주림 | Hungry / Starving | 두 단계 |

## 부대와 명령
| 한국어 | 영어 | 비고 |
|---|---|---|
| 부대 | Squad | 1번 부대 = Squad 1 |
| 특수 칸·특수 1 | Special Groups · Special 1 | 정찰대·공성 병기를 고르는 칸 |
| 정찰대 | Scout Party | |
| 부대 프리셋 | Squad Presets | |
| 편입 부대 | Assigned Squad | 병영에서 나온 병력이 들어갈 부대 |
| 대기(미지정) | Unassigned | |
| 숙련 1단계 | Veteran Level 1 | 도전과제와 같음 |
| 처치 | Kills | |
| 이동 | Move | |
| 행군 / 뛰기 | March / Sprint | |
| 공격 이동 | Attack-Move | |
| 정지 | Stop | |
| 후퇴 | Retreat | |
| 순찰 | Patrol | |
| 돌격 | Charge | |
| 매복·은신 | Ambush · Hidden | |
| 주둔 | Garrison | |
| 교전 중 | In Combat | |
| 언덕 지킴 | Holding the Hill | |
| 후방 공격 | Rear Attack | |

## 진형
| 한국어 | 영어 |
|---|---|
| 진형 | Formation |
| 방진 | Square |
| 횡진 | Line |
| 직진 | Column |
| 추행진 | Wedge |
| 학익진 | Crane Wing |
| 어린진 | Fish Scale |
| 원진 | Circle |

부대 프리셋 이름: 보병대 Infantry Squad · 궁병대 Archer Squad · 기병대 Cavalry Squad · 유격대 Raiding Squad · 혼성대 Mixed Squad

## 지형과 요충지
| 한국어 | 영어 | 비고 |
|---|---|---|
| 요충지 | Key Point | 도전과제·스토어와 같음 |
| 요충지 점령 승리 | Key Point Victory | |
| 고지 1단계 | High Ground 1 | 단계는 숫자만 붙임 |
| 협로 폭 12m | Pass, 12 m wide | |
| 협곡 | Gorge | 스토어와 같음. canyon 은 쓰지 않는다 |
| 들판 | Field | |
| 숲 | Forest | |
| 산 | Mountain | |
| 계곡 | Valley | |
| 절벽 | Cliff | |
| 미탐색·탐색하지 않은 곳 | Unexplored | |
| 시야 / 사거리 | Sight / Range | |

## 게임 종류·설정·결과
| 한국어 | 영어 | 비고 |
|---|---|---|
| 처음 하기 | First Game | 스토어와 같음 |
| 본 게임 | Main Game | 스토어와 같음 |
| 전투 연습 | Battle Practice | 스토어와 같음 |
| 이어하기 / 불러오기 | Continue / Load Game | |
| 저장 / 자동 저장 | Save / Autosave | |
| 게임 설정 | Game Setup | 옵션(Options)과 구분 |
| 옵션 | Options | |
| 병종 스킨 | Unit Appearance | 스토어의 unit appearances |
| 도전과제 | Achievements | |
| 만든 이 | Credits | |
| 난이도: 쉬움 / 보통 / 어려움 | Difficulty: Easy / Normal / Hard | |
| 지형: 균형 / 산악 / 평야 | Terrain: Balanced / Mountains / Plains | |
| 시작 자원: 적음 / 보통 / 많음 | Starting Resources: Low / Normal / High | |
| 맵 크기 / 지도 번호 | Map Size / Map Number | |
| 팀 / 팀 색 | Team / Team Color | |
| 승리 / 패배 / 무승부 | Victory / Defeat / Draw | |
| 일시정지 / 게임 속도 | Pause / Game Speed | |
| 단축키 | Hotkeys | |
| 켬 / 끔 | On / Off | |
| 적용 / 취소 / 닫기 / 뒤로 | Apply / Cancel / Close / Back | |
| 기본값으로 | Reset to Default | 좁으면 Reset |

## 좁은 칸에서만 쓰는 짧은 말

보통은 위 표의 말을 쓰고, 아래 자리에서만 짧게 쓴다 (2026-12-27, 그래픽). 툴팁에는 늘 긴 이름이 나온다.

| 한국어 | 짧은 영어 | 쓰는 자리 | 표의 쓰임 |
|---|---|---|---|
| 사령부 | HQ | 건설 단추 | button |
| 벌목장 | Lumber | 건설 단추 | button |
| 저장소 | Storage | 건설 단추 | button |
| 흙길 | Dirt Rd | 건설 단추 | button |
| 돌길 | Paved | 건설 단추 | button |
| 대기(미지정) | Reserve | 부대 카드 | card |
| 장궁병 | Longbow | 명령 단추 | button |
| 석궁병 | Crossbow | 명령 단추 | button |
| 기병 정찰대 | Mtd. Scout | 명령 단추 | button |
| 기병(검) | Sword Cav | 명령 단추 | button |
| 중갑기병 | Heavy Cav | 명령 단추 | button |
| 보병·궁병·기병 연구 1 | Infantry 1 · Archers 1 · Cavalry 1 | 명령 단추 | button |
| 편입 부대 | Join | 명령 단추 | button |
| 증설 2단계 | Level 2 | 명령 단추 | button |
| 정찰 훈련 1단계 | Scouts 1 | 명령 단추 | button |
| 보급 경로 | Supply | 명령 단추 | button |
| 학익진 | Crane | 진형 단추 | button |
| 어린진 | Scales | 진형 단추 | button |

## 아직 사용자가 정하지 않은 말
아래는 다른 말도 어울려서, 읽어 보고 바꾸고 싶으면 정하면 된다. 정하기 전까지는 표의 말을 쓴다.

| 한국어 | 지금 | 다른 후보 | 고른 까닭 |
|---|---|---|---|
| 단검병 | Daggerman | Skirmisher, Raider | 창병·검병·망치병과 이름 짓는 방식을 맞춤 |
| 학익진 | Crane Wing | Crescent | 스토어에 이미 씀. 모양을 모르는 사람에게는 설명 글이 도움 |
| 일꾼 숙소 | Lodge | Workers' Lodge | 좁은 버튼에 들어감 |
| 평야 성채 | Citadel | Stronghold | 건설 단추에 들어가는 길이 |
| 병종 스킨 | Unit Appearance | Unit Skins | 파는 스킨으로 오해하지 않게 |

## 넘칠 만한 곳
한국어보다 많이 길어져 칸을 넘을 수 있는 곳이다. 번역을 넣은 뒤 촬영으로 확인한다.

| 화면 | 긴 말 | 대책 |
|---|---|---|
| 건설 판 버튼 | 사령부 → Headquarters, 저장소 → Storehouse | 버튼만 짧은 말(HQ) 또는 글자 줄이기 |
| 명령 버튼 | 공격 이동 → Attack-Move, 보급 경로 → Supply Route | 두 줄 |
| 진형 버튼 | 학익진 → Crane Wing, 어린진 → Fish Scale | 두 줄 |
| 부대 카드 | 심한 굶주림 → Starving, 대기 → Unassigned | 좁으면 아이콘만 |
| 위쪽 자원 줄 | 식량·나무·돌 | 아이콘 + 숫자 |
| 게임 설정 줄 | 요충지 점령 승리 → Key Point Victory, 시작 자원 → Starting Resources | 이름 칸 넓히기 |
| 옵션 단축키 탭 | 게임 빠르게 → Speed Up, 부대 프리셋 → Squad Presets | 이름 칸 폭 확인 |
| 툴팁의 강함·약함 줄 | 병종 설명 전체 | 줄 바꿈 |

촬영 목록 (테스트 세션에 부탁, 1080·720 두 크기, 명령줄에 `-pj1lang en` 을 더함):
1. `MenuPreview` 전체 — 첫 화면, 게임 설정, 병종 스킨, 도전과제, 만든 이, 불러오기
2. `OptionsPreview` 전체 — 모든 탭과 저장 목록
3. `HudPreview` 전체 — 건설 판, 병영 고름, 부대 고름, 산성 고름, 툴팁, 경고, 결과 화면
