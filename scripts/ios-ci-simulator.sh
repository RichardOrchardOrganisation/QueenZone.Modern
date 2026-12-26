#!/usr/bin/env bash
# Create or delete a job-owned iPhone Simulator.
# Never erase, shutdown, or delete every simulator on the machine.
# Pick an available iOS runtime/device from `simctl list -j` that matches
# the selected Xcode (DEVELOPER_DIR / iphonesimulator SDK), else newest.
set -euo pipefail

usage() {
  echo "Usage: $0 create|cleanup" >&2
  exit 2
}

cmd="${1:-}"
if [[ "${cmd}" != "create" && "${cmd}" != "cleanup" ]]; then
  usage
fi

xcrun_cmd="${IOS_CI_XCRUN:-xcrun}"
phase=(python3 "${BASH_SOURCE[0]%/*}/mobile_device_phase.py")

if [[ "${cmd}" == "cleanup" ]]; then
  udid="${IOS_SIM_UDID:-}"
  if [[ -z "${udid}" ]]; then
    echo "IOS_SIM_UDID is empty; nothing to clean up."
    exit 0
  fi
  # Maestro's XCTest installer can hold the Simulator after a driver timeout
  # (run 45415391573). simctl shutdown then appears to succeed while the
  # device stays Booted, and bootstatus says "already booted".
  echo "Stopping leftover Maestro/XCTest driver processes for ${udid}"
  pids="$(pgrep -f 'xcodebuild|maestro-ios|XCTest' 2>/dev/null || true)"
  for pid in $pids; do
    args="$(ps -p "$pid" -o args= 2>/dev/null || true)"
    case "$args" in
      *"${udid}"*)
        case "$args" in
          *xcodebuild*|*maestro*|*Maestro*|*xcuitest*|*XCTest*)
            echo "Killing leftover iOS driver process ${pid}"
            kill -TERM "$pid" 2>/dev/null || true
            ;;
          *)
            # Skip processes that mention this job's UDID but are not leftover
            # iOS drivers. Failing here would abort cleanup on a shared Mac.
            ;;
        esac
        ;;
      *)
        # Skip processes that do not belong to this job's simulator.
        ;;
    esac
  done
  echo "Shutting down and deleting job simulator ${udid}"
  "${xcrun_cmd}" simctl shutdown "${udid}" >/dev/null 2>&1 || true
  waits="${IOS_CI_SIM_SHUTDOWN_WAIT_SECONDS:-30}"
  for _ in $(seq 1 "$waits"); do
    line="$("${xcrun_cmd}" simctl list devices 2>/dev/null | grep -F "$udid" || true)"
    case "$line" in
      *"(Shutdown)"*) break ;;
      *"(Booted)"*|*"(Shutting Down)"*|*"(Booting)"*) sleep 1 ;;
      *) break ;;
    esac
  done
  "${xcrun_cmd}" simctl delete "${udid}" >/dev/null 2>&1 || true
  exit 0
fi

if [[ -z "${GITHUB_ENV:-}" ]]; then
  echo "GITHUB_ENV is required to create a job simulator." >&2
  exit 1
fi

# A runner killed mid-job (service restart, Mac sleep/reboot, cancel past the
# grace period) never reaches the always() cleanup, so its job Simulator stays
# behind, sometimes still booted. Delete only QueenZone-CI-iOS-* devices whose
# device.plist has not changed for IOS_CI_SIM_STALE_HOURS (default 6, well past
# the 90-minute job timeout). Never touches other simulators, and a failed
# sweep never fails the job.
sweep_stale_job_simulators() {
  local stale
  stale="$(
    IOS_CI_XCRUN="${xcrun_cmd}" \
    IOS_CI_SIM_DEVICES_DIR="${IOS_CI_SIM_DEVICES_DIR:-${HOME}/Library/Developer/CoreSimulator/Devices}" \
    IOS_CI_SIM_STALE_HOURS="${IOS_CI_SIM_STALE_HOURS:-6}" \
    python3 - <<'PY'
import json, os, subprocess, sys, time

xcrun = os.environ["IOS_CI_XCRUN"]
devices_dir = os.environ["IOS_CI_SIM_DEVICES_DIR"]
max_age = float(os.environ["IOS_CI_SIM_STALE_HOURS"]) * 3600
devices = json.loads(subprocess.check_output([xcrun, "simctl", "list", "-j", "devices"], text=True)).get("devices") or {}
now = time.time()
for runtime_devices in devices.values():
    for device in runtime_devices or []:
        name = str(device.get("name") or "")
        udid = str(device.get("udid") or "")
        if not name.startswith("QueenZone-CI-iOS-") or not udid:
            continue
        plist = os.path.join(devices_dir, udid, "device.plist")
        try:
            age = now - os.path.getmtime(plist)
        except OSError:
            continue
        if age > max_age:
            print(f"{udid}\t{name}\t{device.get('state', '?')}\t{age / 3600:.1f}")
PY
  )" || {
    echo "::warning::Could not list simulators to sweep stale QueenZone-CI-iOS-* devices; continuing."
    return 0
  }
  [[ -n "${stale}" ]] || return 0
  local udid name state hours
  while IFS=$'\t' read -r udid name state hours; do
    [[ -n "${udid}" ]] || continue
    echo "Deleting abandoned job simulator ${name} (${udid}; ${state}; untouched ${hours}h)"
    "${xcrun_cmd}" simctl shutdown "${udid}" >/dev/null 2>&1 || true
    "${xcrun_cmd}" simctl delete "${udid}" >/dev/null 2>&1 || true
  done <<< "${stale}"
}

# Cold hosted Macs needed up to 596 s to create a working simulator
# across ten passing jobs (#2683). Keep tighter limits on the local Mac.
boot_seconds=60
ready_seconds=300
notification_seconds=30
if [[ "${RUNNER_ENVIRONMENT:-}" == github-hosted ]]; then
  boot_seconds=180
  ready_seconds=720
  notification_seconds=120
fi

# #2565: delayed Apple Intelligence FollowUp banners from Settings can steal
# Maestro masthead taps. simctl privacy does not cover notification permissions.
suppress_preferences_notifications() {
  local applesimutils_cmd="${IOS_CI_APPLESIMUTILS:-}"
  if [[ ! -x "${applesimutils_cmd}" ]]; then
    applesimutils_cmd="$(command -v applesimutils || true)"
  fi
  if [[ ! -x "${applesimutils_cmd}" ]]; then
    applesimutils_cmd="${HOME}/.maestro/deps/applesimutils"
  fi
  if [[ ! -x "${applesimutils_cmd}" ]]; then
    echo "Preferences notification suppression skipped: applesimutils unavailable."
    return 0
  fi

  echo "Disabling com.apple.Preferences notification banners for ${udid} (best-effort)."
  "${phase[@]}" ios-notifications "$notification_seconds" "${applesimutils_cmd}" --byId "${udid}" --bundle com.apple.Preferences --setPermissions "notifications=NO" || true
  # setPermissions restarts SpringBoard; wait again without failing creation.
  "${phase[@]}" ios-springboard 60 "${xcrun_cmd}" simctl bootstatus "${udid}" -b || true
}

sweep_stale_job_simulators

pick="$(
  IOS_CI_XCRUN="${xcrun_cmd}" python3 - <<'PY'
import json, os, subprocess, sys

xcrun = os.environ.get("IOS_CI_XCRUN", "xcrun")


def run(*args):
    return subprocess.check_output([xcrun, *args], text=True, timeout=30)


def load_list(*args):
    return json.loads(run("simctl", "list", "-j", *args))


def version_key(value):
    parts = []
    for piece in str(value or "0").replace("-", ".").split("."):
        try:
            parts.append(int(piece))
        except ValueError:
            parts.append(0)
    return parts


try:
    runtimes = load_list("runtimes").get("runtimes") or []
    device_types = load_list("devicetypes").get("devicetypes") or []
except Exception as exc:
    print(f"::error::simctl list -j failed: {exc}", file=sys.stderr)
    sys.exit(1)

ios_runtimes = [
    runtime
    for runtime in runtimes
    if runtime.get("isAvailable", True)
    and (
        str(runtime.get("identifier") or "").startswith("com.apple.CoreSimulator.SimRuntime.iOS")
        or str(runtime.get("name") or "").startswith("iOS")
    )
]
if not ios_runtimes:
    print("::error::No available iOS Simulator runtime in simctl list -j.", file=sys.stderr)
    sys.exit(1)

sdk = os.environ.get("IOS_CI_SIM_SDK", "").strip()
if not sdk:
    try:
        sdk = run("--sdk", "iphonesimulator", "--show-sdk-version").strip()
    except Exception:
        sdk = ""


def matches_sdk(runtime, wanted):
    if not wanted:
        return False
    version = str(runtime.get("version") or "")
    return version == wanted or version.startswith(f"{wanted}.")


matched = [runtime for runtime in ios_runtimes if matches_sdk(runtime, sdk)]
required = os.environ.get("IOS_CI_REQUIRED_RUNTIME")
model = os.environ.get("IOS_CI_REQUIRED_MODEL")
if required:
    matched = [r for r in ios_runtimes if r.get("version") == required]
    if not matched:
        sys.exit(f"::error::Required iOS runtime {required} is unavailable.")
chosen = max(matched or ios_runtimes, key=lambda runtime: version_key(runtime.get("version")))

supported = chosen.get("supportedDeviceTypes") or []
iphones = [
    device
    for device in supported
    if "iPhone" in str(device.get("name") or "")
    or "iPhone" in str(device.get("identifier") or "")
]
if not iphones:
    iphones = [
        device
        for device in device_types
        if str(device.get("productFamily") or "") == "iPhone"
        or "iPhone" in str(device.get("name") or "")
    ]
if model:
    iphones = [device for device in iphones if device.get("name") == model]
    if not iphones:
        sys.exit(f"::error::Required {model} is unavailable on {chosen.get('name')}.")
if not iphones:
    print(
        f"::error::No iPhone device type for runtime {chosen.get('identifier')}.",
        file=sys.stderr,
    )
    sys.exit(1)

device = sorted(
    iphones,
    key=lambda item: version_key(str(item.get("name") or item.get("identifier") or "")),
)[-1]
device_id = device.get("identifier")
runtime_id = chosen.get("identifier")
if not device_id or not runtime_id:
    print("::error::Selected simulator identifiers were empty.", file=sys.stderr)
    sys.exit(1)

print(
    f"Selected {device.get('name')} / {chosen.get('name')} "
    f"(sdk={sdk or 'n/a'}; source=simctl list -j)",
    file=sys.stderr,
)
print(f"{device_id}\t{runtime_id}")
PY
)" || {
  echo "::error::No available iPhone Simulator runtime." >&2
  "${xcrun_cmd}" simctl list devices || true
  "${xcrun_cmd}" simctl list runtimes || true
  exit 1
}

device_type="${pick%%$'\t'*}"
runtime="${pick#*$'\t'}"
if [[ -z "${device_type}" || -z "${runtime}" || "${device_type}" == "${runtime}" ]]; then
  echo "::error::No available iPhone Simulator runtime." >&2
  "${xcrun_cmd}" simctl list devices || true
  "${xcrun_cmd}" simctl list runtimes || true
  exit 1
fi

suffix="${IOS_CI_SIM_NAME_SUFFIX:-}"
name="QueenZone-CI-iOS-${GITHUB_RUN_ID:-local}-${GITHUB_JOB:-job}${suffix}"
udid=$("${xcrun_cmd}" simctl create "${name}" "${device_type}" "${runtime}")
if [[ -z "${udid}" ]]; then
  echo "::error::Failed to create iPhone Simulator ${name}." >&2
  exit 1
fi

# Record the UDID before boot so an always() cleanup can delete this
# simulator even if bootstatus fails.
echo "IOS_SIM_UDID=${udid}" >> "${GITHUB_ENV}"
echo "IOS_SIM_NAME=${name}" >> "${GITHUB_ENV}"
echo "IOS_SIM_DEVICE_TYPE=${device_type}" >> "${GITHUB_ENV}"
echo "IOS_SIM_RUNTIME=${runtime}" >> "${GITHUB_ENV}"
if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
  echo "Simulator $device_type on $runtime" >> "$GITHUB_STEP_SUMMARY"
fi
echo "Booting ${udid} (${name}; ${device_type} / ${runtime})"
"${phase[@]}" ios-boot "$boot_seconds" "${xcrun_cmd}" simctl boot "${udid}" || true
"${phase[@]}" ios-bootstatus "${IOS_CI_BOOT_TIMEOUT_SECONDS:-$ready_seconds}" "${xcrun_cmd}" simctl bootstatus "${udid}" -b
suppress_preferences_notifications || true
