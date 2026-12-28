# Android navigation regression check

The mobile maintainer reviews the Saturday 08:00 UTC Android stress run and
checks the same sequence for each [navigation upgrade](mobile-navigation-patch.md).
For an on-demand run use Mobile device smoke, Android, suite stress, at a fixed
branch head. Check the manual queue first. GitHub can replace an older pending
proof with a new dispatch. The stress job has a 45-minute ceiling including
the Release build. It uses a fresh API 36.1 r4 ARM64 AVD and the local Testing fixture.
The weekday suites and required PR checks are unchanged.

The flow switches Home to Archive and back 12 times, runs the full crossword
play and check journey, reopens the puzzle from its list, then returns Home
and opens the same link five times. No stress retry is allowed. The artifact
android-navigation-stress contains navigation-stress.json, the device
fingerprint, JUnit, Maestro diagnostics, streaming logcat, the crash buffer
and any accessible app tombstone. Retention is 14 days. A setup failure
before Maestro will have incomplete files and must be recorded separately.

The shared Android job records this suite as `stress` for both scheduled
and manual runs. Its 45-day device report retains the JUnit result and
the native verdict separately. A first pass requires both from the same
workflow run, attempt, job and revision. A missing or stale native verdict
cannot establish a pass. Check the shorter-lived native archive for the
original trace. Stress runs remain outside the weekday reliability window.

Record the SHA, run, fingerprint, elapsed time and warning count on #2689.
The count is log lines at warning level matching removeViewAt, parentView
or SurfaceMountingManager across this isolated emulator. It is a diagnostic,
not a confirmed crash count. A process that is missing without a package
crash trace is inconclusive. A clean JUnit does not overrule native evidence.
Check the native trace before assigning a root cause.

- Link Fabric frames to #2673 and re-evaluate the TabBarIcon workaround.
- Track Hermes frames separately with #2140 and #2406.
- Separate transport loss from app assertion misses. Retain the original
  failure and open a linked follow-up for any new signature.
- Compare identical inputs on patched and candidate builds before removing
  the workaround. A few clean observations remain inconclusive. Keep stress
  and negative controls out of the ordinary scheduled reliability measure.
