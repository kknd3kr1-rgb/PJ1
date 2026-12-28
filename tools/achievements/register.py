"""도전과제를 스팀 파트너 사이트에 한꺼번에 등록할 파일을 만든다 (올리지는 않는다).
게임 코드(Achievements.cs)에서 이름·조건을 읽으므로 글을 고친 뒤 다시 돌리면 된다.

  python -I tools/achievements/register.py unity/Logs/AchievementSteam --icons unity/Logs/AchievementIcons/steam
  python -I tools/achievements/register.py 폴더 --icons 폴더 --app 앱번호 --template 스팀에서_내보낸_localization.csv

--template 을 주면 한국어 칸 이름을 그 파일에서 읽는다. 주지 않으면 koreana 로 적고 확인하라고 알린다
(스팀 문서에는 한국어의 API 언어 코드가 koreana 라고만 있고 CSV 칸 이름은 나와 있지 않다).
점검에서 하나라도 어긋나면 파일을 쓰지 않고 1 로 끝난다.
"""
import argparse, csv, re, shutil, struct, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CODE = ROOT / "unity/Assets/PJ1/Simulation/Play/Achievements.cs"
PLAN = ROOT / "docs/achievements-plan.md"
STATS = ROOT / "unity/Assets/PJ1/Presentation"
LIMIT = 100          # 새 게임의 처음 한도
PROGRESS_STAT = "KILLS_TOTAL"
STRING = r'\$?"(?:[^"\\]|\\.)*"'


def read_code(text):
    """코드의 도전과제 목록 → dict 목록. 숫자 상수와 N(…) 도 푼다."""
    consts = {m[1]: int(m[2]) for m in re.finditer(r"\b(\w+) = (\d+)\b", text.split("class AchievementRules")[1].split("\n    }")[0])}
    keys = dict(re.findall(r'const string (\w+) = "([A-Z_]+)"', text))

    def value(tok):
        if not tok.startswith("$"):
            return tok[1:-1]
        def fill(m):
            e = m[1]
            n = re.fullmatch(r"N\((.+)\)", e)
            v = consts[(n[1] if n else e).removeprefix("AchievementRules.")]
            return f"{v:,}" if n else str(v)
        return re.sub(r"\{([^{}]+)\}", fill, tok[2:-1])

    body = text.split("IReadOnlyList<Achievement> All = new[]")[1].split("\n        };")[0]
    rows = []
    for part in re.split(r"new Achievement\(", body)[1:]:
        m = re.match(rf"\s*({STRING}|\w+),\s*({STRING}),\s*({STRING}),\s*({STRING}),\s*({STRING}),(.*)", part, re.S)
        if not m:
            raise ValueError("읽지 못한 도전과제: " + part[:60])
        goal = re.search(r"goal:\s*AchievementRules\.(\w+)", m[6])
        key = value(m[1]) if '"' in m[1] else keys[m[1]]
        rows.append(dict(key=key, ko=value(m[2]), ko_text=value(m[3]), en=value(m[4]), en_text=value(m[5]),
                         goal=consts[goal[1]] if goal else 0, hidden="hidden: true" in m[6]))
    if len(rows) != body.count("new Achievement("):
        raise ValueError("도전과제 수가 맞지 않음")
    return rows


def read_plan(text):
    """문서 표 → {열쇠: (한국어 이름, 조건, 영어 이름, 조건, 숨김)}"""
    out = {}
    for line in text.splitlines():
        c = [x.strip() for x in line.strip().strip("|").split("|")]
        if len(c) >= 6 and (m := re.fullmatch(r"`([A-Z_]+)`", c[1])):
            out[m[1]] = (c[2], c[3], c[4], c[5], len(c) > 6 and c[6] == "숨김")
    return out


def png_size(path):
    head = path.read_bytes()[:24]
    return struct.unpack(">II", head[16:24]) if head[:8] == b"\x89PNG\r\n\x1a\n" else None


def check(rows, plan, icons):
    bad = []
    keys = [r["key"] for r in rows]
    if len(set(keys)) != len(keys): bad.append("열쇠가 겹침")
    if len(rows) > LIMIT: bad.append(f"{len(rows)}개: 처음 한도 {LIMIT}개를 넘음")
    for r in rows:
        k = r["key"]
        if not re.fullmatch(r"[A-Z][A-Z0-9_]*", k): bad.append(f"{k}: 열쇠는 영어 대문자·숫자·밑줄만")
        for f in ("ko", "ko_text", "en", "en_text"):
            if not r[f].strip() or "{" in r[f]: bad.append(f"{k}: {f} 가 비었거나 값이 안 풀림")
        if re.search("[가-힣]", r["en"] + r["en_text"]): bad.append(f"{k}: 영어 글에 한국어가 남음")
        if k not in plan: bad.append(f"{k}: 문서 표에 없음")
        elif plan[k] != (r["ko"], r["ko_text"], r["en"], r["en_text"], r["hidden"]): bad.append(f"{k}: 문서 표와 다름\n    코드 {(r['ko'], r['ko_text'], r['en'], r['en_text'], r['hidden'])}\n    문서 {plan[k]}")
        if icons:
            for end in ("ACHIEVED", "UNACHIEVED"):
                p = icons / f"{k}_{end}.png"
                if not p.exists(): bad.append(f"{p.name}: 아이콘이 없음")
                elif png_size(p) != (256, 256): bad.append(f"{p.name}: 256×256 PNG 가 아님")
    bad += [f"{k}: 문서에는 있는데 코드에 없음" for k in plan if k not in keys]
    if any(r["goal"] for r in rows) and not any(f'"{PROGRESS_STAT}"' in p.read_text(encoding="utf-8-sig") for p in STATS.glob("Steam*.cs")):
        bad.append(f"통계 {PROGRESS_STAT} 를 보내는 코드가 없음")
    return bad


def korean_column(template):
    with open(template, encoding="utf-8-sig", newline="") as f:
        head = [h.strip() for h in next(csv.reader(f))]
    found = [h for h in head if h.lower().startswith("korean")]
    if len(found) != 1:
        raise SystemExit(f"내보낸 파일에 한국어 칸이 없음 (칸: {', '.join(head)}). 도전과제 편집기의 언어 설정에 한국어를 더한 뒤 다시 내보내기")
    return found[0]


def write(path, header, rows):
    with open(path, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f)
        w.writerow(header)
        w.writerows(rows)


def main():
    a = argparse.ArgumentParser()
    a.add_argument("out", type=Path)
    a.add_argument("--icons", type=Path)
    a.add_argument("--app", default="APPID")
    a.add_argument("--template", type=Path)
    a = a.parse_args()
    rows = read_code(CODE.read_text(encoding="utf-8-sig"))
    bad = check(rows, read_plan(PLAN.read_text(encoding="utf-8-sig")), a.icons)
    if bad:
        print("\n".join(["어긋난 곳이 있어 만들지 않음:"] + ["- " + b for b in bad]))
        return 1
    ko = korean_column(a.template) if a.template else "koreana"
    a.out.mkdir(parents=True, exist_ok=True)
    write(a.out / f"{a.app}-achievements-definitions.csv",
          ["api_name", "setid", "permission", "spoiler", "archived", "progress_stat_name", "progress_stat_min", "progress_stat_max"],
          [[r["key"], "", "Client", str(r["hidden"]).lower(), "false"] + ([PROGRESS_STAT, 0, r["goal"]] if r["goal"] else ["", "", ""]) for r in rows])
    write(a.out / f"{a.app}-achievements-localization.csv", ["api_name", "field", "english", ko],
          [x for r in rows for x in ([r["key"], "name", r["en"], r["ko"]], [r["key"], "description", r["en_text"], r["ko_text"]])])
    n = 0
    if a.icons:
        for r in rows:
            for end in ("ACHIEVED", "UNACHIEVED"):
                shutil.copy2(a.icons / f"{r['key']}_{end}.png", a.out); n += 1
    print(f"도전과제 {len(rows)}개, 숨김 {sum(r['hidden'] for r in rows)}개, 진행 막대 {sum(r['goal'] > 0 for r in rows)}개, 아이콘 {n}장 → {a.out}")
    if not a.template: print("확인: 한국어 칸 이름을 koreana 로 적음. 스팀에서 내보낸 파일과 맞는지 --template 으로 확인하기")
    return 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
