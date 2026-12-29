# Scheduled device reliability

The Mobile first-attempt report reads Actions with read-only permissions each
weekday at 22:35 UTC and on manual dispatch. It writes an Actions summary and
a 45-day JSON artifact. To reproduce locally with authenticated GitHub CLI,
set GITHUB_REPOSITORY to the owner/repository and run
`python3 -B scripts/mobile_reliability.py /tmp/qz-reliability`.

The newest 100 scheduled device jobs on the original workflow attempt form
the window. Manual proofs, defects, Saturday stress and workflow reruns are
outside it. Each scheduled suite expects Android and iOS. If the entire run
is cancelled before allocation, both are retained with unknown suite.
A job report cannot count a schedule GitHub never created. The hourly Gardener
compares scheduled main runs to weekday smoke (04:00 UTC), weekday journeys
(16:00 UTC) and Saturday stress (08:00 UTC). Distinct run titles identify the
suite even before jobs start. It checks deadlines from the last 24 hours,
allowing eight hours for dispatch given observed delays up to 7h31m (#2766).
A late run clears the warning on the next inspection. Failed and cancelled
runs count as created. Manual runs cannot satisfy a slot. Check the Actions
queue before considering a replacement. Gardener never dispatches one.
Issue filing uses the existing telemetry opt-in and deduplication rules.
If GitHub also delays Gardener, detection waits for its next execution.

- First pass requires the matching run, SHA, job, suite, platform and attempt,
  successful Actions status, exactly device 1 invocation 1 and passing JUnit.
- Check device attempts from 1 and restart invocation numbering at 1 on
  each device. A device that fails before Maestro can have a single setup
  record without an invocation. A gap or a mix of setup-only and numbered
  records on one device leaves the history incomplete. Keep the available
  attempts, but count no verified recovery or recovery cost for that job.
- Final success is the original job conclusion, including internal recovery.
  Missing or mismatched evidence contributes no first pass. A question mark
  means the entire group lacks attempt reports. Never convert it to zero
  failures. Require 100 jobs with complete evidence for a target decision.
- A crash marker takes precedence over a selector miss. When no explicit
  marker identifies the failure, the first recognized error in the current
  invocation's console supplies the symptom. A late disconnect cannot erase
  an earlier failed assertion. A timeout after flow output does not establish
  an XCTest startup failure. Inspect retained evidence to determine the cause.
- Recovery cost measures the interval from the first invocation start to
  the successful invocation start. An earlier setup failure with no timestamp
  has unknown cost. The job duration includes build time.
- The sanitized job report from PR #2695 supplies the attempts and versions.
  Android groups use the platform-tools release reported by adb, emulator,
  API level and image revision when available. iOS groups use the selected
  simulator runtime and Xcode release. Both include Maestro when detected.
  Unavailable versions are omitted. Never fill missing versions from expected pins.
  Its rollout is a prerequisite for first-pass measurement. Older green
  jobs cannot retrospectively prove first-attempt success.

For [#2789](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/2789),
each Actions iOS smoke or journey invocation can include an optional
`iosPushSample` in its attempt JSON and the scheduled report. After Maestro
finishes and its duration is fixed, verify the booted simulator by job name
and UDID (3 seconds). Stream the last five minutes of `apsd` logs through a
counter (10 seconds plus 1 second for exit). Only the message count and the
number containing `Could not get certificate from simulator` are returned.
An empty or failed query leaves the sample absent. Zero certificate errors
requires at least one message. Counts never change a verdict or trigger
recovery. Compare passing and failing jobs on the same runner image, Xcode,
runtime and Maestro version. Windows can overlap and include boot activity.
These counts measure log volume. Use driver timing for readiness.

The report shows the fraction with complete evidence and the first passes
within that subset. Neither changes the 100-job target. A successful device
job with a recovery or missing first-pass proof emits a workflow warning.
The weekday report looks at the ten newest distinct scheduled runs per
platform and suite. Two recorded occurrences of a symptom, one crash, or
an evidence gap after reporting began trigger a warning with job links in
the summary. Older pre-rollout gaps remain visible in the full window.
Manual reversals and deliberate failures do not enter this sample.

The mobile maintainer reviews repeated symptoms within seven days of first
observation. Compare job links, runner, SHA and versions. Confirm the same
selector or stack before treating two symptoms as one incident. Link the
existing issue or reopen it on recurrence. Record cause, owner, fix revision,
next review date and a targeted negative control. Keep unrelated traces
separate. Require the targeted control and the next 100 scheduled jobs after
deployment with at least 98 first passes, no unexplained crashes and no
recurrence of the affected signature before closing the reliability work.

## Pre-rollout sample on 25 December 2026

The 50 scheduled runs from [19 November](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/actions/runs/44524399980)
through [24 December](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/actions/runs/51667932240)
produced 71 successful jobs, 28 failures and one iOS smoke cancellation.
Android smoke and journeys each passed 20/25. iOS smoke passed 13/25 and
journeys passed 18/25. All 100 lacked the new job report. First-attempt
yield and recovery cost are unknown for this sample.
