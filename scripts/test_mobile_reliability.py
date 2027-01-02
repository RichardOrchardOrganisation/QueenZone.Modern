import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from record_maestro_attempt import record
from mobile_job_report import outcome_warning, summarize
from mobile_reliability import collect, render, summarize_job, totals

RUN = dict(id=5, head_sha="abc", status="completed", event="schedule", created_at="2026-12-01T04:00:00Z",
           html_url="run", run_attempt=2)
JOB = dict(name="Mobile Android device smoke", id=9, conclusion="success", html_url="job",
           started_at="2026-12-01T04:01:00Z", completed_at="2026-12-01T04:03:00Z")
PASS = dict(deviceAttempt=1, invocation=1, category="passed", junit="passed", passingCases=1,
            startedAtUnix=130, durationSeconds=90, exitCode=0)
REPORT = dict(schemaVersion=1, event="schedule", runId="5", runAttempt="1", sha="abc",
              job="mobile-android-smoke", platform="android", suite="smoke", jobStatus="success",
              category="passed", attempts=[PASS], firstPass=True, versions={"maestro": "2.14.0"})


class PushSampleTests(unittest.TestCase):
    udid = "BBBBBBBB-0123-4567-8901-0123456789AB"
    name = "QueenZone-CI-iOS-5-mobile-ios-smoke"
    env = dict(GITHUB_ACTIONS="true", GITHUB_RUN_ID="5", GITHUB_JOB="mobile-ios-smoke",
               IOS_SIM_UDID=udid, IOS_SIM_NAME=name)

    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        (self.root / "junit.xml").write_text('<testsuite tests="1"><testcase name="ok"/></testsuite>')
        fake = self.root / "xcrun"
        fake.write_text(r"""#!/bin/sh
if [ "$2" = list ]; then
    printf '%s' "$DEVICES"
    exit 0
fi
[ "$*" = "simctl spawn $IOS_SIM_UDID log show --last 5m --style compact --predicate process == \"apsd\"" ] || exit 2
printf '%s' "$MESSAGES"
exit "$LOG_STATUS"
""")
        fake.chmod(0o700)
        stub = patch("ios_push_sample.XCRUN", str(fake))
        stub.start()
        self.addCleanup(stub.stop)

    def probe(self, code=0, messages="2026-12-29 08:41:47.681 Df apsd[2:1] sensitive", device=None, **env):
        sim = dict(name=self.name, udid=self.udid, state="Booted")
        devices = json.dumps(dict(devices=dict(runtime=[device or sim])))
        args = {**self.env, "DEVICES": devices, "MESSAGES": messages, "LOG_STATUS": "0", **env}
        with patch.dict(os.environ, args, clear=True), patch("builtins.print") as log:
            self.assertEqual(record(self.root, 1, 123, code, "ios", "smoke"), code)
        text = (self.root / "attempt.json").read_text()
        self.assertNotIn("sensitive", text + str(log.call_args_list))
        return json.loads(text).get("iosPushSample")

    def test_counts_only_job_simulator_messages_without_changing_status(self):
        error = "Could not get certificate from simulator"
        stamp = "2026-12-29 08:41:47.681 Df "
        rows = [stamp + "apsd[2:1] sensitive " + error, stamp + "apsd[2:1] ok", stamp + "other[3:1] " + error]
        self.assertEqual(self.probe(code=7, messages="\n".join(rows)), dict(messages=2, certificateErrors=1))
        retry = dict(name=self.name + "-retry", udid=self.udid, state="Booted")
        self.assertEqual(self.probe(device=retry, IOS_SIM_NAME=retry["name"]), dict(messages=1, certificateErrors=0))

    def test_log_deadline_does_not_override_the_test_result(self):
        with patch("ios_push_sample.owned_simulator", return_value=self.udid), \
                patch("ios_push_sample.subprocess.run", side_effect=subprocess.TimeoutExpired("log", 10)) as probe:
            self.assertIsNone(self.probe(code=7))
            self.assertEqual(probe.call_args.kwargs["timeout"], 10)

    def test_unknown_is_not_zero(self):
        for invalid in [dict(messages="header"), dict(LOG_STATUS="1"), dict(GITHUB_RUN_ID="4"),
                        dict(IOS_SIM_UDID="booted"), dict(GITHUB_ACTIONS="false"), dict(GITHUB_JOB="mobile-ios-proof"),
                        dict(device=dict(name="another", state="Booted", udid=self.udid))]:
            self.assertIsNone(self.probe(**invalid))
        with patch("ios_push_sample.subprocess.run", side_effect=subprocess.TimeoutExpired("probe", 3)) as probe:
            self.assertIsNone(self.probe(code=9))
            self.assertEqual(probe.call_args.kwargs["timeout"], 3)


class ReliabilityTests(unittest.TestCase):
    def row(self, report=REPORT, job=JOB):
        return summarize_job(RUN, job, "android", "smoke", report)

    def test_push_counts_are_validated_in_the_scheduled_report(self):
        def attempt(sample, platform="ios"):
            job = dict(REPORT, platform=platform, job=f"mobile-{platform}-smoke",
                       attempts=[dict(PASS, iosPushSample=sample)])
            return summarize_job(RUN, JOB, platform, "smoke", job)["attempts"][0]
        good = dict(messages=12, certificateErrors=0)
        self.assertEqual(attempt(dict(good, raw="secret"))["iosPushSample"], good)
        self.assertNotIn("iosPushSample", attempt(good, "android"))
        for bad in [None, "secret", dict(good, messages=0), dict(good, certificateErrors=True),
                    dict(good, certificateErrors=-1), dict(good, certificateErrors=13)]:
            self.assertNotIn("iosPushSample", attempt(bad))

    def test_device_job_immediately_flags_recovery_or_incomplete_success(self):
        self.assertIsNone(outcome_warning(REPORT))
        self.assertIsNone(outcome_warning(dict(REPORT, firstPass=False, jobStatus="failure")))
        self.assertIn("lacks", outcome_warning(dict(REPORT, firstPass=False, attempts=[])))
        recovery = dict(REPORT, firstPass=False, attempts=[dict(PASS, category="driver"), PASS])
        self.assertIn("recovered", outcome_warning(recovery))

    def test_measured_subset_is_not_the_rolling_target(self):
        text = render({"rows": [self.row()] * 3 + [self.row(None)] * 97})
        self.assertIn("3/100 jobs with complete evidence", text)
        self.assertIn("3/3 first passes among measured jobs", text)
        self.assertIn("**inconclusive**", text)
        self.assertNotIn("0/0", render({"rows": []}))

    def test_recent_recurrences_include_recoveries_and_require_distinct_matching_jobs(self):
        first = dict(PASS, category="transport", junit="missing", exitCode=1)
        one = self.row(dict(REPORT, attempts=[first, dict(PASS, deviceAttempt=2)], firstPass=False))
        two = dict(one, run=6, job=10, url="other-job")
        text = render({"rows": [two, one]})
        self.assertIn("android / smoke / transport ×2 (2 recovered)", text)
        self.assertIn("[job 10](other-job)", text)
        self.assertIn("[job 9](job)", text)
        for other in [one, dict(two, suite="journeys"), dict(two, platform="ios"),
                      dict(two, evidence="incomplete"), dict(two, category="build")]:
            self.assertNotIn("×2 (", render({"rows": [one, other]}))
        filler = [dict(self.row(), job=i, run=i) for i in range(20, 29)]
        self.assertNotIn("×2 (", render({"rows": [one, *filler, two]}))
        self.assertIn("×2 (", render({"rows": [one, *filler[:-1], two]}))

    def test_missing_rollout_history_is_not_a_recurrence_but_new_gaps_are_visible(self):
        old = dict(self.row(None), job=11, run=7)
        self.assertNotIn("Evidence gap", render({"rows": [self.row(), old]}))
        self.assertIn("Evidence gap", render({"rows": [old, self.row()]}))
        self.assertNotIn("×2 (", render({"rows": [self.row(None), old]}))
        crash = dict(self.row(), first=False, category="app_crash", conclusion="failure")
        self.assertIn("android / smoke / app_crash ×1 (0 recovered)", render({"rows": [crash]}))

    def test_verified_tool_versions_survive_grouping_without_unrelated_fields(self):
        for versions in [
            dict(maestro="2.14.0", adb="37.0.1", emulator="37.1.11", androidApi="36", imageRevision="7"),
            dict(maestro="2.14.0", xcodebuild="27.2", iosRuntime="26.5"),
        ]:
            report = dict(REPORT, versions=dict(versions, privateValue="12.34"))
            self.assertEqual(self.row(report)["versions"], versions)
        invalid = dict(androidApi="٣٦", adb=1.5, emulator="..", maestro="2.14.0 fixture-sensitive", imageRevision=None)
        self.assertEqual(self.row(dict(REPORT, versions=invalid))["versions"], {})

    def test_duplicate_run_job_invocation_and_workflow_rerun(self):
        result = collect([RUN, RUN], lambda _: [JOB, JOB],
                         lambda *_: dict(REPORT, attempts=[PASS, PASS]))
        self.assertEqual(result["excluded"]["reruns"], 1)
        self.assertEqual(len(result["rows"]), 2)
        self.assertEqual(totals(result["rows"])["first"], 1)
        self.assertEqual(result["rows"][0]["seconds"], 120)
        self.assertEqual(result["rows"][1]["conclusion"], "missing")
        self.assertIn("inconclusive", render(result))

    def test_missing_reports_are_distinct_from_cancellations_and_setup_in_the_table(self):
        missing = self.row(None)
        cancelled = self.row(None, dict(JOB, conclusion="cancelled"))
        text = render({"rows": [missing, cancelled]})
        self.assertIn("first passes unknown", text)
        self.assertIn("| android / smoke | 2 | ? | 1 | ? | ? | 1 | 2 |", text)

    def test_recovered_driver_includes_restart_cost_and_is_not_first_pass(self):
        first = dict(PASS, startedAtUnix=10, category="driver", junit="missing", exitCode=1)
        row = self.row(dict(REPORT, attempts=[dict(PASS, deviceAttempt=2), first]))
        self.assertFalse(row["first"])
        self.assertTrue(row["recovered"])
        self.assertEqual(row["category"], "driver")
        self.assertEqual(row["recoverySeconds"], 120)

    def test_incomplete_histories_cannot_establish_a_recovery_or_a_target_verdict(self):
        first = dict(PASS, category="driver", junit="missing", exitCode=1, startedAtUnix=5)
        for attempts in [
            [dict(first, invocation=2), dict(PASS, invocation=3)],
            [first, dict(PASS, invocation=3)],
            [dict(first, deviceAttempt=2), dict(PASS, deviceAttempt=2, invocation=2)],
            [first, dict(PASS, deviceAttempt=3)],
            [first, dict(PASS, deviceAttempt=2, invocation=2)],
            [dict(first, invocation=None), PASS],
            [first, dict(PASS, deviceAttempt=2, invocation=None)],
        ]:
            with self.subTest(identities=[(a["deviceAttempt"], a["invocation"]) for a in attempts]):
                row = self.row(dict(REPORT, firstPass=False, attempts=attempts))
                self.assertFalse(row["recovered"])
                self.assertFalse(row["first"])
                self.assertIsNone(row["recoverySeconds"])
                self.assertEqual(row["evidence"], "incomplete")
                self.assertEqual(len(row["attempts"]), 2)
                self.assertEqual(totals([row])["final"], 1)
                self.assertIn("**inconclusive**", render({"rows": [self.row()] * 99 + [row]}))

    def test_failed_job_with_a_gap_keeps_its_last_symptom_and_missing_evidence(self):
        last = dict(PASS, invocation=2, category="app_crash", exitCode=1, junit="not-passing")
        report = dict(REPORT, jobStatus="failure", category="app_crash", firstPass=False, attempts=[last])
        row = self.row(report, dict(JOB, conclusion="failure"))
        self.assertEqual(row["evidence"], "incomplete")
        self.assertEqual(row["category"], "app_crash")
        self.assertEqual(totals([row])["missing"], 1)

    def test_setup_only_device_and_ordered_shell_retries_form_a_complete_history(self):
        setup = dict(deviceAttempt=1, invocation=None, category="boot")
        retry = dict(PASS, deviceAttempt=2, category="driver", exitCode=1, junit="missing")
        passed = dict(PASS, deviceAttempt=2, invocation=2)
        row = self.row(dict(REPORT, firstPass=False, attempts=[passed, setup, retry, retry]))
        self.assertTrue(row["recovered"])
        self.assertEqual(row["evidence"], "recorded")
        self.assertEqual(row["category"], "boot")
        self.assertIsNone(row["recoverySeconds"])
        self.assertEqual(len(row["attempts"]), 3)

    def test_missing_mismatched_conflicting_and_invalid_reports_never_pass(self):
        for report in [None, dict(REPORT, sha="stale"), dict(REPORT, runAttempt=2),
                       dict(REPORT, attempts=[PASS, dict(PASS, exitCode=1)]),
                       dict(REPORT, attempts=[dict(PASS, passingCases=0)]),
                       dict(REPORT, attempts=[dict(PASS, exitCode=False)]),
                       dict(REPORT, schemaVersion=True),
                       dict(REPORT, attempts=[dict(PASS, invocation=2)])]:
            self.assertFalse(self.row(report)["first"])
            self.assertNotEqual(self.row(report)["evidence"], "recorded")

    def test_cancelled_or_failed_job_overrides_passing_artifact(self):
        for outcome in ("cancelled", "failure"):
            row = self.row(REPORT, dict(JOB, conclusion=outcome))
            self.assertFalse(row["first"])
            self.assertEqual(totals([row])["final"], 0)
        self.assertEqual(self.row(None, dict(JOB, conclusion="cancelled"))["category"], "cancelled")

    def test_controls_and_manual_evidence_are_separate(self):
        for flag in ("trial", "forcedFailure"):
            self.assertIsNone(self.row({**REPORT, flag: True}))
        runs = [dict(RUN, event="workflow_dispatch"), dict(RUN, id=6, display_title="Android navigation stress")]
        self.assertFalse(collect(runs, lambda _: [JOB], lambda *_: REPORT)["rows"])

    def test_ios_install_signatures_from_producer_survive_the_rolling_audit(self):
        env = dict(GITHUB_JOB="mobile-ios-smoke", GITHUB_RUN_ID="5", GITHUB_RUN_ATTEMPT="1",
                   GITHUB_SHA="abc", GITHUB_EVENT_NAME="schedule", QZ_STATUS="failure",
                   QZ_FAILED_STEP="ios-smoke")
        job = dict(JOB, name="Mobile iOS device smoke", conclusion="failure")
        rows = []
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder) / "maestro-results"
            root.mkdir()
            for phase, code in [("ios-install", 124), ("ios-app-container", 124),
                                ("ios-app-container", 7), ("ios-app-container", 124)]:
                marker = dict(phase=phase, exitCode=code, message="private text")
                (root / "ios-install-failure").write_text(json.dumps(marker))
                report = summarize(root, env)
                row = summarize_job(RUN, job, "ios", "smoke", report)
                self.assertEqual(row["attempts"], [dict(deviceAttempt=1, category="install",
                                                        failedPhase=phase, phaseExitCode=code)])
                rows.append(row)
        text = render({"rows": rows})
        self.assertIn("ios / smoke / install / ios-install (exit 124) ×1", text)
        self.assertIn("ios / smoke / install / ios-app-container (exit 124) ×2", text)
        self.assertIn("ios / smoke / install / ios-app-container (exit 7) ×1", text)
        self.assertEqual(totals(rows)["setup"], 4)

    def test_untrusted_or_absent_phase_cannot_change_incident_identity(self):
        for platform, phase, code in [
            ("ios", None, None), ("ios", "private text", 124), ("ios", "ios-install", True),
            ("ios", "ios-install", "124"), ("ios", "ios-install", 0), ("android", "ios-install", 124),
        ]:
            attempt = dict(deviceAttempt=1, category="install", failedPhase=phase, phaseExitCode=code)
            report = dict(REPORT, job=f"mobile-{platform}-smoke", platform=platform, attempts=[attempt],
                          jobStatus="failure", category="install", firstPass=False)
            row = summarize_job(RUN, dict(JOB, conclusion="failure"), platform, "smoke", report)
            self.assertEqual(row["attempts"], [dict(deviceAttempt=1, category="install")])
            self.assertIn(f"{platform} / smoke / install ×1", render({"rows": [row]}))

    def test_scheduled_window_includes_setup_failures_and_deduplicates_review_queue(self):
        setup = dict(REPORT, category="fixture", jobStatus="failure",
                     attempts=[dict(deviceAttempt=1, invocation=None, category="fixture")])
        failure = self.row(setup, dict(JOB, conclusion="failure"))
        rows = [self.row()] * 98 + [failure] * 2
        self.assertEqual(totals(rows)["setup"], 2)
        self.assertIn("**met**", render({"rows": rows}))
        self.assertIn("fixture ×2", render({"rows": rows}))
        self.assertIn("**below target**", render({"rows": rows[1:] + [failure]}))
        self.assertIn("**inconclusive**", render({"rows": rows[1:] + [self.row(None)]}))


if __name__ == "__main__":
    unittest.main()
