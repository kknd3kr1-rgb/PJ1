#!/usr/bin/env bash
# 그래픽 확인용 짧은 화면 캡처.
# 사용: capture.sh <출력폴더> <초> [게임 인자...]
#   예: capture.sh "$SCRATCH/cap1" 25 --seed=777 --fog
# 빌드 → 전체화면으로 autotest 를 <초> 만큼 돌리며 프레임 저장 → 1초에 한 장만 남기고 나머지는 지운다.
set -euo pipefail
OUT="$1"; SECS="${2:-20}"; shift 2 || true
ROOT="$(cd "$(dirname "$0")/../../.." && pwd)"
DOTNET="/c/Program Files/dotnet/dotnet.exe"
GODOT="/c/Users/user/AppData/Local/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"
FPS=30

mkdir -p "$OUT"
rm -f "$OUT"/frame*.png
cd "$ROOT/game"
if ! "$DOTNET" build -nologo -v q 2>&1 | grep -qE "오류 0개|0 Error"; then
  "$DOTNET" build -nologo -v q 2>&1 | grep -E "error" | head -20
  echo "[capture] 빌드 실패"; exit 1
fi

WIN_OUT="$(cygpath -w "$OUT")"
"$GODOT" --path . --fullscreen --write-movie "$WIN_OUT\\frame.png" --fixed-fps "$FPS" --quit-after $((SECS * FPS)) -- --autotest "$@" 2>&1 \
  | grep -E "\[autotest\]|시작:|ERROR|Exception" | head -40 || true

# 1초(30프레임)에 한 장만 남긴다
i=0
for f in $(ls "$OUT"/frame*.png 2>/dev/null | sort); do
  if (( i % FPS != 0 )); then rm -f "$f"; fi
  i=$((i + 1))
done
echo "[capture] 남은 프레임: $(ls "$OUT"/frame*.png 2>/dev/null | wc -l)장 → $OUT"
ls "$OUT"/frame*.png 2>/dev/null | head -60
