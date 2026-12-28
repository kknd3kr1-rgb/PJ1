# 스팀 스토어 글 초안

2026-12-26, 세션 5. 사용자가 고르고 고치기 전의 **초안**이다. 게임 이름은 PJ1 을 그대로 쓴다. 2026-12-27 세션 4 가 지금 게임(f6fd336)과 다시 대조했다.

## 확인 필요
- **지원 언어는 한국어와 영어**: 게임 화면을 두 언어로 볼 수 있다 (2026-12-27, 9c1c352). 음성은 없으므로 "인터페이스"만 표시한다.
- **"최대 8,000명"의 조건**: 전투 연습에서 네 팀 × 2,000명을 골랐을 때의 숫자다. 본 게임은 작은 본진에서 키워 간다. 다른 컴퓨터 성능 측정(`-pj1bench`) 전이라, 권장 사양에서 너무 느리면 숫자를 낮추거나 뺀다.

- **임시 이름**: "평야 성채"와 "일꾼 숙소"는 임시 이름이다. 본문에는 들판의 "성채"(citadels) 한 곳에만 나온다. 일꾼 숙소는 나오지 않는다. 이름을 바꾸면 그 줄을 두 언어 모두 고친다 ([답을 기다리는 일](waiting-for-user.md) 11번).
- **곧 들어갈 기능의 문장**은 본문에 넣지 않고 4장 "들어가면 바로 바꿀 문장"에 적어 두었다. 그 기능이 커밋되면 바꾼다. "매우 어려움"은 빠뜨리면 본문이 틀린 말이 되므로 꼭 바꾼다.

## 쓸 때의 규칙
- 규칙: 지금 게임에 실제로 있는 기능만 쓴다. 다른 게임 이름, 링크, 가격, "지금 판매 중" 같은 때를 타는 말은 쓰지 않는다.
- 짧은 설명: 공식 문서는 "몇백 자"라고만 적었다. 스팀 편집기가 300자에서 막는다는 바깥 글이 여럿이라 **300자(띄어쓰기 포함)** 를 한도로 잡았다. 등록한 뒤 편집기의 글자 수 표시로 확인한다.
- 긴 설명의 `[h2]`, `[list]`, `[b]` 는 스팀 편집기의 서식 표시다. 붙여 넣은 뒤 미리보기로 확인한다.
- 아래 `SHORT`·`LONG` 표시 사이의 글만 스토어에 넣는다.

## 1. 한국어판

### 짧은 설명
<!-- SHORT-KO -->
고지와 길목을 먼저 차지하고, 보급로를 지키며, 부대를 이끌어 적의 사령부를 무너뜨리는 중세풍 실시간 전략 게임. 진형을 짜서 적의 뒤를 치고, 산 위에 성을 쌓으세요. AI 세 팀까지 상대하며, 한 전장에 최대 8,000명이 맞붙습니다.
<!-- /SHORT-KO -->

### 긴 설명
<!-- LONG-KO -->
병사 한 명이 아니라 부대를 지휘합니다.

PJ1은 지형과 보급이 승패를 가르는 실시간 전략 게임입니다. 사령부 하나와 정찰대 두 무리로 시작해 밭과 벌목장을 짓고, 병력을 모으고, 고지와 길목을 차지하며 전선을 넓혀 갑니다. 일꾼을 따로 부릴 필요는 없습니다. 자리만 정하면 건물이 지어지고, 자원은 저절로 쌓입니다. 적의 사령부를 모두 무너뜨리면 승리합니다.

[h2]주요 특징[/h2]
[list]
[*][b]최대 8,000명의 전투[/b]: 팀당 최대 2,000명, 최대 네 팀이 한 전장에서 싸웁니다.
[*][b]부대 단위 지휘[/b]: 최대 200명으로 이루어진 부대를 아홉 개까지 이끕니다. 방진, 추행진, 학익진 등 일곱 가지 진형을 골라 대열을 갖추고, 명령을 여덟 개까지 미리 이어 두세요. 적을 쓰러뜨린 부대는 점점 강해집니다.
[*][b]지형이 곧 무기[/b]: 높은 곳에서는 더 강하게 치고, 궁병은 더 멀리 쏩니다. 숲은 화살 피해를 줄여 주고, 좁은 협곡에서는 적은 병력으로 많은 적을 막을 수 있습니다.
[*][b]끊기면 무너지는 보급[/b]: 저장소를 이어 지어 보급 범위를 넓히세요. 멀리 나간 부대에는 수레가 식량을 나릅니다. 적의 수레를 부수면 실린 식량의 절반을 빼앗습니다.
[*][b]산성과 공성[/b]: 높은 산에는 산성을, 들판에는 밭을 두른 성채를 짓습니다. 충차와 투석기로 성을 부수거나, 지키는 병력이 없는 성을 빼앗을 수도 있습니다.
[*][b]먼저 보는 쪽이 유리한 정찰[/b]: 정찰대로 지형과 적의 움직임을 살피고, 적의 정찰대를 잡아 상대의 눈을 가리세요.
[*][b]물고 물리는 병종[/b]: 전투 병종 열한 가지가 서로 강하고 약합니다. 창병으로 돌격을 막고, 기병으로 궁병을 노리고, 망치병으로 두꺼운 갑옷을 깨세요.
[/list]

[h2]혼자 즐기는 한 판[/h2]
[list]
[*][b]본 게임[/b]: 작은 본진에서 시작해 AI 한 팀에서 세 팀과 겨룹니다. 난이도는 팀마다 쉬움, 보통, 어려움 가운데 고릅니다. AI는 추가 자원을 받지 않습니다. 무기와 갑옷을 연구하고, 새로 뽑은 병력이 모일 곳을 정해 전선으로 바로 보내세요.
[*][b]전투 연습[/b]: 처음부터 병력을 가지고 바로 싸웁니다.
[*][b]처음 하기[/b]: 쉬운 상대와 겨루며 할 일을 한 줄씩 안내받습니다.
[*][b]내게 맞춘 전장[/b]: 지도 크기, 산악·평야 지형, 시작 자원, 요충지 점령 승리를 정합니다. 지도 번호를 바꾸면 새로운 지형이 만들어집니다.
[*][b]편의 기능[/b]: 게임 속도 조절과 일시정지, 저장과 자동 저장, 단축키 바꾸기, 부대 구성 미리 정하기, 병종 겉모습과 팀 색 바꾸기를 지원합니다.
[*][b]보기 편하게[/b]: 글자를 130%까지 키우고, 색약이 있어도 구별하기 쉬운 팀 색을 고를 수 있습니다.
[/list]
<!-- /LONG-KO -->

## 2. 영어판

### Short description
<!-- SHORT-EN -->
Seize the high ground, guard your supply lines and lead whole squads to bring down enemy headquarters in this medieval-style RTS. Form up, strike from behind and raise mountain fortresses. Face up to three AI teams, with as many as 8,000 soldiers on one battlefield.
<!-- /SHORT-EN -->

### Long description
<!-- LONG-EN -->
Command squads, not single soldiers.

PJ1 is a real-time strategy game where terrain and supply decide the war. Start with one headquarters and two scout parties. Build farms and lumber camps, raise an army, and push your front line forward by taking hills and passes. There are no workers to manage: pick a spot and the building goes up, and resources come in on their own. Destroy every enemy headquarters to win.

[h2]Key features[/h2]
[list]
[*][b]Battles of up to 8,000 soldiers[/b]: Up to four teams of 2,000 soldiers each fight on one battlefield.
[*][b]Squad command[/b]: Lead up to nine squads of up to 200 soldiers. Choose from seven formations, including the square, the wedge and the crane wing, and queue up to eight orders in advance. Squads grow stronger as they defeat enemies.
[*][b]Terrain as a weapon[/b]: Troops on high ground hit harder, and archers there shoot farther. Forests soften arrow fire, and a narrow gorge lets a few hold off many.
[*][b]Supply lines that can be cut[/b]: Extend your supply range with a chain of storehouses. Carts bring food to squads that march beyond it. Destroy enemy carts to take half the food they carry.
[*][b]Fortresses and sieges[/b]: Build fortresses on high mountains and walled citadels around farms on the plains. Break them with rams and catapults, or capture one left undefended.
[*][b]Scouting that matters[/b]: Send scouts to explore the land and track the enemy. Hunt down enemy scouts to leave your rivals blind.
[*][b]Units that counter each other[/b]: Eleven combat unit types, each with strengths and weaknesses. Stop charges with spearmen, run down archers with cavalry, and crack heavy armor with hammermen.
[/list]

[h2]Single-player battles[/h2]
[list]
[*][b]Main game[/b]: Grow from a small base and face one to three AI teams. Set each one to Easy, Normal or Hard. The AI gets no extra resources. Research better weapons and armor, and set rally points to send new troops straight to the front.
[*][b]Battle practice[/b]: Start with an army and go straight to the fight.
[*][b]First game[/b]: Play against an easy opponent with step-by-step guidance.
[*][b]Your own battlefield[/b]: Choose the map size, mountains or plains, starting resources and an optional victory by holding key points. Change the map number to generate new terrain.
[*][b]Comfort options[/b]: Adjustable game speed, pause, saving and autosaving, custom hotkeys, squad presets, unit appearances and team colors.
[*][b]Easier to read[/b]: Enlarge text up to 130% and switch to color-blind-friendly team colors.
[/list]
<!-- /LONG-EN -->

## 3. 태그 후보 (20개, 앞쪽이 중요)
2026-12-26 에 스팀의 공개 태그 목록에서 이름을 확인했다. 스팀은 앞 20개까지만 쓰고, 앞 5개가 게임을 잘 설명해야 한다. 출시 전에 5개 이상 붙여야 한다. [공식]

| 순서 | 영어 이름 | 한국어 이름 | 까닭 |
|---|---|---|---|
| 1 | RTS | 실시간 전략 | 장르 |
| 2 | Real Time Tactics | 실시간 전술 | 진형·후방 공격·지형 |
| 3 | Wargame | 전쟁 게임 | 보급·요충지 |
| 4 | Medieval | 중세 | 창·활·기병·성 |
| 5 | Base Building | 기지 건설 | 본진과 성 짓기 |
| 6 | Strategy | 전략 | 큰 갈래 |
| 7 | War | 전쟁 | 주제 |
| 8 | Tactical | 전술 | 병종 상성 |
| 9 | Military | 군사 | 부대 지휘 |
| 10 | Resource Management | 자원관리 | 식량·나무·돌 |
| 11 | Real-Time | 실시간 | 멈추지 않고 흐르는 싸움 |
| 12 | Singleplayer | 싱글 플레이어 | 혼자 하는 게임 |
| 13 | PvE | PvE | AI 상대 |
| 14 | Procedural Generation | 절차적 생성 | 지도 번호마다 새 지형 |
| 15 | Isometric | 아이소메트릭 | 비스듬히 내려다보는 화면 |
| 16 | 3D | 3D | 3D 모델 |
| 17 | Building | 건설 | 건물·길·다리 |
| 18 | Combat | 전투 | |
| 19 | Horses | 말 | 기병 병종 다섯 가지 |
| 20 | Replay Value | 리플레이 가치 | 지도·난이도·지형 설정 |

- 붙이지 않는 것: Real-Time with Pause(일시정지 중에는 보기만 되고 명령을 내릴 수 없음), Multiplayer·PvP·Co-op(없음), Historical(실제 역사를 다루지 않음), City Builder·Grand Strategy·4X(다른 장르), Low Poly(스팀 태그 목록에 없음).

## 4. 나중에 생기면 넣을 자리

### 들어가면 바로 바꿀 문장
초안이 있어 곧 들어갈 기능이다. 커밋되기 전에는 본문에 넣지 않는다.

**"매우 어려움" 난이도** (고르는 화면이 들어갈 때 꼭). 매우 어려움의 AI 는 식량을 20% 더 받으므로(임시값) "본 게임" 줄의 난이도 문장 둘을 바꾼다.
- 한국어: "난이도는 팀마다 쉬움, 보통, 어려움, 매우 어려움 가운데 고릅니다. 매우 어려움에서만 AI가 식량을 더 받습니다."
- 영어: "Set each one to Easy, Normal, Hard or Very Hard. Only Very Hard gives the AI extra food."

**연습 미션 네 개** ("처음 하기" 줄 앞에 새 줄).
- 한국어: `[*][b]연습 미션[/b]: 짧은 미션 네 개로 이동과 공격, 부대와 진형, 보급, 공성을 차례로 익힙니다.`
- 영어: `[*][b]Training missions[/b]: Four short missions teach movement and attack, squads and formations, supply, and siege.`

**ESC 메뉴의 도움말** ("처음 하기" 줄 끝에 덧붙임).
- 한국어: "조작법과 규칙은 게임 중에도 도움말에서 볼 수 있습니다."
- 영어: "Check the controls and rules in the in-game help at any time."

### 아직 없는 기능
지금은 없으므로 스토어 글과 기능 표시에 넣지 않는다.

| 기능 | 넣을 자리 |
|---|---|
| 멀티플레이 | 짧은 설명 끝, "혼자 즐기는 한 판" 다음에 새 묶음, 태그 Multiplayer |
| 스팀 도전과제 | 게임에는 18개가 있음 (2026-12-27). 파트너 사이트에 등록·게시한 뒤 "편의 기능" 줄과 스팀 기능 표시에 넣기 |
| 클라우드 저장 | "편의 기능" 줄과 스팀 기능 표시 |
| 컨트롤러 | 스팀 기능 표시 |
| 이야기 임무(캠페인) | "본 게임" 다음 줄 |

## 5. 올리기 전에 정할 것
- 게임 이름은 지금 PJ1 이다. 사용자가 바꾸면 본문 두 곳(한국어·영어 긴 설명의 둘째 문단)을 고친다.
- 맨 위 "확인 필요" 네 가지.
- AI 가 만든 그림·소리·글이 있으면 스팀 설문에 밝혀야 하는지 확인한다 ([steam-requirements.md](steam-requirements.md)).
