# Windows Defender 오탐 (PJ1.Presentation.dll)

조사: 세션 7, 2026-12-24. 백신 설정은 바꾸지 않았다.

## 무슨 일인가
- 탐지 이름: `Trojan:MSIL/AgentTesla.IK!MTB`, 대상은 `PJ1.Presentation.dll` 하나. `PJ1.Simulation.dll`·`PJ1.Tests.EditMode.dll` 은 깨끗함.
- 기록: 2026-12-18 11:05~11:06, 2026-12-24 00:02~00:04 (게임 폴더), 2026-12-24 12:51 (임시 복사본). 정의 버전 1.467.146.0 에서도 걸림.

## 오탐으로 보는 까닭
- 유니티가 컴파일한 원본(`Library/Bee/artifacts/1900b0aE.dag/PJ1.Presentation.dll`)은 깨끗하고, 유니티 후처리(Unity.ILPP.Runner)를 거친 파일만 걸린다.
- 후처리에서 더해진 이름은 Entities·Burst 가 자동으로 넣는 등록 코드(`AssemblyTypeRegistry`, `__JobReflectionRegistrationOutput__` 등)뿐이다.
- 이 파일은 네트워크·레지스트리·암호화·다른 프로그램 실행 형식을 쓰지 않는다. `Assets` 에 외부 DLL 도 없다.
- 이름과 참조를 견준 조사라 100% 증명은 아니다. 최종 판정은 Microsoft 분석으로 받는다.

## 다시 검사 (코딩 세션, 2026-12-25, 정의 1.467.160.0, 검사만 하고 지우지 않음)
- 에디터 쪽 `Library/ScriptAssemblies/PJ1.Presentation.dll` (12-25 22:51 컴파일): **여전히 걸림**.
- 출시용 빌드 `unity/Builds/Windows/PJ1_Data/Managed/` 의 `PJ1.Presentation.dll`·`PJ1.Simulation.dll` (12-24 11:51 빌드, Mono): **둘 다 깨끗함**.
- 뜻: 지금은 플레이어가 받는 빌드가 아니라 에디터 쪽 후처리 결과만 걸린다. 다만 그 빌드는 일꾼 삭제 등 코드 변경 전 것이다. 빌드를 새로 만들 때마다 `Managed` 폴더를 다시 검사한다 (테스트 세션).
- 다시 검사하는 명령: `"C:\Program Files\Windows Defender\MpCmdRun.exe" -Scan -ScanType 3 -File <DLL 경로> -DisableRemediation`
- 코드 범위 좁히기는 하지 않는다 (아래 3번과 같은 까닭).

## IL2CPP 빌드 시험 (2026-12-25, 테스트 세션 93번, HEAD a613c9f, 정의 1.467.160.0)
- 준비: 유니티 Windows IL2CPP 모듈, VS 2022 Build Tools(MSVC 14.44, Windows SDK 10.0.26100) 설치 (사용자 허락 2026-12-25).
- 빌드 명령: `PlayerBuild.Windows -- -out Builds/WindowsIL2CPP/PJ1.exe -il2cpp`. `-il2cpp` 는 이번 빌드만 IL2CPP 로 만들고 끝나면 원래 방식으로 되돌린다. 출시 설정(Mono)은 그대로다. (그때 명령. 2026-12-26 부터는 옵션 없이 IL2CPP, 아래 절)
- 결과:
  - 빌드 690초, 오류 0, 경고 0.
  - 폴더 158MB: GameAssembly.dll 72.7MB, UnityPlayer.dll 36.9MB, PJ1.exe 0.67MB.
  - **Managed 폴더가 없다.** 걸리던 PJ1.Presentation.dll 자체가 빌드에 들어가지 않는다.
- 백신 검사: 빌드 폴더 전체 "found no threats".
- 디버그 폴더는 `Builds/WindowsIL2CPP_DoNotShip/` 로 옮겨졌다 (`PJ1_BackUpThisFolder_ButDontShipItWithYourGame`, `unity_BurstDebugInformation_DoNotShip`). 이 폴더는 올리지 않는다.
- 참고: 빌드 뒤 ProjectSettings.asset 에 `Standalone: 0`(Mono 를 명시) 한 줄이 생겨 지웠다. 기본값과 같다.
- ~~남음: 출시 설정을 IL2CPP 로 바꿀지 사용자 결정.~~

## 출시 빌드를 IL2CPP 로 바꿈 (사용자 결정 2026-12-26 "IL2CPP 로 바꿔줘", 코딩 세션)
- `ProjectSettings.asset` 의 `scriptingBackend` 에 `Standalone: 1` (IL2CPP). 에디터 메뉴로 빌드해도 IL2CPP 다.
- `PlayerBuild.Windows` 는 옵션 없이 IL2CPP 로 만든다 (약 11분). `-mono` 를 붙이면 이번 빌드만 Mono 로 빨리 만든다 — 시험용이고 출시에 쓰지 않는다. `-il2cpp` 옵션은 없앴다.
- 첫 IL2CPP 출시 빌드 (2026-12-26 00:16~00:24, 테스트 세션, 옵션 없이 기본값): `[PlayerBuild] Succeeded (IL2CPP)`, 오류 0·경고 0, 빌드 463초 (유니티 전체 485초), 폴더 158MB. 들어 있는 것: `PJ1.exe`·`GameAssembly.dll`·`UnityPlayer.dll`·`baselib.dll`·`UnityCrashHandler64.exe`·`D3D12`·`PJ1_Data`, **Managed 폴더 없음**. 배포하지 않는 폴더는 `Builds/Windows_DoNotShip` 로 옮김. Defender 로 `Builds/Windows` 폴더 전체 검사 → found no threats (정의 1.467.160.0). 빌드 뒤 ProjectSettings 차이는 `Standalone: 1` 한 줄뿐.
- 에디터·시험(EditMode·PlayAutoTest)은 그대로 Mono 로 돈다. 그래서 에디터 쪽 `Library/ScriptAssemblies/PJ1.Presentation.dll` 은 계속 걸릴 수 있다 (개발 컴퓨터 문제, 1번 신고로 해결).

## 해결 방법
1. **Microsoft 에 오탐 신고** (근본 해결, 사용자가 직접: 로그인·CAPTCHA 필요)
2. **출시 빌드를 IL2CPP 로** — 했음 (2026-12-26, 위 절): IL2CPP 는 C# 을 기계어로 바꿔 이 DLL 이 빌드에 들어가지 않는다. 새 출시 빌드마다 빌드 폴더 전체를 백신으로 다시 검사한다.
3. 하지 않는 것: 백신 끄기, 탐지를 피하려고 코드를 이리저리 바꾸기 (다음 빌드에서 또 걸릴 수 있고 근본 해결이 아님).

## 신고 방법
주소: https://www.microsoft.com/en-us/wdsi/filesubmission → **Software developer** 선택

| 칸 | 넣을 값 |
|---|---|
| 파일 | `C:\Users\user\Desktop\PJ1\unity\Library\ScriptAssemblies\PJ1.Presentation.dll` |
| Product used | Microsoft Defender Antivirus (Windows 11) |
| Company name | 직접 정한 이름 |
| Number of affected devices | 1-100 |
| Priority | Medium |
| What do you believe this file is? | Incorrectly detected as malware/malicious |
| Detection name | `Trojan:MSIL/AgentTesla.IK!MTB` |
| Definition version | `1.467.146.0` |

Additional information (영어로 써야 함, 그대로 붙여 넣기):

```
This DLL is a build output of our own Unity 6 (6000.3.30f1) game project, compiled locally from our own C# source code. It contains only game presentation code (rendering, camera, input, HUD, sound).

The compiler output is not detected. Only the file produced afterwards by Unity's own IL post-processing step (Unity.ILPP.Runner.exe, used by the Entities and Burst packages) is detected. The names added by that step are Unity's generated type and job registration code.

The assembly does not reference networking, registry, cryptography or process-launching types, and the project contains no third-party DLLs in its Assets folder.

Impact: real-time protection removes the file during compilation, so the project cannot be built or tested, and players could be affected after release. Please review and correct the detection.
```

DLL 은 빌드할 때마다 바뀐다. 신고 전에 파일이 지금도 걸리는지 확인하고, 판정을 받은 뒤 새로 빌드해 다시 검사한다.
