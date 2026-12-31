#!/usr/bin/env bash
# Does in this computer what ci and servers do in GitHub, for the last commit and in a clean copy of it: tools/release/check.sh win-x64
# It is for when there are no machines in GitHub. It only says something about this system and about the servers that it is given:
#   KINSQL_TEST_MYSQL="127.0.0.1;3306;root;password" KINSQL_TEST_POSTGRESQL="127.0.0.1;5432;postgres;password"
set -euo pipefail
cd "$(dirname "$0")/../.."
rid="$1"
commit=$(git rev-parse HEAD)
[ -z "$(git status --porcelain)" ] || { echo "There are changes without a commit" >&2; exit 1; }
[ -n "${KINSQL_TEST_MYSQL:-}" ] && [ -n "${KINSQL_TEST_POSTGRESQL:-}" ] || { echo "Say which servers to use, see above" >&2; exit 1; }

folder=$(mktemp -d)
trap 'rm -rf "$folder" || true' EXIT
git clone -q . "$folder/kinsql"
cd "$folder/kinsql"
git checkout -q --detach "$commit"

step() {
  local name="$1" from=$SECONDS
  shift
  if "$@" > "$folder/log.txt" 2>&1 < /dev/null; then
    echo "passed  $name, $((SECONDS - from)) s"
    grep -E "Total: [0-9]+, Errors" "$folder/log.txt" || true
  else
    echo "FAILED  $name" >&2
    tail -60 "$folder/log.txt" >&2
    exit 1
  fi
}

echo "commit  $commit"
step "Restore" dotnet restore --locked-mode
step "Format" dotnet format --verify-no-changes --no-restore
step "Build" dotnet build --no-restore -c Release
# Each one by itself, so that how many passed and how many did not run is always written.
step "Application" dotnet run --no-build --project tests/KinSQL.Tests -c Release
step "Servers" dotnet run --no-build --project tests/KinSQL.ProviderTests -c Release
step "Servers, native" bash -c "dotnet publish tests/KinSQL.ProviderTests -p:Aot=true -c Release -r $rid -o artifacts/provider-tests && artifacts/provider-tests/KinSQL.ProviderTests"
step "Native application" dotnet publish src/KinSQL.Desktop -c Release -r "$rid" -o "artifacts/$rid"
echo "Everything passed"
