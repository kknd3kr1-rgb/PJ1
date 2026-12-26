# PJ1

## 작업영역 구분
- 이 폴더(`C:\Users\user\Desktop\PJ1`)만 작업 대상. `C:\Users\user\Desktop\homenet` 은 별개 프로젝트이므로 읽기·수정·실행·커밋을 하지 않는다.
- homenet 의 규칙(CLAUDE.md, 메모리, 커밋 방식, 검증 탭 등)을 PJ1 에 적용하지 않는다.
- homenet 쪽 파일이 꼭 필요해 보이면 직접 열지 말고 사용자에게 먼저 묻는다.
- homenet 이 추가 작업 폴더로 붙어 있더라도 위 규칙은 그대로 따른다.

## 공통
- 답변·코드 주석·UI 문구는 한국어.
- **사용자에게 보이는 글은 모두 한국어로 쓴다** (2026-12-18 사용자 지시): 채팅 답변, 작업 마무리 요약(wrap_up recap·질문·버튼), 할 일 목록 문구, 진행 상황 알림, 파일 보낼 때 설명까지. 영어로 쓰지 않는다 (코드 이름·명령어·파일 경로만 원래대로).
- **작업 결과·요약 보고는 반드시 한국어** (2026-12-20 사용자 지시): 테스트 결과, 커밋 결과, 대화 요약·정리, 다른 세션·하위 에이전트가 보낸 영어 보고를 전할 때도 한국어로 옮겨 알린다.
- 할 일 목록은 [docs/TODO.md](docs/TODO.md). 작업을 시작·완료할 때와 사용자가 할 일을 말할 때 갱신한다 (진행 중 / 다음에 할 일 / 나중에 할 일 / 완료).
- **이어서 할 일이 없으면 "기획·밸런스" 세션에 다음 할 일을 묻는다** (2026-12-26 사용자 지시): 맡은 일이 끝나고 남은 일이 없을 때 SendMessage 로 묻는다. **테스트 결과나 다른 세션의 저장을 기다리느라 할 일이 없을 때도 묻는다** (2026-12-26 사용자 지시, "기다리는 중이면 묻지 않는다"던 2026-12-25 규칙을 바꿈). 이때 무엇을 기다리는지와 건드리면 안 되는 파일을 함께 알리고, 결과가 오면 기다리던 일의 확인을 먼저 끝낸다. 기획·밸런스 세션 자신은 TODO 에서 다음 일을 고른다.

## 목표 및 기준
1. **스팀 출시 양식 준수**: Steamworks 스토어 페이지·빌드 요구사항을 따른다. 세부 체크리스트는 [docs/steam-requirements.md](docs/steam-requirements.md). 규격이 불확실하면 Steamworks 공식 문서를 검색해 확인하고 해당 문서를 갱신한다.
2. **캐릭터는 로우폴리 3D 모델** (2026-12-17 사용자 결정, 이전 규칙 "사람은 선으로만" 대체): 사람·말은 무료로 상업 출시 가능한 라이선스(CC0 우선)의 로우폴리 3D 모델로 그린다. 병종 스킨(머리·상의·하의·무기·방패·말 색)과 팀 색 구분은 유지한다. 대규모 전투(4번)를 지키도록 유닛별 뼈대 애니메이션(Animator·SkinnedMeshRenderer)은 쓰지 않고, 애니메이션을 텍스처에 구워(VAT) 인스턴싱으로 그리며, 멀리서 볼 때는 간단한 메시(LOD)를 쓴다. 에셋 출처·라이선스는 docs/asset-credits.md 에 적는다.
3. **배경은 상세한 회화풍**: 배경·지형은 클래식 쿼터뷰 RTS 풍의 상세한 그림(얼룩진 풀밭, 흙 자국, 바위 비탈, 물가 모래, 빽빽한 둥근 숲과 그림자)으로 그린다. 특정 게임의 그림을 베끼지 않고 장르에서 흔한 표현만 쓴다. 대규모 전투 성능(4번)과 캐릭터가 잘 보이는 것을 해치지 않는 선에서 꾸민다.

4. **대규모 전투**: 팀당 최대 2,000 유닛, 최대 4팀 (최대 8,000 유닛)이 동시에 싸울 수 있어야 한다. 모든 쌍을 도는 계산(O(n²))이나 유닛별 노드 렌더링은 쓰지 않는다 (공간 격자·흐름장·MultiMesh).
5. **화면**: 기본 화면 크기(가장 넓은 화면)보다 줌아웃은 하지 않고, 마우스 휠 줌인만 허용한다. 화면 안의 유닛만 그린다. 왼쪽 아래 미니맵에 전체 지형과 유닛 움직임을 점으로 표시한다 (스타크래프트 방식).

## 장르 및 기술 스택
- **장르**: RTS (스타크래프트, 에이지 오브 엠파이어 류).
- **화면**: 3D 지형 + 비스듬히 내려다보는 직교(Orthographic) 카메라로 쿼터뷰 구성. 마우스 오른쪽 버튼을 누른 채 좌우로 끌어 회전(끌지 않고 떼면 우클릭 명령), 휠 줌인(기본 크기까지 줌아웃). Q·W·E·R 은 병종 스킬 키 (2026-12-16 사용자 결정).
- **엔진/언어**: Unity 6 LTS + DOTS (Entities, Burst, Jobs, Entities Graphics) + C#. (2026-12-14 Godot 4 에서 이전 결정. 계획·진행은 [docs/unity-migration.md](docs/unity-migration.md))
- **코드 구조**: 게임 규칙(유닛 능력치, 전투 계산, 자원·생산, AI 판단)은 ECS 시뮬레이션 계층(`Simulation`)에 두고, 계산 자체는 `Unity.Mathematics` 만 쓰는 정적 함수로 분리해 테스트한다. 렌더링·입력·카메라·UI·사운드(`Presentation`)는 시뮬레이션 데이터를 읽기만 하는 얇은 층으로 둔다. 유닛마다 GameObject 를 만들지 않는다 (엔티티 + 인스턴싱).
- **폴더 구조**: `unity/` = 유니티 프로젝트 (`Assets/PJ1/Simulation`, `Assets/PJ1/Presentation`, `Assets/PJ1/Tests`), `docs/` = 문서 (병종·지형 설계는 docs/game-design.md). (이전 순수 C# 규칙 `core/`·`tests/` 는 유니티로 모두 옮기고 2026-12-16 지움. 옛 코드는 git 기록에 있다.)
- **빌드·검증**: Unity 에디터를 명령줄 `-batchmode` 로 실행해 테스트(`-runTests`, EditMode·PlayMode)와 자동 테스트를 돌린다 (명령은 docs/unity-migration.md 의 "명령"). 기능을 추가하면 자동 테스트에도 검증 단계를 추가한다. 게임 창은 사용자가 요청할 때만 띄운다.
- **시험 시간 줄이기** (2026-12-26 사용자 결정, 모든 세션):
  1. AI 대전 측정(AI 끼리 한 판을 끝까지 돌리는 것)은 밸런스 수치를 정할 때만 하고, 판 수는 결정에 필요한 만큼만 적게 잡는다. 결과에 판 수를 적고, 판 수가 적어 갈리지 않으면 그렇다고 밝힌다.
  2. 8,000기 성능 측정은 성능에 영향을 주는 코드를 고쳤을 때만 한다.
  3. 평소에는 고친 기능의 시험만 필터로 돌리고, 전체 시험은 커밋 직전에 한 번만 돌린다 (여러 세션의 저장분을 묶어 한 번에).
- **작업 방식**: 사용자는 코딩하지 않는다. 코드·장면·설정 파일은 모두 Claude 가 텍스트로 작성하고, 가능한 한 명령줄로 실행·빌드·검증한다. 사용자에게는 설치·플레이 확인 등 꼭 필요한 조작만 요청한다.

## graphify

This project has a knowledge graph at graphify-out/ with god nodes, community structure, and cross-file relationships.

- 이 컴퓨터에선 `graphify` 명령이 PATH 에 없다. 아래의 `graphify ...` 는 모두 `python -m graphify ...` 로 실행한다 (2026-12-20 설치, 테스트 세션). graphify-out/ 은 git 에 올리지 않는다 (.gitignore).

Rules:
- When graphify-out/graph.json exists, use the graph before your first grep, search or source-file read for a codebase question, and put this rule in every subagent prompt that explores code. For a precise structural lookup, run a terse `file:line` command — `graphify def NAME`, `graphify callers NAME` / `graphify callees NAME` (add `--depth 3` for callers of callers), `graphify chain FROM TO`, `graphify importers FILE`, `graphify tests NAME`, or `graphify outline FILE`; `callers` already cross-checks with rg, so do not grep again to confirm. Use `graphify query "<question>"` for a broad question about how a feature spans files. Read raw files only for the lines these commands point to. Use `graphify path "<A>" "<B>"` for relationships and `graphify explain "<concept>"` for focused concepts. When the answer is under a Markdown heading, `graphify section "<heading>"` prints that section's text, so the .md need not be opened. These return a scoped subgraph, usually much smaller than GRAPH_REPORT.md or raw grep output.
- If graphify-out/wiki/index.md exists, use it for broad navigation instead of raw source browsing.
- Read graphify-out/GRAPH_REPORT.md only for broad architecture review or when query/path/explain do not surface enough context.
- After modifying code, run `graphify update .` to keep the graph current (AST-only, no API cost).
- A committed graphify-out/graph.json is rewritten whole on every build, so a large diff to it in a pull request is expected. Do not flag it as churn or suggest skipping the graph rebuild or its hooks.
