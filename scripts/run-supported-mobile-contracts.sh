#!/usr/bin/env bash
# Run historical clients with their own source, tests, schemas and locked dependencies.
# Each client gets a fresh current Testing host so write contracts cannot pollute the next run.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
: "${MOBILE_CONTRACT_BASE_SHA:?Set the immutable PR/merge-group base SHA}"
git_executable="$(node --input-type=module -e "import {resolveGitExecutable} from './scripts/lib/git-executable.mjs'; console.log(resolveGitExecutable())")"
clients="$(node scripts/supported-mobile-clients.mjs --base "$MOBILE_CONTRACT_BASE_SHA")"
temp_root="$(cd "${TMPDIR:-/tmp}" && pwd -P)"
work="$(mktemp -d "$temp_root/queenzone-supported-clients.XXXXXX")"
cleanup() {
  case "$work" in
    "$temp_root"/queenzone-supported-clients.*) rm -rf -- "$work" ;;
    *) echo "Refusing to remove an unexpected temporary path." >&2 ;;
  esac
}
trap cleanup EXIT
while IFS=$'\t' read -r id commit; do
  echo "Checking supported mobile client $id at $commit"
  destination="$work/$id"
  mkdir -p "$destination"
  "$git_executable" archive "$commit" src/QueenZone.Mobile | tar -x -C "$destination"
  client_root="$destination/src/QueenZone.Mobile"
  (cd "$client_root" && npm ci --ignore-scripts --no-audit)
  # The historical Windows runner used a raw path in --import. Use the unchanged
  # historical loader/suite through the current cross-platform runner instead.
  QUEENZONE_CONTRACT_CLIENT_ROOT="$client_root" bash scripts/run-mobile-api-contracts.sh --no-build
done <<< "$clients"
