#!/usr/bin/env bash
# Makes the icon of macOS from the image, and says where it is.
set -euo pipefail
set="artifacts/pack/kinsql.iconset"
mkdir -p "$set"
for size in 16 32 128 256 512; do
  sips -z $size $size src/KinSQL.Desktop/Assets/kinsql.png --out "$set/icon_${size}x$size.png" > /dev/null
  sips -z $((size * 2)) $((size * 2)) src/KinSQL.Desktop/Assets/kinsql.png --out "$set/icon_${size}x$size@2x.png" > /dev/null
done
iconutil -c icns "$set" -o artifacts/pack/kinsql.icns
echo artifacts/pack/kinsql.icns
