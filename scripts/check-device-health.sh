#!/usr/bin/env bash
# Run from the repository root. The caller wraps each probe with a deadline.
set -euo pipefail
platform="$1"
port="$2"
if [[ ! "$port" =~ ^[1-9][0-9]{0,4}$ || "$port" -gt 65535 ]]; then
  echo "Invalid Testing port." >&2
  exit 2
fi

case "$platform" in
  android)
    # A finite pipe closes nc's write side too soon. Kestrel can observe a
    # disconnected client and drop the response. Keep stdin open until the
    # status arrives. The caller bounds the whole ADB process group.
    exec python3 - "$port" <<'PY'
from contextlib import suppress
import subprocess
import sys
import tempfile
import time

HOST = "10.0.2.2"
UNREACHABLE = b"RTNETLINK answers: Network is unreachable"


def disconnected(stderr):
    return stderr.rstrip(b"\r\n") in (
        b"error: closed", b"adb: device offline", b"error: device offline")


def wait_for_route():
    # sys.boot_completed precedes wlan0 on cold boots. Reserve at least
    # six seconds of the caller's 15-second budget for the single HTTP probe.
    deadline = time.monotonic() + 9
    while True:
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            sys.exit(69)
        try:
            route = subprocess.run(["adb", "shell", "ip", "route", "get", HOST],
                                   stdin=subprocess.DEVNULL, capture_output=True,
                                   timeout=min(2, remaining))
        except (OSError, subprocess.TimeoutExpired):
            sys.exit(69)
        if route.returncode == 0:
            fields = route.stdout.split()
            if fields[:1] == [HOST.encode()] and b"dev" in fields[:-1]:
                return
            sys.exit(69)
        if not route.stdout and disconnected(route.stderr):
            sys.exit(76)
        if route.stdout or route.returncode != 2 or route.stderr.rstrip(b"\r\n") != UNREACHABLE:
            sys.exit(69)
        time.sleep(min(0.25, max(0, deadline - time.monotonic())))


wait_for_route()

port = sys.argv[1]
command = ["adb", "shell", "-T", "toybox", "nc", "-w", "5", "-W", "5", HOST, port]
request = f"GET /health HTTP/1.1\r\nHost: {HOST}:{port}\r\nConnection: close\r\n\r\n"
# Separate adb's diagnostic channel from the device HTTP response. Do not
# publish either one. A pipe for stderr could block while waiting for status.
with tempfile.TemporaryFile() as diagnostics:
    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=diagnostics) as probe:
        with suppress(BrokenPipeError):
            probe.stdin.write(request.encode("ascii"))
            probe.stdin.flush()
        status = probe.stdout.readline(128)
        with suppress(BrokenPipeError):
            probe.stdin.close()
        probe.stdout.read()
    diagnostics.seek(0)
    diagnostic = diagnostics.read(128)
    if probe.returncode and not status and len(diagnostic) < 128 and disconnected(diagnostic):
        sys.exit(76)  # Reserved for pre-flow ADB transport loss.
if probe.returncode or not status.startswith((b"HTTP/1.1 200 ", b"HTTP/1.0 200 ")):
    sys.exit(1)
PY
    ;;
  ios)
    exec xcrun simctl spawn "${IOS_SIM_UDID:?Job Simulator required}" "${3:?Missing health probe}" "$port"
    ;;
  *) exit 2 ;;
esac
