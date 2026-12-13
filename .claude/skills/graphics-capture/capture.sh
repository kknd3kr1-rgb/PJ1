#!/usr/bin/env bash
# 그래픽 확인용 짧은 화면 캡처.
# 사용: capture.sh <출력폴더(새 폴더)> <실제 초> [게임 인자...]
#   예: capture.sh "$SCRATCH/cap1" 30 --seed=777 --fog
# 빌드 → 전체화면으로 autotest 를 돌리며 프레임 저장 → <실제 초>가 지나면 끈다.
# 전체화면 PNG 저장이 한 장에 약 0.3초라, --fixed-fps 4 (한 장 = 게임 0.25초)로 띄엄띄엄 찍는다.
set -euo pipefail
OUT="$1"; SECS="${2:-20}"; shift 2 || true
ROOT="$(cd "$(dirname "$0")/../../.." && pwd)"
DOTNET="/c/Program Files/dotnet/dotnet.exe"
GODOT="/c/Users/user/AppData/Local/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"
FPS=4

mkdir -p "${OUT:?출력 폴더를 주세요}"
if ls "$OUT"/frame*.png >/dev/null 2>&1; then echo "[capture] $OUT 에 이미 프레임이 있습니다. 새 폴더를 주세요."; exit 1; fi
cd "$ROOT/game"
if ! "$DOTNET" build -nologo -v q 2>&1 | grep -qE "오류 0개|0 Error"; then
  "$DOTNET" build -nologo -v q 2>&1 | grep -E "error" | head -20
  echo "[capture] 빌드 실패"; exit 1
fi

WIN_OUT="$(cygpath -w "$OUT")"
timeout "$SECS" "$GODOT" --path . --fullscreen --write-movie "$WIN_OUT\\frame.png" --fixed-fps "$FPS" -- --autotest "$@" 2>&1 \
  | grep -E "\[autotest\]|시작:|ERROR|Exception" | head -40 || true

echo "[capture] 저장된 프레임: $(ls "$OUT"/frame*.png 2>/dev/null | wc -l)장 → $OUT"
ls "$OUT"/frame*.png 2>/dev/null | awk 'NR % 10 == 1'   # 10장마다 하나씩 이름 표시
