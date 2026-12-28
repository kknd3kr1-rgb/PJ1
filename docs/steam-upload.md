# 스팀에 빌드 올리기 (SteamPipe)

2026-12-26, 세션 5. **아직 한 번도 올려 보지 않았다.** 앱 번호가 생긴 뒤 이 순서로 한다.
표시: [공식] = 공식 문서에서 읽음, [요약] = 공식 문서를 요약으로 읽음 (올릴 때 화면에서 다시 확인), [모름] = 문서에서 못 찾음.

## 0. 먼저 있어야 하는 것
- 파트너 등록과 앱 번호·디포 번호. 디포는 게임 파일 묶음이고, 윈도우용 하나면 된다.
- `SteamRules.AppId` 를 받은 번호로 바꾼 IL2CPP 빌드. **시험용 480 그대로 올리지 않는다.**
- Steamworks SDK 의 ContentBuilder (안에 `steamcmd.exe` 가 있다). 파트너 사이트에서 받는다. **내려받기 전에 사용자 허락을 받는다.** 처음 켜면 스스로 새 판을 받는다. [요약]
- 빌드 올리기 전용 스팀 계정을 따로 두는 것을 권한다. 권한은 "Edit App Metadata"와 "Publish App Changes To Steam" 둘만. [요약]

## 1. 파트너 사이트에서 정할 것
1. 디포를 만들고 운영체제를 Windows, 64비트로.
2. 디포를 패키지에 넣는다. 우리끼리 시험하는 **Dev Comp 패키지와 파는 패키지에 같은 디포**가 있어야 한다. 빠지면 시험할 때 내려받아지지 않는다. [공식]
3. 실행 옵션: 실행 파일 `PJ1.exe`, 인자 없음. 설치 폴더 맨 위에 있으므로 폴더 이름은 쓰지 않는다. 앞에 `/` 나 `.` 도 붙이지 않는다. [요약]
4. 바꾼 설정을 게시(Publish)한다.

## 2. 설정 파일 (tools/steam/)
| 파일 | 하는 일 |
|---|---|
| `app_build.vdf` | 앱 번호, 올릴 폴더(`unity/Builds/WindowsIL2CPP`), 기록 폴더(`unity/Logs/SteamUpload`, git 밖) |
| `depot_build.vdf` | 디포 번호, 올릴 파일(폴더 전체), 뺄 파일 |
| `check_build.py` | 올리기 전 점검. 읽기만 하고, 뺄 목록은 위 파일에서 읽는다 |

- `APP_ID` 와 `DEPOT_ID` 를 받은 번호로 바꾼다. `DEPOT_ID` 는 두 파일에 있다.
- **계정 이름·비밀번호는 파일에 적지 않는다.**
- 뺄 파일: `*.pdb`, `*.log`, `steam_appid.txt`, `PJ1_bench_*.txt`, `PJ1_result_*.txt`, `measure.bat`, 이름이 `_DoNotShip`·`_ButDontShipItWithYourGame` 으로 끝나는 폴더. 빌드 도구가 이미 대부분 옮겨 두므로 두 번째 안전장치다.
- 뺄 목록(`FileExclusion`)을 여러 줄 쓰는 것과 폴더에 `*` 를 쓰는 것은 공식 예시에 있다. 정확한 규칙은 적혀 있지 않아 [모름] **미리 보기 목록에서 꼭 확인한다.**

## 3. 올리는 순서
1. 새로 빌드하고 백신으로 폴더를 검사한다.
2. 점검한다. "빌드 폴더는 올려도 됨"이 나와야 한다.
   ```powershell
   python tools/steam/check_build.py
   ```
3. `app_build.vdf` 의 `Preview` 를 `1` 로 둔 채 실행한다. 아무것도 올리지 않고 기록 폴더에 목록만 만든다. [요약] `SDK폴더` 는 푼 자리로, `계정이름` 은 올리기 전용 계정으로 바꾼다.
   ```powershell
   & "SDK폴더\tools\ContentBuilder\builder\steamcmd.exe" +login 계정이름 +run_app_build "C:\Users\user\Desktop\PJ1\tools\steam\app_build.vdf" +quit
   ```
   - 비밀번호와 Steam Guard 번호는 **사용자가 직접** 창에 넣는다. 명령에 비밀번호를 붙이지 않는다 (명령 기록에 남는다).
   - 한 번 로그인하면 `config\config.vdf` 에 로그인 정보가 저장된다. [요약] 이 파일은 남에게 주거나 git 에 올리지 않는다.
4. 기록 폴더의 목록에서 뺄 파일이 없는지, 파일 수가 점검 결과와 맞는지 본다. 폴더를 찾지 못하면 `ContentRoot` 를 전체 경로로 바꾼다 (기준 위치 설명이 문서 안에서 조금 다르다).
5. `Preview` 를 `0` 으로 바꾸고 같은 명령을 다시 실행한다. 이번에는 정말 올라간다. **올리기 직전에 사용자에게 확인한다.**
6. 파트너 사이트의 Builds 에서 먼저 시험용 가지(branch)에 올린다. 비밀로 하려면 **빌드를 걸기 전에** 비밀번호를 정한다. [공식]
7. 스팀에서 그 가지를 골라 받은 뒤 4장을 확인한다.
8. 괜찮으면 기본 가지(default)로 바꾼다. 기본 가지는 설정 파일로 자동으로 바꿀 수 없고 사이트에서 사람이 해야 한다. [공식] 출시한 뒤에는 휴대폰 확인이 더 필요하다. [공식]

## 4. 올린 뒤 확인
- 스팀의 Play 단추로 켜서 **5분 이상** 논다 (빌드 검토 조건, 최근 7일 안). [요약]
- 오버레이(Shift+Tab), 저장과 이어하기, 도전과제 하나.
- 다른 컴퓨터에서도 켜지는지. 필요한 설치 파일(재배포 패키지)이 있는지는 새 컴퓨터에서 확인한다.
- 검토에는 체험판이 아닌 온전한 게임을 기본 가지에 걸어 두어야 한다. [요약] 빌드 검토에 며칠 걸리는지는 문서에서 찾지 못했다. [모름]

## 5. 다른 컴퓨터에서 성능 재기 (사용자용)
스팀이나 유니티가 없어도 된다. 1분 반쯤 걸린다.

1. 이 컴퓨터의 `unity\Builds\WindowsIL2CPP` **폴더를 통째로** 복사한다 (약 160MB). `PJ1.exe` 만 옮기면 켜지지 않는다. USB 안에서 바로 켜지 말고 그 컴퓨터의 바탕 화면 같은 곳에 둔다.
2. 다른 프로그램을 끄고, 노트북이면 전원을 꽂는다.
3. 복사한 폴더를 열고 위쪽 주소 칸에 `powershell` 을 쳐서 Enter 를 누른다. 열린 창에 아래 한 줄을 넣는다.
   ```powershell
   .\PJ1.exe -pj1bench -pj1bench-quality=2
   ```
4. 큰 전투가 나온다. 스스로 꺼질 때까지 **마우스와 키보드를 건드리지 않는다** (약 70초).
5. `PJ1.exe` 옆에 `PJ1_bench_날짜_시각_q2.txt` 가 생긴다. 폴더에 쓸 수 없으면 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\unity` 에 생긴다. 이 파일을 보내 주면 된다. 컴퓨터 부품 이름과 속도만 들어 있고 개인 정보는 없다.
6. 느린 컴퓨터라면 끝의 `2`(높음)를 `0`(낮음)으로 바꿔 한 번 더 잰다. 최소 사양은 낮음, 권장 사양은 높음으로 정한다.

- "Windows의 PC 보호" 창이 뜰 수 있다. 서명하지 않은 프로그램이라 그렇다. 직접 만든 빌드를 직접 복사한 경우에만 계속한다. 백신이 막으면 끄지 말고 그대로 알려 준다.
- **지금 있는 빌드(2026-12-26 22:26)로는 재지 않는다.** 병력이 8,000명에서 4,919명까지 줄어 실제보다 빠르게 나온다. 고친 빌드가 나온 뒤에 한다.

## 출처 (2026-12-26 확인)
[올리기](https://partner.steamgames.com/doc/sdk/uploading), [디포](https://partner.steamgames.com/doc/store/application/depots), [가지](https://partner.steamgames.com/doc/store/application/branches), [빌드](https://partner.steamgames.com/doc/store/application/builds), [시험](https://partner.steamgames.com/doc/store/testing), [검토](https://partner.steamgames.com/doc/store/review_process)
