# Self-Hosted Runners For Playwright E2E Tests

The `e2e-test` job in `.github/workflows/ci.yml` runs the Playwright smoke suite (`tests/QueenZone.Web.E2E`) on whichever online, idle self-hosted runner has the `e2e` label. The repository currently has Windows and macOS runners, and GitHub assigns the job to the first matching runner that accepts it. Self-hosted runner minutes are not billed, so this keeps the browser-level e2e suite out of the GitHub Actions minutes quota.

The job is a required pull-request merge gate. If both runners are offline, the job remains queued and the pull request cannot merge. It is not a deploy gate: `.github/workflows/deploy.yml` does not rerun e2e after merge.

## Scheduled browser journeys

The **Website browser matrix** workflow runs on main at 11:35 UTC each Tuesday and Friday and supports manual dispatch on main. Firefox and WebKit run sequentially on a self-hosted macOS runner. The Chromium PR gate and the nightly SQL Express runs keep their own schedules and selections.

With the normal build prerequisites and ImageSharp license loaded, run one engine locally on macOS or Windows.

```powershell
pwsh -File ./scripts/Run-E2E.ps1 -Mode Deterministic -MatrixBrowser webkit -BaseUrl http://127.0.0.1:5297
```

Choose `firefox`, `webkit` or `chromium`. The script installs the selected Playwright engine and starts a fresh local Testing host with sample data. It rejects external hosts, attached apps and extra filters. No SQL connection is needed. The selection covers archive navigation, search, phone navigation, posting, poll voting, profile editing and gallery keyboard navigation. WebKit emulates touch and a mobile viewport for the menu. Firefox uses a narrow viewport with pointer input because Playwright does not support Firefox mobile emulation. These checks do not exercise physical devices or the installed Safari app.

Check the job summary for engine, platform, duration and case and fixture counts. An engine mismatch, missing method, empty selection, skip or failed case fails the job. Only sanitized outcomes under `test-results/browser-matrix/<engine>/safe/results.json` are uploaded for seven days. Keep raw TRX, traces and screenshots on the runner. Reproduce failures locally with the same engine.

## One-Time Windows Setup

1. In GitHub, go to the repository's **Settings > Actions > Runners > New self-hosted runner**, choose **Windows**, and copy the generated token/URL (it is single-use and short-lived; re-generate if it expires before you finish).
2. On this machine, open PowerShell and create a runner folder outside the repo, for example:

   ```powershell
   mkdir C:\actions-runner
   cd C:\actions-runner
   ```

3. Download and extract the runner package (use the exact command GitHub shows you on the "New self-hosted runner" page — the version number changes over time):

   ```powershell
   Invoke-WebRequest -Uri https://github.com/actions/runner/releases/download/v2.XXX.X/actions-runner-win-x64-2.XXX.X.zip -OutFile actions-runner.zip
   Expand-Archive -Path actions-runner.zip -DestinationPath .
   ```

4. Configure the runner against this repo, using the token from step 1:

   ```powershell
   .\config.cmd --url https://github.com/RichardOrchardOrganisation/QueenZone.Modern --token <TOKEN_FROM_GITHUB>
   ```

   - Accept the default runner group.
   - Give it a recognizable name, e.g. `richard-win11-desktop`.
   - Add the custom `e2e` label. The workflow targets `[self-hosted, e2e]`; the built-in `Windows` label alone will not pick up this job.

5. Install it as a Windows service so it keeps listening for jobs without a logged-in session:

   ```powershell
   .\svc.cmd install
   .\svc.cmd start
   ```

   Run `.\svc.cmd status` any time to check it's listening. Use `.\svc.cmd stop` to pause it (e.g. if you want this machine's CPU/network back for other work) and `.\svc.cmd uninstall` to remove the service entirely.

## One-Time macOS Setup

1. In GitHub, go to the repository's **Settings > Actions > Runners > New self-hosted runner**, choose **macOS**, and follow the displayed download and extraction commands. The package version and registration token change over time.
2. From the extracted runner directory, configure the runner and add the required label:

   ```bash
   ./config.sh --url https://github.com/RichardOrchardOrganisation/QueenZone.Modern --token <TOKEN_FROM_GITHUB> --labels e2e
   ```

3. Install and start the runner service so it remains available without an interactive shell:

   ```bash
   ./svc.sh install
   ./svc.sh start
   ```

   Use `./svc.sh status`, `./svc.sh stop`, and `./svc.sh uninstall` to inspect or manage it.

### macOS runner label matrix

Keep the three Mac workloads distinct:

| Label | Workload | Availability behavior |
| --- | --- | --- |
| `e2e` | Playwright browser suite | Can run on the Windows or Mac runner; queues if both are unavailable |
| `ios-signing` | Signed TestFlight archive | Mac-only; Apple credentials remain isolated to the release workflow |
| `ios-build` | Unsigned PR Simulator compile and device-smoke iOS jobs | Uses the Mac when online and idle, otherwise hosted `macos-26`. Each iOS suite probes separately. Android smoke waits for requested iOS suites. Dual-platform release reserves the Mac for Android. |

Add `ios-build` to the Apple Silicon runner in **Settings > Actions >
Runners**. If separate runner processes are used for label isolation, serialize
them at the machine level: the M2 Mini has 16 GB RAM and should run only one
Xcode job at a time. Two processes with different labels do not prevent two
simultaneous jobs by themselves.

The iOS status probe needs the Bitwarden-mapped `IOS_RUNNER_ADMIN_TOKEN`
described in `docs/bitwarden-secrets.md`. It lists both repository and
organization runners and logs why each candidate was rejected. If the token
or API is unavailable, it deliberately chooses hosted macOS instead of
leaving the PR queued.

For unsigned PR and merge-group builds, an online, compatible but busy Mac
gets up to 11 fresh checks one minute apart (#2764). In the observed collision
another group compiled until 05:59 UTC and browser jobs ran until 06:02 UTC.
The first probe was at 05:51:50 UTC. The selector has a 12-minute wall limit
including API requests. Expiry falls back to hosted macOS. The selection is
a snapshot. Manual and scheduled runs do not poll. A runner
allocation failure still fails the check. Inspect the original job before any
requeue. Weekly Gardener warnings also cover unassigned iOS smoke and journey
jobs in failed scheduled or manual device workflows on main. For a cancelled
device workflow, both hosted acquisition and capacity annotations are required.

## Machine Prerequisites

The runner executes the same steps as the workflow locally, so this machine needs:

- **.NET 11 SDK** (`dotnet --version` should report `11.0.x`) available on the runner service's `PATH`.
- **PowerShell 7 on macOS** (`pwsh`; for example, `brew install --cask powershell`) so the workflow can invoke Playwright's generated installer script.
- **Playwright browser binaries** — the workflow installs Chromium itself on each run. No manual browser install is needed, but the first run after a Playwright package bump downloads it again.
- **Outbound internet access** to `github.com`, `actions.githubusercontent.com`, and `cdn.playwright.dev` (for the runner itself and for browser downloads).
- **Port 5099 free** — the e2e job binds the published app to `http://127.0.0.1:5099`. If something else is using that port, the "Wait for app to be ready" step will time out.

## Security Notes

A self-hosted runner executes code from pull requests on the machine. Because this repository currently only has trusted agent-prefixed branches and no public external contributors, the `pull_request` trigger is acceptable. Before accepting untrusted contributions, redesign the e2e trigger and approval boundary so unreviewed fork code cannot execute on either self-hosted runner.

## Running It Manually

The workflow also accepts `workflow_dispatch`, so you can trigger `e2e-test` (along with the rest of CI) on demand from the **Actions** tab, useful for checking that at least one matching runner is online after machine restarts or service updates.

### Local run

Use `scripts/Run-E2E.ps1` (same path CI uses). It restores/builds, installs Chromium via the generated `playwright.ps1`, publishes the app, starts it, runs the suite, and stops the process — including stray-process cleanup so a failed run does not leave `QueenZone.Web` locking files.

```powershell
# Same as the CI merge gate (in-memory Testing host, Deterministic category):
powershell -File ./scripts/Run-E2E.ps1 -Mode Deterministic

# Nightly real-data suite against the SQL Express mirror (requires the connection string).
# Applies pending EF migrations to Express before start.
$env:ConnectionStrings__QueenZoneLegacy = "Server=localhost\SQLEXPRESS;Database=queenzone_legacy_sync;Integrated Security=True;TrustServerCertificate=True"
powershell -File ./scripts/Run-E2E.ps1 -Mode RealData

# Read-only sweep against a deployed site (refuses localhost):
powershell -File ./scripts/Run-E2E.ps1 -Mode LiveSite -BaseUrl https://www.queenzone.org

# Deployed DEV journey tip gate (never starts a local app; exact https://dev.queenzone.org):
$env:DEV_AUTH_E2E_PASSWORD = "<synthetic member password>"
powershell -File ./scripts/Run-E2E.ps1 -Mode DevJourney
```

On macOS, invoke with `pwsh` instead of `powershell`. Pass `-SkipAppStart` to attach to an app you already started at `-BaseUrl`.

Failed tests write screenshots (`.png`) and Playwright traces (`.zip`) under `test-results/e2e/`. Open a trace with:

```powershell
npx playwright show-trace test-results/e2e\<name>.zip
```

### Nightly real-data run budget

The `ui-e2e-realdata` job in `nightly-legacy-checks.yml` has a 45-minute timeout on both runners — the Windows box (an i3, the weaker of the two) and the Mac Mini (M2). If a run hits that timeout:

1. Check whether the SQL Express mirror sync (`sync-legacy-db`) actually completed before the UI job started — a stale or partially-synced mirror can make queries and page loads slower than usual, not just fail outright.
2. Check for a stray `QueenZone.Web` process left over from a previous run holding port 5099 or files locked, forcing `Run-E2E.ps1`'s cleanup/retry path to spend time it wouldn't otherwise need — see the `EPERM` entry below.
3. Compare the two OS shards: if only the Windows (i3) shard is slow, it's likely just weaker hardware, not a regression — the Mac timing out too is the stronger signal something changed (a new slow test, a mirror-side data growth, or a network issue reaching the mirror over the LAN).
4. If the budget is consistently too tight as the suite grows, raise `timeout-minutes` on the `ui-e2e-realdata` job rather than trimming test coverage to fit.

### Reproducing a nightly failure locally from a downloaded trace

The `ui-e2e-realdata` job uploads `test-results/e2e/`, `e2e-app.log`, and `e2e-app.err.log` as a build artifact (`e2e-realdata-<os>-<run-id>`, 1-day retention) whenever it fails. To investigate on this machine:

1. Download the artifact from the failed run's **Actions** page (or `gh run download <run-id> -n e2e-realdata-<os>-<run-id>`).
2. Open the relevant `.zip` trace with `npx playwright show-trace <path>.zip` — this replays the DOM, network, and console state at the point of failure without needing the mirror or a running app.
3. Read `e2e-app.log` / `e2e-app.err.log` from the artifact for server-side errors (stack traces, SQL exceptions) that happened around the same timestamp as the test failure.
4. To re-run the same test against a fresh local mirror instead of just replaying the trace, sync a mirror copy (`scripts/Sync-LegacyDbToSqlExpress.ps1`, or reuse an existing one) and run `Run-E2E.ps1 -Mode RealData -CategoryFilter "<TestClassName>"` to scope the run to the failing fixture. Mirror data drifts daily, so a failure that reproduces against a same-day sync is a code issue; one that only reproduced against the original (now-stale) nightly mirror may just be transient real-data shape drift.

Locator-only RealData fixes are not covered by the PR-gate Deterministic suite (in-memory Testing has no compose recipient, so the Message textarea never sits next to the masthead **Messages** icon). After merging such a change, dispatch **Nightly legacy DB checks** with `skip_sync=true` and `category_filter` set to the fixture name instead of waiting for the 03:00 UTC schedule. Playwright accessible-name matching is substring-based unless `Exact = true` — see `docs/architecture/testing-policy.md` ("Selector conventions").

## Troubleshooting

- **Job stuck in "Waiting for a runner to pick up this job"**: neither matching runner is available. Confirm each runner is online in **Settings > Actions > Runners**, has the `e2e` label, and has its service running (`.\svc.cmd status` on Windows or `./svc.sh status` on macOS).
- **Job fails immediately with a missing SDK/tool error**: re-check the prerequisites above; the self-hosted runner uses whatever is already on `PATH` on this machine, unlike GitHub-hosted runners which come preconfigured.
- **Stale Chromium after a Playwright version bump**: remove the runner account's Playwright browser cache and let the next run re-download it (`%USERPROFILE%\AppData\Local\ms-playwright` on Windows; `~/Library/Caches/ms-playwright` on macOS).
- **Checkout fails with `EPERM: operation not permitted, unlink ... QueenZone.Web.exe`**: a previous run failed to terminate the real `QueenZone.Web.exe` process (the child-process PID lookup during app start can occasionally miss it), leaving it orphaned and holding its own exe file locked. `scripts/Run-E2E.ps1` kills leftover `QueenZone.Web` processes by image name both before start and after stop, and the `e2e-test` job still sweeps before checkout, so this should self-heal on the next run. If it still happens, the orphaned process may be running with higher privileges than the runner's own session (this has happened when a run was started or affected by an elevated/admin process) — open an elevated PowerShell on this machine and run `Stop-Process -Name QueenZone.Web -Force`, then re-run the job.

## Manual mobile proof admission

Mobile device runs share the Mac with scheduled health checks. To prevent a
cross-branch proof backlog (#2431), `mobile-device-smoke.yml` admits one active
manual workflow and one pending manual workflow across branches, platforms and
suites. New requests replace the older pending request; they do not cancel the
active run. Dispatch proofs sequentially and check cancelled pending requests
before assuming evidence will arrive.

Scheduled mobile runs have separate concurrency groups. This bounds manual
contention; it does not promise runner priority or eliminate waiting for an
active job. Nightly DB checks and the live-site sweep remain separate,
non-required health checks.

The self-hosted Android smoke wrapper bounds each ADB probe to 10 seconds
(plus timeout termination grace) and emulator boot to four minutes plus the
last bounded probe and cleanup. A hung probe writes `android-boot-failure`
before returning failure, so existing infrastructure classification applies.
The shared timeout helper supports both coreutils and the macOS Bash fallback.
