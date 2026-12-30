#!/usr/bin/env bash
# Builds the installer of one system: tools/release/pack.sh win-x64
# It leaves in artifacts/release/<system> the installer, the packages for the updates, the symbols, the list of components
# (SBOM) and the checksums. It publishes nothing. It has to run in the same system that it builds for.
set -euo pipefail
cd "$(dirname "$0")/../.."
rid="$1"
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
app="artifacts/pack/$rid"
out="artifacts/release/$rid"
rm -rf "$app" "$out"
mkdir -p "$out"

dotnet tool restore
dotnet publish src/KinSQL.Desktop -c Release -r "$rid" -o "$app"

# The symbols are not installed, but without them a report of an error cannot be read.
symbols="artifacts/pack/symbols-$rid"
rm -rf "$symbols"
mkdir -p "$symbols"
find "$app" -maxdepth 1 \( -name '*.pdb' -o -name '*.dbg' -o -name '*.dSYM' \) -exec mv {} "$symbols/" \;
[ -n "$(ls "$symbols")" ] || { echo "There are no symbols" >&2; exit 1; }
tar -czf "$out/KinSQL-$version-$rid-symbols.tar.gz" -C "$symbols" .

case "$rid" in
  win-*) options=(--mainExe KinSQL.exe --icon src/KinSQL.Desktop/Assets/kinsql.ico --shortcuts StartMenuRoot) ;;
  linux-*) options=(--mainExe KinSQL --icon src/KinSQL.Desktop/Assets/kinsql.png --categories Development) ;;
  *) options=(--mainExe KinSQL --icon "$(tools/release/icns.sh)") ;;
esac

# Its folder in Windows is %LocalAppData%\KinSQL.Desktop. It is deleted with the application, so the data is in another one.
# Each system has its channel, so an update is always for the same one.
dotnet vpk --skip-updates --yes pack --packId KinSQL.Desktop --packTitle KinSQL --packAuthors "KinSQL contributors" --packVersion "$version" \
  --packDir "$app" --runtime "$rid" --channel "$rid" --outputDir "$out" "${options[@]}"

dotnet dotnet-CycloneDX src/KinSQL.Desktop/KinSQL.Desktop.csproj --runtime "$rid" --exclude-dev --output-format Json \
  --set-name KinSQL --set-version "$version" --output "$out" --filename "KinSQL-$version-$rid.cdx.json"

cd "$out"
if command -v sha256sum > /dev/null; then sum=(sha256sum); else sum=(shasum -a 256); fi
find . -maxdepth 1 -type f ! -name 'SHA256SUMS*' | sed 's|^\./||' | LC_ALL=C sort | while read -r file; do "${sum[@]}" "$file"; done > "SHA256SUMS-$rid"
cat "SHA256SUMS-$rid"
