#!/usr/bin/env bash
# Writes THIRD-PARTY-LICENSES.txt: the full texts that have to go with the application. Run it when a dependency changes.
# It needs the packages restored, and reads public repositories of GitHub with gh.
set -euo pipefail
cd "$(dirname "$0")/../.."
packages="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
out=THIRD-PARTY-LICENSES.txt

part() { printf '\n%s\n%s\n%s\n\n' "$(printf '=%.0s' {1..100})" "$1" "$(printf '=%.0s' {1..100})"; }
clean() { tr -d '\r' | sed 's/^\xEF\xBB\xBF//; s/[[:space:]]*$//'; }
github() { part "$1"; gh api "repos/$2/contents/$3" -H "Accept: application/vnd.github.raw+json" | clean; }
package() {
  local folder; folder=$(ls -d "$packages/$2"/*/ | sort -V | tail -1)
  part "$1"; clean < "$folder/$3"
}

{
  echo "KinSQL includes the components of THIRD-PARTY-NOTICES.md. These are their licenses."
  github "Avalonia" AvaloniaUI/Avalonia licence.md
  github "AvaloniaEdit" AvaloniaUI/AvaloniaEdit LICENSE
  github "MicroCom" kekekeks/MicroCom LICENSE
  package "ANGLE" avalonia.angle.windows.natives LICENSE
  package ".NET Community Toolkit" communitytoolkit.mvvm License.md
  package ".NET Community Toolkit: third parties" communitytoolkit.mvvm ThirdPartyNotices.txt
  github "MySqlConnector" mysql-net/MySqlConnector LICENSE
  github "Npgsql" npgsql/npgsql LICENSE
  github ".NET" dotnet/runtime LICENSE.TXT
  package ".NET: third parties" microsoft.dotnet.ilcompiler THIRD-PARTY-NOTICES.TXT
  github "Microsoft.Data.Sqlite" dotnet/efcore LICENSE.txt
  github "SQLitePCLRaw" ericsink/SQLitePCL.raw LICENSE.TXT
  github "SSH.NET" sshnet/SSH.NET LICENSE
  package "Bouncy Castle" bouncycastle.cryptography LICENSE.md
  package "SkiaSharp and HarfBuzzSharp" skiasharp LICENSE.txt
  package "Skia, HarfBuzz and what they include" skiasharp.nativeassets.win32 THIRD-PARTY-NOTICES.txt
  github "Tmds.DBus.Protocol" tmds/Tmds.DBus COPYING
  github "Velopack" velopack/velopack LICENSE
  github "Inter" rsms/inter LICENSE.txt
  part "DM Mono"; clean < src/KinSQL.Desktop/Assets/Fonts/DMMono-OFL.txt
  part "Manrope"; clean < src/KinSQL.Desktop/Assets/Fonts/Manrope-OFL.txt
  part "Lucide"; clean < src/KinSQL.Desktop/Assets/Icons/Lucide-LICENSE.txt
} > "$out.new"
mv "$out.new" "$out"
wc "$out"
