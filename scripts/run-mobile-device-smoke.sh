#!/usr/bin/env bash
# Boot the Testing contract host and run the Maestro device smoke suite
# against a Release-embedded build baked at the loopback Testing origin
# (#872 Option A, #1322). Never Debug / expo-dev-client — that waits for Metro.
# Do not start a packager here.
#
# Never points Testing at a real database, blob store, live site, or OAuth.
# Usage (repo root):
#   ./scripts/run-mobile-device-smoke.sh --platform android
#   ./scripts/run-mobile-device-smoke.sh --platform ios
#   ./scripts/run-mobile-device-smoke.sh --platform android --skip-build --apk path/to/app-release.apk
#   ./scripts/run-mobile-device-smoke.sh --platform android --prove-failure
#   ./scripts/run-mobile-device-smoke.sh --platform android --suite journeys
#   ./scripts/run-mobile-device-smoke.sh --platform android --suite release
#   ./scripts/run-mobile-device-smoke.sh --platform android --suite proof --feature mobile.photos.viewer
#   ./scripts/run-mobile-device-smoke.sh --dump-android-host
#   ./scripts/run-mobile-device-smoke.sh --self-test-adb-timeout
#   ./scripts/run-mobile-device-smoke.sh --self-test-app-crash
#
# CI owns a single fresh-device retry for positively identified startup
# faults. Once an app flow may have executed, Android transport death is
# diagnostic only. Never repeat an assertion, native crash or possible write.
# Local callers without the workflow coordinator retain driver recovery.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"

platform=""
skip_build=false
skip_host=false
no_build_host=false
prove_failure=false
dump_android_host=false
self_test_adb_timeout=false
self_test_app_crash=false
suite="smoke"
feature=""
isolated=false
apk=""
app=""
port="${SMOKE_PORT:-5098}"
results_dir="${SMOKE_RESULTS_DIR:-$root/src/QueenZone.Mobile/maestro-results}"
fixture="${QUEENZONE_MOBILE_CONTRACT_FIXTURE:-$root/src/QueenZone.Mobile/contracts/host.json}"
host_log="${SMOKE_HOST_LOG:-$results_dir/contract-host.log}"
android_logcat_pid=""
android_watchdog_pid=""
android_log_since=""

usage() {
  sed -n '2,19p' "$0" | sed 's/^# \{0,1\}//'
}

while [[ "$#" -gt 0 ]]; do
  case "$1" in
    --isolated-scenario)
      isolated=true
      shift
      ;;
    --platform)
      platform="${2:-}"
      shift 2
      ;;
    --skip-build)
      skip_build=true
      shift
      ;;
    --skip-host)
      skip_host=true
      shift
      ;;
    --no-build)
      no_build_host=true
      shift
      ;;
    --prove-failure)
      prove_failure=true
      shift
      ;;
    --suite)
      suite="${2:-}"
      shift 2
      ;;
    --feature)
      feature="${2:-}"
      shift 2
      ;;
    --apk)
      apk="${2:-}"
      shift 2
      ;;
    --app)
      app="${2:-}"
      shift 2
      ;;
    --port)
      port="${2:-}"
      shift 2
      ;;
    --results-dir)
      results_dir="${2:-}"
      shift 2
      ;;
    --dump-android-host)
      dump_android_host=true
      shift
      ;;
    --self-test-adb-timeout)
      self_test_adb_timeout=true
      shift
      ;;
    --self-test-app-crash)
      self_test_app_crash=true
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Unknown argument: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

if [[ "$dump_android_host" != true ]] && [[ "$self_test_adb_timeout" != true ]] && [[ "$self_test_app_crash" != true ]] && [[ "$platform" != "android" ]] && [[ "$platform" != "ios" ]]; then
  echo "--platform android|ios is required." >&2
  exit 2
fi

if [[ "$suite" != "auth-links" ]] && [[ "$suite" != "smoke" ]] && [[ "$suite" != "journeys" ]] && [[ "$suite" != "release" ]] && [[ "$suite" != "proof" ]]; then
  echo "--suite smoke|journeys|release|proof|auth-links is required (default smoke)." >&2
  exit 2
fi

# Only the scenario runner supplies a fresh results directory and entry.
if [[ "$isolated" = true ]]; then
  if [[ "$skip_host" = true || "$prove_failure" = true || ! -s "$results_dir/scenario.yaml" || -n "${MOBILE_RELIABILITY_TRIAL:-}" ]] ||
     [[ "$suite" != smoke && "$suite" != journeys ]]; then
    echo "Isolated scenarios need a fresh host and a smoke or journeys entry." >&2
    exit 2
  fi
fi

if [[ "$suite" = "proof" ]] && [[ -z "$feature" ]]; then
  echo "--feature <map-id> is required with --suite proof." >&2
  exit 2
fi

if [[ "$prove_failure" = true ]] && [[ "$suite" != "smoke" ]]; then
  echo "--prove-failure is only valid with --suite smoke." >&2
  exit 2
fi

# The stress workflow reuses the isolated Android smoke job and its APK.
if [[ "${NAVIGATION_STRESS:-false}" = true && "$dump_android_host" != true ]]; then
  if [[ "$platform" != android || "$suite" != smoke || "$prove_failure" = true ]]; then
    echo "Navigation stress requires the Android smoke job without a forced failure." >&2
    exit 2
  fi
  suite=stress
fi

if [[ "$platform" = "ios" ]] && [[ "$(uname -s)" != "Darwin" ]]; then
  echo "iOS Simulator smoke requires macOS. Document CI-only verification on Linux agents." >&2
  exit 2
fi

unset ConnectionStrings__QueenZoneLegacy || true
unset ConnectionStrings__BlobStorage || true
unset ConnectionStrings__SqlServerTest || true

mkdir -p "$results_dir"

# Hard deadline for ADB recover. A wedged `adb start-server` on the
# self-hosted Mac hung ~81m until the 90m job cancel, skipping classify and
# the existing fresh-AVD retry (#1529).
ANDROID_ADB_TIMEOUT_SECONDS="${ANDROID_ADB_TIMEOUT_SECONDS:-45}"
ANDROID_ADB_PROBE_TIMEOUT_SECONDS="${ANDROID_ADB_PROBE_TIMEOUT_SECONDS:-10}"

source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/run-with-timeout.sh"

# Recovery must not restart a shared ADB daemon or reconnect sibling
# devices. Wait only for the emulator selected before this attempt.
android_recover_adb() {
  [[ "${ANDROID_SERIAL:-}" =~ ^emulator-[0-9]+$ ]] || return 1
  echo "Waiting for the selected Android emulator (deadline ${ANDROID_ADB_TIMEOUT_SECONDS}s)..."
  run_with_timeout "$ANDROID_ADB_TIMEOUT_SECONDS" adb -s "$ANDROID_SERIAL" wait-for-device
}

android_adb_state() {
  local state=""
  if ! command -v adb >/dev/null; then
    echo missing
    return 0
  fi
  state="$(run_with_timeout "$ANDROID_ADB_PROBE_TIMEOUT_SECONDS" adb get-state 2>/dev/null || true)"
  state="$(printf '%s' "$state" | tr -d '\r\n')"
  if [[ -n "$state" ]]; then
    printf '%s\n' "$state"
  else
    echo missing
  fi
}

# Host-side snapshot that still works after emulator-5554 is gone. Do not
# wait on adb logcat here — that is empty once the device is missing (#1454).
dump_android_host_diagnostics() {
  local tag="${1:-manual}"
  local out="$results_dir/emulator-host.txt"
  local avd_dir avd_name
  mkdir -p "$results_dir"
  {
    echo "===== dump tag=$tag at $(date -u +%Y-%m-%dT%H:%M:%SZ) ====="
    echo "adb_state=$(android_adb_state)"
    echo "=== adb devices -l ==="
    if command -v adb >/dev/null; then
      run_with_timeout "$ANDROID_ADB_PROBE_TIMEOUT_SECONDS" adb devices -l || echo "adb devices timed out or failed"
    else
      echo "adb not on PATH"
    fi
    echo "=== qemu/emulator processes ==="
    # Do not match this script, emulator-host.txt, or the hosted job name.
    ps -eo pid,ppid,stat,pcpu,pmem,rss,args 2>/dev/null | grep -E '[q]emu-system|[e]mulator/emulator|[e]mulator64-' || echo "none"
    echo "=== free -h ==="
    free -h 2>/dev/null || true
    echo "=== /proc/meminfo (head) ==="
    head -n 8 /proc/meminfo 2>/dev/null || true
    echo "=== dmesg oom/qemu ==="
    # Hosted GHA VMs are KVM guests; do not scrape kvm-clock boot noise.
    if dmesg -T 2>/dev/null | grep -Ei 'out of memory|killed process|oom-kill|qemu-system' | tail -n 40; then
      :
    elif command -v sudo >/dev/null && sudo -n dmesg -T 2>/dev/null | grep -Ei 'out of memory|killed process|oom-kill|qemu-system' | tail -n 40; then
      :
    else
      echo "dmesg unavailable or no matching lines"
    fi
    echo "=== AVD config.ini ==="
    for avd_dir in "$HOME"/.android/avd/*.avd; do
      [[ -d "$avd_dir" ]] || continue
      echo "--- $avd_dir/config.ini ---"
      cat "$avd_dir/config.ini" 2>/dev/null || true
    done
    echo "=== AVD lock files ==="
    ls -la "$HOME"/.android/avd/*.avd/*.lock 2>/dev/null || echo "no locks"
  } >> "$out" 2>&1 || true
  for avd_dir in "$HOME"/.android/avd/*.avd; do
    [[ -d "$avd_dir" ]] || continue
    avd_name="$(basename "$avd_dir" .avd)"
    cp "$avd_dir/config.ini" "$results_dir/avd-${avd_name}-config.ini" 2>/dev/null || true
  done
}

copy_android_disk_logs() {
  local f
  for f in "$HOME"/.android/*.log "$HOME"/.android/avd/*/*.log; do
    [[ -f "$f" ]] || continue
    cp "$f" "$results_dir/$(basename "$f")" 2>/dev/null || true
  done
}

# Only "true"/"false" when the remote pidof ran. Timeout, adb errors, and
# missing markers stay "unknown" so they cannot look like process death.
interpret_android_pidof_probe() {
  local status="$1"
  local output="$2"
  local remote="" pids=""
  output="$(printf '%s' "$output" | tr -d '\r')"
  if [[ "$status" -eq 124 ]]; then
    printf '%s\n' unknown
    return 0
  fi
  if [[ "$output" != *__QZ_PIDOF_STATUS:* ]]; then
    printf '%s\n' unknown
    return 0
  fi
  remote="${output##*__QZ_PIDOF_STATUS:}"
  remote="${remote%%$'\n'*}"
  pids="${output%__QZ_PIDOF_STATUS:*}"
  pids="$(printf '%s' "$pids" | tr -d '\n')"
  pids="${pids#"${pids%%[![:space:]]*}"}"
  pids="${pids%"${pids##*[![:space:]]}"}"
  if [[ "$remote" = "0" && "$pids" =~ ^[0-9]+([ \t]+[0-9]+)*$ ]]; then
    printf '%s\n' true
    return 0
  fi
  if [[ "$remote" = "1" && -z "$pids" ]]; then
    printf '%s\n' false
    return 0
  fi
  printf '%s\n' unknown
}

android_app_process_state() {
  local output="" status=0
  if ! command -v adb >/dev/null; then
    printf '%s\n' unknown
    return 0
  fi
  if [[ "$(android_adb_state)" != "device" ]]; then
    printf '%s\n' unknown
    return 0
  fi
  set +e
  output="$(run_with_timeout "$ANDROID_ADB_PROBE_TIMEOUT_SECONDS" adb shell 'pidof org.queenzone.mobile; echo __QZ_PIDOF_STATUS:$?' 2>/dev/null)"
  status=$?
  set -e
  interpret_android_pidof_probe "$status" "$output"
}

collect_android_tombstone() {
  local listing="" entry remote content
  listing="$(run_with_timeout "$ANDROID_ADB_PROBE_TIMEOUT_SECONDS" adb shell ls -t /data/tombstones 2>/dev/null || true)"
  listing="$(printf '%s\n' "$listing" | tr -d '\r')"
  [[ -n "$listing" ]] || return 0
  while IFS= read -r entry; do
    [[ -n "$entry" ]] || continue
    case "$entry" in
      *.pb) continue ;;
      tombstone_[0-9]*|tombstone[0-9]*) ;;
      *) continue ;;
    esac
    remote="/data/tombstones/${entry}"
    if [[ -n "${android_log_since:-}" ]]; then
      local modified
      modified="$(run_with_timeout "$ANDROID_ADB_PROBE_TIMEOUT_SECONDS" adb shell stat -c %Y "$remote" 2>/dev/null | tr -d '\r' || true)"
      [[ "$modified" =~ ^[0-9]+$ && "$modified" -ge "${android_log_since%.*}" ]] || continue
    fi
    content="$(run_with_timeout "$ANDROID_ADB_PROBE_TIMEOUT_SECONDS" adb exec-out cat "$remote" 2>/dev/null || true)"
    if printf '%s' "$content" | grep -Eq 'org\.queenzone\.mobile|ueenzone\.mobile'; then
      printf '%s\n' "$content" > "$results_dir/tombstone"
      echo "android_tombstone=$remote" >> "$results_dir/harness.log"
      return 0
    fi
  done <<< "$listing"
}

collect_android_crash_artifacts() {
  mkdir -p "$results_dir"
  if ! command -v adb >/dev/null; then
    return 0
  fi
  if [[ "$(android_adb_state)" != "device" ]]; then
    return 0
  fi
  if [[ ! -s "$results_dir/logcat-crash.txt" ]]; then
    run_with_timeout 30 adb logcat -b crash -d ${android_log_since:+-T "$android_log_since"} > "$results_dir/logcat-crash.txt" 2>/dev/null || true
  fi
  if [[ ! -s "$results_dir/tombstone" ]]; then
    collect_android_tombstone
  fi
}

append_app_crash_step_summary() {
  if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]] && [[ -f "$results_dir/android-app-crash-summary.md" ]]; then
    cat "$results_dir/android-app-crash-summary.md" >> "$GITHUB_STEP_SUMMARY" || true
  fi
}

detect_android_app_crash() {
  local process_alive="unknown"
  local classifier_status=0
  local classifier="${QZ_ANDROID_CRASH_CLASSIFIER:-$root/scripts/classify-android-app-crash.mjs}"
  if [[ -f "$results_dir/android-app-crash" ]]; then
    return 0
  fi
  if command -v adb >/dev/null && [[ "$(android_adb_state)" = "device" ]]; then
    process_alive="$(android_app_process_state)"
  fi
  collect_android_crash_artifacts
  set +e
  node "$classifier" \
    --logcat "$results_dir/logcat.txt" \
    --crash-buffer "$results_dir/logcat-crash.txt" \
    --tombstone "$results_dir/tombstone" \
    --process-alive "$process_alive" \
    --write-dir "$results_dir" \
    --print-report
  classifier_status=$?
  set -e
  if [[ "$classifier_status" -ne 0 ]]; then
    echo "Android app-crash classifier failed (status ${classifier_status}); falling back to miss or transport classification." >&2
    rm -f "$results_dir/android-app-crash" \
      "$results_dir/android-app-crash-frames.txt" \
      "$results_dir/android-app-crash-summary.md"
    return 0
  fi
  if [[ -f "$results_dir/android-app-crash" ]]; then
    if grep -qE '^source=(logcat|crash-buffer|tombstone)$' "$results_dir/android-app-crash"; then
      rm -f "$results_dir/android-transport-death"
      echo "android_failure_class=APP_CRASH" >> "$results_dir/harness.log"
      append_app_crash_step_summary
    else
      rm -f "$results_dir/android-app-crash" \
        "$results_dir/android-app-crash-frames.txt" \
        "$results_dir/android-app-crash-summary.md"
    fi
  fi
}

android_app_crashed() {
  [[ -f "$results_dir/android-app-crash" ]]
}

# Maestro console text from LocalXCTestInstaller.IOSDriverTimeoutException
# (run 45415391573). A missing JUnit report alone does not identify a startup fault.
ios_driver_timeout_re="iOS driver not ready in time"

# The pinned JUnit console omits individual commands. A trace or the
# suite-wait message can be the only evidence of a started flow.
no_flow_artifacts() {
  local traces
  [[ ! -e "$results_dir/junit.xml" ]] || return 1
  [[ -d "$results_dir/debug" ]] || return 0
  traces="$(find "$results_dir/debug" -name commands.json -print -quit)" || return 1
  [[ -z "$traces" ]]
}

ios_driver_failed_before_flow() {
  no_flow_artifacts \
    && [[ -f "$maestro_console_log" ]] \
    && grep -q "$ios_driver_timeout_re" "$maestro_console_log" \
    && ! grep -Eiq 'Running on |Running flow|Waiting for flows to complete|Launch app|Assertion is false|Element not found|Flow Failed|APP_CRASH|\[(Failed|Passed)\]' "$maestro_console_log"
}

# A missing ADB connection after a failed command cannot establish when
# transport died. Only accept Maestro's sole device-selection error for
# the emulator explicitly selected by both Maestro and ADB.
android_driver_failed_before_flow() {
  local target="${MAESTRO_TARGET_DEVICE:-}" message
  [[ "${QZ_SMOKE_SHARED_ADB:-0}" != 1 ]] || return 1
  [[ "$target" =~ ^emulator-[0-9]+$ && "$target" = "${ANDROID_SERIAL:-}" ]] || return 1
  no_flow_artifacts || return 1
  message="$(sed '/^[[:space:]]*$/d' "$maestro_console_log")" || return 1
  [[ "$message" = "Device $target was requested, but it is not connected." ]]
}

ios_sim_state() {
  local udid="$1" line
  [[ -n "$udid" ]] || { echo unknown; return 0; }
  line="$(xcrun simctl list devices 2>/dev/null | grep -F "$udid" | head -n 1 || true)"
  case "$line" in
    *"(Booted)"*) echo Booted ;;
    *"(Shutdown)"*) echo Shutdown ;;
    *"(Shutting Down)"*) echo "Shutting Down" ;;
    *"(Booting)"*) echo Booting ;;
    *"(Creating)"*) echo Creating ;;
    *) echo unknown ;;
  esac
}

wait_ios_sim_shutdown() {
  local udid="$1"
  local waits="${QZ_IOS_SHUTDOWN_WAIT_SECONDS:-30}"
  local i state
  for i in $(seq 1 "$waits"); do
    state="$(ios_sim_state "$udid")"
    if [[ "$state" == "Shutdown" ]]; then
      echo "Simulator $udid reached Shutdown after ${i}s."
      return 0
    fi
    sleep 1
  done
  echo "Timed out waiting for Simulator $udid to leave $(ios_sim_state "$udid") after ${waits}s." >&2
  return 1
}

ios_driver_process_is_leftover() {
  local args="$1" udid="${2:-}"
  [[ -n "$udid" && "$args" == *"$udid"* ]] || return 1
  case "$args" in
    *xcodebuild*|*maestro*|*Maestro*|*xcuitest*|*XCTest*|*maestro-ios*)
      return 0
      ;;
    *)
      # Predicate is false for non-driver processes. Do not fail cleanup for
      # unrelated processes on a shared Mac.
      return 1
      ;;
  esac
}

kill_leftover_ios_driver_processes() {
  local udid="${1:-}"
  local pids pid args
  if [[ -n "${QZ_IOS_DRIVER_PIDS:-}" ]]; then
    pids="${QZ_IOS_DRIVER_PIDS}"
  else
    pids="$(pgrep -f 'xcodebuild|maestro-ios|XCTest' 2>/dev/null || true)"
  fi
  for pid in $pids; do
    [[ "$pid" == "$$" || "$pid" == "$PPID" ]] && continue
    args="$(ps -p "$pid" -o args= 2>/dev/null || true)"
    [[ -n "$args" ]] || continue
    if ios_driver_process_is_leftover "$args" "$udid"; then
      echo "Killing leftover iOS driver process $pid: $args"
      kill -TERM "$pid" 2>/dev/null || true
    fi
  done
  local _
  for _ in 1 2 3; do
    sleep 1
    for pid in $pids; do
      [[ "$pid" == "$$" || "$pid" == "$PPID" ]] && continue
      kill -0 "$pid" 2>/dev/null || continue
      args="$(ps -p "$pid" -o args= 2>/dev/null || true)"
      if ios_driver_process_is_leftover "$args" "$udid"; then
        kill -KILL "$pid" 2>/dev/null || true
      fi
    done
  done
}

write_ios_driver_marker() {
  local reason="${1:-driver-not-ready}"
  mkdir -p "$results_dir"
  {
    echo "class=ios_driver_failure"
    echo "reason=$reason"
    echo "detected_at=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    echo "udid=${IOS_SIM_UDID:-}"
    echo "sim_state=$(ios_sim_state "${IOS_SIM_UDID:-}")"
  } > "$results_dir/ios-driver-failure"
  echo "infra: iOS smoke driver_failure: ${reason}" >&2
  echo "android_failure_class=ios_driver_failure reason=$reason" >> "$results_dir/harness.log"
  if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
    {
      echo "### infra: iOS smoke driver startup failure"
      echo
      echo "${reason}"
    } >> "$GITHUB_STEP_SUMMARY"
  fi
}

# Missing TestHost output or a host that dies before the fixture is infra
# (contract-host-start-failure), not a selector miss (#2556). CI must not retry.
write_contract_host_start_failure() {
  local reason="${1:-host-not-ready}"
  mkdir -p "$results_dir"
  {
    echo "class=contract_host_start_failure"
    echo "reason=$reason"
    echo "detected_at=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  } > "$results_dir/contract-host-start-failure"
  echo "infra: contract-host start failure: ${reason}" >&2
  echo "android_failure_class=contract_host_start_failure reason=$reason" >> "$results_dir/harness.log"
  if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
    {
      echo "### infra: contract-host start failure"
      echo
      echo "${reason}"
    } >> "$GITHUB_STEP_SUMMARY"
  fi
}

# Kill leftover xcodebuild/Maestro XCTest processes, wait until simctl reports
# Shutdown, then boot. Return 1 instead of booting a leftover Booted device
# (run 45415391573: bootstatus said "already booted" while xcodebuild held it).
recover_ios_simulator_for_driver_retry() {
  local udid="${1:-}"
  if [[ -z "$udid" ]]; then
    echo "No IOS_SIM_UDID; cannot recover the Simulator for an iOS driver retry." >&2
    return 1
  fi
  echo "Stopping leftover Maestro/XCTest driver processes before Simulator shutdown."
  kill_leftover_ios_driver_processes "$udid"
  echo "Shutting down Simulator $udid after iOS driver timeout."
  xcrun simctl shutdown "$udid" || true
  if ! wait_ios_sim_shutdown "$udid"; then
    echo "Simulator $udid did not reach Shutdown (state=$(ios_sim_state "$udid")). Not starting Maestro attempt 2 on a leftover Booted Simulator." >&2
    return 1
  fi
  echo "Simulator $udid is Shutdown; booting a clean Simulator for driver retry."
  xcrun simctl boot "$udid"
  xcrun simctl bootstatus "$udid" -b
}

probe_device_host() {
  local result=0
  python3 scripts/mobile_device_phase.py "$platform-host" 15 bash scripts/check-device-health.sh "$platform" "$port" "$probe" || result=$?
  if [[ "$result" -eq 0 ]]; then
    return 0
  fi
  if [[ "$platform" == android && "$result" -eq 76 ]]; then
    write_android_transport_marker "adb-disconnected-during-health-check"
    echo "Android ADB disconnected before the device health response." >&2
  elif [[ "$platform" == android && "$result" -eq 69 ]]; then
    echo "class=connection" > "$results_dir/android-route-unavailable"
    echo "Android could not confirm a route to 10.0.2.2 before the health request." >&2
  else
    write_contract_host_start_failure "device-health-check-failed"
    echo "The device failed to reach the Testing host before Maestro." >&2
  fi
  return 1
}

write_android_transport_marker() {
  local reason="${1:-device-server-or-emulator-transport-loss}"
  local qemu_state="missing"
  local logcat_bytes=0
  dump_android_host_diagnostics "transport-marker-$reason"
  copy_android_disk_logs
  if ps -eo args 2>/dev/null | grep -Eq '[q]emu-system|[e]mulator/emulator|[e]mulator64-'; then
    qemu_state="running"
  fi
  if [[ -f "$results_dir/logcat.txt" ]]; then
    logcat_bytes="$(wc -c < "$results_dir/logcat.txt" | tr -d ' ')"
  fi
  {
    echo "class=transport_death"
    echo "reason=$reason"
    echo "detected_at=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    echo "adb_state=$(android_adb_state)"
    echo "qemu_state=$qemu_state"
    echo "logcat_bytes=$logcat_bytes"
  } > "$results_dir/android-transport-death"
  echo "android_failure_class=transport_death reason=$reason qemu_state=$qemu_state logcat_bytes=$logcat_bytes" >> "$results_dir/harness.log"
}

run_adb_timeout_self_test() {
  local status elapsed start finish

  start="$(date +%s)"
  set +e
  run_with_timeout 1 sleep 8
  status=$?
  set -e
  finish="$(date +%s)"
  elapsed=$((finish - start))
  if [[ "$status" -ne 124 ]]; then
    echo "self-test: expected 124 from timed-out sleep, got $status" >&2
    exit 1
  fi
  if [[ "$elapsed" -ge 6 ]]; then
    echo "self-test: timeout wrapper took ${elapsed}s; expected fail-fast under 6s" >&2
    exit 1
  fi

  set +e
  run_with_timeout 5 true
  status=$?
  set -e
  if [[ "$status" -ne 0 ]]; then
    echo "self-test: expected 0 from true, got $status" >&2
    exit 1
  fi

  start="$(date +%s)"
  set +e
  ANDROID_ADB_TIMEOUT_IMPL=bash run_with_timeout 1 sleep 8
  status=$?
  set -e
  finish="$(date +%s)"
  elapsed=$((finish - start))
  if [[ "$status" -ne 124 ]]; then
    echo "self-test: bash fallback expected 124, got $status" >&2
    exit 1
  fi
  if [[ "$elapsed" -ge 6 ]]; then
    echo "self-test: bash fallback took ${elapsed}s; expected fail-fast under 6s" >&2
    exit 1
  fi

  tmpdir="$(mktemp -d)"
  cat > "$tmpdir/adb" <<'EOF'
#!/usr/bin/env bash
if [[ "$*" = "-s emulator-5554 wait-for-device" ]]; then
  sleep 120
  exit 0
fi
exit 0
EOF
  chmod +x "$tmpdir/adb"
  start="$(date +%s)"
  set +e
  PATH="$tmpdir:$PATH" ANDROID_SERIAL=emulator-5554 ANDROID_ADB_TIMEOUT_IMPL=bash ANDROID_ADB_TIMEOUT_SECONDS=2 android_recover_adb
  status=$?
  set -e
  finish="$(date +%s)"
  elapsed=$((finish - start))
  rm -rf "$tmpdir"
  if [[ "$status" -eq 0 ]]; then
    echo "self-test: hung adb wait-for-device should fail recover" >&2
    exit 1
  fi
  if [[ "$elapsed" -ge 15 ]]; then
    echo "self-test: hung adb wait-for-device recover took ${elapsed}s; expected fail-fast under 15s" >&2
    exit 1
  fi

  marker_dir="$(mktemp -d)"
  results_dir="$marker_dir" write_android_transport_marker "adb-recover-timeout"
  if [[ ! -f "$marker_dir/android-transport-death" ]]; then
    echo "self-test: android-transport-death marker was not written" >&2
    rm -rf "$marker_dir"
    exit 1
  fi
  if ! grep -q '^class=transport_death$' "$marker_dir/android-transport-death"; then
    echo "self-test: marker class mismatch" >&2
    cat "$marker_dir/android-transport-death" >&2
    rm -rf "$marker_dir"
    exit 1
  fi
  if ! grep -q '^reason=adb-recover-timeout$' "$marker_dir/android-transport-death"; then
    echo "self-test: marker reason mismatch" >&2
    cat "$marker_dir/android-transport-death" >&2
    rm -rf "$marker_dir"
    exit 1
  fi
  echo "--- sample android-transport-death ---"
  cat "$marker_dir/android-transport-death"
  rm -rf "$marker_dir"

  echo "ADB timeout self-test passed."
}

run_app_crash_self_test() {
  local got tmp boom
  got="$(interpret_android_pidof_probe 124 '')"
  if [[ "$got" != "unknown" ]]; then
    echo "self-test: timed-out pidof should be unknown, got $got" >&2
    exit 1
  fi
  got="$(interpret_android_pidof_probe 1 '')"
  if [[ "$got" != "unknown" ]]; then
    echo "self-test: pidof without a remote status marker should be unknown, got $got" >&2
    exit 1
  fi
  got="$(interpret_android_pidof_probe 0 $'5154\n__QZ_PIDOF_STATUS:0')"
  if [[ "$got" != "true" ]]; then
    echo "self-test: successful pidof should be true, got $got" >&2
    exit 1
  fi
  got="$(interpret_android_pidof_probe 0 $'\n__QZ_PIDOF_STATUS:1')"
  if [[ "$got" != "false" ]]; then
    echo "self-test: successful empty pidof should be false, got $got" >&2
    exit 1
  fi

  tmp="$(mktemp -d)"
  results_dir="$tmp"
  mkdir -p "$tmp"
  echo "class=transport_death" > "$tmp/android-transport-death"
  cp "$root/scripts/fixtures/android-app-crash/other-process-then-our-app.logcat" "$tmp/logcat.txt"
  detect_android_app_crash
  if [[ -f "$tmp/android-app-crash" ]]; then
    echo "self-test: mixed logcat must not write android-app-crash" >&2
    rm -rf "$tmp"
    exit 1
  fi
  if [[ ! -f "$tmp/android-transport-death" ]]; then
    echo "self-test: mixed logcat / pidof-alone must not delete android-transport-death" >&2
    rm -rf "$tmp"
    exit 1
  fi

  boom="$tmp/boom.mjs"
  printf '%s\n' 'throw new Error("ENOENT reproduced");' > "$boom"
  QZ_ANDROID_CRASH_CLASSIFIER="$boom" detect_android_app_crash
  if [[ -f "$tmp/android-app-crash" ]]; then
    echo "self-test: classifier throw must not leave android-app-crash" >&2
    rm -rf "$tmp"
    exit 1
  fi
  if [[ ! -f "$tmp/android-transport-death" ]]; then
    echo "self-test: classifier throw must not delete android-transport-death" >&2
    rm -rf "$tmp"
    exit 1
  fi
  rm -rf "$tmp"
  echo "Android app-crash self-test passed."
}

if [[ "$self_test_adb_timeout" = true ]]; then
  run_adb_timeout_self_test
  exit 0
fi

if [[ "$self_test_app_crash" = true ]]; then
  run_app_crash_self_test
  exit 0
fi

if [[ "$dump_android_host" = true ]]; then
  dump_android_host_diagnostics "cli-dump-android-host"
  exit 0
fi

rm -f "$results_dir/android-transport-death" \
  "$results_dir/android-route-unavailable" \
  "$results_dir/android-app-crash" \
  "$results_dir/android-app-crash-frames.txt" \
  "$results_dir/android-app-crash-summary.md" \
  "$results_dir/logcat-crash.txt" \
  "$results_dir/tombstone" \
  "$results_dir/ios-install-failure" \
  "$results_dir/ios-driver-failure" \
  "$results_dir/contract-host-start-failure"
{
  echo "started_at=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  echo "platform=$platform"
  echo "suite=$suite"
  echo "prove_failure=$prove_failure"
} > "$results_dir/harness.log"
export QUEENZONE_MOBILE_CONTRACT_FIXTURE="$fixture"

host_pid=""

stop_android_side_processes() {
  if [[ -n "${android_watchdog_pid}" ]]; then
    kill "$android_watchdog_pid" 2>/dev/null || true
    wait "$android_watchdog_pid" 2>/dev/null || true
    android_watchdog_pid=""
  fi
  if [[ -n "${android_logcat_pid}" ]]; then
    kill "$android_logcat_pid" 2>/dev/null || true
    wait "$android_logcat_pid" 2>/dev/null || true
    android_logcat_pid=""
  fi
}

start_android_logcat() {
  if ! command -v adb >/dev/null; then
    return 0
  fi
  if [[ -n "${android_logcat_pid}" ]]; then
    kill "$android_logcat_pid" 2>/dev/null || true
    wait "$android_logcat_pid" 2>/dev/null || true
    android_logcat_pid=""
  fi
  # Bound the stream to this run using the device clock. Reconnecting to
  # logcat otherwise replays old buffer entries. Never clear shared buffers.
  android_log_since="$(run_with_timeout "$ANDROID_ADB_PROBE_TIMEOUT_SECONDS" adb shell date +%s 2>/dev/null | tr -d '\r' || true)"
  if [[ ! "$android_log_since" =~ ^[0-9]+$ ]]; then
    echo "Cannot establish the Android device log start time." >&2
    write_android_transport_marker "device-clock-unavailable"
    return 1
  fi
  android_log_since="$android_log_since.000"
  adb logcat -T "$android_log_since" -v threadtime > "$results_dir/logcat.txt" 2>"$results_dir/logcat.err" &
  android_logcat_pid=$!
  echo "android_logcat_pid=$android_logcat_pid" >> "$results_dir/harness.log"
}

start_android_watchdog() {
  if ! command -v adb >/dev/null; then
    return 0
  fi
  if [[ -n "${android_watchdog_pid}" ]]; then
    kill "$android_watchdog_pid" 2>/dev/null || true
    wait "$android_watchdog_pid" 2>/dev/null || true
    android_watchdog_pid=""
  fi
  (
    for _ in $(seq 1 3600); do
      sleep 2
      if [[ "$(android_adb_state)" != "device" ]]; then
        dump_android_host_diagnostics "watchdog-adb-lost"
        exit 0
      fi
    done
  ) &
  android_watchdog_pid=$!
  echo "android_watchdog_pid=$android_watchdog_pid" >> "$results_dir/harness.log"
}

install_android_apk() {
  if ! python3 scripts/mobile_device_phase.py android-install 120 adb install -r "$apk"; then
    echo "class=apk_install_failure" > "$results_dir/android-apk-install-failure"
    echo "Android APK installation failed before Maestro. See the adb install error." >&2
    return 1
  fi
}

collect_diagnostics() {
  local reason="${1:-unknown}"
  echo "collect_diagnostics reason=$reason" >> "$results_dir/harness.log"
  if [[ "$platform" = "android" ]]; then
    dump_android_host_diagnostics "collect-$reason"
    copy_android_disk_logs
    # Streaming logcat is started while the device is alive. A post-death
    # `adb logcat -d` overwrite would replace that file with empty output.
    if [[ ! -s "$results_dir/logcat.txt" ]] && command -v adb >/dev/null; then
      run_with_timeout 30 adb logcat -d ${android_log_since:+-T "$android_log_since"} > "$results_dir/logcat.txt" 2>/dev/null || true
    fi
    collect_android_crash_artifacts
  fi
  if [[ "$platform" = "ios" ]]; then
    xcrun simctl spawn "${IOS_SIM_UDID:-booted}" log show --last 5m --style compact \
      > "$results_dir/simulator.log" 2>/dev/null || true
  fi
  if [[ -f "$host_log" ]]; then
    cp "$host_log" "$results_dir/contract-host.log" 2>/dev/null || true
  fi
}

# Give the wrapper and TestHost their own group before either can spawn
# children. Process enumeration can be blocked even with pgrep on PATH.
start_host_process() {
  python3 -c 'import os, sys; os.setsid(); os.execvp(sys.argv[1], sys.argv[1:])' "$@" >"$host_log" 2>&1 &
  host_pid=$!
}

stop_host_group() {
  local pid="$1" target="-$1" tick
  [[ "$pid" =~ ^[0-9]+$ && "$pid" -gt 1 ]] || return 1
  # If startup failed before setsid(), only the launcher can exist.
  if ! kill -TERM -- "$target" 2>/dev/null; then
    kill -TERM "$pid" 2>/dev/null || true
  fi
  for tick in 1 2 3 4 5; do
    if ! kill -0 -- "$target" 2>/dev/null && ! kill -0 "$pid" 2>/dev/null; then
      break
    fi
    sleep 1
  done
  if kill -0 -- "$target" 2>/dev/null; then
    kill -KILL -- "$target" 2>/dev/null || true
  fi
  wait "$pid" 2>/dev/null || true
}

cleanup() {
  local status=$?
  stop_android_side_processes
  if [[ "$status" -ne 0 ]]; then
    collect_diagnostics "exit-$status"
  fi
  if [[ -n "${host_pid}" ]]; then
    stop_host_group "$host_pid"
  fi
  # Re-raise the original status. macOS /bin/bash 3.2 can otherwise exit with
  # the trap's last command status after a fatal `set -u` error, which made
  # iOS legs pass without launching the app (run 41408627952).
  exit "$status"
}
trap cleanup EXIT

# Put the failure signature where a reviewer looks first, so repeat offenders
# are visible across runs without downloading artifacts (testing-policy rule 7).
# The class is the harness's own: APP_CRASH, transport_death,
# ios_driver_failure, selector_miss.
write_failure_summary() {
  local summary_platform="$1" summary_suite="$2" failure_class="$3" signature="$4"
  [[ -n "${GITHUB_STEP_SUMMARY:-}" ]] || return 0
  {
    echo "### Maestro failure: ${summary_platform} ${summary_suite}"
    echo ""
    echo "- Class: \`${failure_class}\`"
    if [[ -n "$signature" ]]; then
      local line
      while IFS= read -r line; do
        case "$line" in
          "Maestro failing flow: "*) echo "- Flow: \`${line#Maestro failing flow: }\`" ;;
          "Maestro failing selector: "*) echo "- Selector: \`${line#Maestro failing selector: }\`" ;;
          *) ;; # Other diagnostics stay in the step log only.
        esac
      done <<< "$signature"
    else
      echo "- No JUnit failure recorded (Maestro may not have started a flow)."
    fi
    echo ""
    echo "Classify before changing a flow: screenshots, hierarchy and logs are in the \`maestro-results\` artifact."
  } >> "$GITHUB_STEP_SUMMARY" || true
}

# Fail with the owning process instead of letting the new host die on bind
# ("exited before writing the fixture") or a later flow talk to a stale host.
assert_port_free() {
  local check_port="$1" owner
  command -v lsof >/dev/null 2>&1 || return 0
  owner="$(lsof -nP -iTCP:"$check_port" -sTCP:LISTEN 2>/dev/null | tail -n +2 || true)"
  if [[ -n "$owner" ]]; then
    echo "Port ${check_port} is already in use; refusing to start the Testing contract host." >&2
    echo "$owner" >&2
    echo "Stop that process (often an orphaned QueenZone.TestHost from a killed run) or set SMOKE_PORT." >&2
    return 1
  fi
}

# Local runs without IOS_SIM_UDID target the "booted" Simulator. On the shared
# self-hosted Mac a CI job's Simulator may also be booted, and simctl/Maestro
# would pick one arbitrarily. Refuse to guess.
assert_single_ios_target() {
  [[ -n "${IOS_SIM_UDID:-}" ]] && return 0
  local booted count
  booted="$(xcrun simctl list devices booted 2>/dev/null | grep -E '\(Booted\)' || true)"
  count="$(printf '%s' "$booted" | grep -c . || true)"
  if [[ "$count" -gt 1 ]]; then
    echo "More than one iOS Simulator is booted and IOS_SIM_UDID is not set:" >&2
    echo "$booted" >&2
    echo "Set IOS_SIM_UDID to the Simulator this run should use, or shut the others down." >&2
    return 1
  fi
}

# Keep first-use news mapping/sanitizer work out of the device smoke journey.
# Best effort: a slow or failed warm-up must not replace the real flow result.
warm_up_host() {
  # MobileApiContractHost.PublishedNewsId (not exposed in the fixture JSON).
  local published_news_id=1003
  local endpoint elapsed
  for endpoint in /api/v1/content/news "/api/v1/content/news/${published_news_id}"; do
    if elapsed=$(curl --fail --silent --show-error --max-time 60 \
      --output /dev/null --write-out '%{time_total}' \
      "http://127.0.0.1:${port}${endpoint}"); then
      echo "Contract host warm-up ${endpoint}: ${elapsed}s"
    else
      echo "Contract host warm-up ${endpoint} failed after ${elapsed}s; continuing."
    fi
  done
}

start_host() {
  export ASPNETCORE_ENVIRONMENT=Testing
  export QUEENZONE_MOBILE_CONTRACT_HOST=1
  export QUEENZONE_MOBILE_SMOKE_SESSION=1
  # Same Testing-only opt-in as scripts/Run-E2E.ps1. Publishes in-memory drafts
  # (including studios-and-collaborators) via CrosswordBrowserFixture.
  export CrosswordBrowserFixture__Enabled=true
  export ASPNETCORE_URLS="http://127.0.0.1:${port}"

  if [[ "$no_build_host" = true ]]; then
    testhost_dll="$root/tests/QueenZone.TestHost/bin/Release/net11.0/QueenZone.TestHost.dll"
    if [[ ! -f "$testhost_dll" ]]; then
      echo "QueenZone.TestHost not built; run dotnet build tests/QueenZone.TestHost/QueenZone.TestHost.csproj -c Release" >&2
      write_contract_host_start_failure "missing-testhost-output"
      exit 1
    fi
  fi

  rm -f "$fixture" "${fixture}.tmp"
  assert_port_free "$port"

  if [[ "$no_build_host" != true ]]; then
    dotnet build tests/QueenZone.TestHost/QueenZone.TestHost.csproj --configuration Release
  fi

  echo "Starting Testing contract host on ${ASPNETCORE_URLS} (log: $host_log)..."
  start_host_process dotnet run \
    --project tests/QueenZone.TestHost/QueenZone.TestHost.csproj \
    --configuration Release \
    --no-build \
    --no-launch-profile

  for _ in $(seq 1 90); do
    if [[ -f "$fixture" ]]; then
      break
    fi
    if ! kill -0 "$host_pid" 2>/dev/null; then
      echo "Contract host exited before writing the fixture." >&2
      cat "$host_log" >&2 || true
      write_contract_host_start_failure "exited-before-fixture"
      exit 1
    fi
    sleep 1
  done

  if [[ ! -f "$fixture" ]]; then
    echo "Timed out waiting for $fixture" >&2
    cat "$host_log" >&2 || true
    write_contract_host_start_failure "timeout-waiting-for-fixture"
    exit 1
  fi

  if ! curl --max-time 10 -sf "http://127.0.0.1:${port}/health" >/dev/null; then
    write_contract_host_start_failure "health-check-failed"
    echo "Health check failed for http://127.0.0.1:${port}/health" >&2
    cat "$host_log" >&2 || true
    exit 1
  fi

  warm_up_host
  echo "Contract host ready at http://127.0.0.1:${port}"
}

export_journey_env() {
  if [[ ! -f "$fixture" ]]; then
    echo "Contract fixture $fixture is missing; cannot export journey IDs." >&2
    exit 1
  fi

  ATTACH_TOPIC_ID="$(
    node -e '
      const fs = require("fs");
      const fixture = JSON.parse(fs.readFileSync(process.env.QUEENZONE_MOBILE_CONTRACT_FIXTURE, "utf8"));
      if (fixture.environment !== "Testing") {
        throw new Error("Journeys refuse a non-Testing fixture environment: " + fixture.environment);
      }
      const id = fixture.attachTopicId;
      if (!Number.isInteger(id) || id <= 0) {
        throw new Error("Contract fixture is missing attachTopicId.");
      }
      process.stdout.write(String(id));
    '
  )"
  export ATTACH_TOPIC_ID
  echo "ATTACH_TOPIC_ID is set."
}

push_attach_fixture() {
  local src="$root/src/QueenZone.Mobile/maestro/fixtures/attach.txt"
  if [[ ! -f "$src" ]]; then
    echo "Missing attach fixture at $src" >&2
    exit 1
  fi

  if [[ "$platform" = "android" ]]; then
    # The smoke-only Inject action writes the fixture into the app cache.
    # Android 16 denies Release apps access to shell-owned ADB-pushed files,
    # including files placed under their external app-specific directory.
    SMOKE_ATTACH_URL="$(
      node -e 'process.stdout.write("queenzone://smoke-attach?uri=" + encodeURIComponent("file:///data/user/0/org.queenzone.mobile/cache/attach.txt") + "&name=attach.txt&type=text/plain")'
    )"
  else
    local data
    data="$(xcrun simctl get_app_container "${IOS_SIM_UDID:-booted}" org.queenzone.mobile data)"
    if [[ -z "$data" ]] || [[ ! -d "$data" ]]; then
      echo "Could not resolve the iOS Simulator data container for org.queenzone.mobile." >&2
      exit 1
    fi
    mkdir -p "$data/Documents"
    cp "$src" "$data/Documents/attach.txt"
    SMOKE_ATTACH_URL="$(
      node -e 'process.stdout.write("queenzone://smoke-attach?uri=" + encodeURIComponent(process.argv[1]) + "&name=attach.txt&type=text/plain")' \
        "file://${data}/Documents/attach.txt"
    )"
  fi
  export SMOKE_ATTACH_URL
  echo "SMOKE_ATTACH_URL is set (length ${#SMOKE_ATTACH_URL}; path not printed)."
}

android_release_apk() {
  local dir="$root/src/QueenZone.Mobile/android/app/build/outputs/apk/release"
  if [[ -f "$dir/app-release.apk" ]]; then
    printf '%s\n' "$dir/app-release.apk"
    return 0
  fi
  if [[ -f "$dir/app-release-unsigned.apk" ]]; then
    printf '%s\n' "$dir/app-release-unsigned.apk"
    return 0
  fi
  return 1
}

ios_release_app() {
  local dir="$root/src/QueenZone.Mobile/ios/build/Build/Products/Release-iphonesimulator"
  if [[ -d "$dir/QueenZone.app" ]]; then
    printf '%s\n' "$dir/QueenZone.app"
    return 0
  fi
  local found
  found="$(ls -d "$dir"/*.app 2>/dev/null | head -n 1 || true)"
  if [[ -n "$found" ]] && [[ -d "$found" ]]; then
    printf '%s\n' "$found"
    return 0
  fi
  return 1
}

build_android() {
  (
    cd src/QueenZone.Mobile
    export EXPO_PUBLIC_APP_ENV=development
    export EXPO_PUBLIC_API_BASE_URL="http://10.0.2.2:${port}"
    export EXPO_PUBLIC_SMOKE_EMBED=1
    export SENTRY_DISABLE_AUTO_UPLOAD=true
    export QUEENZONE_MOBILE_SMOKE_EMBED=1
    export FORCE_BUNDLING=1
    echo "Baking Android Release smoke APK for ${EXPO_PUBLIC_API_BASE_URL}"
    npx expo prebuild --platform android
    (
      cd android
      ./gradlew assembleRelease
    )
  )
  apk="$(android_release_apk || true)"
}

build_ios() {
  (
    cd src/QueenZone.Mobile
    export EXPO_PUBLIC_APP_ENV=development
    export EXPO_PUBLIC_API_BASE_URL="http://127.0.0.1:${port}"
    export EXPO_PUBLIC_SMOKE_EMBED=1
    export SENTRY_DISABLE_AUTO_UPLOAD=true
    export QUEENZONE_MOBILE_SMOKE_EMBED=1
    export FORCE_BUNDLING=1
    echo "Baking iOS Simulator Release smoke app for ${EXPO_PUBLIC_API_BASE_URL}"
    npx expo prebuild --platform ios --clean
    cd ios
    workspace="$(ls -d ./*.xcworkspace | head -n 1)"
    scheme="$(basename "$workspace" .xcworkspace)"
    qz_ios_job_args=()
    if [[ -n "${QZ_SMOKE_BUILD_JOBS:-}" ]]; then
      if [[ ! "$QZ_SMOKE_BUILD_JOBS" =~ ^[1-9][0-9]*$ ]]; then
        echo "QZ_SMOKE_BUILD_JOBS must be a positive integer." >&2
        exit 2
      fi
      qz_ios_job_args=(-jobs "$QZ_SMOKE_BUILD_JOBS")
    fi
    xcodebuild "${qz_ios_job_args[@]}" \
      -workspace "$workspace" \
      -scheme "$scheme" \
      -sdk iphonesimulator \
      -configuration Release \
      -derivedDataPath build \
      CODE_SIGNING_ALLOWED=NO \
      build
  )
  app="$(ios_release_app || true)"
}

if [[ "$skip_host" != true ]]; then
  start_host
else
  echo "Skipping host start; expecting an already-running Testing contract host."
  if ! curl --max-time 10 -sf "http://127.0.0.1:${port}/health" >/dev/null; then
    write_contract_host_start_failure "health-check-failed"
    echo "Health check failed for http://127.0.0.1:${port}/health" >&2
    exit 1
  fi
fi

if [[ "$suite" = "journeys" ]]; then
  export_journey_env
fi

if [[ "$skip_build" != true ]]; then
  if [[ "$platform" = "android" ]]; then
    build_android
  else
    build_ios
  fi
fi

if [[ "$platform" = "android" ]] && [[ -z "$apk" ]]; then
  apk="$(android_release_apk || true)"
fi
if [[ "$platform" = "ios" ]] && [[ -z "$app" ]]; then
  app="$(ios_release_app || true)"
fi

if [[ "$platform" = "android" ]]; then
  if [[ -z "$apk" ]] || [[ ! -f "$apk" ]]; then
    echo "Android smoke APK not found at '${apk:-<empty>}'." >&2
    exit 1
  fi
  if ! command -v adb >/dev/null; then
    echo "adb is required to install the Android smoke APK." >&2
    exit 1
  fi
  echo "Installing $apk"
  if ! python3 scripts/mobile_device_phase.py android-wait 30 adb wait-for-device ||
    ! python3 scripts/mobile_device_phase.py android-package-manager 15 adb shell pm path android; then
    write_android_transport_marker "device-not-responsive-before-install"
    exit 1
  fi
  install_android_apk
  start_android_logcat
  start_android_watchdog
  if [[ "$suite" = "journeys" ]]; then
    # Clear before push_attach_fixture. Clearing from launchApp afterwards
    # deletes the app-private attachment URI while leaving its UI metadata.
    adb shell pm clear org.queenzone.mobile >/dev/null
  fi
else
  if [[ -z "$app" ]] || [[ ! -d "$app" ]]; then
    echo "iOS Simulator .app not found at '${app:-<empty>}'." >&2
    exit 1
  fi
  assert_single_ios_target
  echo "Installing $app"
  if [[ "$suite" = "journeys" ]]; then
    # A Simulator install preserves an existing data container. Remove the
    # prior install so journeys start clean before their fixture is copied.
    xcrun simctl uninstall "${IOS_SIM_UDID:-booted}" org.queenzone.mobile >/dev/null 2>&1 || true
  fi
  python3 -B scripts/install_ios_smoke.py "${IOS_SIM_UDID:-booted}" "$app" "$results_dir"
fi

if [[ "${QZ_DEVICE_RECOVERY:-local}" == workflow ]]; then
  probe=""
  if [[ "$platform" == ios ]]; then
    probe="${RUNNER_TEMP:?}/qz-simulator-health"
    python3 scripts/mobile_device_phase.py ios-probe-build 60 xcrun --sdk iphonesimulator swiftc \
      -target "$(uname -m)-apple-ios16.0-simulator" scripts/SimulatorHealth.swift -o "$probe"
  fi
  probe_device_host
fi

if [[ "$suite" = "journeys" ]]; then
  push_attach_fixture
fi

# CI must run the checksum-verified job installation. A developer's
# existing installation is a fallback for local runs only.
if [[ -n "${QZ_MAESTRO_BIN:-}" ]]; then
  if [[ ! -x "$QZ_MAESTRO_BIN/maestro" ]]; then
    echo "Pinned Maestro installation is missing." >&2
    exit 1
  fi
  export PATH="$QZ_MAESTRO_BIN:$PATH"
elif ! command -v maestro >/dev/null && [[ -d "${HOME}/.maestro/bin" ]]; then
  PATH="${HOME}/.maestro/bin:${PATH}"
  export PATH
fi

if ! command -v maestro >/dev/null; then
  echo "Maestro is not on PATH. Install with: curl -Ls \"https://get.maestro.mobile.dev\" | bash" >&2
  echo "Looked in: ${HOME}/.maestro/bin" >&2
  ls -la "${HOME}/.maestro/bin" >&2 || true
  exit 1
fi

flow="src/QueenZone.Mobile/maestro/smoke.yaml"
proof_flows=()
if [[ "$prove_failure" = true ]]; then
  flow="src/QueenZone.Mobile/maestro/prove-failure.yaml"
  echo "Running forced-assertion flow to prove failure artifacts."
elif [[ "$suite" = "auth-links" ]]; then
  flow="src/QueenZone.Mobile/maestro/auth-links.yaml"
elif [[ "$suite" = "journeys" ]]; then
  flow="src/QueenZone.Mobile/maestro/journeys.yaml"
  if [[ -n "${MOBILE_RELIABILITY_TRIAL:-}" ]]; then
    flow="$(node scripts/mobile-reliability-pilot.mjs flow "$MOBILE_RELIABILITY_TRIAL" "$results_dir")"
    echo "Reliability pilot toolchain: Maestro $(maestro --version)"
    if [[ "$platform" = android ]]; then
      adb version
      adb shell getprop ro.build.fingerprint
      # The runner boots with -noaudio. A separate emulator -version process
      # can require libpulse even though the running emulator is healthy.
      emulator_package="${ANDROID_SDK_ROOT:-${ANDROID_HOME:-}}/emulator/source.properties"
      if ! grep -E '^Pkg\.Revision[[:space:]]*=' "$emulator_package" 2>/dev/null; then
        echo "Android emulator package revision unavailable"
      fi
    else
      xcrun simctl list devices booted
    fi
  else
    echo "Running on-demand Maestro journeys (#1071)."
  fi
elif [[ "$suite" = stress ]]; then
  flow="src/QueenZone.Mobile/maestro/navigation-stress.yaml"
  run_with_timeout 10 adb shell getprop ro.build.fingerprint > "$results_dir/device-fingerprint.txt"
elif [[ "$suite" = "release" ]]; then
  flow="src/QueenZone.Mobile/maestro/release.yaml"
  echo "Running the P0 Maestro release suite (#1411)."
elif [[ "$suite" = "proof" ]]; then
  proof_flow_list="$(node "$root/scripts/check-feature-map.mjs" --flows "$feature")"
  while IFS= read -r proof_flow; do
    if [[ -n "$proof_flow" ]]; then
      proof_flows+=("$proof_flow")
    fi
  done <<< "$proof_flow_list"
  if [[ "${#proof_flows[@]}" -eq 0 ]]; then
    echo "Feature '$feature' has no Maestro flows in the feature map." >&2
    exit 1
  fi
  # A feature-map flow normally runs inside smoke.yaml, after 01-launch.
  # Proof runs it alone, so give it the same initial app state on both hosts.
  flow="$results_dir/proof.yaml"
  maestro_relative_dir="$(node -e 'const path = require("node:path"); console.log(path.relative(path.resolve(process.argv[1]), path.resolve(process.argv[2])).replaceAll(path.sep, "/"))' "$results_dir" "$root/src/QueenZone.Mobile/maestro")"
  {
    printf 'appId: org.queenzone.mobile\n---\n'
    printf '%s\n' "- runFlow: ${maestro_relative_dir}/flows/01-launch.yaml"
    for proof_flow in "${proof_flows[@]}"; do
      case "$proof_flow" in
        src/QueenZone.Mobile/maestro/flows/*.yaml) ;;
        *) echo "Unexpected Maestro proof flow: $proof_flow" >&2; exit 1 ;;
      esac
      [[ -f "$proof_flow" ]] || { echo "Missing Maestro proof flow: $proof_flow" >&2; exit 1; }
      printf '%s\n' "- runFlow: ${maestro_relative_dir}/flows/${proof_flow##*/}"
    done
  } > "$flow"
  echo "Running feature-map proof for $feature."
fi

if [[ "$isolated" = true ]]; then
  flow="$results_dir/scenario.yaml"
elif [[ "${QZ_REVERSE_SMOKE:-false}" = true && "$suite" = smoke && "$prove_failure" = false ]]; then
  flow="$results_dir/reverse-smoke.yaml"
  node scripts/run-mobile-scenarios.mjs --reverse-smoke "$results_dir" > "$flow"
fi

# bash 3.2 (macOS) treats "${arr[*]}" on an empty array as unbound under set -u.
if [[ "$platform" = "ios" ]]; then
  export MAESTRO_DRIVER_STARTUP_TIMEOUT="${MAESTRO_DRIVER_STARTUP_TIMEOUT:-240000}"
  echo "MAESTRO_DRIVER_STARTUP_TIMEOUT=$MAESTRO_DRIVER_STARTUP_TIMEOUT" >> "$results_dir/harness.log"
fi
echo "Running Maestro ($flow${proof_flows[*]+ ${proof_flows[*]}}). Selector and assertion failures are not retried."
maestro_args=()
if [[ "$platform" = "ios" ]] && [[ -n "${IOS_SIM_UDID:-}" ]]; then
  export MAESTRO_TARGET_DEVICE="$IOS_SIM_UDID"
fi
if [[ -n "${MAESTRO_TARGET_DEVICE:-}" ]]; then
  maestro_args+=(--device "$MAESTRO_TARGET_DEVICE")
fi
maestro_args+=(test "$flow")
maestro_args+=(
  --format junit
  --output "$results_dir/junit.xml"
  --debug-output "$results_dir/debug"
  --flatten-debug-output
  -e "SMOKE_PORT=${port}"
)
if [[ "$suite" = "journeys" ]]; then
  maestro_args+=(
    -e "SMOKE_ATTACH_URL=${SMOKE_ATTACH_URL}"
    -e "ATTACH_TOPIC_ID=${ATTACH_TOPIC_ID}"
  )
fi

maestro_console_log="$results_dir/maestro-console.log"
# DeviceServerDiedException, viewHierarchy DEADLINE_EXCEEDED, and a vanished
# emulator-5554 are transport death. JUnit "Unknown error" alone is not.
android_transport_re="DeviceServerDiedException|Device server died|device offline|DEADLINE_EXCEEDED|host:transport:|device 'emulator-[0-9]+' not found"

android_emulator_gone() {
  [[ "$(android_adb_state)" != "device" ]]
}

android_transport_died() {
  local dir="${1:-$results_dir}"
  if [[ -f "$dir/junit.xml" ]] && grep -Eq "$android_transport_re" "$dir/junit.xml"; then
    return 0
  fi
  if [[ -f "$maestro_console_log" ]] && grep -Eq "$android_transport_re" "$maestro_console_log"; then
    return 0
  fi
  if [[ -d "$dir/debug" ]] && grep -ERq "$android_transport_re" "$dir/debug"; then
    return 0
  fi
  if command -v adb >/dev/null && android_emulator_gone; then
    return 0
  fi
  return 1
}

maestro_invocation=0
run_maestro_once() {
  local status previous item started
  # Classifiers and proof packaging read only the latest files. Keep older
  # attempts outside debug/ so recursive matching cannot see their failures.
  if [[ -e "$maestro_console_log" || -e "$results_dir/junit.xml" || -e "$results_dir/debug" ]]; then
    previous="$results_dir/attempt-$maestro_invocation"
    if [[ "$maestro_invocation" -eq 0 || -e "$previous" ]]; then
      previous="$(mktemp -d "$results_dir/prior.XXXXXX")" || exit 1
    else
      mkdir "$previous" || exit 1
    fi
    for item in "$maestro_console_log" "$results_dir/junit.xml" "$results_dir/debug" "$results_dir/attempt.json"; do
      if [[ -e "$item" ]]; then
        mv "$item" "$previous/" || exit 1
      fi
    done
  fi
  maestro_invocation=$((maestro_invocation + 1))
  echo "maestro_invocation=$maestro_invocation phase=start" | tee -a "$results_dir/harness.log"
  started="$(date +%s)"
  maestro "${maestro_args[@]}" 2>&1 | tee "$maestro_console_log"
  status="${PIPESTATUS[0]}"
  python3 -B scripts/record_maestro_attempt.py "$results_dir" "$maestro_invocation" "$started" "$status" "$platform" "$suite" | tee -a "$results_dir/harness.log"
  status="${PIPESTATUS[0]}"
  echo "maestro_invocation=$maestro_invocation phase=end exit=$status" | tee -a "$results_dir/harness.log"
  if [[ "$status" -ne 0 ]]; then
    local guide="https://github.com/RichardOrchardOrganisation/QueenZone.Modern/blob/main/docs/architecture/testing-policy.md#failure-triage"
    echo "Preserve the failed Maestro attempt before any recovery. See $guide" >&2
    if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
      {
        echo "### Maestro $platform $suite failed on invocation $maestro_invocation (exit $status)"
        echo ""
        echo "Keep the first attempt and review harness.log, JUnit, screenshots and hierarchy. Record the cause or open issue and any recovery separately. [Failure triage]($guide)"
        echo ""
      } >> "$GITHUB_STEP_SUMMARY" || true
    fi
  fi
  return "$status"
}

set +e
run_maestro_once
maestro_status=$?
set -e

# A crash near the final assertion can leave a passing JUnit result.
if [[ "$suite" = stress ]]; then
  collect_android_crash_artifacts
  process_state="$(android_app_process_state)"
  transport_state="$(android_adb_state)"
  node scripts/android-navigation-result.mjs "$results_dir" "$maestro_status" "$process_state" "$transport_state" || maestro_status=1
fi

# Local recovery must never replay a possible write. Keep transport
# classification for diagnostics even when it is unsafe to retry.
if [[ "$platform" = "android" ]] \
  && [[ "$maestro_status" -ne 0 ]]; then
  detect_android_app_crash
fi
if [[ "$platform" = "android" ]] \
  && [[ "${NAVIGATION_STRESS:-false}" != true ]] \
  && [[ "$maestro_status" -ne 0 ]] \
  && [[ "${QZ_DEVICE_RECOVERY:-local}" != workflow ]] \
  && android_driver_failed_before_flow \
  && ! android_app_crashed \
  && android_transport_died; then
  echo "Maestro lost the Android device transport; waiting for the selected emulator before retrying once."
  if ! android_recover_adb; then
    write_android_transport_marker "adb-recover-timeout"
    echo "Android ADB recover timed out or failed after Maestro transport loss; a fresh-emulator job retry is required." >&2
  else
    android_ready=false
    for i in $(seq 1 45); do
      if [[ "$(android_adb_state)" = "device" ]] \
        && [[ "$(run_with_timeout "$ANDROID_ADB_PROBE_TIMEOUT_SECONDS" adb shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" = "1" ]]; then
        android_ready=true
        break
      fi
      # After a disconnect, a still-running emulator may take a few seconds to
      # reappear. A vanished qemu process never will — stop waiting so CI can
      # boot a fresh emulator instead of burning 90s (#1432).
      if [[ "$i" -ge 5 ]] && android_emulator_gone; then
        echo "Android emulator is gone after the Maestro transport failure; a fresh-emulator job retry is required." >&2
        break
      fi
      sleep 2
    done
    if [[ "$android_ready" = true ]]; then
      stop_android_side_processes
      mkdir -p "$results_dir/crash-attempt-$maestro_invocation"
      for file in logcat.txt logcat.err logcat-crash.txt tombstone; do
        if [[ -f "$results_dir/$file" ]]; then
          mv "$results_dir/$file" "$results_dir/crash-attempt-$maestro_invocation/"
        fi
      done
      start_android_logcat
      start_android_watchdog
      install_android_apk
      set +e
      run_maestro_once
      maestro_status=$?
      set -e
      if [[ "$maestro_status" -eq 0 ]]; then
        echo "android_failure_class=recovered_after_transport_death" >> "$results_dir/harness.log"
      elif android_transport_died; then
        write_android_transport_marker "retry-still-transport-death"
      else
        detect_android_app_crash
        if android_app_crashed; then
          echo "In-process Android retry failed because the app process crashed. Not requesting a fresh emulator." >&2
        else
          echo "In-process Android retry failed on a selector or assertion miss. Not requesting a fresh emulator." >&2
          echo "android_failure_class=selector_miss" >> "$results_dir/harness.log"
        fi
      fi
    else
      write_android_transport_marker "emulator-gone"
      echo "Android emulator did not return online after the Maestro transport failure." >&2
    fi
  fi
fi

# Hosted macOS occasionally exits Maestro's xcodebuild driver process before
# XCTest starts listening. Run 34061996744 failed this way, while the same
# Maestro/Xcode/Simulator combination started successfully hours earlier.
# Run 45415391573 timed out on both invocations: simctl shutdown did not
# reach Shutdown because leftover xcodebuild still held the Simulator, then
# bootstatus said "already booted". A driver timeout without JUnit or flow output suggests no app flow
# began. Recover (kill leftover driver, wait for Shutdown, then boot) and
# retry only that infrastructure startup; assertion and in-flow failures stay
# single-attempt. Never start attempt 2 on a leftover Booted Simulator.
if [[ "$platform" = "ios" ]] \
  && [[ "$maestro_status" -ne 0 ]] \
  && [[ "${QZ_DEVICE_RECOVERY:-local}" != workflow ]] \
  && ios_driver_failed_before_flow; then
  echo "Maestro iOS driver failed before any flow began; recovering the Simulator and retrying driver startup once."
  write_ios_driver_marker "driver-timeout-first"
  retry_udid="${IOS_SIM_UDID:-$(xcrun simctl list devices booted | grep -oE '[0-9A-F-]{36}' | head -n 1)}"
  set +e
  recover_ios_simulator_for_driver_retry "$retry_udid"
  recover_status=$?
  set -e
  if [[ "$recover_status" -ne 0 ]]; then
    echo "infra: Simulator recover failed after iOS driver timeout; a fresh-simulator job retry is required." >&2
    write_ios_driver_marker "shutdown-still-booted"
  else
    set +e
    run_maestro_once
    maestro_status=$?
    set -e
    if [[ "$maestro_status" -eq 0 ]]; then
      rm -f "$results_dir/ios-driver-failure"
      echo "ios_failure_class=recovered_after_driver_timeout" >> "$results_dir/harness.log"
    elif ios_driver_failed_before_flow; then
      write_ios_driver_marker "driver-timeout-retry"
    else
      rm -f "$results_dir/ios-driver-failure"
    fi
  fi
fi

write_proof_bundle() {
  local stamp proof_dir result detail
  stamp="$(date -u +%Y%m%d-%H%M%S)"
  proof_dir="$root/artifacts/proof/${feature}/${platform}/${stamp}"
  mkdir -p "$proof_dir"
  if [[ -f "$results_dir/junit.xml" ]]; then
    cp "$results_dir/junit.xml" "$proof_dir/junit.xml"
  fi
  if [[ -d "$results_dir/debug" ]]; then
    cp -a "$results_dir/debug" "$proof_dir/debug" || true
  fi
  if [[ "$platform" = "android" ]] && command -v adb >/dev/null; then
    adb exec-out screencap -p > "$proof_dir/screenshot.png" 2>/dev/null || true
  elif [[ "$platform" = "ios" ]] && command -v xcrun >/dev/null; then
    xcrun simctl io "${IOS_SIM_UDID:-booted}" screenshot "$proof_dir/screenshot.png" >/dev/null 2>&1 || true
  fi
  if [[ "$maestro_status" -eq 0 ]]; then
    result="PASS"
    detail="Maestro proof for ${feature} passed on ${platform}."
  else
    result="FAIL"
    detail="Maestro proof for ${feature} failed on ${platform} with status ${maestro_status}."
  fi
  {
    echo "# Proof"
    echo
    echo "- Feature: ${feature}"
    echo "- SHA: $(git -C "$root" rev-parse HEAD 2>/dev/null || echo unknown)"
    echo "- Platform: ${platform}"
    echo "- Result: ${result}"
    echo
    echo "## Flows / specs"
    printf '%s\n' "${proof_flows[@]/#/- }"
    echo
    echo "## Detail"
    echo "$detail"
  } > "$proof_dir/proof.md"
  echo "PROOF_DIR=$proof_dir" >> "$results_dir/harness.log"
  echo "Wrote proof bundle $proof_dir"
}

if [[ "$suite" = "proof" ]]; then
  write_proof_bundle
fi

if [[ "$maestro_status" -ne 0 ]]; then
  echo "Maestro failed with status $maestro_status" >&2
  android_failure_class="selector_miss"
  if [[ "$platform" = "android" ]]; then
    detect_android_app_crash
  fi
  if android_app_crashed; then
    android_failure_class="APP_CRASH"
    echo "Maestro failing cause: APP_CRASH" >&2
    echo "The app process died; this is not a selector or assertion miss." >&2
  elif [[ "$platform" = "android" ]] \
    && { [[ -f "$results_dir/android-transport-death" ]] || android_transport_died; }; then
    android_failure_class="transport_death"
    echo "Maestro failing cause: Android device transport death" >&2
    echo "A hierarchy timeout or dead emulator is not a selector miss." >&2
  elif [[ "$platform" = "ios" ]] \
    && { [[ -f "$results_dir/ios-driver-failure" ]] || ios_driver_failed_before_flow; }; then
    android_failure_class="ios_driver_failure"
    echo "Maestro failing cause: iOS driver startup timeout" >&2
    echo "The XCTest driver never started; this is not a selector or assertion miss." >&2
    echo "infra: iOS smoke driver startup failure" >&2
    if [[ ! -f "$results_dir/ios-driver-failure" ]]; then
      write_ios_driver_marker "driver-timeout-unrecovered"
    fi
  elif [[ ! -s "$results_dir/junit.xml" ]] && grep -Eiq 'Unknown Property:|Error parsing flow|Commands Section Required' "$maestro_console_log"; then
    android_failure_class="flow_configuration"
    echo "Maestro failing cause: invalid flow configuration before execution" >&2
  else
    echo "Maestro failing cause: selector or assertion miss" >&2
  fi
  echo "android_failure_class=$android_failure_class" >> "$results_dir/harness.log"
  junit_report="$results_dir/junit.xml"
  failure_signature=""
  if [[ -f "$junit_report" ]]; then
    failure_signature="$(node -e '
      const fs = require("fs");
      const xml = fs.readFileSync(process.argv[1], "utf8");
      const printSelector = process.argv[2] === "selector_miss";
      const cases = [...xml.matchAll(/<testcase\b([^>]*)>([\s\S]*?)<\/testcase>/g)];
      for (const c of cases) {
        const name = /name="([^"]*)"/.exec(c[1])?.[1] ?? "?";
        const file = /file="([^"]*)"/.exec(c[1])?.[1] ?? "";
        const fail = /<failure(?:\s[^>]*)?>([^<]*)<\/failure>/.exec(c[2]);
        if (fail) {
          console.error("Maestro failing flow: " + (file || name));
          if (printSelector) {
            console.error("Maestro failing selector: " + fail[1].trim());
          }
        }
      }
    ' "$junit_report" "$android_failure_class" 2>&1 || true)"
    [[ -z "$failure_signature" ]] || echo "$failure_signature" >&2
  fi
  write_failure_summary "$platform" "$suite" "$android_failure_class" "$failure_signature"
  collect_diagnostics "maestro-$maestro_status"
  # Evidence can be incomplete after a driver crash. Preserve the original failure.
  node scripts/diagnose-mobile-transition.mjs "$results_dir" || true
fi

exit "$maestro_status"
