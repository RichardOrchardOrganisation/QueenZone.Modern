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
    # Only inspect the status line. Do not log headers, response or credentials.
    response="$(printf 'GET /health HTTP/1.1\r\nHost: 10.0.2.2:%s\r\nConnection: close\r\n\r\n' "$port" |
      adb shell -T toybox nc -w 5 10.0.2.2 "$port")"
    [[ "$response" == "HTTP/1.1 200 "* || "$response" == "HTTP/1.0 200 "* ]]
    ;;
  ios)
    exec xcrun simctl spawn "${IOS_SIM_UDID:?Job Simulator required}" "${3:?Missing health probe}" "$port"
    ;;
  *) exit 2 ;;
esac
