# 쌓인 패치 합치기 계획 (세션 4, 2026-12-27)

**지금 상태 (2026-12-28 00:00)**

게임 폴더에 이미 들어간 것 (모두 커밋 전, **다시 붙이지 않는다**):
- 1묶음 1~6: 건물, 짓는 중·손상, 병종, 전투 효과, 지형, 측정 모드. 유니티 시험 32/32 통과.
- 2묶음 7a~7e: 순간 멈춤 둘, 저장소 자리, 4팀 판 목표, 이긴 판 마무리.
- 표에 없던 AI 둘: 주둔 풀기(ai-release)와 물러나 회복하기(ai-regroup2). 둘 다 꺼진 채로 들어 있고, 측정 뒤 켤지 정한다. 예전에 버린 재집결과는 다른 것이다.
- 12d 노는 병영 알림 (23:57).

아직 붙일 것: 6b, 8, 9, 10, 11, 12a, 12a-2, 12b, 12c, 12e, 12f, 12g, 13, 14.
- 00:00 무렵의 게임 폴더 사본에 13 을 뺀 모두를 차례로 붙임: 전부 붙고 컴파일 오류 0. 유니티 시험은 초안마다 따로.
- 12a 는 **23:59 에 다시 뽑은 mission-ui.patch** 를 쓴다. mission-ui-2229-old.patch 는 쓰지 않는다.

커밋할 때 볼 것: 노는 병영 알림이 ESC 메뉴와 같은 파일 다섯(GameHud, HelpOverlay, OptionsMenu, KeyMap, LangEnglish)에 섞여 있다. 한 커밋으로 묶는 것이 쉽다. 나누려면 사본에서 `patch -R -p1 < drafts-coding-idle/idle-producers.patch` 로 빼면 된다 (확인함: 되돌려지고 컴파일 오류 0).

## 커밋 뒤 첫 묶음 (2026-12-28)

> **2026-12-28 00:35 커밋 1601e2d 는 R42 의 일부만 담았다** (ESC 메뉴, 건물·병종·전투 효과·건물 상태 그림). 음악·지형·AI·노는 생산 알림·측정 모드·깃발은 게임 폴더에 있지만 커밋되지 않았다. 아래 묶음은 그 나머지까지 든 게임 폴더 위에 붙는다. 나머지를 먼저(또는 함께) 커밋해야 하고, 빼고 커밋하려면 다시 맞춰야 한다.

R42 묶음(ESC 메뉴, 1묶음, 음악, AI, 노는 병영 알림)이 커밋된 뒤, 그것을 기다리던 것들을 아래 차례로 붙인다. 이 표가 아래의 옛 차례표보다 먼저다.

| 차례 | 초안 | 넣는 것 (`unity/Logs/` 아래) | 붙이는 법 | 시험 | 그림 |
|---|---|---|---|---|---|
| 0 | 정찰병 등 깃발 작게 | UnitMeshes.cs 한 파일. 이미 게임 폴더에 있음 (00:12). R42 커밋에서는 뺌. 없으면 drafts-graphics/units-flag/patch_flag.py | 있으면 다시 붙이지 않음 | UnitSkinTests (13/13 통과) | UnitSkinPreview |
| 1 | 코딩의 검토 고침 | drafts-coding-review-fix/review-fix.patch | -p1 | FxEffectTests, BuildingLookTests, BenchReportTests, IdleProductionTests, AchievementTests, PlayAutoTest | FxBattleShot |
| 2 | 매우 어려움 화면 | drafts-coding-ai-hard/ai-hard-ui.patch | -p1 | AiHardTests, SaveListTests, LangTests | MenuPreview |
| 3 | 도전과제 글 | drafts-coding-ai-hard/ai-hard-ach.patch | -p1 | AchievementTests, LangTests | - |
| 3b | 어려움 상성 기억 | drafts-coding-counter/counter-memory.patch (저장 형식 13 → 14) | -p1 | AiHardTests, AiDifficultyTests, SaveLoadTests, SaveListTests | - |
| 4 | 계정별 저장 폴더 | drafts-session5/cloud/cloud-folder.patch (2026-12-28 새 판) | **-p4** | SaveFolderTests, AchievementTests | - |
| 5 | 직접 저장 100칸 | drafts-session5/cloud/save-slots.patch (2026-12-28 새 판) | **-p4** | SaveListTests, LangTests | - |
| 6 | 그래픽 품질 단계 | drafts-session7-quality/patch.py | py | GraphicsLevelTests, UnitLodTests, LangTests | OptionsPreview |
| 7 | 미니맵 | drafts-session7-minimap/patch.py | py | MinimapTests | HudTourPreview, OverlayPreview |
| 8 | 게임 안 글 | drafts-session4-text/text-fix.patch | -p1 | FirstGameGuideTests, HelpOverlayTests, KeyMapTests, LangTests | HelpPreview |
| 9 | 연습 미션 | drafts-coding-mission/mission-ui.patch (23:59 판) | -p1 | MissionTests, MissionScreenTests, TutorialSeedTests, OptionPrefsTests | MissionPreview |
| 10 | 미션 중 저장 끔 | drafts-coding-mission/mission-ui-esc.patch | -p1 | MissionTests | - |
| 11 | 미션이 막히던 곳 | drafts-session4-mission/mission-fix.patch (**00:17 판**) | -p1 | 9와 같음. **9만 넣고 시험하면 미션 3이 실패한다** | - |
| 12 | "연습 미션 4" 한 줄 | drafts-session4-text/text-fix-mission4.patch | -p1 | FirstGameGuideTests, LangTests | - |
| 13 | 첫 화면 장면 | drafts-graphics/menu-scene/patch_menu.py | py, 한 번만 | MenuSceneTests | MenuSceneShot |
| 14 | 화면 크기별 확인 도구 | drafts-session7-screens/patch.py | py | ScreenFitTests, AccessibilityTests | ScreenFitPreview |
| 15 | 4팀 AI 측정 도구 | drafts-coding-ai4/ai4-measure.patch (새 파일 하나) | -p1, 3b 뒤에 (3b 가 더한 측정 칸을 씀) | BalanceMeasureAi4 의 짧은 시험 두 개 (묶음 도구는 돌리지 않으니 전체 시험에서 봄, 긴 측정은 따로) | - |
| 16 | 첫 화면 버전 표시 | drafts-session4-version/version.patch | -p1, 맨 뒤 | LangTests | MenuPreview (첫 화면 오른쪽 아래) |
| 17 | 첫 화면 저장 설명 언어 | drafts-graphics/menu-lang/menu-lang.patch | -p1, 13·16 뒤 | LangTests, MenuSceneTests | - |
| 18 | 명령 설명 상자 자리 | drafts-graphics/minimap-mouse/minimap-mouse.patch | -p1, 7 뒤 | MinimapTests | ScreenFitPreview |
| 19 | 스토어 사진 도구 | StoreShots.cs 한 파일. 이미 게임 폴더에 있고 첫 묶음 커밋 대상에 들어 있음 (그래픽 확인 2026-12-28). 게임에는 안 들어가는 촬영 도구 | 다시 붙이지 않음 | - | 푸시 뒤 StoreShots 한 번 |

- **꼭 지킬 앞뒤**: 2 → 3, 4 → 5, 9 → 10·11·12·13, 8 → 12, 9 → 14. 나머지는 바뀌어도 된다.
- **함께**: 3 을 저장할 때 docs/achievements-plan.md 6장 표 16·17 줄을 고친다 (코딩). 2 가 커밋되면 docs/store-text.md 의 난이도 문장, 9 가 커밋되면 연습 미션 문장을 넣는다 (세션 4).
- **시험 통과 (00:54 사본, unity/Logs/draft-batch/첫묶음2)**: 20개 모두 붙음, 시험 254/254, 촬영 15/15. 그 뒤 바뀐 초안 없음. BalanceMeasureAi4 의 짧은 시험만 따로 돌린다.
- **넣는 차례**: ① R42 나머지(음악, 지형, AI, 노는 생산 알림, 측정 모드, 깃발)를 **먼저 커밋**한다 (사용자 승인 필요). ② 그다음 이 묶음을 게임 폴더에 저장한다. ③ 저장한 게임 폴더가 `unity/Logs/R43-src` 와 같은지 비교 → 같으면 미리 돌린 R43 결과(EditMode 998/998, PlayMode 3/3, PlayAutoTest 통과)를 쓰고, 다르면 전체 시험을 다시 → 사용자 승인 → 커밋. 먼저 저장하면 LangEnglish·GameHud·MainMenu·TeamAi* 에서 두 묶음의 줄이 섞여 나눠 커밋하기 어렵다. ①에서 무엇을 빼기로 하면 저장하기 전에 다시 준비해 본다.
- **저장 형식**: 올리는 것은 3b 하나뿐이라 번호가 겹치지 않는다. 올린 뒤에는 그 전에 저장한 판을 열 수 없다. 다음에 올릴 때는 15.
- **도구로 한 번에** (테스트 세션): `python tools/bench/drafts/batch.py prepare --name 첫묶음` 뒤에 `run 첫묶음`. 목록(`drafts.json`)이 이 표와 같은 차례다. 시험 25개 클래스와 촬영 15가지를 유니티 한 번으로 돌린다.
- **손으로 돌릴 때의 필터**: 이어서 PlayAutoTest.
  `UnitSkinTests;AiHardTests;AiDifficultyTests;SaveLoadTests;AchievementTests;SaveListTests;SaveFolderTests;GraphicsLevelTests;UnitLodTests;MinimapTests;FirstGameGuideTests;HelpOverlayTests;KeyMapTests;LangTests;MissionTests;MissionScreenTests;TutorialSeedTests;OptionPrefsTests;MenuSceneTests;ScreenFitTests;AccessibilityTests;FxEffectTests;BuildingLookTests;BenchReportTests;IdleProductionTests`
- **확인한 것** (00:20 무렵의 게임 폴더 = R42 사본 + 깃발, 도구의 prepare 로도 모두 붙고 오류 0): 위 차례로 붙인 것과, 미션을 앞에 품질·미니맵·저장을 뒤에 붙인 것의 결과가 같다. 컴파일 오류 0 (Simulation·Presentation·Tests·Editor).
- **8,000기 성능**: 품질 단계가 그리기를 고치므로 이 묶음에서 한 번 잰다.
- **이 묶음 다음**: 6b 긴 판 안정성, 14 효과음(사용자가 듣고 답한 뒤), 13 스토어 스크린샷 도구.

## 결론
- 초안 19개가 지금 작업 트리(f6fd336 + 커밋 대기분) 위에 **모두 충돌 없이 붙고, 컴파일 오류 0** (Simulation·Presentation·Tests·Editor).
- 차례를 꼭 지킬 것은 아래 "반드시 앞뒤" 여섯 가지뿐이다.
- 컴파일과 붙는지만 본 것이다. 유니티 시험·그림·성능은 초안마다 따로 해야 한다.

## 먼저 끝나야 하는 커밋 대기분

| 이름 | 상태 | 이것을 기다리는 초안 |
|---|---|---|
| 명령 예약·집결 지점 | f6fd336 으로 커밋됨 | 없음 |
| ESC 메뉴·설정·도움말 | 커밋 대기 | 품질, 미니맵, 글, 미션, 미션 저장 끔, 미션 4 한 줄, 매우 어려움 화면 |
| 배경 음악 | 커밋 대기 (사용자가 고칠 곳이 있다고 하심) | 효과음 |
| 어려움 상성·매우 어려움 규칙 (ai-hard) | 원본에 저장됨, 커밋 전. 다른 AI 초안도 그 위에 저장됨 (따로 커밋하기 어려우니 AI 묶음으로 함께) | 긴 판 안정성 (Battlefield) |

까닭: 커밋 대기 중인 파일에 초안을 얹으면 두 작업의 줄이 섞여 따로 커밋할 수 없다.
ESC 메뉴와 음악은 MainMenu·PlayAutoTest 등이 서로 섞여 있을 수 있으니 커밋할 때 파일별로 본다.

## 붙이는 차례

경로는 `unity/Logs/` 아래. 패치는 `unity/Assets/PJ1` 에서 `patch -p1 < 파일`, py 는 `python 파일 <Assets/PJ1 폴더>`.

| 차례 | 초안 | 넣는 것 | 고치는 파일 (새 파일은 +) | 기다리는 것 | 붙인 뒤 시험 |
|---|---|---|---|---|---|
| **1묶음** | | | **커밋 대기 파일과 겹치지 않음: 시험만 통과하면 바로** | | |
| 1 | 건물 모양 | 〔게임 폴더에 있음〕 drafts-graphics/buildings/patch_buildings.py | BuildingRenderer, BuildingRendererFort, HudIcons, EconomyPreview | 유니티 그림 | 그림 EconomyPreview·OverlayPreview·IconPreview |
| 2 | 건물 짓는 중·손상 | 〔게임 폴더에 있음〕 drafts-graphics/building-states/patch_states.py | BuildingRenderer, BuildingRendererFort, BuildingSmoke, Instanced.shader, RubblePreview, +BuildingLook, +BuildingRendererStates, +BuildingLookTests | 1 | BuildingLookTests, 그림 RubblePreview |
| 3 | 병종 구분 | 〔게임 폴더에 있음〕 drafts-graphics/units/patch_units.py | UnitMeshes, UnitSkinPreview, UnitSkinTests | 유니티 그림 | UnitSkinTests, 그림 UnitSkinPreview |
| 4 | 전투 효과 | 〔게임 폴더에 있음〕 drafts-graphics/battle-fx/patch_fx.py | ProjectileRenderer, FxEffects, FxRules, SoftParticles, SoftParticleRules, BuildingRubble, Projectile.shader, FxEffectTests, +FxBattleShot | 유니티 그림 | FxEffectTests, 그림 FxBattleShot |
| 5 | 지형 | 〔게임 폴더에 있음〕 drafts-session7-terrain/apply.py | ForestRenderer, PropRenderer, TerrainShadows, Terrain.shader | 촬영 결과 (바뀔 수 있음) | TerrainShadowsTests, 그림 SceneShots |
| 6 | 측정 모드 | 〔게임 폴더에 있음〕 drafts-session7-bench/patch.py | BenchMode, BenchReport, BenchReportTests (게임 밖 파일은 README) | 없음 (수치는 9와 같은 빌드에서) | BenchReportTests |
| 6b | 긴 판 안정성 | drafts-session7-longgame/patch.py | Battlefield, BattlefieldEconomy, GameSound, +LongGameTests, +LongGameProbe | ai-hard·순간 멈춤 커밋, 배경 음악 커밋 (같은 파일을 고침) | LongGameTests, SaveLoadTests, SoundTests, 60분 판 한 번(LongGameProbe) |
| **2묶음** | | | **어려움 AI 측정이 끝나고 ai-hard 가 커밋된 뒤** | | |
| 7a | 순간 멈춤 b23 | 〔게임 폴더에 있음〕 drafts-coding-spikes/spikes-b23.patch | Battlefield, TeamAiEconomy, TeamAiSiege, TeamAiSupply, EnemySightings, TeamAi, +BattlefieldTickViews, +SpikeTests | ai-hard | SpikeTests, ScoutingTests, AiDefenseTests, SaveLoadTests, AiDifficultyTests, AiHardTests |
| 7b | 순간 멈춤 b1 | 〔게임 폴더에 있음〕 drafts-coding-spikes/spikes-b1.patch | EnemySightings, ScoutExplorer, TeamAi, +SimPhase, +SpikePhaseTests | ai-hard | 7a 와 같음 + SpikePhaseTests |
| 7c | 저장소 자리 찾기 | 〔게임 폴더에 있음〕 drafts-coding-ai-spot/ai-spot.patch | TeamAiSupply, +AiSupplySpotTests | 측정 끝 | AiSupplySpotTests, AiSupplyTests, AiAdvanceTests |
| 7d | 4팀 판 목표 | 〔게임 폴더에 있음〕 drafts-coding-ai-ffa/ai-ffa.patch | TeamAiEconomy, TeamAi, TeamAiDefense, TeamAiRally, +TeamAiFfa, +AiFfaTests | ai-hard | AiFfaTests, AiDefenseTests, AiRallyTests, AiDifficultyTests |
| 7e | 이긴 판 마무리 | 〔게임 폴더에 있음〕 drafts-coding-ai-ffa/ai-finish.patch, ai-release.patch (주둔 풀기) | TeamAi, SaveLoadTests, +TeamAiFinish, +AiFinishTests | 7d, AI 측정 | AiFinishTests, SaveLoadTests |
| **3묶음** | | | **ESC 메뉴 커밋 뒤** | | |
| 8 | 매우 어려움 화면 | drafts-coding-ai-hard/ai-hard-ui.patch | MainMenu, ResultScreen, SaveList, LangEnglish | ESC 메뉴, ai-hard | AiHardTests, SaveListTests, LangTests, 그림 MenuPreview |
| 9 | 그래픽 품질 단계 | drafts-session7-quality/patch.py | GraphicsOptions, InstanceBatch, ForestRenderer, PropRenderer, UnitRenderer, FxEffects, SoftParticles, Terrain.shader, OptionsMenu, LangEnglish, ScenePerfProbe, +GraphicsLevel, +GraphicsLevelTests | ESC 메뉴, 5 | GraphicsLevelTests, UnitLodTests, LangTests, 그림 OptionsPreview |
| 10 | 미니맵 | drafts-session7-minimap/patch.py | MinimapImage, GameHud, GameHudAlerts, StrategicOverlay, MinimapTests | ESC 메뉴 | MinimapTests, 그림 HudTourPreview·OverlayPreview |
| 11 | 게임 안 글 | drafts-session4-text/text-fix.patch | HelpOverlay, LangEnglish, FirstGameGuide, FirstGameGuideTests, HelpOverlayTests | ESC 메뉴 | FirstGameGuideTests, HelpOverlayTests, LangTests, KeyMapTests, 그림 HelpPreview·HudTourPreview |
| 12a | 연습 미션 | drafts-coding-mission/mission-ui.patch (23:59 판) | GameHud, MainMenu, OptionPrefs, LangEnglish, FirstGameGuide, PlaySession, PlayGame, AchievementStore, ProjectileRenderer, TerrainRenderer, UnitRenderer, +미션 파일들 | ESC 메뉴, 시드 확인 | MissionTests, TutorialSeedTests, MissionScreenTests, FirstGameGuideTests, LangTests, OptionPrefsTests, 그림 MissionPreview·MenuPreview |
| 12a-2 | 미션이 막히던 곳 고치기 (뒤에 더함) | drafts-session4-mission/mission-fix.patch | MissionRunner, TutorialMissions, BattlefieldMission, MissionOverlay, MissionTests (12a 의 새 파일들) | 12a | MissionTests, MissionScreenTests, TutorialSeedTests |
| 12b | 미션 중 저장 끔 | drafts-coding-mission/mission-ui-esc.patch | OptionsMenuGame | 12a | MissionTests |
| 12c | "연습 미션 4" 한 줄 | drafts-session4-text/text-fix-mission4.patch | FirstGameGuide, LangEnglish | 11, 12a | FirstGameGuideTests, LangTests |
| 12d | 노는 병영 알림 | 〔게임 폴더에 있음〕 drafts-coding-idle/idle-producers.patch | GameHud, HelpOverlay, OptionsMenu, KeyMap, LangEnglish, +GameHudIdle, +BattlefieldIdleProduction, +IdleProductionTests | ESC 메뉴와 함께 커밋 | IdleProductionTests, KeyMapTests, HelpOverlayTests, LangTests, 그림 HudTourPreview |
| 12e | 첫 화면 장면 | drafts-graphics/menu-scene/patch_menu.py (한 번만) | MainMenu, PlayGame, PresentationBootstrap, +새 파일 4개 | 1, 3, 9, 12a | MenuSceneTests, 그림 MenuSceneShot (준비 시간도 봄) |
| 12f | 계정별 저장 폴더 (클라우드 준비) | drafts-session5/cloud/cloud-folder.patch (`unity/Assets/PJ1` 에서 `patch -p4`, 다른 것은 대개 `-p1`) | SaveFolder, SaveFiles, SkinSettings, SquadPresetSettings, AchievementStore, SteamLink, SaveFolderTests | 없음. **첫 출시 전에 꼭** (나중에 바꾸면 저장 자리가 갈림) | SaveFolderTests, SaveListTests, AchievementTests |
| 12g | 직접 저장 100칸까지 | drafts-session5/cloud/save-slots.patch (`-p4`) | SaveList, SaveFiles, SaveListPanel, LangEnglish, SaveListTests | 12f. 매우 어려움 화면(8)이 같은 파일을 고치나 먼저 넣어도 됨 | SaveListTests, LangTests |
| 13 | 스토어 스크린샷 도구 | StoreShots.cs 는 drafts-graphics/store-shots/new/ (새 판), StoreShotsMission.cs 는 drafts-session7-shots/Editor/ | StoreShots, +StoreShotsMission | 12a (StoreShots 만은 언제든) | 그림 StoreShots·StoreShotsMission |
| **4묶음** | | | **배경 음악 커밋 뒤** | | |
| 14 | 효과음 | drafts-session7-sfx/patch.py + Editor/SoundPerfProbe.cs 복사 | SoundSynth, SoundRules, GameSound, GuideOverlay, SoundTests, +SoundCues, +GameSoundBattle | 배경 음악 | SoundTests |

묶음끼리는 기다리던 커밋이 먼저 끝난 쪽부터 해도 된다. 넣지 않는 것:
- 어려움 AI 재집결(drafts-coding-ai-regroup): TODO 에 "안 가·나·다 버림" 으로 적혀 있다. 되살린다면 `TeamAiRegroup.Regroups` 가 `AiDifficulty.Hard` 만 보아 매우 어려움에서 켜지지 않으니 `HardLike` 로 고쳐야 한다. 붙는 데와 컴파일에는 문제가 없어 눈에 띄지 않는다.
- drafts-graphics/mission, drafts-session4-tutorial: 연습 미션 패치에 이미 들어 있다. 함께 넣지 않는다.

## 반드시 앞뒤
1. 건물 모양 → 건물 짓는 중·손상
2. 지형 → 그래픽 품질 단계
3. ai-hard → 매우 어려움 화면
4. 연습 미션 → 미션 중 저장 끔, 미션이 막히던 곳 고치기
5. 게임 안 글·연습 미션 → "연습 미션 4" 한 줄 (먼저 넣으면 없는 메뉴를 가리킴)
6. 연습 미션 → StoreShotsMission.cs
7. 계정별 저장 폴더 → 직접 저장 100칸까지
8. 연습 미션, 건물 모양, 병종 구분 → 첫 화면 장면 (품질 "낮음"도 따르므로 품질 단계 뒤가 좋음)
9. 4팀 판 목표 → 이긴 판 마무리

## 여러 초안이 함께 고치는 파일

| 파일 | 초안 |
|---|---|
| LangEnglish | 매우 어려움 화면, 품질, 글, 미션, 미션 4 한 줄, 노는 병영 알림 |
| TeamAi | b23, b1, 4팀 목표, 이긴 판 마무리 |
| TeamAiEconomy | b23, 4팀 목표 |
| TeamAiSupply | b23, 저장소 자리 |
| EnemySightings | b23, b1 |
| FirstGameGuide | 글, 미션, 미션 4 한 줄 |
| MainMenu | 매우 어려움 화면, 미션, 첫 화면 장면 |
| PlayGame | 미션, 첫 화면 장면 |
| HelpOverlay | 글, 노는 병영 알림 |
| OptionsMenu | 품질, 노는 병영 알림 |
| Battlefield | b23, 긴 판 안정성 |
| GameSound | 효과음, 긴 판 안정성 |
| GameHud | 미니맵, 미션, 노는 병영 알림 |
| ForestRenderer, PropRenderer, Terrain.shader | 지형, 품질 |
| FxEffects, SoftParticles | 전투 효과, 품질 |
| ProjectileRenderer | 전투 효과, 미션 |
| UnitRenderer | 품질, 미션 |
| BuildingRenderer, BuildingRendererFort | 건물 모양, 건물 짓는 중·손상 |

모두 서로 다른 줄이라 충돌은 없다. 한 초안을 고치면 같은 줄의 다른 초안도 다시 붙여 본다.
미션 패치는 GameHud(미니맵 뒤)와 ProjectileRenderer(전투 효과 뒤)에서 "fuzz" 가 나온다. 두 곳 모두 맞는 자리에 들어간 것을 눈으로 확인했다.

## 확인한 것
- 19개를 1 → 14 와 거의 같은 차례(AI 넷을 맨 앞, 매우 어려움 화면을 맨 뒤)로 하나씩 붙이며 초안마다 컴파일: 오류 0. 미션은 22:29 판으로 다시 붙여 확인.
- AI 넷은 세 가지 차례로 붙여 결과가 같음. 먼저 나온 초안들(건물·병종·지형·전투 효과·품질·측정·글·효과음·미션·매우 어려움)은 거꾸로 붙여도 결과가 같음. 미니맵·건물 짓는 중·스크린샷 도구는 거꾸로 붙여 보지 않음.
- 세션 7(도구)과 그래픽도 각자 다른 차례로 합쳐 오류 0 이라고 알려 옴.
- 원본은 읽기만 함.
- 더한 것(6b, 7e, 12d, 12e)은 19개와 mission-fix 를 합친 사본에 두 차례(앞에서부터, 거꾸로)로 붙임: 결과 같음, 컴파일 오류 0. 23:50 무렵의 게임 폴더에 6b 와 idle-producers.patch 만 얹은 것도 오류 0. 12f 는 합친 사본 뒤에 붙여도, 게임 폴더에 먼저 넣고 연습 미션을 그 위에 얹어도 붙고 오류 0 (AchievementStore 는 다른 줄).

## 다시 확인하려면
초안이나 원본이 바뀌면 `python tools/bench/drafts/batch.py prepare --name <이름>` (세션 7, 유니티 없이 약 1분). 그 도구의 차례(drafts.json)는 이 표와 다르지만 "반드시 앞뒤" 를 모두 지키므로 그대로 써도 된다. 재집결 줄만 빼면 된다.
테스트가 촬영하려고 원본에 초안을 잠깐 넣어 둔 동안에는 돌리지 않는다 (2026-12-27 22:39 무렵 지형 네 파일이 들어가 있었다).
새 .cs 파일의 .meta 는 유니티가 만들며, 커밋할 때 함께 넣는다.
