"""출시 빌드 폴더를 살핀다. 읽기만 하고 게임을 켜지 않는다.
사용: python -I tools/build/check_release.py 빌드폴더 [--source 빌드한_소스] [--version 0.1.0] [--steam on|off] [--size 163] [--ship]
--source 는 unity 폴더가 든 자리 (기본: 이 저장소). --size 는 견줄 지난 빌드 크기(MB). --ship 이면 "주의"도 통과시키지 않는다.
종료 0 = 통과, 1 = 고칠 것이 있음."""
import argparse, fnmatch, json, re, struct, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.stdout.reconfigure(encoding="utf-8")
a = argparse.ArgumentParser()
a.add_argument("build", type=Path)
a.add_argument("--source", type=Path, default=ROOT)
a.add_argument("--version")
a.add_argument("--steam", choices=("on", "off"), default="on")
a.add_argument("--size", type=float, default=163)
a.add_argument("--ship", action="store_true")
a = a.parse_args()
build, data = a.build, a.build / "PJ1_Data"
STEAM_DLL = "PJ1_Data/Plugins/x86_64/steam_api64.dll"
# 측정하려고 잠깐 넣는 코드 (있으면 안 되는 이름). 새로 만들면 여기에 더한다
DEV_ONLY = ["PhaseClock"]
fails = warns = 0


def ok(text): print("  됨   " + text)


def bad(text):
    global fails
    fails += 1
    print("  실패 " + text)


def warn(text):
    global warns
    warns += 1
    print("  주의 " + text)


def read(path): return path.read_bytes() if path.is_file() else b""


files = [p for p in build.rglob("*") if p.is_file()] if build.is_dir() else []
if not files: sys.exit(f"빌드 폴더가 없거나 비었음: {build}")
rel = {p.relative_to(build).as_posix(): p for p in files}

# 1. 있어야 할 파일, 올리면 안 되는 파일 (뺄 목록은 스팀 설정 파일과 같은 것을 쓴다)
missing = [n for n in ("PJ1.exe", "GameAssembly.dll", "UnityPlayer.dll", "PJ1_Data/globalgamemanagers", "PJ1_Data/StreamingAssets/Terrain/yangpyeong_600.hgt") if n not in rel]
bad("없는 파일: " + ", ".join(missing)) if missing else ok("꼭 있어야 할 파일")
patterns = [p.replace("\\", "/").lower() for p in re.findall(r'"FileExclusion"\s+"([^"]+)"', (ROOT / "tools/steam/depot_build.vdf").read_text(encoding="utf-8"))]
extra = [r for r in rel if any(fnmatch.fnmatchcase(r.lower(), q) for p in patterns for q in (p, "*/" + p))]
bad("올리면 안 되는 파일: " + ", ".join(extra)) if extra else ok("올리면 안 되는 파일 없음")

# 2. 빌드 방식
if (data / "Managed").exists(): bad("Managed 폴더가 있음: IL2CPP 가 아니라 Mono 빌드")
else: ok("IL2CPP 빌드")
boot = read(data / "boot.config").decode("utf-8", "replace")
bad("개발용 빌드(Development Build)로 만듦") if re.search(r"player-connection-(debug|mode)|^development", boot, re.M) else ok("개발용 빌드 아님")

# 3. 편집기 도구·시험·측정용 코드
meta = read(data / "il2cpp_data/Metadata/global-metadata.dat")
has = lambda name: b"\0" + name.encode() + b"\0" in meta
if not has("GameHud"): bad("빌드 안의 이름표를 읽지 못함: 개발용 코드를 확인할 수 없음")
else:
    names = set(DEV_ONLY)
    for d in ("Editor", "Tests"):
        for f in (a.source / "unity/Assets/PJ1" / d).rglob("*.cs"):
            # 맨 바깥 클래스만 (안쪽 클래스는 Data 처럼 흔한 이름이라 엔진 것과 겹친다)
            names |= set(re.findall(r"^(?:    )?(?:(?:public|internal|static|sealed|partial|abstract) )*(?:class|struct) (\w+)", f.read_text(encoding="utf-8-sig"), re.M))
    if len(names) < 20: bad(f"소스에서 편집기·시험 코드를 찾지 못함: {a.source}")
    found = sorted(n for n in names if has(n))
    bad("개발용 코드가 들어감: " + ", ".join(found)) if found else ok(f"편집기·시험·측정용 코드 없음 (이름 {len(names)}개 찾아봄)")
assemblies = json.loads(read(data / "ScriptingAssemblies.json") or b'{"names":[]}')["names"]
tests = [n for n in assemblies if re.search(r"Tests|TestRunner|nunit|PJ1\.Editor|Assembly-CSharp-Editor", n, re.I)]
bad("시험·편집기 묶음이 들어감: " + ", ".join(tests)) if tests else ok("시험·편집기 묶음 없음")

# 4. 측정 모드, 오류 기록
dll = read(build / "GameAssembly.dll")
ok("측정 모드 (-pj1bench) 들어 있음") if has("BenchMode") else bad("측정 모드가 없음")
ok("오류 기록·비상 저장 들어 있음") if has("CrashLog") else bad("오류 기록이 없음")

# 5. 판 번호, 이름
managers = read(data / "globalgamemanagers")
packed = lambda s: struct.pack("<i", len(s.encode())) + s.encode()
if not a.version: warn("판 번호를 확인하지 않음 (--version 으로 알려 주기)")
elif packed(a.version) in managers: ok(f"판 번호 {a.version}")
else: bad(f"판 번호가 {a.version} 이 아님")
company, product = (read(data / "app.info").decode("utf-8").splitlines() + ["", ""])[:2]
if company == "DefaultCompany" or product == "unity": warn(f"회사·제품 이름이 유니티 기본값: {company} / {product} (출시 전에 바꾸기)")
else: ok(f"회사·제품 이름 {company} / {product}")

# 6. 스팀
if a.steam == "on":
    ok("스팀 연결 있음") if STEAM_DLL in rel else bad("steam_api64.dll 이 없음")
    rules = a.source / "unity/Assets/PJ1/Presentation/SteamRules.cs"
    m = re.search(r"uint AppId = (\w+);", rules.read_text(encoding="utf-8-sig")) if rules.is_file() else None
    if not m: bad("SteamRules.cs 에서 앱 번호를 읽지 못함")
    elif m[1] in ("TestAppId", "480", "0"): warn("스팀 앱 번호가 아직 시험용 480: 스팀에 올리지 않기")
    else: ok(f"스팀 앱 번호 {m[1]}")
else: bad("스팀 없는 빌드인데 steam_api64.dll 이 있음") if STEAM_DLL in rel else ok("스팀 연결 없음")

# 7. 크기, 만든 컴퓨터의 경로
size = sum(p.stat().st_size for p in files) / 1048576
(warn if abs(size - a.size) > a.size * 0.15 else ok)(f"크기 {size:.0f}MB, 파일 {len(files)}개 (지난 빌드 {a.size:.0f}MB)")
paths = set()
for r, p in rel.items():
    if p.suffix.lower() in (".dll", ".exe", ".dat", ".json", ".config", ".info") or "." not in p.name:
        body = dll if r == "GameAssembly.dll" else p.read_bytes()
        paths |= {(r, m.decode("latin-1")) for m in re.findall(rb"[A-Z]:[\\/]Users[\\/][^\\/\0]{1,40}[\\/]", body)}
if paths: warn("만든 컴퓨터의 폴더 이름이 남음: " + ", ".join(sorted(f"{r} ({p})" for r, p in paths)) + " → 사용자 폴더 밖에서 빌드하면 안 남음")
else: ok("만든 컴퓨터의 사용자 폴더 이름 없음")

save = rf"%USERPROFILE%\AppData\LocalLow\{company}\{product}"
print(f"\n저장 폴더: {save}\n  오류 기록 Logs\\error_날짜.txt (최근 5개), 비상 저장 Saves\\emergency.pj1, 유니티 기록 Player.log")
good = not fails and not (a.ship and warns)
print(f"\n{'통과' if good else '고칠 것이 있음'}: 실패 {fails}, 주의 {warns}")
sys.exit(0 if good else 1)
