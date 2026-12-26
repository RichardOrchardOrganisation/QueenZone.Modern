"""Verify iOS installation without repeating a command or starting Maestro."""
import json
import os
from pathlib import Path
import sys
import time

from mobile_device_phase import run

INSTALL_SECONDS = 120
LOOKUP_SECONDS = 20


def install(device, app, hosted, phase=run, clock=time.monotonic):
    deadline = clock() + INSTALL_SECONDS + LOOKUP_SECONDS
    status = phase("ios-install", INSTALL_SECONDS, ["xcrun", "simctl", "install", device, app])
    if status:
        return "ios-install", status

    # Hosted CoreSimulator can still be registering the app after install.
    # Borrow only unused install time, keeping the tighter local limit.
    remaining = deadline - clock()
    limit = remaining if hosted else min(LOOKUP_SECONDS, remaining)
    if limit <= 0:
        return "ios-app-container", 124
    status = phase("ios-app-container", limit, [
        "xcrun", "simctl", "get_app_container", device, "org.queenzone.mobile", "app",
    ])
    return "ios-app-container", status


if __name__ == "__main__":
    target, bundle, results = sys.argv[1:]
    name, code = install(target, bundle, os.getenv("RUNNER_ENVIRONMENT") == "github-hosted")
    if code:
        marker = Path(results) / "ios-install-failure"
        marker.write_text(json.dumps({"phase": name, "exitCode": code}) + "\n", encoding="utf-8")
        print(f"iOS setup failed before Maestro ({name}, exit {code}).", file=sys.stderr)
    sys.exit(code)
