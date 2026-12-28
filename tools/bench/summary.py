# 측정 결과 파일들을 표로 정리한다. 예: python -I tools/bench/summary.py unity/Logs/bench/폴더
import re, sys
from pathlib import Path
from statistics import mean

sys.stdout.reconfigure(encoding="utf-8")
ROW = re.compile(r"^(.+?): 평균 ([\d.]+) fps, 1% 낮은 ([\d.]+) fps, 가장 긴 프레임 ([\d.]+)ms, 틱 평균 ([\d.]+)ms·최대 ([\d.]+)ms, 버린 시간 ([\d.]+)초, 유닛 (\d+)기")

def read(path):
    text = path.read_text(encoding="utf-8-sig")
    info = dict(l.split(": ", 1) for l in text.splitlines() if ": " in l and not ROW.match(l))
    rows = {m[1]: [float(x) for x in m.groups()[1:]] for m in map(ROW.match, text.splitlines()) if m}
    info["주의"] = re.findall(r"^- (측정 중에.+)$", text, re.M)
    return info, rows

runs, bad = [], []
for f in sorted(Path(sys.argv[1]).glob("*PJ1_bench_*.txt")):
    info, rows = read(f)
    if "전체" not in rows: bad.append(f"{f.name}: 결과가 없음"); continue
    if info.get("다른 유니티·PJ1", "").startswith("있었음"): bad.append(f"{f.name}: 다른 유니티·PJ1 이 켜져 있어 뺌"); continue
    runs.append((f.name, info, rows))
if not runs: sys.exit("쓸 수 있는 결과가 없음\n" + "\n".join(bad))
first = runs[0][1]
for k in ("커밋", "원격 데스크톱", "CPU", "메모리", "그래픽 카드", "해상도"): print(f"- {k}: {first.get(k, '적히지 않음')}")
print("\n| 판 | 품질 | 평균 fps | 1% 낮은 fps | 가장 긴 프레임 | 틱 평균 | 버린 시간 | 끝 유닛 | CPU 속도 | 전원 |\n|---|---|---|---|---|---|---|---|---|---|")
for name, info, rows in runs:
    a = rows["전체"]
    print(f"| {name} | {info['품질'].split(',')[0]} | {a[0]} | {a[1]} | {a[2]}ms | {a[3]}ms | {a[5]}초 | {a[6]:.0f} | {info.get('CPU 속도', '적히지 않음')} | {info.get('전원', '적히지 않음')} |")
print("\n| 품질 | 구간 | 판 수 | 평균 fps (판마다) | 1% 낮은 fps (판마다) |\n|---|---|---|---|---|")
for q in sorted({i["품질"].split(",")[0] for _, i, _ in runs}):
    group = [r for _, i, r in runs if i["품질"].split(",")[0] == q]
    for part in group[0]:
        v = [r[part] for r in group if part in r]
        print(f"| {q} | {part} | {len(v)} | {mean(x[0] for x in v):.1f} ({', '.join(str(x[0]) for x in v)}) | {mean(x[1] for x in v):.1f} ({', '.join(str(x[1]) for x in v)}) |")
notes = [f"{name}: {n}" for name, i, _ in runs for n in i["주의"]]
print("\n" + "\n".join(bad + notes) if bad or notes else "")
