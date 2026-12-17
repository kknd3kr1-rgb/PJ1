#!/bin/bash
# 사용: itch.sh <게임 페이지 URL> <출력 폴더> [업로드 순번(기본 1)] [key 보내기 1/0]
G="$1"; OUT="$2"; IDX="${3:-1}"; SENDKEY="${4:-0}"
cd "$OUT" || exit 1
CJ=cj.txt; A="Mozilla/5.0"
curl -sL -c $CJ -b $CJ -A "$A" "$G/purchase" -o p.html
T=$(grep -oE 'name="csrf_token" value="[^"]+"' p.html | head -1 | sed 's/.*value="//;s/"$//')
D=$(curl -s -c $CJ -b $CJ -A "$A" -X POST --data-urlencode "csrf_token=$T" "$G/download_url" | sed 's/.*"url":"//;s/".*//;s#\\/#/#g')
curl -sL -c $CJ -b $CJ -A "$A" "$D" -o d.html
grep -oE 'data-upload_id="[0-9]+"|class="name" title="[^"]+"|file_size"><span>[^<]+' d.html
UP=$(grep -oE 'data-upload_id="[0-9]+"' d.html | sed -n "${IDX}p" | grep -oE '[0-9]+')
KEY=$(python -c "import sys,urllib.parse;print(urllib.parse.unquote(sys.argv[1]))" "${D##*/download/}")
T2=$(grep -oE 'name="csrf_token" value="[^"]+"' d.html | head -1 | sed 's/.*value="//;s/"$//')
ARGS=(--data-urlencode "csrf_token=$T2")
[ "$SENDKEY" = 1 ] && ARGS+=(--data-urlencode "key=$KEY")
R=$(curl -s -c $CJ -b $CJ -A "$A" -e "$D" -H "X-Requested-With: XMLHttpRequest" -X POST "${ARGS[@]}" "$G/file/$UP?source=game_download")
echo "$R" | head -c 200; echo
case "$R" in *'"url"'*) ;; *) exit 2;; esac
U=$(echo "$R" | sed 's/.*"url":"//;s/".*//;s#\\/#/#g')
curl -sL -A "$A" "$U" -o asset.zip -w "%{http_code} %{size_download}\n"
