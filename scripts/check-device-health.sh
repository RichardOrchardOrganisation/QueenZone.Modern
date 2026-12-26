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

port = sys.argv[1]
command = ["adb", "shell", "-T", "toybox", "nc", "-w", "5", "-W", "5", "10.0.2.2", port]
request = f"GET /health HTTP/1.1\r\nHost: 10.0.2.2:{port}\r\nConnection: close\r\n\r\n"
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
    if probe.returncode and not status and len(diagnostic) < 128 and diagnostic.rstrip(b"\r\n") in (
            b"error: closed", b"adb: device offline", b"error: device offline"):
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
