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
import subprocess
import sys

port = sys.argv[1]
command = ["adb", "shell", "-T", "toybox", "nc", "-w", "5", "-W", "5", "10.0.2.2", port]
request = f"GET /health HTTP/1.1\r\nHost: 10.0.2.2:{port}\r\nConnection: close\r\n\r\n"
with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as probe:
    probe.stdin.write(request.encode("ascii"))
    probe.stdin.flush()
    status = probe.stdout.readline(128)
    probe.stdin.close()
    probe.stdout.read()
if probe.returncode or not status.startswith((b"HTTP/1.1 200 ", b"HTTP/1.0 200 ")):
    sys.exit(1)
PY
    ;;
  ios)
    exec xcrun simctl spawn "${IOS_SIM_UDID:?Job Simulator required}" "${3:?Missing health probe}" "$port"
    ;;
  *) exit 2 ;;
esac
