#!/usr/bin/env bash
# Opens what pack.sh built, and checks that the window starts and stays open: tools/release/try.sh linux-x64
# In Linux without a screen, run it with xvfb-run.
set -euo pipefail
cd "$(dirname "$0")/../.."
rid="$1"
out="$PWD/artifacts/release/$rid"
folder=$(mktemp -d)
trap 'rm -rf "$folder" || true' EXIT
export KINSQL_DATA="$folder/data" APPIMAGE_EXTRACT_AND_RUN=1

case "$rid" in
  linux-*) program="$out/KinSQL.Desktop-$rid.AppImage"; chmod +x "$program" ;;
  win-*) pwsh -NoProfile -Command "Expand-Archive '$(cygpath -w "$out/KinSQL.Desktop-$rid-Portable.zip")' '$(cygpath -w "$folder")\\app'"; program="$folder/app/current/KinSQL.exe" ;;
  *) ditto -x -k "$out/KinSQL.Desktop-$rid-Portable.zip" "$folder/app"; program=$(find "$folder/app" -path '*/Contents/MacOS/KinSQL' | head -1) ;;
esac

"$program" > "$folder/log.txt" 2>&1 &
process=$!
for _ in $(seq 60); do
  sleep 1
  kill -0 $process 2> /dev/null || break
  [ -f "$KINSQL_DATA/kinsql.db" ] && break
done
sleep 3
if ! kill -0 $process 2> /dev/null || [ ! -f "$KINSQL_DATA/kinsql.db" ]; then
  echo "It did not start:" >&2
  cat "$folder/log.txt" >&2
  exit 1
fi
kill $process
wait $process 2> /dev/null || true
echo "It starts"
