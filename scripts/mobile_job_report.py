"""Summarize device attempts without publishing raw console, fixture or UI text."""
from datetime import datetime
import json
import os
from pathlib import Path
import re
import subprocess
import time

import ios_push_sample

MARKERS = {
    "android-app-crash": "app_crash",
    "android-route-unavailable": "connection",
    "contract-host-start-failure": "fixture",
    "ios-install-failure": "install",
    "android-apk-install-failure": "install",
    "android-install-failure": "setup",
    "android-boot-failure": "boot",
    "ios-driver-failure": "driver",
    "android-transport-death": "transport",
}
SUITES = {"smoke", "journeys", "release", "proof"}


def read_json(path):
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
        return data if isinstance(data, dict) else {}
    except (OSError, ValueError):
        return {}


def classify(folder, record):
    for marker, category in MARKERS.items():
        if (folder / marker).is_file():
            return category
    if (record.get("passed") is True and record.get("junit") == "passed"
            and type(record.get("passingCases")) is int and record["passingCases"] > 0
            and record.get("exitCode") == 0):
        return "passed"
    console = folder / "maestro-console.log"
    if not console.is_file():
        return "unknown"
    symptom = first_console_failure(console, record)
    if symptom == "unknown" and record.get("platform") == "android" and record.get("exitCode"):
        return android_command_failure(folder)
    return symptom


def android_command_failure(folder):
    # Only one flow trace can establish ordering. Read the first failed command's
    # error field, never command arguments, screenshots or a previous invocation.
    traces = (folder / "debug").rglob("commands.json")
    trace = next(traces, None)
    if trace is None or next(traces, None) is not None:
        return "unknown"
    limit = 2 * 1024 * 1024
    try:
        with trace.open("rb") as stream:
            data = stream.read(limit + 1)
        if len(data) > limit:
            return "unknown"
        commands = json.loads(data)
    except (OSError, ValueError, RecursionError):
        return "unknown"
    if not isinstance(commands, list):
        return "unknown"
    for command in commands:
        meta = command.get("metadata") if isinstance(command, dict) else None
        if not isinstance(meta, dict):
            return "unknown"
        if meta.get("status") == "FAILED":
            return android_error_category(meta.get("error"))
    return "unknown"


def android_error_category(error):
    message = error.get("message") if isinstance(error, dict) else None
    if isinstance(message, str) and re.fullmatch(
            r"Command failed \(host:transport:emulator-\d+\): device offline", message):
        return "transport"
    return "unknown"


# A native crash or explicit setup marker takes precedence in classify().
# Inside one console, match in execution order, including within a line.
CONSOLE_EVENTS = re.compile(
    r"(?P<flow>Waiting for flows to complete|Running on |Running flow|Launch app|\[(?:Passed|Failed)\])"
    r"|(?P<driver>iOS driver not ready in time)"
    r"|(?P<setup>Unknown Property:|Error parsing flow|Commands Section Required)"
    r"|(?P<transport>DeviceServerDied|Device server died|device offline|host:transport:"
    r"|Device emulator-\d+ was requested, but it is not connected\.)"
    r"|(?P<connection>ECONNREFUSED|NSURLErrorTimedOut|ConnectException)"
    r"|(?P<auth>Authentication failed|Invalid access token)"
    r"|(?P<navigation>was not handled by any navigator|No route named)"
    r"|(?P<assertion>Assertion is false|No visible element found|Element not found)",
    re.IGNORECASE,
)


def first_console_failure(console, record):
    startup = (record.get("platform") == "ios" and record.get("junit") == "missing"
               and not (console.parent / "junit.xml").exists()
               and not any((console.parent / "debug").rglob("commands.json")))
    with console.open(encoding="utf-8", errors="replace") as stream:
        for line in stream:
            for event in CONSOLE_EVENTS.finditer(line):
                if event.lastgroup == "flow":
                    startup = False
                elif event.lastgroup != "driver" or startup:
                    return event.lastgroup
    return "unknown"


def belongs_to_job(record, identity, invocation):
    return (type(record.get("schemaVersion")) is int and record["schemaVersion"] == 1
            and type(record.get("invocation")) is int and record["invocation"] == invocation
            and type(record.get("exitCode")) is int
            and all(value and record.get(key) == value for key, value in identity.items()))


# Maestro 2.14.0 writes these markers to the invocation log, before
# individual flow logs begin. Do not infer readiness from console output.
DRIVER_OPEN = "[TRACE] ios.xctest.XCTestIOSDevice.open: Opening a connection"
DRIVER_STATUS = ("[ INFO] xcuitest.installer.LocalXCTestInstaller.xcTestDriverStatusCheck: "
                 "[Done] Perform XCUITest driver status check on ")


DRIVER_LAUNCH = re.compile(
    r"^\d\d:\d\d:\d\d\.\d+ \[ INFO\] xcuitest\.installer\.LocalXCTestInstaller\.startXCTestRunner: "
    r"\[Start\] Running XcUITest with \x60xcodebuild test-without-building\x60 with (\d{1,5}) and config:", re.M)
SERVER_START = re.compile(
    r"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d+[+-]\d{4}) maestro-driver-iosUITests-Runner"
    r"\[\d+:\d+\] \[FlyingFox\] starting server 127\.0\.0\.1:(\d{1,5})\s*$", re.M)


def server_start_details(folder, header, started, duration):
    """A log announcing startup is not proof that the status endpoint responded."""
    launches = DRIVER_LAUNCH.findall(header)
    opens = [line.split(" ", 1)[0] for line in header.splitlines() if line.partition(" ")[2] == DRIVER_OPEN]
    logs = list((folder / "debug").glob("xctest_runner_*.log"))
    if len(launches) != 1 or len(opens) != 1 or len(logs) != 1 or type(started) is not int:
        return {}
    with logs[0].open("rb") as log:
        content = log.read(1024 * 1024 + 1)
    servers = SERVER_START.findall(content.decode("utf-8", errors="replace"))
    if len(content) > 1024 * 1024 or len(servers) != 1 or servers[0][1] != launches[0]:
        return {}
    server = datetime.strptime(servers[0][0], "%Y-%m-%d %H:%M:%S.%f%z")
    # Maestro stores only the local wall clock. Reject mismatched days and
    # invocations instead of attributing a previous simulator's listener.
    opened = datetime.combine(server.date(), datetime.strptime(opens[0], "%H:%M:%S.%f").time(), server.tzinfo)
    if started <= opened.timestamp() <= server.timestamp() < started + duration + 1:
        return {"driverOpenToServerStartMs": round((server - opened).total_seconds() * 1000)}
    return {}


def ios_driver_details(folder, duration, started=None):
    if type(duration) is not int or duration < 0:
        return {}
    try:
        with (folder / "debug" / "maestro.log").open("rb") as log:
            raw = log.read(1024 * 1024 + 1)
    except OSError:
        return {}
    header = raw[:1024 * 1024].decode("utf-8", errors="replace")
    details = driver_status_details(header, duration)
    if len(raw) <= 1024 * 1024:
        try:
            details.update(server_start_details(folder, header, started, duration))
        except (OSError, ValueError, OverflowError):
            # An absent or malformed runner trace must not hide status evidence.
            pass
    return details


def driver_status_details(header, duration):
    opened = None
    try:
        for line in header.splitlines():
            stamp, _, message = line.partition(" ")
            if message == DRIVER_OPEN:
                if opened is not None:
                    return {}
                opened = datetime.strptime(stamp, "%H:%M:%S.%f")
            elif message.startswith(DRIVER_STATUS):
                if opened is None:
                    return {}
                finished = datetime.strptime(stamp, "%H:%M:%S.%f")
                delta = round((finished - opened).total_seconds() * 1000)
                # Invocation times are recorded in whole seconds. Clock-only
                # timestamps cannot establish an interval across midnight.
                if 0 <= delta < (duration + 1) * 1000:
                    return {"driverOpenToStatusMs": delta}
                return {}
    except ValueError:
        return {}
    return {}


def ios_install_details(folder):
    marker = read_json(folder / "ios-install-failure")
    phase, code = marker.get("phase"), marker.get("exitCode")
    if phase in ("ios-install", "ios-app-container") and type(code) is int and code != 0:
        return {"failedPhase": phase, "phaseExitCode": code}
    return {}


NATIVE_CATEGORIES = {
    "fabric-crash": "app_crash", "hermes-crash": "app_crash", "other-app-crash": "app_crash",
    "transport": "transport", "assertion": "assertion", "passed": "passed",
    "missing-evidence": "unknown", "unclassified": "unknown",
}


def stress_details(folder, record, category):
    verdict = read_json(folder / "navigation-stress.json")
    outcome = verdict.get("outcome")
    # Never turn a successful JUnit result alone into a native pass.
    if (not isinstance(outcome, str) or outcome not in NATIVE_CATEGORIES
            or not all(verdict.get(key) == record[key] for key in ("runId", "runAttempt", "job", "sha"))
            or type(verdict.get("maestroStatus")) is not int
            or verdict["maestroStatus"] != record["exitCode"]):
        return {"category": "unknown" if category == "passed" else category}
    if outcome == "passed" and (verdict.get("processAlive") != "true" or verdict.get("transport") != "device"):
        return {"category": "unknown" if category == "passed" else category}
    native = NATIVE_CATEGORIES[outcome]
    if native == "app_crash" or category == "passed" or (category == "unknown" and native != "passed"):
        category = native
    return {"category": category, "nativeOutcome": outcome}


def attempt(folder, device, invocation, identity):
    path = folder / "attempt.json"
    record = read_json(path)
    # A leftover file must never acquire the enclosing job's SHA or attempt.
    # Marker-only setup failures legitimately have no invocation record.
    if path.is_file() and not belongs_to_job(record, identity, invocation):
        return {"deviceAttempt": device, "invocation": invocation, "category": "unknown", "junit": "unknown"}
    category = classify(folder, record)
    details = {"category": category}
    if identity["platform"] == "ios" and identity["suite"] in ("smoke", "journeys") and record:
        details.update(ios_push_sample.public_sample(record))
        details.update(ios_driver_details(folder, record.get("durationSeconds"), record.get("startedAtUnix")))
    if identity["suite"] == "stress" and record:
        details = stress_details(folder, record, category)
    return {
        "deviceAttempt": device,
        "invocation": invocation,
        **details,
        **ios_install_details(folder),
        "junit": record.get("junit") if record.get("junit") in
                 ("passed", "missing", "invalid", "not-passing") else "unknown",
        **{key: record[key] for key in ("startedAtUnix", "durationSeconds", "exitCode", "passingCases")
           if type(record.get(key)) is int},
    }


def attempts_in(folder, device, identity):
    previous = sorted((p for p in folder.glob("attempt-*") if re.fullmatch(r"attempt-\d+", p.name)),
                      key=lambda p: int(p.name.split("-")[1]))
    rows = [attempt(p, device, int(p.name.split("-")[1]), identity) for p in previous]
    ran = (folder / "attempt.json").is_file() or (folder / "maestro-console.log").is_file()
    rows.append(attempt(folder, device, len(rows) + 1 if ran else None, identity))
    return rows


def version(*command, pattern=r"\b(\d+\.\d+(?:\.\d+)*)\b"):
    try:
        result = subprocess.run(command, capture_output=True, timeout=8, text=True)
        match = re.search(pattern, result.stdout, re.MULTILINE)
        return match[1] if result.returncode == 0 and match else None
    except (OSError, subprocess.TimeoutExpired):
        return None


def tool_versions(platform, env):
    versions = {"maestro": version("maestro", "--version")}
    if platform == "ios":
        versions["xcodebuild"] = version("xcodebuild", "-version", pattern=r"^Xcode (\d+(?:\.\d+)+)\b")
        runtime = re.fullmatch(r"com\.apple\.CoreSimulator\.SimRuntime\.iOS-(\d+(?:-\d+)+)",
                               env.get("IOS_SIM_RUNTIME", ""))
        if runtime:
            versions["iosRuntime"] = runtime[1].replace("-", ".")
        return versions

    # The first line is ADB's protocol version, shared across different SDK releases.
    versions["adb"] = version("adb", "version", pattern=r"^Version (\d+(?:\.\d+)+)\b")
    emulator = env.get("QZ_ANDROID_EMULATOR", "")
    if re.fullmatch(r"\d+(?:\.\d+)+", emulator):
        versions["emulator"] = emulator
    image = re.fullmatch(r"system-images/android-(\d+(?:\.\d+)?)/google_apis/[\w-]+@(\d+)",
                         env.get("QZ_ANDROID_IMAGE", ""))
    if image:
        versions.update(androidApi=image[1], imageRevision=image[2])
    return versions


def failure_stage(step):
    if step.startswith("build-"):
        return "build"
    if step in ("boot-simulator", "reboot-simulator"):
        return "boot"
    if step.startswith(("ios-", "android-")) and step not in ("android-sysimg-cache", "android-emulator-install"):
        return "device"
    return "setup"


def final_category(root, job, status, stage, last):
    final = last["category"]
    if status == "cancelled":
        final = "cancelled"
    elif (status == "failure" and job == "mobile-android-journeys" and stage == "device"
          and final == "unknown" and last["invocation"] is None
          and not (root / "android-emulator-booted").is_file()):
        final = "boot"
    elif status != "success" and final in ("passed", "unknown") and stage != "device":
        final = stage
    elif status != "success" and final == "passed":
        final = "unknown"
    return final


def summarize(root, env):
    job = env["GITHUB_JOB"]
    platform = "ios" if job.startswith("mobile-ios") else "android"
    suite = env.get("QZ_SUITE")
    if job == "mobile-android-smoke" and (env.get("NAVIGATION_STRESS") == "true" or suite == "stress"):
        suite = "stress"
    elif suite not in SUITES:
        suite = job.rsplit("-", 1)[1]
    suffix = "-ios-driver-first" if platform == "ios" else "-transport-first"
    first = root.with_name(root.name + suffix)
    identity = {"runId": env.get("GITHUB_RUN_ID"), "runAttempt": env.get("GITHUB_RUN_ATTEMPT"),
                "job": job, "sha": env.get("GITHUB_SHA"), "platform": platform, "suite": suite}
    earlier = attempts_in(first, 1, identity) if first.is_dir() else []
    rows = earlier + attempts_in(root, 2 if earlier else 1, identity)
    status = env["QZ_STATUS"]
    step = env.get("QZ_FAILED_STEP", "setup-or-cleanup")
    final = final_category(root, job, status, failure_stage(step), rows[-1])
    return {
        "schemaVersion": 1, **identity, "event": env.get("GITHUB_EVENT_NAME"),
        "runner": env.get("RUNNER_ENVIRONMENT"), "image": env.get("ImageVersion"),
        "forcedFailure": env.get("QZ_FORCED") == "true",
        "trial": env.get("QZ_TRIAL", "off") != "off",
        "completedAtUnix": int(time.time()), "jobStatus": status, "category": final,
        "failedStep": step if status != "success" else None,
        "firstPass": status == "success" and len(rows) == 1 and final == "passed",
        "attempts": rows,
    }


def outcome_warning(report):
    if report["jobStatus"] == "success" and not report["firstPass"]:
        if len(report["attempts"]) > 1 and report["category"] == "passed":
            return "Device suite recovered. Review the first attempt and record its cause before handoff."
        return "Device result lacks a verified first pass. Check JUnit and the attempt history."
    return None


if __name__ == "__main__":
    report = summarize(Path("src/QueenZone.Mobile/maestro-results"), os.environ)
    report["versions"] = tool_versions(report["platform"], os.environ)
    output = Path(os.environ["RUNNER_TEMP"]) / "mobile-device-report.json"
    output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print("Device result", report["category"], "· first pass", report["firstPass"])
    warning = outcome_warning(report)
    if warning and os.environ.get("GITHUB_ACTIONS") == "true":
        print(f"::warning title=Mobile first attempt::{warning}")
