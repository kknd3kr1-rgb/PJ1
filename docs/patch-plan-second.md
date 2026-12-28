# 둘째 묶음 넣는 차례

세션 4, 2026-12-28, 기획 요청. 첫 묶음 20개가 든 게임 폴더(`unity/Logs/R43-src` 와 같음) 위에 붙인다. 앞 묶음은 [patch-plan-20261227.md](patch-plan-20261227.md).

**지금 상태**: 모두 초안이고 게임 폴더에는 아직 없다. 사본에 차례대로 붙이면 충돌이 없고 컴파일 오류도 0 이다. 함께 붙인 시험은 아직 돌리지 않았다.

## 차례

두 번에 나눠 커밋한다. 둘째 커밋은 측정과 진단이 끝난 것만 넣는다.

| 커밋 | 차례 | 초안 | 넣는 것 (`unity/Logs/` 아래) | 저장 형식 | 정해졌나 |
|---|---|---|---|---|---|
| 가 | 1 | 주둔 풀기 켬 | drafts-coding-garrison/garrison-release-on.patch | 14 → **15** | 넣기 확정 |
| 가 | 2 | 벌목장 한도 6 | drafts-coding-lumberA/lumber-a.patch | 그대로 | 넣기 확정 |
| 나 | 3 | 창병은 2단계 연구 몫을 안 봄 | drafts-session5-spear/**spear-share.v16.patch** | 15 → **16** | 측정 중 |
| 나 | 4 | 이른 무너짐 고침: 둘 중 하나 | drafts-session4-early/release-floor.patch (나) 또는 recall-garrison.patch (다) | 그대로 | 진단 뒤 고르고 10판 측정 |
| 나 | 5 | 연습 미션 4 의 한 줄 | drafts-session4-docs/mission4-tip.patch | 그대로 | 넣기로 함 |
| 나 | 6 | 4팀 측정 시드 고르기 (시험 도구) | drafts-session7-ai4seeds/ai4-seed-list.patch | 그대로 | 넣어도 게임은 안 바뀜 |

- 붙이는 법은 모두 같다: `Assets/PJ1` 에서 `patch -p1 --binary`.
- **꼭 지킬 앞뒤**: 1 → 3, 2 → 3, 1 → 4. 5 와 6 은 아무 때나 된다.
- 3 이 측정에서 떨어지면 빼고 4~6 만 넣는다. 4 는 3 이 없어도 붙는다.
- 커밋은 둘 다 사용자 승인이 있어야 한다.

## 저장 형식

- 가를 넣으면 15, 나에 창병이 들어가면 16 이다. 창병을 빼면 15 그대로다.
- 창병 초안은 파일이 둘이다. **넣을 때는 v16** 을 쓴다. `spear-share.patch` 는 형식을 15 로 둔 측정용이다. 가를 커밋한 뒤 이것을 넣으면 번호는 같은데 내용이 다른 저장이 생겨, 앞 저장을 잘못 읽을 수 있다.
- 번호가 오를 때마다 그 전에 저장한 판은 열리지 않는다. 플레이 확인용 빌드를 나 뒤에 만들면 한 번만 겪는다.

## 겹치는 파일

| 파일 | 고치는 초안 | 괜찮은가 |
|---|---|---|
| Save/SaveGame.cs | 1, 3 | 같은 번호 줄을 고친다. 차례를 지키면 붙는다 |
| Save/AiSave.cs | 1, 3 | 1 이 더한 칸 바로 뒤에 3 이 더한다. 차례를 지키면 붙는다 |
| Economy/TeamAiEconomy.cs | 2, 3 | 3 이 2 위에서 만들어졌다 |
| Scouting/TeamAiFinish.cs, AiReleaseTests | 1, 4 의 "나" | "나"가 1 위에서 만들어졌다 |
| SaveLoadTests 의 저장하지 않는 값 목록 | 1, 4 의 "다" | "다"가 1 위에서 만들어졌다. 창병 초안은 새 판에서 이 줄을 고치지 않아 손으로 합칠 것이 없다 |

나머지 파일은 한 초안만 고친다: TroopResearch.cs(3), TeamAi.cs·TeamAiDefense.cs(4 의 "다"), LangEnglish.cs·TutorialMissions.cs(5), BalanceMeasureAi4.cs(6).

## 시험

**가** (8개 클래스)

`AiReleaseTests;AiGarrisonKeepTests;AiFinishTests;AiLumberTests;StartQuarryTests;AiDifficultyTests;SaveLoadTests;SaveListTests`

**나** (4 를 "나"로 고르면 13개 클래스)

`AiSpearShareTests;AiLumberTests;StartQuarryTests;TroopResearchTests;AiReleaseTests;AiGarrisonKeepTests;AiFinishTests;AiDifficultyTests;AiHardTests;SaveLoadTests;SaveListTests;LangTests;MissionTests`

4 를 "다"로 고르면 뒤에 더한다: `;AiRecallTests;AiDefenseTests;AiSupplyTests`

- 6 의 짧은 시험은 묶음 도구가 돌리지 않는다(클래스 이름이 Tests 로 끝나지 않음). 전체 시험에서 본다.
- 전체 시험은 커밋마다 직전에 한 번이다. 촬영과 8,000기 성능 측정은 넣지 않았다. 그리기를 고치는 초안이 없고, AI 판단에 더한 계산은 유닛 목록을 한 번 도는 정도다.

## 도구로 한 번에

`drafts.json` 에 넣을 줄은 `unity/Logs/drafts-session4-second/drafts-later.json` 에 있다. 첫 묶음이 푸시된 뒤 `tools/bench/drafts/drafts.json` 의 `drafts` 끝에 붙인다. 모두 `later` 라 `--only` 로 부를 때만 붙는다.

- 가: `python tools/bench/drafts/batch.py prepare --name 둘째-가 --only garrison-release,lumber-a`
- 나: 가가 게임 폴더에 든 뒤 `python tools/bench/drafts/batch.py prepare --name 둘째-나 --only spear-share,release-floor,mission4-tip,ai4-seeds` ("다"면 release-floor 대신 recall-garrison)
- release-floor 와 recall-garrison 은 하나만 고른다. 함께도 붙지만 둘을 같이 재지 않았다.

이미 준비한 사본: `unity/Logs/draft-batch/` 의 둘째묶음-앞(가), 둘째묶음-나2(1·2·3·4의 "나"·5·6), 둘째묶음-다2(4가 "다"). 초안이 바뀌면 다시 준비한다.

## 넣은 뒤 고칠 문서

- [balance-log.md](balance-log.md): 1·2 의 "아직 넣지 않았다"와, 3·4 의 측정 결과
- [tutorial-missions.md](tutorial-missions.md): 5 가 바꾼 한 줄의 인용
- [game-design.md](game-design.md): AI 의 벌목장 한도, 주둔 풀기, 창병과 연구 몫, 고른 4 의 규칙
