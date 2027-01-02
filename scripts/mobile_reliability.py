"""Read-only rolling first-attempt audit. Never download raw device logs."""
import argparse
import collections
import datetime as dt
import io
import json
import os
from pathlib import Path
import re
import subprocess
import zipfile

import ios_push_sample

PLATFORMS = {"Android": "android", "iOS": "ios"}
SUITES = {"device smoke": "smoke", "extended device suite": "journeys"}
CATEGORIES = {"setup", "build", "boot", "driver", "transport", "connection", "auth", "navigation",
              "assertion", "unknown", "passed", "cancelled", "crash", "app_crash", "install", "fixture"}
STRESS = "Android navigation stress"
VERSION_FIELDS = {"maestro", "xcodebuild", "adb", "iosRuntime", "emulator", "androidApi", "imageRevision"}


def category(value):
    return value if isinstance(value, str) and value in CATEGORIES else "unknown"


def stamp(value):
    return dt.datetime.fromisoformat(value.replace("Z", "+00:00"))


def duration(job):
    if not job.get("started_at") or not job.get("completed_at"):
        return None
    return max(0, int((stamp(job["completed_at"]) - stamp(job["started_at"])).total_seconds()))


def public_attempt(platform, attempt):
    fields = ("deviceAttempt", "invocation", "durationSeconds")
    result = {k: attempt[k] for k in fields if type(attempt.get(k)) is int}
    result["category"] = category(attempt.get("category"))
    if platform == "ios":
        result.update(ios_push_sample.public_sample(attempt))
    phase, code = attempt.get("failedPhase"), attempt.get("phaseExitCode")
    if (platform == "ios" and result["category"] == "install"
            and phase in ("ios-install", "ios-app-container") and type(code) is int and code != 0):
        result.update(failedPhase=phase, phaseExitCode=code)
    return result


def complete_history(records):
    """After sorting and deduplication, each fresh device starts its own sequence."""
    devices = collections.defaultdict(list)
    for device, invocation in records:
        devices[device].append(invocation)
    for expected, (device, invocations) in enumerate(devices.items(), start=1):
        if device != expected:
            return False
        # An early setup failure has no Maestro invocation on that device.
        if invocations != [None] and invocations != list(range(1, len(invocations) + 1)):
            return False
    return True


def matching_report(report, run, platform, suite):
    return (type(report.get("schemaVersion")) is int and report["schemaVersion"] == 1
            and str(report.get("runId")) == str(run["id"])
            and str(report.get("runAttempt")) == "1" and report.get("job") == f"mobile-{platform}-{suite}"
            and report.get("sha") == run["head_sha"] and report.get("event") == "schedule"
            and report.get("platform") == platform and report.get("suite") == suite)


def valid_attempt_position(identity):
    device, invocation = identity
    return device >= 1 and (invocation is None or invocation >= 1)


def ordered_attempts(attempts):
    records = {}
    for attempt in attempts:
        if not isinstance(attempt, dict):
            return {}, "invalid"
        device, invocation = attempt.get("deviceAttempt"), attempt.get("invocation")
        if type(device) is not int or (invocation is not None and type(invocation) is not int):
            return {}, "invalid"
        identity = device, invocation
        if identity in records and records[identity] != attempt:
            return {}, "conflict"
        records[identity] = attempt
    if not all(map(valid_attempt_position, records)):
        return {}, "invalid"
    return dict(sorted(records.items(), key=lambda pair: (pair[0][0], pair[0][1] or 0))), None


def verified_pass(report, last):
    return (report.get("jobStatus") == "success" and report.get("category") == "passed"
            and last.get("category") == "passed" and last.get("invocation") is not None
            and last.get("junit") == "passed" and type(last.get("exitCode")) is int and last["exitCode"] == 0
            and type(last.get("passingCases")) is int and last["passingCases"] > 0)


def recovery_seconds(first, last):
    start, retry = first.get("startedAtUnix"), last.get("startedAtUnix")
    if type(start) is int and type(retry) is int and retry >= start:
        return retry - start
    return None


def outcome_category(row, report, first_attempt):
    if row["conclusion"] == "cancelled":
        return "cancelled"
    source = first_attempt if row["recovered"] else report
    result = category(source.get("category"))
    if result == "passed" and not row["first"]:
        return "unknown"
    return result


def record_outcome(row, report, records):
    conclusion = row["conclusion"]
    attempts = list(records.values())
    complete = complete_history(records)
    row["evidence"] = "recorded" if complete else "incomplete"
    row["versions"] = {k: v for k, v in (report.get("versions") or {}).items()
                       if k in VERSION_FIELDS and isinstance(v, str) and re.fullmatch(r"\d+(?:\.\d+)*", v, re.ASCII)}
    row["attempts"] = [public_attempt(row["platform"], attempt) for attempt in attempts]
    last = attempts[-1]
    passed = complete and conclusion == "success" and verified_pass(report, last)
    row["first"] = passed and list(records) == [(1, 1)] and report.get("firstPass") is True
    row["recovered"] = passed and len(records) > 1
    if conclusion == "success" and not (row["first"] or row["recovered"]):
        row["evidence"] = "incomplete"
    if row["recovered"]:
        row["recoverySeconds"] = recovery_seconds(attempts[0], last)
    row["category"] = outcome_category(row, report, attempts[0])


def summarize_job(run, job, platform, suite, report):
    conclusion = job.get("conclusion") or "missing"
    row = {
        "run": run["id"], "job": job.get("id"), "sha": run["head_sha"], "platform": platform,
        "suite": suite, "runner": job.get("runner_name") or "unassigned",
        "url": job.get("html_url") or run["html_url"], "date": run["created_at"][:10],
        "seconds": duration(job), "versions": {}, "attempts": [], "conclusion": conclusion,
        "first": False, "recovered": False, "recoverySeconds": None, "evidence": "missing",
        "category": "cancelled" if conclusion == "cancelled" else "unknown",
    }
    if not isinstance(report, dict) or not report:
        return row
    if not matching_report(report, run, platform, suite):
        return {**row, "evidence": "mismatch"}
    if report.get("forcedFailure") or report.get("trial"):
        return None
    if not isinstance(report.get("attempts"), list) or not isinstance(report.get("versions", {}), dict):
        return {**row, "evidence": "invalid"}
    records, error = ordered_attempts(report["attempts"])
    if error:
        return {**row, "evidence": error}
    if records:
        record_outcome(row, report, records)
    return row


def scheduled_jobs(run, jobs_for, report_for):
    jobs = {j["name"]: j for j in jobs_for(run) if j.get("conclusion") != "skipped"}
    suites = [name for name in SUITES if any(f"Mobile {p} {name}" in jobs for p in PLATFORMS)]
    # A schedule cancelled before allocation still counts both expected devices.
    for name in suites or ["unknown"]:
        suite = SUITES.get(name, "unknown")
        for label, platform in PLATFORMS.items():
            job = jobs.get(f"Mobile {label} {name}", {})
            if not job and run.get("conclusion") == "cancelled":
                job = {"conclusion": "cancelled"}
            report = report_for(run, platform, suite) if job.get("id") else None
            yield summarize_job(run, job, platform, suite, report)


def collect(runs, jobs_for, report_for, limit=100):
    rows, seen, excluded = [], set(), collections.Counter()
    for run in sorted(runs, key=lambda r: r["created_at"], reverse=True):
        if len(rows) >= limit:
            break
        if run["id"] in seen:
            continue
        seen.add(run["id"])
        if run["event"] != "schedule" or run.get("display_title") == STRESS or run["status"] != "completed":
            excluded["nonstandardRuns"] += 1
            continue
        excluded["reruns"] += run.get("run_attempt", 1) - 1
        for row in scheduled_jobs(run, jobs_for, report_for):
            if row is None:
                excluded["controls"] += 1
            elif len(rows) < limit:
                rows.append(row)
    return {"rows": rows, "excluded": dict(excluded)}


def totals(rows):
    return {
        "jobs": len(rows), "first": sum(r["first"] for r in rows),
        "final": sum(r["conclusion"] == "success" for r in rows),
        "recovered": sum(r["recovered"] for r in rows),
        "cancelled": sum(r["conclusion"] == "cancelled" for r in rows),
        "missing": sum(r["evidence"] != "recorded" for r in rows),
        "setup": sum(r["category"] in ("install", "setup", "fixture", "build", "boot") for r in rows),
    }


def incident_key(row):
    key = row["platform"], row["suite"], row["category"]
    if row["category"] == "install" and row["attempts"]:
        failed = row["attempts"][0 if row["recovered"] else -1]
        if "failedPhase" in failed:
            return (*key, f'{failed["failedPhase"]} (exit {failed["phaseExitCode"]})')
    return key


def recent_incidents(schedules):
    # A gap AFTER evidence collection started is actionable. Do not alert
    # on pre-rollout history. All missing jobs still affect the target.
    recorded = any(r["evidence"] == "recorded" for r in schedules[10:])
    missing = []
    incidents = collections.defaultdict(list)
    for row in reversed(schedules[:10]):
        if row["evidence"] == "recorded":
            recorded = True
            if not row["first"]:
                incidents[incident_key(row)].append(row)
        elif recorded:
            missing.append(row)
    return missing, incidents


def recent_warnings(rows):
    """Rows are newest first. Use distinct schedules, never individual retry records."""
    groups = collections.defaultdict(dict)
    for row in rows:
        groups[row["platform"], row["suite"]].setdefault(row["run"], row)
    for (platform, suite), group in sorted(groups.items()):
        schedules = list(group.values())
        missing, incidents = recent_incidents(schedules)
        if missing:
            yield f"Evidence gap for {platform} / {suite} in {len(missing)} job(s)", missing[::-1]
        for key, matches in sorted(incidents.items()):
            if len(matches) >= 2 or key[2] in ("app_crash", "crash"):
                recovered = sum(row["recovered"] for row in matches)
                yield f'{" / ".join(key)} ×{len(matches)} ({recovered} recovered)', matches[::-1]


def warning_summary(rows):
    lines = []
    lines.extend(["", "## Early warnings", "",
                  "Latest ten schedules per platform and suite. Check the traces before grouping causes."])
    alerts = list(recent_warnings(rows))
    for title, matches in alerts:
        links = ", ".join(f'[job {r["job"]}]({r["url"]})' if r["job"] else
                          f'[run {r["run"]}]({r["url"]})' for r in matches)
        lines.append(f"- **{title}** — {links}")
    if not alerts:
        lines.append("No early warnings in the available evidence.")
    return lines


def append_suite_totals(lines, groups):
    for key, group in sorted(groups.items()):
        values = totals(group)
        columns = ("jobs", "first", "final", "recovered", "setup", "cancelled", "missing")
        cells = [str(values[column]) if column not in ("first", "recovered", "setup")
                 or values["missing"] < len(group) else "?" for column in columns]
        lines.append("| " + " / ".join(key) + " | " + " | ".join(cells) + " |")


def target_verdict(counts):
    if counts["jobs"] != 100 or counts["missing"]:
        return "inconclusive"
    return "met" if counts["first"] >= 98 else "below target"


def render(data):
    rows = data["rows"]
    counts = totals(rows)
    verdict = target_verdict(counts)
    measured = len(rows) - counts["missing"]
    coverage = f'{measured}/{len(rows)} jobs with complete evidence' if rows else "No scheduled jobs"
    first = f'{counts["first"]}/{measured} first passes among measured jobs' if measured else "first passes unknown"
    final = f'{counts["final"]}/{len(rows)}' if rows else "unknown"
    lines = ["# Scheduled mobile reliability", "",
             f"{coverage}, {first}. Final successes across the full window {final}.", "",
             f'Target 98/100 is **{verdict}**. Every job needs complete evidence for a verdict.',
             "", "| Platform / suite | Jobs | First | Final | Recovered | Setup | Cancelled | Missing reports |",
             "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |"]
    groups, incidents = collections.defaultdict(list), collections.defaultdict(list)
    for row in rows:
        groups[row["platform"], row["suite"]].append(row)
        if not row["first"]:
            incidents[incident_key(row)].append(row)
    append_suite_totals(lines, groups)
    known = [r["recoverySeconds"] for r in rows if r["recoverySeconds"] is not None]
    recovery = (f'Known recovery time {sum(known)} seconds across {len(known)} of {counts["recovered"]} recoveries.'
                if known else "No measured recovery intervals.")
    lines.extend(["", recovery, f'Excluded workflow reruns {data.get("excluded", {}).get("reruns", 0)}.'])
    lines.extend(warning_summary(rows))
    lines.extend(["", "## Review queue", "", "Categories group symptoms only. Confirm matching traces before linking incidents."])
    for key, group in sorted(incidents.items()):
        sample = group[0]
        due = dt.date.fromisoformat(group[-1]["date"]) + dt.timedelta(days=7)
        disposition = "evidence needed" if sample["category"] == "unknown" else "investigate"
        lines.append(f'- {" / ".join(key)} ×{len(group)} — {disposition}, review by {due}. [Latest job]({sample["url"]})')
    lines.extend(["", "The JSON artifact includes revisions, versions, runner names, durations, retry cost and job links.",
                  "Manual proofs, deliberate defects, navigation stress and workflow reruns are outside the sample."])
    return "\n".join(lines) + "\n"


def github(repository, limit):
    def api(path, raw=False):
        result = subprocess.check_output(["gh", "api", f"repos/{repository}/actions/{path}"], timeout=60)
        return result if raw else json.loads(result)

    runs = api("workflows/mobile-device-smoke.yml/runs?event=schedule&per_page=100")["workflow_runs"]
    artifacts = {}

    def jobs_for(run):
        return api(f'runs/{run["id"]}/attempts/1/jobs?per_page=100')["jobs"]

    def report_for(run, platform, suite):
        rid = run["id"]
        if rid not in artifacts:
            artifacts[rid] = {a["name"]: a for a in api(f"runs/{rid}/artifacts?per_page=100")["artifacts"]}
        item = artifacts[rid].get(f"device-result-{rid}-1-mobile-{platform}-{suite}")
        if not item or item["expired"] or item["size_in_bytes"] > 131072:
            return None
        try:
            with zipfile.ZipFile(io.BytesIO(api(f'artifacts/{item["id"]}/zip', raw=True))) as archive:
                info = archive.getinfo("mobile-device-report.json")
                if info.file_size <= 131072:
                    return json.loads(archive.read(info))
        except (KeyError, ValueError, zipfile.BadZipFile):
            return None
        return None

    return collect(runs, jobs_for, report_for, limit)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("destination", type=Path)
    parser.add_argument("--limit", type=int, default=100, choices=range(1, 101))
    args = parser.parse_args()
    report = github(os.environ["GITHUB_REPOSITORY"], args.limit)
    groups = collections.defaultdict(list)
    for row in report["rows"]:
        groups[row["platform"], row["suite"], row["sha"], row["runner"],
               json.dumps(row["versions"], sort_keys=True)].append(row)
    report["breakdown"] = [dict(platform=p, suite=s, sha=sha, runner=r, versions=json.loads(v), **totals(group))
                           for (p, s, sha, r, v), group in groups.items()]
    args.destination.mkdir(parents=True, exist_ok=True)
    (args.destination / "mobile-reliability.json").write_text(json.dumps(report, indent=2) + "\n")
    (args.destination / "mobile-reliability.md").write_text(render(report))
    print(render(report))
    if os.environ.get("GITHUB_ACTIONS") == "true":
        # Only fixed category names and counts. Job links stay in Markdown.
        for title, _ in recent_warnings(report["rows"]):
            print(f"::warning title=Review device evidence::{title}. See the first-attempt report.")
