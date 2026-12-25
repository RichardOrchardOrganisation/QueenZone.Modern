#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/mobile-device-pins.sh"
sdk="${ANDROID_SDK_ROOT:-${ANDROID_HOME:?Android SDK not configured}}"

check_package() {
  local package="$1" expected="$2" file="$sdk/$1/source.properties" actual
  if [[ ! -r "$file" ]]; then
    echo "::error::Missing Android SDK package $package (expected $expected)." >&2
    exit 1
  fi
  actual="$(awk -F= '/^Pkg\.Revision[[:space:]]*=/ {gsub(/[[:space:]]/, "", $2); print $2}' "$file")"
  if [[ "$actual" != "$expected" ]]; then
    echo "::error::Android $package expected $expected, found ${actual:-unknown}. Check scripts/mobile-device-pins.sh." >&2
    exit 1
  fi
  echo "Android $package revision $actual" | tee -a "$GITHUB_STEP_SUMMARY"
}

check_package emulator "$emulator_version"
check_package platform-tools "$platform_tools"
check_package "$image_path" "$image_revision"
for tool in platform-tools/adb emulator/emulator; do
  if [[ ! -x "$sdk/$tool" || ! "$(command -v "${tool##*/}" || true)" -ef "$sdk/$tool" ]]; then
    echo "::error::Expected $sdk/$tool on PATH." >&2
    exit 1
  fi
done
echo "QZ_ANDROID_EMULATOR=$emulator_version" >> "$GITHUB_ENV"
echo "QZ_ANDROID_PLATFORM_TOOLS=$platform_tools" >> "$GITHUB_ENV"
echo "QZ_ANDROID_IMAGE=$image_path@$image_revision" >> "$GITHUB_ENV"
