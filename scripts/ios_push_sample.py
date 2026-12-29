"""Read-only post-Maestro simulator diagnostics. Never return raw log lines."""

import json
import os
import subprocess
from uuid import UUID

XCRUN = "/usr/bin/xcrun"
COUNT_MESSAGES = """
index($4, "apsd[") == 1 {
    messages++
    if (index($0, "Could not get certificate from simulator")) errors++
}
END { if (messages) print messages, errors+0 }
"""


def public_sample(record):
    sample = record.get("iosPushSample")
    if not isinstance(sample, dict):
        return {}
    total, errors = sample.get("messages"), sample.get("certificateErrors")
    if type(total) is int and type(errors) is int and total > 0 and 0 <= errors <= total:
        return {"iosPushSample": {"messages": total, "certificateErrors": errors}}
    return {}


def owned_simulator(suite):
    job = f"mobile-ios-{suite}"
    run = os.getenv("GITHUB_RUN_ID", "")
    if os.getenv("GITHUB_ACTIONS") != "true" or os.getenv("GITHUB_JOB") != job or not run.isdecimal():
        return None
    expected = f"QueenZone-CI-iOS-{run}-{job}"
    name, udid = os.getenv("IOS_SIM_NAME"), os.getenv("IOS_SIM_UDID", "")
    if name not in (expected, expected + "-retry") or str(UUID(udid)) != udid.lower():
        return None
    result = subprocess.run([XCRUN, "simctl", "list", "devices", "--json"], check=True,
                            capture_output=True, timeout=3)
    devices = json.loads(result.stdout)["devices"]
    matches = [d["udid"] for group in devices.values() for d in group
               if d["name"] == name and d["state"] == "Booted"]
    return udid if matches == [udid] else None


def count_messages(udid):
    # Stream directly to awk. A busy simulator can produce hundreds of MB.
    command = [XCRUN, "simctl", "spawn", udid, "log", "show", "--last", "5m",
               "--style", "compact", "--predicate", 'process == "apsd"']
    with subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL) as logs:
        try:
            counts = subprocess.run(["/usr/bin/awk", COUNT_MESSAGES], stdin=logs.stdout,
                                    capture_output=True, check=True, timeout=10, env={"LC_ALL": "C"})
            if logs.wait(timeout=1) != 0:
                return {}
        finally:
            if logs.poll() is None:
                logs.kill()
    total, errors = map(int, counts.stdout.split())
    return {"iosPushSample": {"messages": total, "certificateErrors": errors}}


def observe(platform, suite):
    if platform != "ios" or suite not in ("smoke", "journeys"):
        return {}
    try:
        udid = owned_simulator(suite)
        return count_messages(udid) if udid else {}
    except (OSError, subprocess.SubprocessError, ValueError, KeyError, TypeError, AttributeError):
        # An incomplete probe is unknown and cannot change the device result.
        return {}
