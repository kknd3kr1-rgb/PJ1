"""스팀에 올리기 전에 빌드 폴더를 살핀다. 읽기만 하고 아무것도 지우거나 올리지 않는다.
사용: python tools/steam/check_build.py [빌드 폴더]   (기본 unity/Builds/WindowsIL2CPP)
종료 0 = 올려도 됨, 1 = 고칠 것이 있음."""
import fnmatch, re, sys
from pathlib import Path

here = Path(__file__).resolve().parent
build = Path(sys.argv[1]) if len(sys.argv) > 1 else here.parents[1] / 'unity/Builds/WindowsIL2CPP'
# 스팀 연결이 든 빌드라면 steam_api64.dll 도 있어야 한다 (없으면 오버레이·도전과제가 안 됨)
NEEDED = ['PJ1.exe', 'GameAssembly.dll', 'UnityPlayer.dll', 'PJ1_Data/globalgamemanagers', 'PJ1_Data/Plugins/x86_64/steam_api64.dll']

if not build.is_dir():
    sys.exit(f'빌드 폴더가 없음: {build}')
patterns = re.findall(r'"FileExclusion"\s+"([^"]+)"', (here / 'depot_build.vdf').read_text(encoding='utf-8'))
files = [p for p in build.rglob('*') if p.is_file()]
bad = []
for p in files:
    rel = p.relative_to(build).as_posix().lower()
    for pat in patterns:
        pat = pat.replace('\\', '/').lower()
        if fnmatch.fnmatchcase(rel, pat) or fnmatch.fnmatchcase(rel, '*/' + pat):
            bad.append(rel)
            break
missing = [n for n in NEEDED if not (build / n).is_file()]
print(f'폴더 {build}\n파일 {len(files)}개, {sum(p.stat().st_size for p in files) / 1048576:.0f}MB')
for b in bad: print('올리면 안 되는 파일:', b)
for m in missing: print('있어야 하는데 없는 파일:', m)
for name in ('app_build.vdf', 'depot_build.vdf'):
    if re.search(r'"(APP_ID|DEPOT_ID)"', (here / name).read_text(encoding='utf-8')): print(f'번호를 아직 안 넣음: {name}')
print('고칠 것이 있음' if bad or missing else '빌드 폴더는 올려도 됨')
sys.exit(1 if bad or missing else 0)
