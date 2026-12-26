#!/usr/bin/env bash
# Never replace a developer's CLI on a shared runner.
set -euo pipefail
source "$(dirname "$0")/mobile-device-pins.sh"
dest="$(mktemp -d "${RUNNER_TEMP:?}/qz-maestro.XXXXXXXX")"
url="https://github.com/mobile-dev-inc/Maestro/releases/download/cli-${maestro_version}/maestro.zip"
curl --fail --silent --show-error --location --proto '=https' --retry 2 --max-time 240 \
  --output "$dest/maestro.zip" "$url"
if ! (cd "$dest" && printf '%s  maestro.zip\n' "$maestro_sha256" | shasum -a 256 -c -); then
  echo "::error::Maestro $maestro_version integrity check failed." >&2
  exit 1
fi
unzip -q "$dest/maestro.zip" -d "$dest"
bin="$dest/maestro/bin"
actual="$(MAESTRO_CLI_NO_ANALYTICS=1 "$bin/maestro" --version)"
if [[ "$actual" != "$maestro_version" ]]; then
  echo "::error::Expected Maestro $maestro_version, found $actual." >&2
  exit 1
fi
# A malformed control can make a red job look like a working assertion.
# config.yaml is project metadata and has no executable commands.
find src/QueenZone.Mobile/maestro -name '*.yaml' ! -name config.yaml -print0 |
  MAESTRO_CLI_NO_ANALYTICS=1 xargs -0 "$bin/maestro" check-syntax
echo "$bin" >> "$GITHUB_PATH"
echo "QZ_MAESTRO_BIN=$bin" >> "$GITHUB_ENV"
echo "MAESTRO_CLI_NO_ANALYTICS=1" >> "$GITHUB_ENV"
echo "Maestro $actual (SHA-256 verified), runner ${RUNNER_ENVIRONMENT}, image ${ImageVersion:-local}" | tee -a "$GITHUB_STEP_SUMMARY"
