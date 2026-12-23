# 스팀 출시 요구사항 체크리스트

Steamworks 공식 문서 기준 요약(2026-12 조사). 규격은 바뀔 수 있으므로 출시 전 Steamworks 대시보드의 실제 체크리스트와 공식 템플릿으로 다시 확인한다.
"확인 필요" 표시는 공식 문서로 아직 대조하지 못한 항목이다.

## 1. 출시 절차
1. Steam Direct 등록 및 앱 비용 납부 (앱당 100달러, 확인 필요)
2. 스토어 페이지 작성 → 리뷰 제출
3. 스토어 페이지 통과("Ready for release") 후에야 빌드 리뷰 제출 가능
4. 출시 전 "Coming Soon" 페이지 공개 기간 확보 (최소 2주로 알려짐, 확인 필요)
5. 리뷰 기간: 보통 3~5영업일, 최소 7영업일 이상 여유를 두라고 안내됨 (최근 적체로 더 길어질 수 있음)

## 2. 스토어 페이지
- 게임 방식: **싱글 플레이어(AI 상대)만** — 첫 출시는 멀티 없음 (사용자 결정 2026-12-23, docs/game-design.md 13-10). 스토어 기능 표시도 싱글 플레이어로.
- 게임 이름, 짧은 설명, 상세 설명
- 스크린샷 (게임 실제 화면, 최소 5장·1920x1080 권장으로 알려짐, 확인 필요)
- 트레일러 (권장)
- 장르·태그, 지원 언어, 지원 OS, 시스템 요구사항
- 성인 콘텐츠 설문(Mature Content Survey) 작성
- 스토어 페이지에 표시한 기능(컨트롤러 지원, 도전과제 등)은 빌드에 실제 구현되어 있어야 함

## 3. 그래픽 에셋
모든 캡슐 이미지는 읽을 수 있는 게임 로고/이름을 포함하고, 정확한 규격이어야 하며, PG-13 수준이어야 한다. 2024년 8월부터 큰 규격으로 바뀌었고 예전 규격은 받지 않는다.

| 에셋 | 크기(px) | 비고 |
|---|---|---|
| Header Capsule | 920 x 430 | 필수 |
| Small Capsule | 462 x 174 | 필수, 더 작은 크기는 자동 생성 |
| Main Capsule | 1232 x 706 | 필수 (자료마다 다름, 공식 템플릿으로 확인) |
| Vertical Capsule | 748 x 896 | 확인 필요 |
| Page Background | 1438 x 810 | 선택 |
| Library Capsule | 600 x 900 | 확인 필요 |
| Library Hero | 3840 x 1240 | 확인 필요 |
| Library Logo | 1280 x 720 이내 (PNG 투명 배경) | 확인 필요 |
| Event Cover | 800 x 450 | 이벤트용 |

## 4. 빌드
- default 브랜치에 거의 최종인 빌드 업로드 (스토어에 쓴 기능 모두 포함, 리뷰 중·후 업데이트 가능)
- 실행 옵션(Launch Options)과 depot 설정 완료
- Steam 의 Play 버튼으로 최소 5분 이상 실행 기록이 있어야 빌드 리뷰 제출 가능
- 성인 전용 성적 콘텐츠로 표시한 경우 스토어 페이지와 빌드를 모두 제출해야 리뷰 시작

## 참고 자료
- https://partner.steamgames.com/doc/store/assets/standard
- https://partner.steamgames.com/doc/store/assets/libraryassets
- https://partner.steamgames.com/doc/store/assets/rules
- https://partner.steamgames.com/doc/store/review_process
- https://partner.steamgames.com/doc/store/releasing
- https://partner.steamgames.com/doc/store/coming_soon

- [ ] 외부 그림 라이선스 확인: [asset-credits.md](asset-credits.md) 목록 (CC0)
