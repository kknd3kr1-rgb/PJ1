"""여러 초안을 유니티 한 번 실행으로 시험·촬영한다. 쓰는 법은 옆의 README.md.

  prepare  원본의 사본에 초안을 차례로 붙이고 유니티 없이 컴파일한다 (유니티를 켜지 않음)
  run      준비한 것을 유니티 복사본에 옮겨 한 번에 돌리고 표를 적는다 (테스트·테스트2 세션만)
  report   표만 다시 적는다
"""
import argparse, collections, datetime, json, os, re, shutil, subprocess, sys, time
import xml.etree.ElementTree as ET
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8", line_buffering=True)
HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
UNITY = REPO / "unity"
LOGS = UNITY / "Logs"
EXE = Path(os.environ.get("PJ1_UNITY", r"C:\Program Files\Unity\Hub\Editor\6000.3.30f1\Editor\Unity.exe"))
TEXT = {".cs", ".shader", ".hlsl", ".asmdef", ".compute"}
TOOL = "Assets/PJ1/DraftBatch"


def die(text):
    sys.exit("멈춤: " + text)


def sh(cmd, **kw):
    env = dict(os.environ, PYTHONIOENCODING="utf-8", PYTHONUTF8="1", PYTHONDONTWRITEBYTECODE="1")
    r = subprocess.run([str(c) for c in cmd], capture_output=True, text=True, encoding="utf-8", errors="replace", env=env, **kw)
    return r.returncode, (r.stdout + r.stderr).strip()


def last(text, n=3):
    return " / ".join(l.strip() for l in text.splitlines()[-n:])[:400]


# ---------- 준비 ----------

def snapshot(root):
    return {p.relative_to(root).as_posix(): p.read_bytes() for p in root.rglob("*") if p.is_file() and p.suffix in TEXT}


def restore(root, before):
    for rel in snapshot(root).keys() - before.keys():
        (root / rel).unlink()
    for rel, data in before.items():
        p = root / rel
        if not p.exists() or p.read_bytes() != data:
            p.parent.mkdir(parents=True, exist_ok=True)
            p.write_bytes(data)


def patch_exe():
    found = shutil.which("patch")
    for c in (found, r"C:\Program Files\Git\usr\bin\patch.exe"):
        if c and Path(c).exists():
            return c
    die("patch 명령이 없음 (Git for Windows 의 usr/bin/patch.exe)")


def apply_patch(src, root, strip=1):
    """줄바꿈이 달라 안 붙는 일이 없게 패치와 대상 파일을 LF 로 맞춰 붙이고, 대상은 원래 줄바꿈으로 되돌린다."""
    data = src.read_bytes().replace(b"\r\n", b"\n")
    crlf = []
    for m in re.findall(rb"^\+\+\+ (?:[^/\t\n]+/){%d}([^\t\n]+)" % strip, data, re.M):
        p = root / m.decode("utf-8")
        if p.exists() and b"\r\n" in p.read_bytes():
            crlf.append(p)
            p.write_bytes(p.read_bytes().replace(b"\r\n", b"\n"))
    base = [patch_exe(), f"-p{strip}", "--binary", "--batch", "--no-backup-if-mismatch", "-r", "-"]
    def go(*more):
        r = subprocess.run(base + list(more), input=data, capture_output=True, cwd=root)
        return r.returncode, (r.stdout + r.stderr).decode("utf-8", "replace")
    code, out = go("--dry-run", "--forward")
    if code == 0:
        code, out = go("--forward")
    elif go("--dry-run", "-R")[0] == 0:
        out = "이미 원본에 들어 있음"
        code = -1
    for p in crlf:
        if p.exists():
            p.write_bytes(p.read_bytes().replace(b"\r\n", b"\n").replace(b"\n", b"\r\n"))
    return code, out


def apply(draft, root):
    """(상태, 글). 상태: 붙음 / 이미 있음 / 안 붙음"""
    if "in" in draft:   # [파일, 그 초안에만 있는 글]: 스크립트로 붙이는 초안이 이미 원본에 들어갔는지
        file, mark = draft["in"]
        if (root / file).exists() and mark in (root / file).read_text(encoding="utf-8-sig"):
            return "이미 있음", "이미 원본에 들어 있음"
    for step in draft["steps"]:
        if "copy" in step:
            src, dst = step["copy"]
            if not (LOGS / src).exists():
                return "안 붙음", f"파일이 없음: {src}"
            (root / dst).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(LOGS / src, root / dst)
            continue
        src = LOGS / (step.get("py") or step["patch"])
        if not src.exists():
            return "안 붙음", f"파일이 없음: {src.relative_to(LOGS)}"
        code, out = sh([sys.executable, src, root]) if "py" in step else apply_patch(src, root, step.get("strip", 1))
        if code == -1:
            return "이미 있음", out
        if code:
            bad = [l for l in out.splitlines() if "FAILED" in l or "AssertionError" in l] or out.splitlines()[-2:]
            return "안 붙음", " / ".join(bad)[:400]
    return "붙음", ""


def compile_all(out, stage):
    """원본 유니티가 만든 csproj 를 빌려 사본을 dotnet 으로 컴파일한다. 오류 목록을 돌려준다."""
    proj = out / "cs"
    proj.mkdir(exist_ok=True)
    u = UNITY.as_posix()
    dirs = {"PJ1.Simulation": "Simulation", "PJ1.Presentation": "Presentation", "PJ1.Tests.EditMode": "Tests/EditMode",
            "PJ1.DraftBatch": "DraftBatch", "Assembly-CSharp-Editor": "Editor"}
    for name, d in dirs.items():
        base = "PJ1.Tests.EditMode" if name == "PJ1.DraftBatch" else name
        s = (UNITY / f"{base}.csproj").read_text(encoding="utf-8-sig")
        if name == "PJ1.DraftBatch":
            s = s.replace("PJ1.Tests.EditMode", name)
        s = re.sub(r'\s*<Compile Include="Assets\\[^>]*/>', "", s)
        s = re.sub(r'(Include="|<HintPath>)(Assets|Library|Packages)\\', lambda m: f"{m[1]}{u}/{m[2]}/", s)
        s = s.replace("Temp\\obj\\", f"{proj.as_posix()}/obj/").replace("Temp\\bin\\Debug\\", f"{proj.as_posix()}/bin/")
        more = f'<Compile Include="{stage.as_posix()}/Assets/PJ1/{d}/**/*.cs" />'
        if name == "Assembly-CSharp-Editor":
            more += '<ProjectReference Include="PJ1.DraftBatch.csproj" />'
        i = s.rindex("</Project>")
        (proj / f"{name}.csproj").write_text(s[:i] + f"<ItemGroup>{more}</ItemGroup>" + s[i:], encoding="utf-8")
    errors, broken = [], []
    for name in ("PJ1.Tests.EditMode", "Assembly-CSharp-Editor"):
        code, text = sh(["dotnet", "build", proj / f"{name}.csproj", "-v", "q", "-nologo", "-clp:NoSummary"])
        found = re.findall(r"([^\\/\s]+\.cs\(\d+,\d+\)): error (.+?)(?: \[|$)", text, re.M)
        errors += [f"{a}: {b}" for a, b in found]
        if code and not found:
            broken.append(f"{name}: {last(text)}")
    return sorted(set(errors)) + broken


def hook(root):
    """촬영 도구가 유니티를 끄지 않고, 장면마다 다른 인자를 읽게 바꾼다 (사본만)."""
    dst = root / "DraftBatch"
    dst.mkdir()
    for f in ("DraftBatch.cs", "PJ1.DraftBatch.asmdef"):
        shutil.copyfile(HERE / "unity" / f, dst / f)
    shutil.copyfile(HERE / "unity/DraftArgs.cs", root / "Simulation/DraftArgs.cs")
    for p in list((root / "Editor").rglob("*.cs")) + list((root / "Presentation").rglob("*.cs")):
        old = p.read_bytes()
        new = re.sub(rb"(?:global::)?(?:System\.)?\bEnvironment\.GetCommandLineArgs\(\)", b"PJ1.Simulation.DraftArgs.Get()", old)
        if "Editor" in p.relative_to(root).parts:
            new = re.sub(rb"(?:UnityEditor\.)?\bEditorApplication\.Exit\(", b"PJ1.DraftBatch.Batch.Exit(", new)
        if new != old:
            p.write_bytes(new)


def test_classes(root):
    found = {}
    for p in (root / "Tests/EditMode").rglob("*.cs"):
        for c in re.findall(r"\bclass (\w+Tests?)\b", p.read_text(encoding="utf-8-sig")):
            found[c] = p.relative_to(root).as_posix()
    return found


def pick(args):
    drafts = json.loads((HERE / "drafts.json").read_text(encoding="utf-8"))["drafts"]
    ids = [d["id"] for d in drafts]
    only, without = (set(filter(None, (x or "").split(","))) for x in (args.only, args.without))
    if (only | without) - set(ids):
        die(f"모르는 초안: {', '.join((only | without) - set(ids))}. 있는 것: {', '.join(ids)}")
    grew = bool(only)
    while grew:   # 먼저 필요한 초안을 함께
        more = {n for d in drafts if d["id"] in only for n in d.get("needs", [])} - only
        only |= more
        grew = bool(more)
    return [d for d in drafts if (d["id"] in only if only else not d.get("later")) and d["id"] not in without]   # later: --only 로 부를 때만


def prepare(args):
    drafts = pick(args)
    out = LOGS / "draft-batch" / (args.name or datetime.datetime.now().strftime("%Y%m%d_%H%M%S"))
    if out.exists():
        die(f"이미 있는 이름: {out}")
    stage = out / "stage"
    root = stage / "Assets/PJ1"
    shutil.copytree(UNITY / "Assets/PJ1", root)
    _, head = sh(["git", "-C", REPO, "rev-parse", "--short", "HEAD"])
    print(f"원본 사본: {head} + 커밋 안 된 저장분")

    done, state = {}, []
    now = snapshot(root)
    for d in drafts:
        row = dict(id=d["id"], name=d["name"], files=[], note="")
        state.append(row)
        missing = [n for n in d.get("needs", []) if n not in done]
        if missing:
            row["state"], row["note"] = "건너뜀", f"먼저 필요한 초안이 없음: {', '.join(missing)}"
        else:
            row["state"], row["note"] = apply(d, root)
        if row["state"] in ("안 붙음", "건너뜀", "이미 있음"):
            restore(root, now)
        if row["state"] in ("붙음", "이미 있음"):
            new = snapshot(root)
            row["files"] = sorted(k for k in new.keys() | now.keys() if new.get(k) != now.get(k))
            now = new
            done[d["id"]] = d
        print(f"- {d['name']} ({d['id']}): {row['state']}" + (f" — {row['note']}" if row["note"] else f", 파일 {len(row['files'])}개"))

    hook(root)
    print("컴파일 중 (유니티 없이)")
    errors = compile_all(out, stage)
    print("컴파일 오류 없음" if not errors else "컴파일 오류:\n" + "\n".join(f"  {e}" for e in errors[:20]))

    classes = test_classes(root)
    where = {}
    for c, f in classes.items():
        where.setdefault(f, []).append(c)
    for row in state:
        d = done.get(row["id"])
        if not d:
            row.update(tests=[], shots=[])
            continue
        row["tests"] = sorted(set(d["tests"]) | {c for f in row["files"] for c in where.get(f, [])})
        row["lost"] = [t for t in row["tests"] if t not in classes]
        row["shots"] = []
        for method, extra in d["shots"] + ([["PlayAutoTest", ""]] if d.get("auto") else []):
            if method != "PlayAutoTest" and not (root / "Editor" / f"{method}.cs").exists():
                print(f"  촬영 {method}: 도구가 아직 없어 뺌")
                continue
            row["shots"].append(f"{method} {extra}".strip())
    tests = sorted({t for r in state for t in r["tests"] if t in classes})
    shots = list(dict.fromkeys(s for r in state for s in r["shots"]))
    if args.auto and "PlayAutoTest" not in shots:
        shots.insert(0, "PlayAutoTest")

    items = []
    for s in shots:
        method, *extra = s.split()
        folder = out / "shots" / re.sub(r"[^\w.-]+", "_", s)
        items.append(dict(id=s, kind="shot", method=method, args="\n".join(["-out", folder.as_posix(), *extra]), filters=[]))
    # 시험은 맨 뒤: 유니티 시험 실행기는 끝났다고 알린 뒤에도 뒷정리로 장면을 바꿔, 그때 찍던 촬영의 카메라가 지워졌다 (묶음1)
    if tests:
        items.append(dict(id="tests", kind="tests", method="", args="", filters=[rf"^PJ1\.Tests\.({'|'.join(tests)})\."]))
    plan = dict(progress=(out / "progress.jsonl").as_posix(), results=(out / "results.xml").as_posix(), items=items)
    (out / "plan.json").write_text(json.dumps(plan, ensure_ascii=False, indent=1), encoding="utf-8")
    info = dict(base=head, made=time.strftime("%Y-%m-%d %H:%M"), errors=errors, drafts=state)
    (out / "drafts.json").write_text(json.dumps(info, ensure_ascii=False, indent=1), encoding="utf-8")
    print(f"시험 클래스 {len(tests)}개, 촬영 {len(shots)}개\n준비한 폴더: {out}")
    if errors:
        die("컴파일 오류를 고치거나 --without 으로 그 초안을 빼고 다시 준비하세요.")
    print(f"다음: python tools/bench/drafts/batch.py run {out.name}")


# ---------- 유니티 실행 ----------

def unity_running():
    """켜져 있는 유니티 에디터 수와, 복사본 경로로 켜진 것. 명령줄에는 비밀 값이 있을 수 있어 밖으로 내보내지 않는다.
    UnityCLI 의 unity.exe 도 이름이 같지만(대소문자를 가리지 않음) 에디터가 아니라 세지 않는다."""
    script = "Get-CimInstance Win32_Process -Filter \"Name='Unity.exe'\" | ForEach-Object { if ($_.CommandLine -match 'AssetImportWorker|auth-broker') { 'helper' } elseif ($_.CommandLine -and $_.CommandLine.Replace('\\','/').ToLower().Contains($env:PJ1_TARGET)) { 'here' } elseif ($_.ExecutablePath -like '*\\UnityCLI\\*') { 'helper' } else { 'other' } }"
    return lambda target: subprocess.run(["powershell", "-NoProfile", "-Command", script], capture_output=True, text=True,
                                         env=dict(os.environ, PJ1_TARGET=target.as_posix().lower())).stdout.split()


def mirror(src, dst, keep_meta=True):
    """내용이 다른 파일만 쓰고, 원본에 없는 파일은 지운다. 유니티가 새 파일에 만들어 둔 .meta 는 남긴다."""
    wrote = gone = 0
    want = {p.relative_to(src).as_posix(): p for p in src.rglob("*") if p.is_file()}
    for rel, p in want.items():
        q = dst / rel
        if q.exists() and q.stat().st_size == p.stat().st_size and q.read_bytes() == p.read_bytes():
            continue
        q.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(p, q)
        wrote += 1
    folders = {parent.as_posix() for rel in want for parent in Path(rel).parents}
    for q in [q for q in dst.rglob("*") if q.is_file()]:
        rel = q.relative_to(dst).as_posix()
        if rel in want or (keep_meta and rel.endswith(".meta") and (rel[:-5] in want or rel[:-5] in folders)):
            continue
        q.unlink()
        gone += 1
    for q in sorted((q for q in dst.rglob("*") if q.is_dir()), key=lambda q: -len(q.parts)):
        if not any(q.iterdir()):
            q.rmdir()
    return wrote, gone


def progress(out):
    p = out / "progress.jsonl"
    lines = [json.loads(l) for l in p.read_text(encoding="utf-8").splitlines() if l.strip()] if p.exists() else []
    return {l["id"] for l in lines}, {l["id"]: l for l in lines if l["event"] == "end"}


def open_run(name):
    out = Path(name) if Path(name).is_absolute() else LOGS / "draft-batch" / name
    if not (out / "plan.json").exists():
        die(f"준비한 폴더가 아님: {out}")
    return out


def run(args):
    out = open_run(args.name)
    target = Path(args.to).resolve() if args.to else REPO / ".bench/9c1c352/unity"
    allowed = target.parent == REPO and target.name == "unity-2" or (REPO / ".bench") in target.parents
    if not allowed or target == UNITY or not (target / "Assets/PJ1").is_dir():
        die(f"돌릴 수 있는 곳은 .bench 아래 복사본과 unity-2 뿐: {target}")
    if json.loads((out / "drafts.json").read_text(encoding="utf-8"))["errors"]:
        die("컴파일 오류가 있는 준비본")
    if not EXE.exists():
        die(f"유니티가 없음: {EXE}")
    lock = target.parent / f"{target.name}.draft-batch.lock"
    try:
        with open(lock, "x", encoding="utf-8") as f:
            f.write(f"{out.name}, pid {os.getpid()}, {time.strftime('%Y-%m-%d %H:%M')}")
    except FileExistsError:
        die(f"다른 세션이 이 복사본을 쓰는 중: {lock.read_text(encoding='utf-8')}. 정말 끝난 것이면 이 파일을 지우고 다시: {lock}")
    try:
        found = unity_running()(target)
        if "here" in found:
            die("이 복사본으로 유니티가 이미 켜져 있음")
        if found.count("other") >= 2:
            die("유니티가 이미 두 개 켜져 있음 (동시에 두 개까지)")
        for name in ("Packages", "ProjectSettings"):
            mirror(UNITY / name, target / name, False)
        wrote = gone = 0
        for p in (UNITY / "Assets").iterdir():
            if p.name == "PJ1":
                continue
            if p.is_dir():
                a, b = mirror(p, target / "Assets" / p.name)
                wrote, gone = wrote + a, gone + b
            elif not (target / "Assets" / p.name).exists() or (target / "Assets" / p.name).read_bytes() != p.read_bytes():
                shutil.copyfile(p, target / "Assets" / p.name)
                wrote += 1
        a, b = mirror(out / "stage/Assets/PJ1", target / "Assets/PJ1")
        print(f"복사본 맞춤: 바뀐 파일 {wrote + a}개, 지운 파일 {gone + b}개")
        drive(out, target, args)
    finally:
        lock.unlink(missing_ok=True)
    write_report(out)


def drive(out, target, args):
    items = [i["id"] for i in json.loads((out / "plan.json").read_text(encoding="utf-8"))["items"]]
    for turn in range(1, args.tries + 1):
        started, ended = progress(out)
        if all(i in ended for i in items):
            return
        log = out / f"unity-{len(list(out.glob('unity-*.log'))) + 1}.log"
        print(f"유니티 켬 ({turn}번째), 남은 항목 {len(items) - len(ended)}개, 기록 {log.name}")
        p = subprocess.Popen([str(EXE), "-batchmode", "-projectPath", str(target), "-executeMethod", "PJ1.DraftBatch.Batch.Run",
                              "-draftplan", str(out / "plan.json"), "-logFile", str(log)])
        seen, quiet, why = len(started) + len(ended), time.time(), ""
        while p.poll() is None:
            time.sleep(3)
            s, e = progress(out)
            if len(s) + len(e) != seen:
                seen, quiet = len(s) + len(e), time.time()
                for i in e.keys() - ended.keys():
                    print(f"  끝: {i} ({'성공' if e[i]['code'] == 0 else '실패'}, {e[i]['seconds']:.0f}초)")
                ended = e
            if time.time() - quiet > args.minutes * 60:
                why = f"{args.minutes}분 동안 진행이 없어 끔"
                p.kill()   # 이 도구가 켠 유니티만
                p.wait()
        s, e = progress(out)
        for i in e.keys() - ended.keys():
            print(f"  끝: {i} ({'성공' if e[i]['code'] == 0 else '실패'}, {e[i]['seconds']:.0f}초)")
        if not s:   # 하나도 시작하지 못함 = 유니티 컴파일 실패 등
            text = log.read_text(encoding="utf-8", errors="replace") if log.exists() else ""
            found = list(dict.fromkeys(re.findall(r"^.*error CS.*$", text, re.M)))
            (out / "unity-failed.txt").write_text("\n".join(found[:20]) or why or f"유니티가 시작하지 못함 (종료 {p.returncode})", encoding="utf-8")
            return
        for i in s - e.keys():
            with open(out / "progress.jsonl", "a", encoding="utf-8") as f:
                f.write(json.dumps(dict(id=i, event="end", code=-1, seconds=0, errors=[why or f"도중에 유니티가 꺼짐 (종료 {p.returncode}), {log.name} 확인"]), ensure_ascii=False) + "\n")


# ---------- 표 ----------

def read_tests(out):
    """클래스 → [통과, 실패, 건너뜀, 초], 실패 목록 [(클래스, 이름, 글)]"""
    count, fails = collections.defaultdict(lambda: [0, 0, 0, 0.0]), []
    if not (out / "results.xml").exists():
        return count, fails
    for c in ET.parse(out / "results.xml").iter("test-case"):
        cls = c.get("classname", "").split(".")[-1]
        r = c.get("result")
        count[cls][0 if r == "Passed" else 1 if r == "Failed" else 2] += 1
        count[cls][3] += float(c.get("duration") or 0)
        if r == "Failed":
            text = " ".join((c.findtext("failure/message") or c.findtext("output") or "까닭이 적히지 않음").split())
            fails.append((cls, c.get("name"), text[:300]))
    return count, fails


def cell(text):
    return str(text).replace("|", "\\|").replace("\n", " ")


def write_report(out):
    info = json.loads((out / "drafts.json").read_text(encoding="utf-8"))
    plan = json.loads((out / "plan.json").read_text(encoding="utf-8"))
    count, fails = read_tests(out)
    _, ended = progress(out)
    folder = {i["id"]: Path(i["args"].split("\n")[1]) for i in plan["items"] if i["kind"] == "shot"}
    lines = [f"# 초안 묶어 돌리기 결과 ({out.name})", "", f"- 바탕: {info['base']} + 커밋 안 된 저장분 ({info['made']} 사본)"]
    broken = out / "unity-failed.txt"
    if broken.exists():
        lines += ["- **유니티가 시험을 시작하지 못함**:", "", "```", broken.read_text(encoding="utf-8"), "```"]
    total = [sum(v[k] for v in count.values()) for k in range(4)]
    lines += [f"- 시험 {total[0] + total[1]}개 가운데 통과 {total[0]}, 실패 {total[1]}, 건너뜀 {total[2]}" if count else "- 시험 결과 없음",
              "- 초안을 모두 함께 붙인 결과다. 한 시험을 여러 초안이 쓰면 그 초안 모두에 적힌다.", "",
              "| 초안 | 붙이기 | 시험 | 촬영 | 판정 |", "|---|---|---|---|---|"]
    details = []
    for d in info["drafts"]:
        mine = [f for f in fails if f[0] in d["tests"]]
        ok = sum(count[t][0] for t in d["tests"] if t in count)
        ran = [t for t in d["tests"] if t in count]
        none = [t for t in d["tests"] if t not in count]
        bad_shots, good = [], 0
        for s in d["shots"]:
            e = ended.get(s)
            pics = len(list(folder[s].rglob("*.png"))) if folder[s].exists() else 0
            why = "돌리지 않음" if e is None else " / ".join(e.get("errors") or []) or f"종료 {e['code']}" if e["code"] else "그림이 없음" if not pics and s != "PlayAutoTest" else ""
            if why:
                bad_shots.append((s, why))
            else:
                good += 1
                if e.get("errors"):
                    details.append((d["name"], f"촬영 {s}: 찍혔지만 오류 글이 있음 — {e['errors'][0]}"))
        if d["state"] not in ("붙음", "이미 있음"):
            verdict = d["state"]
            details.append((d["name"], f"{d['state']}: {d['note']}"))
        elif mine or any(w != "돌리지 않음" for _, w in bad_shots):
            verdict = "**실패**"
        elif none or bad_shots:
            verdict = "덜 확인됨"
        elif not d["tests"] and not d["shots"]:
            verdict = "확인할 것 없음"
        else:
            verdict = "통과"
        lines.append(f"| {d['name']} ({d['id']}) | {d['state']} | {f'{ok}/{ok + len(mine)}' if ran else '-'} | {f'{good}/{len(d['shots'])}' if d['shots'] else '-'} | {verdict} |")
        for s, why in bad_shots:
            details.append((d["name"], f"촬영 {s}: {why}"))
        if none:
            details.append((d["name"], f"돌지 않은 시험: {', '.join(none)}"))
    if fails:
        lines += ["", "## 실패한 시험", ""]
        for cls, name, text in fails:
            who = [o["name"] for o in info["drafts"] if cls in o["tests"]]
            lines.append(f"- **{cls}.{name}** — {', '.join(who)}\n  {text}")
    if details:
        lines += ["", "## 살펴볼 것", ""] + [f"- **{n}** — {t}" for n, t in details]
    lines += ["", "## 촬영", "", "| 도구 | 결과 | 시간 | 그림 | 폴더 |", "|---|---|---|---|---|"]
    for s, f in folder.items():
        e = ended.get(s)
        n = len(list(f.rglob("*.png"))) if f.exists() else 0
        lines.append(f"| {s} | {'돌리지 않음' if e is None else '성공' if e['code'] == 0 else '실패'} | {e['seconds']:.0f}초 | {n}장 | {f.relative_to(out).as_posix()} |" if e else f"| {s} | 돌리지 않음 | - | {n}장 | - |")
    slow = sorted(((v[3], k) for k, v in count.items()), reverse=True)[:5]
    if slow:
        lines += ["", "오래 걸린 시험: " + ", ".join(f"{k} {t:.0f}초" for t, k in slow)]
    (out / "report.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"표: {out / 'report.md'}")
    print("\n".join(lines[2:])[:6000])


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = a.add_subparsers(dest="cmd", required=True)
    p = sub.add_parser("prepare")
    p.add_argument("--only", help="이 초안들만 (쉼표, 먼저 필요한 것은 저절로)")
    p.add_argument("--without", help="이 초안들을 빼고 (쉼표)")
    p.add_argument("--name", help="결과 폴더 이름")
    p.add_argument("--auto", action="store_true", help="PlayAutoTest 도 돌림")
    r = sub.add_parser("run")
    r.add_argument("name")
    r.add_argument("--to", help="유니티 복사본 (기본 .bench/9c1c352/unity)")
    r.add_argument("--minutes", type=int, default=25, help="이만큼 진행이 없으면 끄고 다음으로")
    r.add_argument("--tries", type=int, default=4, help="유니티가 도중에 꺼지면 이어서 켜는 횟수")
    sub.add_parser("report").add_argument("name")
    args = a.parse_args()
    {"prepare": prepare, "run": run, "report": lambda x: write_report(open_run(x.name))}[args.cmd](args)


if __name__ == "__main__":
    main()
