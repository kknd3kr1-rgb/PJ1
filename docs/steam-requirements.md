# 스팀 출시 요구사항 체크리스트

Steamworks 공식 문서와 대조함 (2026-12-25, 세션 5). 규격은 바뀔 수 있으므로 출시 직전에 Steamworks 대시보드의 체크리스트로 다시 확인한다.

표시: **[공식]** 공식 문서로 확인 · **[요약]** 공식 문서의 긴 페이지를 도구가 줄인 내용이라 출시 전 원문 재확인 · **[기사]** 언론 기사 · **[모름]** 확인하지 못함

## 0. 지금 우리 게임 상태

### 사용자 결정이 필요한 것 (대기)
| 무엇 | 왜 필요한가 |
|---|---|
| 게임 이름 | 캡슐 그림·로고·실행 파일·스토어 전부에 들어간다. 사용자 "추후에 생각" (2026-12-24) — 먼저 묻지 않는다 |
| 개발사 이름 | 스토어 표시와 저장 폴더 경로에 쓴다 (아래 "저장 폴더") |
| 등록 명의 (개인 / 사업자) | 법적 이름이 은행·세금 서류와 같아야 한다. 한국 등급분류에도 영향이 있을 수 있다 |
| 지원 언어 | 게임 글은 지금 한국어만 있다. 스토어 글은 영어가 필요하다 (2장) |
| AI 사용 표시 | 제출 때 설문에 답해야 한다 (5장) |
| 가격 | 3장의 가격 규칙 안에서 정한다 |

### 만들 것 (결정 없이도 준비할 수 있는 것은 ★)
| 항목 | 지금 | 필요한 것 |
|---|---|---|
| 회사·제품 이름 | `DefaultCompany` / `unity` (유니티 기본값) | 이름이 정해지면 바꾼다 |
| 저장 폴더 | 저장·스킨·프리셋이 `persistentDataPath` 아래. 이 경로에 회사·제품 이름이 들어간다 | **출시 전에 한 번만 바꾼다.** 바꾸면 이전 저장이 안 보이므로 옮겨 주는 처리도 함께 |
| 실행 파일 아이콘 | 시안 3개 (2026-12-26, `tools/app-icon/icons.py` 가 512·256 PNG, ICO, 184 JPG 를 만든다). 사용자가 고르기를 기다림 | 고른 것을 빌드에 넣기 |
| 빌드 방식 | IL2CPP (2026-12-26 사용자 결정). 유니티 IL2CPP 모듈·VS C++ 도구 설치함. 시험 빌드 690초·158MB, `Managed` 폴더 없음, 백신 검사 깨끗. 이전 Mono 는 백신 오탐이 있었음 ([defender-false-positive.md](defender-false-positive.md)) | 출시 빌드마다 폴더 전체 백신 검사 |
| ★ 올릴 때 뺄 폴더 | 빌드에 `unity_BurstDebugInformation_DoNotShip` 이 생김 | 빌드 도구가 `빌드폴더_DoNotShip` 으로 옮기게 코드 작성, 시험 빌드에서 옮겨지는 것 확인 (2026-12-25) |
| ★ 화면 설정 | 옵션에 품질·그림자·소리만 있음 | 창 모드·해상도 고르기 (스팀 필수로 확인된 것은 아니고 권장). 됨: 시험 통과·커밋 046c2eb (2026-12-26). 실제 창 전환은 게임을 띄워 사람이 확인 |
| ★ 만든 이·라이선스 화면 | 없음 | 첫 화면 "만든 이". **꼭 필요**: 지형 높이 자료(Terrain Tiles)의 출처와 pixelfx 의 MIT 문구 전체. 됨: 시험 통과·커밋 046c2eb, 1920×1080·1280×720 그림 확인 (2026-12-26) |
| 시스템 요구사항 | 다른 컴퓨터에서 잰 적 없음 | 최소·권장 사양을 정할 측정 (IL2CPP 출시 빌드가 생긴 뒤) |
| 스크린샷 | 8장 (2026-12-26, 1920x1080 실제 게임 화면, 모든 연령용 5장·전투 3장). `Editor/StoreShots.cs` 로 다시 찍는다. 그림은 `unity/Logs/StoreShots` (git 밖) | 그래픽이 바뀌면 다시 찍기 (규격은 4장) |
| 트레일러 | 없음 | 4장 |

빌드 크기는 123MB (2026-12-24 에 만든 것). 64비트 Windows 용만 만든다.

## 1. 등록과 일정
1. 계약 동의(비밀 유지·배포 계약) → 앱 비용 → 회사 정보 → 은행 → 세금 설문 → 본인 확인 [공식]
   - 개인도 "Sole Proprietorship"으로 등록할 수 있다. 은행 계좌 이름이 같아야 하고 별칭은 쓸 수 없다. [공식]
   - 세금 정보 확인은 **최대 30일** 걸릴 수 있다. [공식]
2. 앱 비용은 게임마다 **100달러**. 환불되지 않지만, 조정 총매출 1,000달러를 넘으면 돌려받는다. [공식]
3. 처음 몇 개 게임은 비용을 낸 날부터 **21일**이 지나야 출시할 수 있다. [공식]
4. 스토어 페이지를 먼저 제출하고, 그다음 빌드를 제출한다. 출시 전에 둘 다 통과해야 한다. [공식]
5. "출시 예정" 페이지를 **최소 2주** 공개한다. [공식]
6. 스토어 리뷰는 보통 3~5영업일. **7영업일 이상 전에** 제출하라고 안내한다. [공식] 최근에는 최대 12영업일까지 걸린다는 보도가 있다. [기사, 2026-11]
7. 통과해도 저절로 출시되지 않는다. 출시 단추를 직접 누른다. [공식]

**거꾸로 세면**: 세금 확인 30일, 비용 뒤 21일, 공개 2주, 리뷰 여유를 생각해 희망 출시일보다 **적어도 두세 달 전**에 등록을 시작하는 것이 안전하다 (이 기간은 우리 추정).

## 2. 스토어 페이지
- 게임 방식: **싱글 플레이어(AI 상대)만** — 첫 출시는 멀티 없음 (사용자 결정 2026-12-23, docs/game-design.md 13-10). 스토어 기능 표시도 싱글 플레이어로.
- 짧은 설명: "몇백 자"까지, 줄바꿈·목록 없는 글. 정확한 글자 수는 공식 문서에 없다. "지금 판매 중" 같은 때를 타는 말은 쓰지 않는다. [공식]
- 상세 설명: 그림 한 장 5MB, 합계 15MB 아래. 다른 사이트·다른 게임 링크 금지. [공식]
- 언어: 언어마다 인터페이스·음성·자막을 따로 표시한다. **영어가 기본 언어라 스토어의 모든 글 칸에 영어가 있어야 한다.** [공식] 게임 안에도 영어가 꼭 있어야 하는지는 문서에 없다. [모름] 게임이 지원하지 않는 언어를 적으면 리뷰에서 떨어진다. [요약]
- 시스템 요구사항을 적는다. [공식]
- 표시한 기능(컨트롤러, 도전과제, 클라우드 등)은 빌드에 실제로 있어야 한다. [요약]

## 3. 가격
- 가격 검토는 보통 1~2영업일. [공식]
- 가장 싼 기본 가격은 0.99달러 단계. [요약]
- 출시 할인은 출시와 동시에 시작하는 것만 된다. 그 밖의 할인은 출시 뒤 30일 동안 할 수 없다. [공식]

## 4. 그래픽 에셋
| 에셋 | 크기(px) | 형식 | 필수 | 규칙 |
|---|---|---|---|---|
| Header Capsule | 920 x 430 | 적혀 있지 않음 | 필수 | 그림과 로고만 |
| Small Capsule | 462 x 174 | 적혀 있지 않음 | 필수 | 로고가 거의 꽉 차게 |
| Main Capsule | 1232 x 706 | 적혀 있지 않음 | 필수 | 그림과 로고만 |
| Vertical Capsule | 748 x 896 | 적혀 있지 않음 | 필수 | 그림과 로고만 |
| Library Capsule | 600 x 900 | 적혀 있지 않음 | 필수 | 로고 포함, 부제는 됨, 다른 글 금지 |
| Library Header | 920 x 430 | 적혀 있지 않음 | 필수 | 없으면 Header Capsule 을 씀 |
| Library Hero | 3840 x 1240 | PNG | 필수 | **글자 금지**, 중요한 것은 가운데 860 x 380 안 |
| Library Logo | 너비 1280 또는 높이 720 | PNG (투명) | 필수 | 로고만 |
| 바로가기 아이콘 | 256 x 256 또는 512 x 512 | ICO·PNG | 필수 | |
| 앱 아이콘 | 184 x 184 | JPG | 필수 | |
| 스크린샷 | 1920 x 1080 이상, 16:9 | 적혀 있지 않음 | 필수 | 아래 |
| 트레일러 | 1920 x 1080 까지 | MOV·WMV·MP4 (H.264 + AAC 권장) | 필수 | 아래 |
| Event Cover | 800 x 450 | 적혀 있지 않음 | 이벤트를 올릴 때 | |
| Page Background | 1438 x 810 | 적혀 있지 않음 | 선택 | 은은한 그림 |

크기와 필수 여부는 [공식].

- **캡슐 글자**: 게임 그림·게임 이름·공식 부제만. 평점, 상, 할인, "찜하기" 같은 문구 금지. 모두 PG-13 수준. [공식]
- **스크린샷**: 최소 5장, 실제 게임 화면만 (컨셉 그림·홍보 문구 금지). 그중 4장 이상을 "모든 연령에 적합"으로 표시하는데, 유혈·폭력이 없어야 한다. [요약] → 전투 장면 말고 마을 짓기·행군 장면도 4장 찍는다.
- **트레일러**: 이제 권장이 아니라 **필수**. 초당 30 또는 60장, 5,000Kbps 이상. [공식]

## 5. 콘텐츠 설문
- 일반 내용, 성인 내용, 생성형 AI 세 부분을 모두 답한다. 답에 따라 여러 지역의 등급이 만들어져 스토어에 표시된다. [공식]
- 성인 내용은 게임에서 볼 수 없게 막아 둔 것도 빌드에 들어 있으면 밝혀야 한다. [공식]

### 생성형 AI (사용자 결정 대기)
- 밝혀야 하는 것: AI 로 만들어 **게임에 들어가고 플레이어가 보고 듣는 것** (그림·소리·이야기·번역 등). 개발을 빠르게 하는 도구로 쓴 것은 이 설문의 초점이 아니다. [공식]
- 적은 내용은 스토어 페이지에 공개된다. [기사, 2026-01]
- 우리 게임: 게임 실행 중에 AI 가 만드는 내용은 없다 (게임의 "AI 상대"는 생성형 AI 가 아니다). 하지만 아이콘·건물 모양·효과음·음악·게임 글은 Claude 가 쓴 코드와 글로 만들었다.
- **권장**: 코드로 만들었더라도 플레이어가 보고 듣는 것이므로 "미리 만든 AI 콘텐츠"로 밝힌다. 문서에 이 경우가 딱 적혀 있지는 않아 최종 판단은 사용자가 한다.

### 한국 등급분류 (확인 안 됨)
- 국내에 게임을 내려면 연령 등급분류를 받아야 한다는 보도가 있다. 전체~15세 PC 게임은 게임콘텐츠등급분류위원회(GCRB)가 맡고, 2026년 11월부터 설문과 서약으로 약 2일 만에 받는 간소화 절차가 생겼다. [기사, 2026-11]
- **[모름]** 스팀으로만 파는 개인 개발자도 꼭 받아야 하는지, 사업자등록 없이 신청할 수 있는지, 비용과 서류, 스팀 설문이 한국 등급을 대신하는지. 스팀 공식 문서에서 한국 안내를 찾지 못했고, 게임물관리위원회 누리집은 자동 접속을 막아 읽지 못했다.
- **할 일**: 등록 전에 사용자가 GCRB 에 직접 묻는다.

## 6. 빌드
- 스토어에 쓴 기능이 모두 든, 거의 최종인 빌드를 올린다.
- depot 이름과 실행 옵션(실행 파일 경로)을 정하고, depot 을 패키지에 넣는다. [공식]
- 스팀의 Play 단추로 **5분 이상** 실행한 기록이 최근 7일 안에 있어야 한다. [요약]
- 자주 떨어지는 까닭: 실행 오류, 필요한 설치 파일 빠짐, 디버그 빌드, 적어 놓고 없는 기능, 잘못 켜 둔 클라우드, 임시 그림·이름. [요약]
- **Steamworks 연동(SDK)은 필수가 아니다.** 권장일 뿐이라 첫 출시는 코드 연동 없이도 된다. [공식] DRM 이 필수라는 말도 문서에 없다.
- **클라우드 저장**: 코드를 고치지 않고 스팀 설정에서 폴더만 지정하는 방식(Auto-Cloud)이 있다. [요약] 켠다면 `Saves`·`unit_skins.json`·`squad_presets.json` 을 지정한다. 화면 설정처럼 컴퓨터마다 다른 것은 넣지 않는다. [공식] 저장 폴더 이름을 확정한 뒤 켠다.

## 참고 자료
- 그래픽: https://partner.steamgames.com/doc/store/assets , [standard](https://partner.steamgames.com/doc/store/assets/standard) , [libraryassets](https://partner.steamgames.com/doc/store/assets/libraryassets) , [rules](https://partner.steamgames.com/doc/store/assets/rules) , [community](https://partner.steamgames.com/doc/store/assets/community) , [trailer](https://partner.steamgames.com/doc/store/trailer)
- 등록·출시: [onboarding](https://partner.steamgames.com/doc/gettingstarted/onboarding) , [appfee](https://partner.steamgames.com/doc/gettingstarted/appfee) , [releasing](https://partner.steamgames.com/doc/store/releasing) , [coming_soon](https://partner.steamgames.com/doc/store/coming_soon) , [review_process](https://partner.steamgames.com/doc/store/review_process) , [pricing](https://partner.steamgames.com/doc/store/pricing)
- 설문·글·언어: [contentsurvey](https://partner.steamgames.com/doc/gettingstarted/contentsurvey) , [description](https://partner.steamgames.com/doc/store/page/description) , [languages](https://partner.steamgames.com/doc/store/localization/languages)
- 빌드: [uploading](https://partner.steamgames.com/doc/sdk/uploading) , [api](https://partner.steamgames.com/doc/sdk/api) , [drm](https://partner.steamgames.com/doc/features/drm) , [cloud](https://partner.steamgames.com/doc/features/cloud)
- 기사: [등급분류 간소화 (비즈워치 2026-11)](https://news.bizwatch.co.kr/article/mobile/2026/11/03/0019) , [리뷰 적체 (게임메카 2026-11)](https://www.gamemeca.com/en/view.php?gid=1782970) , [AI 표시 규칙 (GamingOnLinux 2026-01)](https://www.gamingonlinux.com/2026/01/valve-tweak-steam-ai-disclosure-form-for-developers-to-clarify-its-for-content-consumed-by-players/)

- [ ] 외부 그림 라이선스 확인: [asset-credits.md](asset-credits.md) 목록 (CC0)
