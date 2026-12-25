#!/usr/bin/env bash
# Android version codes follow workflow creation order. A newer scheduled APK
# can run before an older dispatch. Give each invocation its own package store
# while keeping the installed SDK and system image on the runner.
set -euo pipefail
private_avd="$(mktemp -d "${RUNNER_TEMP:?Missing runner temp}/qz-avd.XXXXXXXX")"
trap 'rm -rf -- "$private_avd"' EXIT
export ANDROID_AVD_HOME="$private_avd"
"$@"
