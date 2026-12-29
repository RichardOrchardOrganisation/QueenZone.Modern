"""Record one Maestro invocation without copying command arguments or log content."""

import json
import os
from pathlib import Path
import sys
import time
from xml.etree.ElementTree import ParseError

from ui_proof_archive import passed_cases
import ios_push_sample


def report_status(report):
    if not report.is_file() or not report.stat().st_size:
        return "missing", 0
    try:
        count = passed_cases(report.read_bytes())
    except (OSError, ValueError, ParseError):
        return "invalid", 0
    return ("passed" if count else "not-passing"), count


def record(directory, invocation, started, exit_code, platform, suite):
    junit, count = report_status(directory / "junit.xml")
    valid = exit_code == 0 and count > 0
    entry = {
        "schemaVersion": 1,
        "runId": os.getenv("GITHUB_RUN_ID"),
        "runAttempt": os.getenv("GITHUB_RUN_ATTEMPT"),
        "job": os.getenv("GITHUB_JOB"),
        "step": os.getenv("GITHUB_ACTION"),
        "sha": os.getenv("GITHUB_SHA"),
        "runner": os.getenv("RUNNER_ENVIRONMENT"),
        "platform": platform,
        "suite": suite,
        "invocation": invocation,
        "startedAtUnix": started,
        "durationSeconds": max(0, int(time.time()) - started),
        "exitCode": exit_code,
        "junit": junit,
        "passingCases": count,
        "passed": valid,
    }
    entry.update(ios_push_sample.observe(platform, suite))
    line = json.dumps(entry, separators=(",", ":"))
    (directory / "attempt.json").write_text(line + "\n", encoding="utf-8")
    print("maestro_attempt=" + line)
    if exit_code == 0 and not valid:
        print("Maestro exited 0 without a passing JUnit report.", file=sys.stderr)
        return 3
    return exit_code


if __name__ == "__main__":
    folder, number, start, status, device, group = sys.argv[1:]
    sys.exit(record(Path(folder), int(number), int(start), int(status), device, group))
