"""AI 난이도 맞대결 결과(balance-ai*.md) 여러 개를 한 표로 묶는다.

쓰기: python tools/bench/summarize_ai18.py [-o 결과.md] [--head "git 9c1c352 ..."] 파일1.md 파일2.md ...
읽는 것: 판별 표 (BalanceMeasureAi.cs). HardWatch 열은 없어도 된다. 한 판은 팀 0·1 두 줄이 다 있어야 센다.
"""
import argparse
import math
import pathlib
import sys

ORDER = ["쉬움", "보통", "어려움", "매우 어려움"]
COUNTERS = ["상성 훈련/상성 칸 훈련/모든 훈련 (묶음)", "상성 훈련/모든 훈련 (묶음)"]   # 있는 것만 (판마다 칸이 다르면 첫째 것)
HARD = ["1.3배 모자란 때 %", "아는 적/실제 적 평균", "모자란 때 밖에 서 있는 병력 평균/최대", "저장소로 가는 병력 %", "싸우는 병력 중 수가 밀린 %"]
LONG = 45.0


def cells(line):
    return [c.strip() for c in line.strip().strip("|").split("|")]


def read(path):
    """판 목록: (쌍, 시드, 자리) 마다 팀 0·1 의 줄."""
    head, rows = None, {}
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        if not line.startswith("|"):
            head = None
            continue
        c = cells(line)
        if c[0] == "시드":
            head = c if "결과" in c else None   # 5분마다의 흐름 표는 읽지 않는다
        elif head and c[0].isdigit():
            if len(c) != len(head):
                sys.exit(f"{path.name}: 칸 수가 머리글과 다름 ({len(c)} / {len(head)}): {line[:80]}")
            row = dict(zip(head, c))
            rows.setdefault((int(row["시드"]), row["자리"], row["끝난 때"]), []).append(row)
    games = []
    for (seed, seat, _), pair in rows.items():
        # 같은 시드·자리·끝난 때가 다른 쌍에서 겹쳐도 팀 0·1 순서로 적히므로 둘씩 끊는다
        for i in range(0, len(pair), 2):
            two = pair[i:i + 2]
            if len(two) < 2 or [r["팀"] for r in two] != ["0", "1"]:
                print(f"주의: {path.name} 시드 {seed} {seat} — 두 팀의 줄이 다 없어 뺌", file=sys.stderr)
                continue
            names = tuple(sorted((r["난이도"] for r in two), key=ORDER.index))
            won = [r for r in two if r["결과"] == "승"]
            games.append(dict(pair=names, seed=seed, seat=seat, teams=two, minutes=float(two[0]["끝난 때"].rstrip("+")),
                              winner=won[0] if len(won) == 1 else None, file=path.name))
    return games


def p_value(a, b):
    """반반이라고 할 때 이만큼 또는 더 치우칠 확률 (양쪽)."""
    n = a + b
    return min(1.0, 2 * sum(math.comb(n, k) for k in range(max(a, b), n + 1)) / 2 ** n) if n else 1.0


def table(head, rows):
    return "\n".join(["| " + " | ".join(head) + " |", "|" + "---|" * len(head)] + ["| " + " | ".join(map(str, r)) + " |" for r in rows]) + "\n"


def mean_cell(values, name):
    """'12' 나 '41/107' 칸들의 판 평균. 이름에 최대가 있으면 둘째 값은 평균이 아니라 가장 큰 값."""
    parts = [v.split("/") for v in values if v != "-"]
    if not parts:
        return "-"
    cols = list(zip(*[[float(x) for x in p] for p in parts]))
    out = [f"{max(c):g}" if i == 1 and "최대" in name else f"{sum(c) / len(c):.1f}" for i, c in enumerate(cols)]
    return "/".join(out) + (f" ({len(parts)}판)" if len(parts) < len(values) else "")


def report(games, title):
    pairs = sorted({g["pair"] for g in games}, key=lambda p: [ORDER.index(x) for x in p])
    out = [f"# AI 난이도 맞대결 정리 ({len(games)}판)\n"]
    if title:
        out.append(title + "\n")

    out.append("## 쌍별 결과\n")
    rows, notes = [], []
    for p in pairs:
        gs = [g for g in games if g["pair"] == p]
        low, high = (sum(1 for g in gs if g["winner"] and g["winner"]["난이도"] == d) for d in p)
        chance = p_value(low, high)
        verdict = "모름 (판이 적거나 비슷함)" if chance >= 0.05 else f"갈림: {p[1] if high > low else p[0]} 쪽이 더 셈"
        rows.append([f"{p[0]} 대 {p[1]}", len(gs), low, high, len(gs) - low - high, f"{chance:.2f}", verdict])
        for g in gs:
            if g["winner"] and g["winner"]["난이도"] == p[0]:
                notes.append(f"{p[0]} 승, {p[1]} 패: 시드 {g['seed']} {g['seat']}, {g['minutes']:.1f}분")
    out.append(table(["쌍", "판 수", "낮은 난이도 승", "높은 난이도 승", "안 끝남·무승부", "우연히 이만큼 치우칠 확률", "순서"], rows))
    out.append("확률이 0.05 아래일 때만 갈렸다고 적는다 (10판이면 9:1, 6판이면 6:0 부터. 4판은 4:0 이어도 갈리지 않는다). "
               "같은 시드의 두 판은 지도가 같아 완전히 따로인 판이 아니므로 확률은 어림이다.\n")
    out.append("낮은 난이도가 이긴 판:\n" + ("\n".join(f"- {n}" for n in notes) if notes else "- 없음") + "\n")

    out.append("## 난이도별 승수\n")
    rows = []
    for d in ORDER:
        gs = [g for g in games if d in g["pair"]]
        if gs:
            w = sum(1 for g in gs if g["winner"] and g["winner"]["난이도"] == d)
            done = sum(1 for g in gs if g["winner"])
            rows.append([d, len(gs), w, done - w, len(gs) - done])
    out.append(table(["난이도", "판 수", "승", "패", "안 끝남·무승부"], rows))

    out.append("## 시작 자리별 승수\n")
    rows = []
    for label, gs in [(f"{p[0]} 대 {p[1]}", [g for g in games if g["pair"] == p]) for p in pairs] + [("모두", games)]:
        a, b = (sum(1 for g in gs if g["winner"] and g["winner"]["팀"] == t) for t in "01")
        rows.append([label, a, b, f"{p_value(a, b):.2f}"])
    out.append(table(["쌍", "자리 0 승", "자리 1 승", "우연히 이만큼 치우칠 확률"], rows))

    out.append("## 시드별 자리 바꿈\n")
    rows, same, both = [], 0, 0
    for p in pairs:
        for seed in sorted({g["seed"] for g in games if g["pair"] == p}):
            two = {g["seat"]: g for g in games if g["pair"] == p and g["seed"] == seed}
            text = [f"{g['winner']['난이도']} (자리 {g['winner']['팀']})" if (g := two.get(s)) and g["winner"] else "안 끝남·무승부" if s in two else "아직" for s in ("그대로", "바꿈")]
            verdict = "-"
            if len(two) == 2 and all(g["winner"] for g in two.values()):
                both += 1
                seats = {g["winner"]["팀"] for g in two.values()}
                same += len(seats) == 1
                verdict = f"같은 자리 ({seats.pop()})" if len(seats) == 1 else "같은 난이도"
            rows.append([f"{p[0]} 대 {p[1]}", seed, *text, verdict])
    out.append(table(["쌍", "시드", "그대로 승자", "바꿈 승자", "두 판을 이긴 쪽"], rows))
    out.append(f"두 판이 다 끝난 시드 {both}개 중 {same}개에서 난이도와 상관없이 같은 자리가 두 판을 모두 이겼다.\n")

    out.append("## 판 길이\n")
    rows = []
    for label, gs in [(f"{p[0]} 대 {p[1]}", [g for g in games if g["pair"] == p]) for p in pairs] + [("모두", games)]:
        m = [g["minutes"] for g in gs]
        rows.append([label, f"{sum(m) / len(m):.1f}", f"{min(m):.1f}", f"{max(m):.1f}", sum(x > LONG for x in m), sum(not g["winner"] for g in gs)])
    out.append(table(["쌍", "평균 (분)", "가장 짧음", "가장 긺", "45분 넘음", "안 끝남·무승부"], rows))
    out.append("안 끝난 판은 멈춘 때까지의 길이로 셌다.\n")

    out.append("## 어려움이 약해질 만한 까닭 (HardWatch)\n")
    watched = [g for g in games if all(h in r for r in g["teams"] for h in HARD)]
    if not watched:
        out.append("이 파일들에는 HardWatch 열이 없다.\n")
        return "\n".join(out)
    COUNTER = next((c for c in COUNTERS if any(c in r for g in watched for r in g["teams"])), "")
    extra = bool(COUNTER)
    if len(watched) < len(games):
        out.append(f"열이 있는 {len(watched)}판만.\n")
    rows = [[f"{g['pair'][0]} 대 {g['pair'][1]}", g["seed"], g["seat"], r["팀"], r["난이도"], r["결과"], *[r[h] for h in HARD], *([r.get(COUNTER, "-")] if extra else [])] for g in watched for r in g["teams"]]
    out.append(table(["쌍", "시드", "자리", "팀", "난이도", "결과", *HARD, *([COUNTER] if extra else [])], rows))
    out.append("### 판 평균\n")
    groups = []
    for p in pairs:
        if ORDER.index(p[1]) < 2:   # 어려움보다 낮은 쌍
            continue
        gs = [g for g in watched if g["pair"] == p and g["winner"]]
        for won, label in ((False, "진"), (True, "이긴")):
            sel = [g for g in gs if (g["winner"]["난이도"] == p[1]) == won]
            for d, who in ((p[1], p[1]), (p[0], f"상대 {p[0]}")):
                rs = [r for g in sel for r in g["teams"] if r["난이도"] == d]
                if rs:
                    groups.append([f"{p[0]} 대 {p[1]}: {p[1]} 쪽이 {label} 판", who, len(rs), *[mean_cell([r[h] for r in rs], h) for h in HARD]])
    lost = [r for g in watched if g["winner"] for r in g["teams"] if r["난이도"] == "어려움" and r["결과"] != "승"]
    if lost:
        groups.append(["모든 쌍: 어려움이 진 판", "어려움", len(lost), *[mean_cell([r[h] for r in lost], h) for h in HARD]])
    out.append(table(["묶음", "팀", "판 수", *HARD], groups) if groups else "어려움이 나온 끝난 판이 없다.\n")
    out.append("판마다 같은 무게로 평균했다. 평균/최대 칸의 최대는 묶음에서 가장 큰 값이다. 괄호의 판 수는 값이 있는 판만 센 것이다. "
               "진 판에서 값이 나쁜 것이 진 까닭인지, 지고 있어서 나빠진 것인지는 이 표만으로 알 수 없다.\n")
    return "\n".join(out)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("files", nargs="+", type=pathlib.Path)
    ap.add_argument("-o", "--out", type=pathlib.Path)
    ap.add_argument("--head", default="", help="머리에 적을 글 (git 해시, 조건)")
    a = ap.parse_args()
    games, seen = [], set()
    for f in a.files:
        for g in read(f):
            key = (g["pair"], g["seed"], g["seat"])
            if key in seen:
                print(f"주의: {f.name} {key} 는 앞 파일에도 있어 뺌", file=sys.stderr)
                continue
            seen.add(key)
            games.append(g)
    if not games:
        sys.exit("읽은 판이 없음")
    text = report(games, a.head)
    if a.out:
        a.out.write_text(text, encoding="utf-8", newline="\n")
        print(f"{len(games)}판 → {a.out}")
    else:
        sys.stdout.reconfigure(encoding="utf-8")
        print(text)


if __name__ == "__main__":
    main()
