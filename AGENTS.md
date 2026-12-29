# Agent Guide

This repository is the modern QueenZone rebuild. The project is archive-first: it should fully expose valuable legacy public content while keeping visitor-facing archive pages read-only. News is the first live editorial slice, so the architecture should also support newly approved news articles.

## When a check fails

Every agent must follow [failure triage](docs/architecture/testing-policy.md#failure-triage) on local, PR, merge queue, scheduled and device failures, including failures that recover. Keep this visible in the PR and handoff.

1. Before rerunning or editing, preserve the first failing command or run, SHA, environment, failing step and sanitised evidence. Inspect the logs and artifacts. For Maestro, compare the selector with the screenshot and hierarchy.
2. Classify the cause or mark it unknown. Fix the cause and show the original defect fails the regression test. Never retry assertions or crashes, skip checks, relax assertions or raise timeouts to get green. Only documented, bounded infrastructure recovery is automatic. For Maestro, Scripts tests compare existing waits and recovery counts with the event base. Keep the original limit, isolate the scenario and fix readiness or the underlying failure (#2786).
3. Report first result, diagnosis, fix or matching issue, and verification separately from retries. Track recurring or unresolved failures even when unrelated to your diff. A later pass alone cannot close them. If credentials or access block verification, name the missing capability and who can unblock it without exposing secrets.

## Source Of Truth

- `README.md` gives the project overview and local development commands.
- `docs/architecture/testing-policy.md` defines the required testing layers (including CI Web.Tests mixed sharding).
- `docs/architecture/development-standards.md` records how QueenZone consumes the shared [development-standards](https://github.com/RichardOrchardOrganisation/development-standards) kit: the pinned version (`development-standards.lock.json`), which managed files are adopted, kept local, or deliberately absent, and how to update. `development-standards.json` is the single source for the C# coverage floors, the mobile floors file, and the UI paths the PR verification check treats as UI. The shared rules are the managed section at the end of this file.
- `docs/decisions/` contains accepted architectural decisions ([index](docs/decisions/README.md)).
- `docs/decisions/0006-hybrid-ef-core-admin-writes.md` is the Dapper vs EF access matrix and contributor rules for SQL in `QueenZone.Data`.
- `docs/architecture/blob-storage-ugc.md` is the UGC blob upload foundation (`QueenZone.Storage` / `IBlobUploadService`).
- `docs/architecture/opentofu-inventory.md` is the live Azure/Cloudflare ownership inventory for OpenTofu adoption (`infra/import/` holds sanitised IDs).
- `docs/architecture/opentofu-contributor-runbook.md` is the OpenTofu operating contract, including `prevent_destroy` on SQL, Storage, and other irreplaceable resources. OpenTofu does not manage blob objects or SQL rows, and it will not automatically refuse to destroy a data store unless that lifecycle flag is set.
- `docs/architecture/github-environments.md` is the GitHub Environment map (purpose, secrets/vars, protection, workflows). Production Actions use `prod-release-gated`, `prod-deploy-gated`, `prod-google-play`, and `prod-data-read` — not ungated `prod-release` / `prod-deploy` or legacy `dev` / `deploy`.
- `docs/architecture/codeql.md` is the default CodeQL scan contract: Expo Android modules are path-ignored and `java-kotlin` is skipped because no first-party Java/Kotlin remains (#1418 Option A). Do not add an Android SDK CodeQL build.
- `docs/decisions/0007-rich-text-editor-quill.md` is the shared Quill rich-text editor decision (partial + `/api/uploads/editor-image`).
- `docs/architecture/json-api-v1.md` is the versioned `/api/v1` JSON API contract (pagination, Problem Details, OpenAPI).
- `docs/decisions/0019-api-versioning-convention.md` is the mobile/store-lag operational convention (breaking → `/api/v2` alongside v1; keep v1 while installed store builds depend on it). Complements [ADR 0010](docs/decisions/0010-versioned-json-api-conventions.md).
- `docs/decisions/0009-react-native-for-mobile-app.md` and `docs/decisions/0011-mobile-project-location-and-build-tooling.md` are the mobile client tech and project-location decisions. `docs/decisions/0012-react-navigation-app-shell.md` is the React Navigation shell and public vs member tab boundary. `docs/decisions/0018-mobile-server-state-strategy.md` is the mobile server-state decision (bespoke hooks, not React Query).
- `docs/mobile-development-environment.md` is the shared Windows/macOS native toolchain (Node 24, JDK 17, Android SDK 36).
- `docs/backlog/migration-backlog.md` tracks migration work.
- `docs/backlog/book-content-extraction-approach.md` is the standard approach for pulling new quote/event/trivia candidates out of book PDFs for `queen_quotes.csv` / `queen_history_events.csv` — use `pdftotext`, not vision-based PDF reading.
- `docs/sql/data-api-builder-mcp.md` explains the local SQL MCP setup for read-only legacy database investigation.
- `docs/agent-bitwarden-secrets.md` is the multi-machine Bitwarden Secrets Manager (`bws`) setup for local agents (Windows vs macOS).
- `.cursor/agents/` and `.cursor/skills/orchestrate-epic/` are the **Cursor-only** issue-queue overlay (planner / implementer / verifier / reviewer). Pin `/orchestrate-epic` as a Custom Mode in Cursor. Grok and other non-Cursor agents do not use that loop — they stay a single agent in the current chat (see [Grok and other non-Cursor agents](#grok-and-other-non-cursor-agents)). The portable protocol is the **issue-queue** Cursor plugin (`~/.cursor/plugins/local/issue-queue`, skill `/orchestrate-issues`). This repo keeps copies so a clone works without the plugin.
- `docs/feature-map/` is the maintained mobile + web feature map (entry points, sources, test IDs, Maestro flows, E2E specs). Both verify skills read it. `node scripts/check-feature-map.mjs` (also `npm run preflight` in `src/QueenZone.Mobile`) fails CI when a screen or public/member page is unmapped.
- `docs/architecture/workaround-audit.md` lists every known workaround, suppression, and version pin with a keep / remove decision. `config/suppression-baseline.json` is its CI ratchet (see [Workarounds and suppressions](#workarounds-and-suppressions)).
- `docs/architecture/mutation-rate-limiting.md` is the mutation abuse-control contract (named policies, read-only classifications, and the endpoint inventory guard).

Keep durable workflow guidance in this file and keep user-facing setup guidance in `README.md`.

## UI Architecture

`QueenZone.Web` uses ASP.NET Core Razor Pages for server-rendered pages. Public archive pages, news pages, and admin editorial screens should live under `src/QueenZone.Web/Pages` as `.cshtml` files with page models.

Do not build visitor-facing or admin pages by streaming inline HTML from minimal route handlers. Minimal endpoints are appropriate for small non-page responses such as `/health` or the versioned JSON API under `/api/v1` (`src/QueenZone.Web/Api/`). Existing narrow endpoints in `src/QueenZone.Web/Endpoints/` (RSS, uploads, streaming) stay outside that contract. See `docs/architecture/json-api-v1.md`.

The React Native client lives at `src/QueenZone.Mobile/` as an Expo development-build project (TypeScript, `expo-dev-client`, Continuous Native Generation). Keep it out of `QueenZone.sln`. Expo Go is not a supported runtime. Native `ios/` and `android/` output is generated at build time and is not committed. Navigation is React Navigation (bottom tabs + native stacks per tab); signed-out vs signed-in surfaces follow ADR 0012. See `src/QueenZone.Mobile/README.md`.

Mobile server state uses the in-repo hooks, not a query library: `useHomeSection` for home sections, `useDetailQuery` for a single resource, `usePagedContent` for paginated and infinite lists, all fetching through `src/cache/fetchCached.ts` with a key from `src/cache/keys.ts` (same `cacheKey` shares one in-flight promise). Cross-screen invalidation uses `src/cache/externalStore.ts` (prefix subscribe/invalidate via `useSyncExternalStore`). Do not add `@tanstack/react-query` or another server-state library, and do not add a new bespoke pub/sub module for cache invalidation — see ADR 0018 for the decision and its revisit trigger.

`design/tokens/*.css` (colors, typography, spacing/shadows/motion) is the **canonical** source for design-token CSS custom properties, documented in `design/README.md`. `src/QueenZone.Web/wwwroot/design-system/tokens/` and every `design/design_handoff_*/tokens/` folder are generated copies — never hand-edit them. After changing anything under `design/tokens/`, run `pwsh ./scripts/Sync-DesignTokens.ps1` to propagate the change, or CI's "Design token sync check" (`pwsh ./scripts/Sync-DesignTokens.ps1 -Check`) will fail the PR. `site.css` itself (`src/QueenZone.Web/wwwroot/css/site.css`) consumes these tokens via `var(--...)` and is edited directly as normal.

Web frontend work (HTML, CSS, and client-side JavaScript under `src/QueenZone.Web`) should follow [Modern Web Guidance](https://developer.chrome.com/docs/modern-web-guidance). The skill is installed at `.agents/skills/modern-web-guidance` so Codex and Cursor pick it up. This does not apply to `src/QueenZone.Mobile`.

### Browser support (QueenZone.Web)

This repository has no `browserslist` file and no previously documented Baseline level. QueenZone.Web ships untranspiled CSS and JavaScript from `wwwroot`. The required Playwright merge-gate suite (`scripts/Run-E2E.ps1`) installs and runs Chromium only.

**Proposed target (see #2481):** Baseline Widely available, which is also the Modern Web Guidance default. Features that have been interoperable in the major browser engines for at least 30 months may be used without compatibility fallbacks. Newly available or limited-availability features need the fallbacks in the relevant guide. The CLI reads this from `.mwgrc`.

## Branch And Pull Request Policy

Do not push feature work directly to `main`.

Use a branch named after the agent doing the work, not a single shared prefix. The agent slug must match whoever is performing the task so parallel work from different tools stays distinguishable.

Branch format:

```text
{agent}/{task}
```

- `{agent}`: lowercase slug for the active agent or assistant (for example `grok`, `claude`, `codex`, `composer`).
- `{task}`: short kebab-case description of the work (for example `news-pagination`, `seo-foundation`).

Examples:

| Agent / tool    | Prefix      | Example branch                | Auto label     |
| --------------- | ----------- | ----------------------------- | -------------- |
| Grok            | `grok/`     | `grok/news-pagination`        | `agent:grok`   |
| Claude Code     | `claude/`   | `claude/seo-foundation`       | `agent:claude` |
| Codex           | `codex/`    | `codex/legacy-news-dedup`       | `agent:codex`  |
| Cursor Composer | `composer/` | `composer/health-smoke-tests` | `agent:composer` |
| Cursor Agent    | `cursor/`   | `cursor/news-pagination`      | `agent:cursor` |
| New tool        | `{name}/`   | `my-tool/forum-archive-review`| `agent:{name}` |

GitHub Actions applies the matching `agent:*` label from the branch prefix via `.github/workflows/agent-pr-label.yml`.

Use the prefix for the agent you are, not a default from an earlier session or another tool. Different agents working on the same area should use different branch names, such as `grok/news-pagination` and `claude/news-pagination`, rather than reusing one shared branch.

### Open a pull request when a task is finished

When an agent finishes a task that changed tracked files, commit the work, push the branch, and open a pull request against `main` — don't leave finished work sitting uncommitted or unpublished for the user to package up. This applies once the change is actually complete and verified (default verification passed, or a clear note on what was skipped and why); it does not mean opening a PR mid-task or for exploratory/throwaway work the user didn't ask to keep.

Exceptions: skip auto-opening a PR when the user says they'll commit or push themselves, when work is explicitly a draft/spike not meant for review, or when repo/session instructions say not to. If a git identity, push access, or `gh` auth isn't available, say so instead of silently skipping.

### Check `main` before opening a pull request

The default branch is **`main`** (not `master`). Fetch it before opening a PR so coverage and conflict checks use the current base:

```powershell
git fetch origin main
```

If there is a conflict, stale changed-line coverage result, or another concrete reason to update the branch, merge `origin/main` (or rebase when the stack workflow calls for it), resolve conflicts, and rerun relevant verification. A moving `main` alone does not require an update: the merge queue tests the candidate against the latest base. Updating a queued branch removes it from the queue and starts its checks again.

Before merging to `main`, open a pull request and fill in `.github/pull_request_template.md`. The pull request should include:

- Which agent authored the change.
- Summary of the change.
- Tests run.
- Whether real legacy database checks were run.
- Any skipped checks or known follow-up work.
- A `## Verification` section when the PR changes mobile screens/navigation/UI or web Pages/Views/wwwroot: feature-map ids, the `capture-proof` command, platform, result, and uploaded proof links. `Not verified:` discloses a gap but does not satisfy the gate. Cloud agents cannot run the Android emulator; write `NOT RUN` and dispatch `mobile-device-smoke.yml` with `suite: proof`. Opt out only with the `no-ui-verification` label plus `Verification-skip-reason:`. Expo web is not mobile proof.
- An Issue line as plain text (never inside backticks or a code block): Closes #N, Fixes #N, Resolves #N, Part of #N, or Relates to #N. Always include it. N must be an issue, not a pull request.

For multi-session work, use `docs/agent-handoff-cheatsheet.md`.

### Uploaded UI proof is required

The required `e2e-test` check validates uploaded proof for UI PRs and checks it again in the merge queue. See [UI proof contract](docs/architecture/ui-proof.md).

- Declare affected feature-map IDs in `## Verification`. Web CI captures passing browser states and uploads screenshot/test bundles automatically. Native mobile changes need Android and iOS proof from `mobile-device-smoke.yml`, dispatched at the current PR branch with `suite: proof`, the feature ID, and `platform: both`.
- A trusted workflow posts artifact links to the PR and refreshes the evidence check after device runs or description/waiver edits. New commits require new evidence. Expired, failed, skipped, empty, wrong-feature, and old-commit evidence does not count. Local paths, arbitrary URLs, and `Not verified:` do not satisfy the gate.
- If proof cannot be supplied, obtain an explicit maintainer waiver: apply `no-ui-verification` and add a visible, non-empty `Verification-skip-reason:` line. Do not add a waiver merely to make CI green. Waivers do not bypass failing browser tests or other required checks.
- Inspect the uploaded screenshots and record relevant actions and observed results. Passing tests and screenshot capture do not establish visual correctness. Documentation and backend-only changes do not need screenshots.

### Merge queue on `main`

Every merge to `main` goes through GitHub's merge queue with squash. After opening a PR, use `gh pr merge --auto --squash` to enable auto-merge while checks are pending; when checks are ready, `gh pr merge --squash` adds it to the queue. GitHub tests the temporary merge-group commit and merges only after all required checks pass. To withdraw a queued PR, use the PR's **Remove from queue** control in GitHub. A failed or timed-out merge group is removed automatically; inspect its CI run and PR timeline, fix the cause, then enqueue again. Do not bypass the queue or remove required checks to force a merge. On PRs the `coverage` job diffs against the PR event's base SHA, so a `main` that moved after the push should not fail it; only merge groups require `origin/main` as an ancestor. See `docs/architecture/testing-policy.md` for the queue CI contract.

### Linking issues so merge auto-closes them

Every PR description must include at least one **plain-text** line matching Closes #N, Fixes #N, Resolves #N, Part of #N, or Relates to #N (case-insensitive). Always include that line. Never wrap it in backticks or a fenced code block: `check-issue-link` strips those, and GitHub will not auto-close an issue from a code span.

Correct:

Relates to #1863

Wrong: wrapping the same phrase in backticks or a fenced code block.

N must be an existing issue, not a pull request. The check fails if any keyword line (for example Relates to #N) references a PR. To mention a related PR, write it without a link keyword:

Related PR: #1788

The template's Issue section lists those options. Closes / Fixes / Resolves close the issue on merge; Part of and Relates to do not. A prose mention like "Implements #123" or a bare `[#123](...)` link anywhere else does not close the issue. Each N must be an existing issue in this repository, not a pull request. The `check-issue-link` job fails without that line, or if N is not an issue. Dependabot and the `no-issue` label are exempt; the check says which one applied. Editing the description re-runs the check.

## Grok and other non-Cursor agents

Grok, Claude, Codex, Composer, and any agent that is **not** a Cursor chat with `/orchestrate-epic` pinned work as a **single agent in this chat**.

- Do not load `/orchestrate-epic` or `/orchestrate-issues` because the user listed issue numbers (`761, 762 and 763`, `work on #15 #16 #17`).
- Do not spawn the planner / implementer / verifier / reviewer / orchestrator subagent loop. Do not act as a parent coordinator that refuses to implement.
- Implement, test, commit, and open PRs yourself. If given several issues, do them **one at a time** in this same chat (finish or PR one, then the next). Use that agent's branch prefix (`grok/`, `claude/`, `codex/`, …).

## Cursor issue-queue orchestration

This section applies **only** when `/orchestrate-epic` is pinned as a Custom Mode in Cursor (or `/orchestrator` is invoked there). It does not apply to Grok.

Cursor custom subagents are markdown files in `.cursor/agents/` (`planner`, `implementer`, `verifier`, `reviewer`, `orchestrator`). The QueenZone spawn protocol lives in `.cursor/skills/orchestrate-epic/SKILL.md` (overlay: surfaces, tests, `cursor/` branches, no worktrees). Pin that skill as a Custom Mode (`/orchestrate-epic`, then Alt+Enter on Windows or Option+Enter on Mac), or invoke `/orchestrator`. Do not also pin `/orchestrate-issues` in the same QueenZone chat.

The same loop is packaged as the **issue-queue** Cursor plugin for other repos: clone or copy `~/.cursor/plugins/local/issue-queue` onto the machine, reload Cursor, pin `/orchestrate-issues`. Product rules stay in that repo's `AGENTS.md`. Change the loop in the plugin first, then copy it into the QueenZone overlay.

In that Custom Mode, use `/orchestrate-epic` for **one issue** (`work on #757`), an epic's children, or an explicit list (`work on #15 #16 #17`). Skip planner when the queue has a single issue. The parent keeps a scoreboard and loops **one issue at a time** through implementer → verifier → reviewer → (one implementer response if the review requested changes) → PR so child context does not accumulate in the parent chat. Reviewer runs once per issue; do not send the same ticket back for a second review. Do not run sibling implementers in parallel. Share the parent checkout; do not isolate a git worktree per issue (that re-runs `dotnet restore` via `.cursor/worktrees.json` and is the usual cause of a slow queue). Website and `src/QueenZone.Mobile` are both in scope; do not mix those surfaces in one implementer unless the issue requires both. Child branches use `cursor/` unless the prompt names another agent.

Grok 4.6 effort when that Cursor mode is pinned: parent high (xhigh only if the split is messy), planner high, implementer medium, verifier high, reviewer high.

## Correction hierarchy

When correcting an agent, fix the mistake at the lowest-numbered level that is practical:

- `L1` code: make the mistake impossible.
- `L2` static: analyzer, lint, CI script or Sonar rule.
- `L3` rule: `AGENTS.md`, `.cursor/rules` or Bugbot.
- `L4` skill.
- `L5` review: style guide or human review.

#1789 is the worked example: the coverage-gate base-ref problem was fixed in the check itself (`L2`), not by telling agents to remember a different `git` ref.

The second time a rule id is seen, it becomes an `L1`/`L2` check, tracked with the `guardrail` label.

This section is the single source for the hierarchy. Other docs should link here rather than copy it. The `qz-finding` tag format (one hidden HTML comment per finding) is defined in [`.cursor/agents/reviewer.md`](.cursor/agents/reviewer.md). Known rule ids live in [`.github/issue-filer/finding-rules.json`](.github/issue-filer/finding-rules.json).

## Workarounds and suppressions

The codebase is agents' memory, so a workaround copied once becomes the pattern. `docs/architecture/workaround-audit.md` is the inventory; these are the rules.

- Do not add a lint, analyzer, or coverage suppression (`eslint-disable`, `#pragma warning disable`, `NOSONAR`, `@ts-ignore` / `@ts-expect-error`, `[SuppressMessage]`, `[ExcludeFromCodeCoverage]`, `NuGetAuditSuppress`, `istanbul ignore`) to get a change through. Fix the code. If a suppression is truly needed, give the reason and the issue that removes it on the same line: `// eslint-disable-next-line some/rule -- reason (#1234)`.
- C# analyzer severities live in the root `.editorconfig`; `Directory.Build.props` makes every remaining warning a build error, locally and in CI. A severity change there is a policy change with its reason on the line above it, never a way to land one PR. Production code may not call the APIs in `BannedSymbols.txt` (rule RS0030); use the replacement each line names.
- `node scripts/check-suppressions.mjs` (the `Suppression check` workflow) fails when a file gains an unlinked suppression, and when a file drops below `config/suppression-baseline.json`. After removing suppressions, run `node scripts/check-suppressions.mjs --write` and commit the lower baseline. Never raise it by hand.
- Do not copy these existing exceptions into new code. Each is kept for a reason that doesn't carry over:
  - `[ExcludeFromCodeCoverage]` on SQL Server-only repository paths, EF entities, and `QueenZone.Tools` commands. Cover new code with SQLite or in-memory tests instead.
  - `#pragma warning disable EF1003` in `EfAdminNewsRepository` (SQL from fixed schema branches). Never do this for SQL built from request data.
  - `#pragma warning disable CS8509` in `MemberApiEndpoints.MapNewsSuggestionOutcome`. Use an `is` check when failures share a result.
  - `react-hooks/exhaustive-deps` disables. Destructure the function you call (`const { refresh } = paged;`) and list it, or make helpers stable with `useCallback`. Reanimated shared values in `ZoomableArchiveImage` are the only kept case.
  - The two React Compiler rules still globally `off` (`refs`, `set-state-in-effect`) in `src/QueenZone.Mobile/eslint.config.js`, plus `purity` for the serialized iOS widget (#1821). Don't turn off more rules.
  - The mobile `react-native-reanimated` / `react-native-worklets` pins and the JS-thread pinch/double-tap in `ZoomableArchiveImage` (#1782).
- Before writing a small private helper (normalise, truncate, tag-strip, rowversion check, unique-violation check), search for a shared one: `SubmissionInput`, `TriviaValidation`, `HtmlTags`, `LegacyDateTime`, `QueenZoneConcurrency`, or `DbUpdateExceptionExtensions`. #1822 consolidated the known duplicates; don't add another copy.

## CodeScene

After changing supported source or test files, run CodeScene `code_health_review` on each changed file and any extracted files. Compare with the base revision. If Code Health drops, fix the regression, repeat the review, and confirm the result with `code_health_score`. Preserve behaviour and meaningful assertions; do not suppress findings or move complexity elsewhere to improve a score.

Before committing code changes, stage the intended files and run `pre_commit_code_health_safeguard` for the repository. Resolve reported regressions before finishing. If CodeScene is unavailable or a file type is unsupported, report the check as NOT RUN with the reason; do not claim it passed. Documentation-only changes do not require a code-health score. These checks complement the required tests, coverage and UI proof below.

## Testing Expectations

Follow `docs/architecture/testing-policy.md`.

### Mutation testing

Use mutation testing as an opt-in assertion-quality check. Consider a targeted run when changing permissions, publication/visibility rules, validation, URL safety, cache invalidation, concurrency, or complex branching; also consider it for repeated defects or weak assertions despite high coverage. Run the agreed scope when a reviewer requests it.

Follow [the mutation testing policy](docs/architecture/testing-policy.md#mutation-testing). Use the existing deterministic tests for the selected module; mobile `.test.ts` uses Node while `.test.tsx` uses Jest. Record the command, tool version, commit, scope, runtime and mutation outcomes in the PR. Recheck suspicious survivors without coverage optimisation where supported, strengthen useful behaviour assertions, and explain equivalent or unreachable mutations. Report an unavailable run and its reason explicitly.

There is no minimum mutation score or required mutation CI job. Keep normal coverage, provider, browser and device checks. Do not add exclusions, suppressions or assertions on private implementation merely to increase the score. See the [October 2026 pilot assessment](docs/architecture/mutation-testing-pilot.md) for measured costs and findings.

### Web UI verification for every agent

For web UI changes, read the [shared web verification guide](.cursor/skills/verify-queenzone/SKILL.md), regardless of agent or editor. Its location under `.cursor` is historical; this verification workflow applies to Codex, Claude, Grok, Composer, Cursor, and other agents. It does not enable the Cursor issue-queue orchestration loop.

- Resolve affected `docs/feature-map/` IDs and run `pwsh -File scripts/Verify-Web.ps1 -Feature <id> -KeepRunning` for each affected feature. Finish and clean up one host before starting the next. This Windows host helper builds prerequisites, checks the isolated Testing host, runs every mapped deterministic Playwright fixture, and writes proof plus PR verification text.
- Use an available real-browser tool to exercise the changed journey on that same host. Prefer Chrome DevTools MCP for interactive inspection when available; Playwright MCP, Codex browser tools, and Cursor browser tools also qualify. Check tool availability rather than assuming an MCP is installed. The .NET Playwright suite remains the repeatable regression runner; an MCP session does not replace it.
- Inspect the screenshots, changed controls, relevant console/network failures, and desktop/mobile web layouts when affected. Record the tool, actions, viewport, expected/observed results, commit, environment, and evidence. HTTP/API responses and screenshot creation alone are not UI proof.
- Use the generated `proof.md` for the PR Verification section, upload its artifacts, and replace local paths with reviewable links. Automated results, screenshot capture, and visual inspection are separate. Missing specs, unavailable browsers, skipped tests, or unperformed visual checks remain NOT RUN / Not verified.
- Run `pwsh -File .cursor/skills/verify-queenzone/scripts/control-queenzone.ps1 cleanup` after interactive inspection. On other hosts, use supported CI verification and report any missing interactive check. Native mobile proof still follows the mobile verification workflow.

### Default verification before a pull request

```powershell
dotnet restore QueenZone.sln
dotnet build QueenZone.sln --configuration Release --no-restore
dotnet format QueenZone.sln --verify-no-changes
dotnet test QueenZone.sln --configuration Release --no-build
```

Use deterministic sample or fake data for normal unit and web integration tests. Real legacy database tests must be opt-in and clearly reported.

When adding a `POST`, `PUT`, `PATCH`, or `DELETE`, classify it in `docs/architecture/mutation-rate-limiting.md`. `MutationEndpointInventoryTests` fails CI unless the non-admin route has named rate-limit metadata, an exact reviewed read-only classification, or a typed persistent-control exception. Authentication, antiforgery, and idempotency are not enough.

If a PR touches any file under `design/tokens/`, also run `pwsh ./scripts/Sync-DesignTokens.ps1` before committing (see UI Architecture above) — CI's "Design token sync check" gate fails otherwise.

When changing EF `SqlQueryRaw` projections over legacy tables, check the real SQL Server column types or cast projections to the C# row model types explicitly. Many legacy IDs and counts are `smallint`, which SQL Server materializes as `System.Int16`; in-memory route tests will not catch `Int16`-to-`Int32` mapping failures. Prefer a deterministic SQL-shape test plus an opt-in read-only legacy DB probe for new public legacy read surfaces. Do not add new `IsSqliteDatabase()` branches for production SQL; use the SQL Server test + mirror probe pair in `docs/architecture/testing-policy.md` (#1672).

Legacy read probes and self-cleaning write probes run automatically every night via `.github/workflows/nightly-legacy-checks.yml`. They use a same-day SQL Express mirror synced from the live Azure SQL DB, never the live database. The read probes run on macOS over the LAN; write probes run locally on the Windows SQL Express host. This is continuous signal, not a PR gate. See `docs/architecture/testing-policy.md` ("Data Integration Tests").

### The `E2E` hosting environment

`QueenZoneEnvironments.E2E` (`src/QueenZone.Web/Infrastructure/QueenZoneEnvironments.cs`) is a second automated-test environment, distinct from `Testing`: it composes the same test auth handlers (`UsesTestAuth`) and in-memory blob storage (`UsesInMemoryBlobStorage`) as `Testing`, but it does **not** use in-memory data (`UsesInMemoryData` matches only `Testing`) — it points at the real SQL Express mirror instead, so the nightly Playwright suite can exercise real legacy rows, `smallint`/`bit` projections, and encoding edge cases that sample data cannot reproduce.

**`Testing` must never be given a real connection string.** `WebApplicationFactory` tests (207+ files in `QueenZone.Web.Tests`) rely on `Testing` always resolving to in-memory sample data regardless of what `ConnectionStrings__QueenZoneLegacy` happens to be set to in the ambient environment — that is the guarantee `QueenZoneWebServiceCollectionExtensions.cs` provides by short-circuiting to `AddQueenZoneInMemoryData()` before it even reads the connection string for `Testing`. If `Testing` were changed to read a real connection string, every WAF test would start silently depending on whatever database happened to be configured on the machine or CI runner, and a bad row in that database could make unrelated PRs fail (or, worse, pass against stale data) for reasons that have nothing to do with the code under test. `E2E` exists as a separate environment specifically so this guarantee never has to be relaxed.

`E2E` has its own guard in the other direction: `E2EConnectionGuard.EnsureSafe` (`src/QueenZone.Web/Infrastructure/E2EConnectionGuard.cs`) runs at startup and refuses to boot unless `ConnectionStrings__QueenZoneLegacy` targets the `queenzone_legacy_sync` database on an allow-listed local SQL Express server (`localhost\SQLEXPRESS` and equivalents, or the Mac runner's LAN address to the Windows box, `glory11`). It mirrors `scripts/Assert-SqlExpressMirrorConnection.ps1` in-process, so a misconfigured nightly run can never point the write-heavy Playwright suite at Azure SQL or any other remote server — the guard fails closed on an empty connection string too, rather than silently falling back to in-memory data the way `Testing` does.

Run the E2E-suite locally or on demand with `scripts/Run-E2E.ps1`:

```powershell
# Same as the PR merge gate (Testing environment, in-memory, Deterministic category):
powershell -File ./scripts/Run-E2E.ps1 -Mode Deterministic

# Nightly real-data suite against the SQL Express mirror (E2E environment).
# RealData applies pending EF migrations to Express before start (sync/skip_sync
# can omit modern tables such as QuizSprintRuns).
$env:ConnectionStrings__QueenZoneLegacy = "Server=localhost\SQLEXPRESS;Database=queenzone_legacy_sync;Integrated Security=True;TrustServerCertificate=True"
powershell -File ./scripts/Run-E2E.ps1 -Mode RealData

# Read-only sweep against a deployed site, no local app or database:
powershell -File ./scripts/Run-E2E.ps1 -Mode LiveSite -BaseUrl https://www.queenzone.org

# Deployed DEV journey tip gate (no local app; exact https://dev.queenzone.org):
$env:DEV_AUTH_E2E_PASSWORD = "<synthetic member password>"
powershell -File ./scripts/Run-E2E.ps1 -Mode DevJourney
```

See `docs/architecture/testing-policy.md` ("Nightly UI Regression (Real Data)") and `docs/architecture/self-hosted-e2e-runner.md` for suite content, runner setup, and troubleshooting.

When a change touches private messaging writes, SortKey assignment, or conversation locking, prefer the opt-in SQL Express mirror probe after the EF migration is applied:

```powershell
$env:ConnectionStrings__QueenZoneLegacy = "Server=localhost\SQLEXPRESS;Database=queenzone_legacy_sync;Integrated Security=True;TrustServerCertificate=True"
$env:RUN_PRIVATE_MESSAGE_PROBE = "true"
powershell -File .\scripts\Probe-PrivateMessaging.ps1
```

`ConnectionStrings__QueenZoneLegacy` must point to `queenzone_legacy_sync` on the local SQL Express instance. The script rejects Azure SQL and remote servers. The probe creates throwaway members, concurrent first-sends and replies, asserts IDENTITY `SortKey` + `LastMessageSortKey` tip consistency, then deletes the probe rows. Report whether it was run or skipped.

When a change touches admin news writes or discovery-to-news promotion, prefer running the opt-in admin write probe before release or after deployment verification:

```powershell
$env:RUN_LEGACY_WRITE_PROBE = "true"
powershell -File .\scripts\Probe-AdminNewsLegacyWrites.ps1
```

`ConnectionStrings__QueenZoneLegacy` must point to `queenzone_legacy_sync` on the local SQL Express instance. The script rejects Azure SQL and remote servers. It runs the admin news write lifecycle probe, the news-section `Admin_news_*` write Facts, and the self-seeding discovery promotion probe.

When a change touches modern forum thread/post writes, prefer:

```powershell
$env:RUN_FORUM_WRITE_PROBE = "true"
powershell -File .\scripts\Probe-ForumWrites.ps1
```

When a change touches photo or article submissions, or photo-submission promotion into the public gallery (`PIC_FILES_T` / `PIC_CAT_T`), prefer:

```powershell
$env:RUN_CONTENT_SUBMISSION_PROBE = "true"
powershell -File .\scripts\Probe-ContentSubmissions.ps1
```

`ConnectionStrings__QueenZoneLegacy` must point to `queenzone_legacy_sync` on the local SQL Express instance. The script refuses Azure SQL and remote servers. It runs `EfContentSubmissionLiveProbeTests`: photo/article submission status transitions plus the self-cleaning photo-promotion probe (inserts a visible `PIC_FILES_T` row joined to a real `PIC_CAT_T` category via the same repository path as `PhotoSubmissionPromotionService`, then deletes probe rows). Report whether it was run or skipped.

When a change touches member account create or external logins, prefer:

```powershell
$env:RUN_MEMBER_ACCOUNT_PROBE = "true"
powershell -File .\scripts\Probe-MemberAccounts.ps1
```

When a change touches the member public activity feed (`EfMemberPublicActivityRepository`, `/members/{id}`, `/following`) or the timestamp mapping of any source it reads, run `MemberPublicActivitySqlServerTests` for deterministic production ordering and prefer the read-only activity probe for real mirror rows. SQLite has no `ORDER BY` for `DateTimeOffset`, so its unit tests sort client-side while SQL Server pages the `UNION ALL` server-side:

```powershell
$env:RUN_MEMBER_ACTIVITY_PROBE = "true"
powershell -File .\scripts\Probe-MemberActivity.ps1
```

When a change touches admin URL ingestion, the news-agent run-request queue, or the local `process-news-requests` runner, prefer the opt-in URL ingestion probe after the EF migration is applied:

```powershell
$env:ConnectionStrings__QueenZoneLegacy = "Server=localhost\SQLEXPRESS;Database=queenzone_legacy_sync;Integrated Security=True;TrustServerCertificate=True"
$env:RUN_NEWS_AGENT_URL_INGESTION_PROBE = "true"
powershell -File .\scripts\Probe-NewsAgentUrlIngestion.ps1          # schema + queue only
powershell -File .\scripts\Probe-NewsAgentUrlIngestion.ps1 -Full    # fetch + triage (optional OpenRouter key)
```

Both modes delete their requests, heartbeats, candidates, evidence, AI runs, and drafts before returning. The full probe never publishes. Report whether it was run or skipped.

When a change touches news-agent editorial guidance publish, rollback, or restore-default (`EfNewsAgentGuidanceRepository`), prefer the opt-in execution-strategy probe — Sqlite/in-memory providers never configure a retrying execution strategy, so only a real SQL Server connection with retry-on-failure enabled can catch a method that opens a transaction directly instead of routing it through `Database.CreateExecutionStrategy()`:

```powershell
$env:ConnectionStrings__QueenZoneLegacy = "Server=localhost\SQLEXPRESS;Database=queenzone_legacy_sync;Integrated Security=True;TrustServerCertificate=True"
$env:RUN_NEWS_AGENT_GUIDANCE_PROBE = "true"
powershell -File .\scripts\Probe-NewsAgentGuidance.ps1
```

`ConnectionStrings__QueenZoneLegacy` must point to `queenzone_legacy_sync` on the local SQL Express instance. The script rejects Azure SQL and remote servers. It runs `EfNewsAgentGuidanceLiveProbeTests`, which publishes, rolls back, and restores the compiled default for the Triage guidance type, then restores whatever draft/published rows it found there beforehand. Report whether it was run or skipped.

### Pull request CI gates (must pass before merge)

GitHub Actions workflow `.github/workflows/ci.yml` blocks merge when these fail:

| Check | Requirement | Blocks PR? |
| --- | --- | --- |
| **Build** | `dotnet restore`, `dotnet build` (Release), uploads binaries + Linux publish artifact. Warnings are errors: `AnalysisLevel=latest-recommended` plus `BannedSymbols.txt` for `src/` (see [Workarounds and suppressions](#workarounds-and-suppressions)) | Yes |
| **Formatting** | `dotnet format QueenZone.sln --verify-no-changes` (matches root `.editorconfig`; CRLF via `.gitattributes`) — runs as its own job in parallel with Build/Test, not a Build step | Yes |
| **Test (sharded)** | Mixed `QueenZone.Web.Tests` shards (Release, Coverlet) | Yes |
| **Small test projects** | `Tools`/`Storage`/`NewsAgent` test projects, in parallel with the Web.Tests shards | Yes |
| **Global line coverage** | At least `dotnet.globalLine` in `development-standards.json` across the union of deterministic suite reports | Yes |
| **Changed-line coverage** | At least `dotnet.changedLine` in `development-standards.json` of changed, coverable `.cs` lines in the PR diff vs `main` | Yes |
| **CRAP ratchet** | No method/function above CRAP **30** unless it is listed in `config/crap-baseline.dotnet.json` / `config/crap-baseline.mobile.json`, and no baselined score may rise. Last step of `coverage` (.NET) and `mobile-js` (mobile). See "Change risk (CRAP)" below | Yes |
| **Smoke test** | Published app responds on `/health`, `/`, `/news` (starts after `build`, overlaps coverage) | Yes |
| **EF migrations (SQL Express mirror)** | When migration-related paths change: `has-pending-model-changes` + `database update` against the SQL Express mirror (no production Azure SQL, no prod GitHub Environment) | Yes (job runs only for those PRs) |
| **Playwright e2e** | Self-hosted runner selected by the `e2e` label (Windows or macOS) | Yes (required PR merge gate; not rerun by deploy) |
| **Mobile JS** | `npm ci`, `scripts/check-npm-advisories.mjs` (high/critical fail-closed; see `src/QueenZone.Mobile/npm-advisory-allowlist.md`), typecheck, `npm run lint`, `npm run test:coverage`, `scripts/Test-TypeScriptCoverageGate.mjs`, and Expo Doctor in `src/QueenZone.Mobile` when that tree (or the mobile coverage scripts) changes | Runs when mobile files change; skipped otherwise (non-matrix skip is treated as passing) |
| **Mobile Android build** | Unsigned debug APK via `expo prebuild` + `gradlew assembleDebug`, uploaded as a 1-day workflow artifact | Runs when mobile files change (or `workflow_dispatch`) |
| **Mobile iOS build** | Unsigned Simulator build via `expo prebuild` + `xcodebuild`; prefers an idle self-hosted `ios-build` Mac and falls back to `macos-26`; zipped and uploaded as a 1-day artifact | Runs when mobile files change (or `workflow_dispatch`) |

A separate `Workflow lint` workflow (`.github/workflows/workflow-lint.yml`) runs on `.github/**` changes: actionlint (config `.github/actionlint.yaml`, shellcheck at warning severity) and zizmor, failing on high severity (reviewed exceptions in `.github/zizmor.yml`). Pass `${{ }}` values to `run:` through `env:`, scope `id-token: write` to the job that needs it, and keep dependency caches out of release and deploy workflows.

PRs that only change `src/QueenZone.Mobile/` (or docs/infra/design) skip the .NET build, tests, coverage, smoke, e2e, and the App Service deploy. Mixed web + mobile PRs run both. See `scripts/classify-pipeline-changes.sh` and `docs/architecture/testing-policy.md`.

There are two separate deploy workflows, not one: `deploy-dev.yml` auto-deploys every merge to `main` against the `dev` environment (Australia East App Service `queenzone-devbox`, `dev.queenzone.org`); `deploy.yml` deploys **production** to the Canada East App Service `queenzone-prod` and only triggers on a `v*` tag push (or manual dispatch from `main`) — see [epic #1264](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/1264) Phase 4/5. Promote a change to production by tagging the already-merged, already-dev-verified commit: `git tag vX.Y.Z <sha> && git push --tags`. The previous Australia East production app `queenzone-dev` was retired on **14 September 2026**; do not target it for deployment or rollback. See `docs/architecture/azure-hosting-plan.md` ("Environments") for the full picture.

Production tip gates, tagging, override, and rollback: [`docs/release/README.md`](docs/release/README.md). `deploy.yml` accepts a `v*` tag push or a `workflow_dispatch` of that same tag, not a dispatch from `main`.

Coverage exclusions are configured in `coverlet.runsettings`. EF Core files under `**/Migrations/**/*.cs` are excluded from coverage metrics.

The changed-line gate compares `git diff origin/main...HEAD` for `*.cs` files. Large new modules (services, repositories, workers) usually need targeted unit or integration tests, often with fakes or SQLite/in-memory EF, or the gate will fail.

### Change risk (CRAP)

CRAP = complexity² × (1 − coverage)³ + complexity, per method (.NET: Coverlet complexity and line coverage) or function (mobile: ESLint `complexity` and statement coverage). Above **30** a method is too complex for the tests it has.

- Keep new and changed methods **≤ 30**; aim for complexity ≤ 15 (Sonar's cognitive-complexity limit). Untested code fails above complexity 5. Complexity above 30 fails even at 100% coverage, so split it; tests can't fix it.
- In Razor views, move decisions into the page model or a view model. In React Native screens, move them into hooks or pure functions. Then unit-test those directly.
- The ratchet fails on a hotspot that is not in the baseline, or a baselined score that rose by more than 0.1. Existing hotspots may stay, but must not get worse.
- When a PR lowers or removes a hotspot, lock it in: download `crap-baseline.proposed.json` from the CI report (`coverage-report-<run id>` → `crap/`, or `mobile-coverage-<run id>`) and commit it over the baseline. The proposal only lowers or drops entries. For mobile, `node scripts/Get-MobileCrapReport.mjs --baseline config/crap-baseline.mobile.json --write-baseline` after `npm run test:coverage` does the same locally. A local .NET run lacks the SQL Server shard, so use the CI file.
- Never raise a baseline score or add an entry by hand. The one exception is renaming or moving a baselined method: update its key in the same PR, keeping the score, and say so in the PR.

Report details and flags: `docs/architecture/testing-policy.md`.

### CI Web.Tests sharding (agents)

CI parallelizes `QueenZone.Web.Tests` with **mixed** shards (light unit tests + `WebApplicationFactory` tests in every shard). Scripts: `scripts/Get-WebTestShardFilter.ps1`, `scripts/Invoke-WebTestsShard.ps1`. Full policy and anti-patterns: `docs/architecture/testing-policy.md` (section **CI test sharding**).

- Local default remains `dotnet test QueenZone.sln` (no filter).
- **Do not** split CI/jobs as unit-only vs WAF-only for speed — measured regression in [#442](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/442).
- No shard manifest to maintain when adding tests; discovery is automatic from `*Tests` classes.

### EF migration PRs (required before merge)

If the PR touches any of:

- `src/QueenZone.Data/Migrations/`
- `src/QueenZone.Data/QueenZoneDbContext.cs`
- `src/QueenZone.Data/QueenZoneDbContextFactory.cs`
- `src/QueenZone.Data/Entities/`

then CI runs **EF migrations (SQL Express mirror)** (`has-pending-model-changes` + `database update` against `queenzone_legacy_sync` on the Windows self-hosted SQL Express). That job has no production connection string and no production GitHub Environment. Production Azure SQL `database update` runs on `deploy.yml` migrate after merge / tag / dispatch. Unit/SQLite tests do **not** catch SQL Server batch-binding errors; Express also misses Azure-only failures (filegroups, collation, DTU-bound DDL) — those move to the post-merge migrate.

`.github/workflows/test-migrations-against-mirror.yml` (manual `workflow_dispatch`) is the on-demand path against the same mirror, including an optional live resync. Check "resync first" to force a fresh copy from the live DB (currently about 25-30 minutes), or leave it against whatever's already there. A clean mirror run does not guarantee a clean run against Azure SQL.

Locally, before opening such a PR:

```powershell
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/QueenZone.Data/QueenZone.Data.csproj --startup-project src/QueenZone.Web/QueenZone.Web.csproj

$env:ConnectionStrings__QueenZoneLegacy = "<migration connection string>"
dotnet ef database update --project src/QueenZone.Data/QueenZone.Data.csproj --startup-project src/QueenZone.Web/QueenZone.Web.csproj
```

Rules of thumb for hand-written SQL migrations:

- Separate dependent DDL into separate `migrationBuilder.Sql(...)` calls (SQL Server batch binding).
- Prefer idempotent SQL; large indexes may need `suppressTransaction: true` and a higher command timeout.
- Keep the EF model snapshot in sync (or add a no-op sync migration).

### Pre-PR verification (recommended before opening the PR)

Run the [default verification](#default-verification-before-a-pull-request) first, then the same coverage gate CI enforces so failures are caught early:

```powershell
git fetch origin main
# After default restore/build/format, collect coverage and gate:
dotnet test QueenZone.sln --configuration Release --no-build --collect:"XPlat Code Coverage" --settings coverlet.runsettings --results-directory ./TestResults
powershell -File ./scripts/Test-CoverageGate.ps1 -Reports ./TestResults -BaseRef origin/main
```

On Linux or GitHub Actions, use `pwsh` instead of `powershell` for the last command. The gate reads its floors from `development-standards.json`; do not pass `-GlobalLineThreshold` / `-ChangedLineThreshold` to reproduce CI. `node scripts/verify.mjs --profile dotnet --base-ref origin/main` runs restore, build, format, tests with coverage, this gate, the CRAP report, the suppression check, and the feature-map check in one command (it does not replace e2e, EF migration, or provider checks).

If the gate reports uncovered changed lines, it prints up to 20 `path:line` entries. Add or extend tests until changed-line coverage meets `dotnet.changedLine`.

When the PR changes `src/QueenZone.Mobile`, run the same host-free gate CI uses before the coverage job — not app typecheck + Jest alone:

```powershell
cd src/QueenZone.Mobile
npm ci
npm run preflight
```

`npm run typecheck` is `tsc --noEmit && tsc --noEmit -p tsconfig.test.json` (app sources plus test files, `src/test/`, `jest.setup.ts`, and `contracts/**/*.ts`). `npm run preflight` is that combined typecheck + lint + unit tests + Expo Doctor. `npm run lint` is type-aware: it runs `@typescript-eslint` rules such as `no-floating-promises`, `no-misused-promises` and `switch-exhaustiveness-check` with both tsconfig projects. Mark a promise you deliberately do not await with `void`, and handle real failures. A `*.test.tsx` file must not share its base name with a `*.test.ts` sibling: TypeScript keeps only one of them, so the other is never type-checked (name Jest suites `*.jest.test.tsx` instead). Doctor's package-version check consults Expo's current SDK list, so a lockfile that passed this morning can fail CI the same afternoon when Expo publishes a patch (`npx expo install <package>`). Do not skip Doctor on mobile PRs.

When the PR also changes production TypeScript/TSX, run the mobile coverage gate (floors in `scripts/mobile-coverage-floors.json`, the file `typescript.floors` names in `development-standards.json`; do not copy the web C# floors):

```powershell
cd src/QueenZone.Mobile
npm run coverage
```

Full detail, test-layer guidance, and coverage troubleshooting: `docs/architecture/testing-policy.md` (sections **Continuous Integration**, **Mobile coverage gates**, and **Pre-pull request checklist**).

## Local Secrets

Do not commit secrets.

Local secrets belong in ignored files such as:

- `src/QueenZone.Web/appsettings.Local.json`
- `src/QueenZone.NewsAgent.Worker/appsettings.Local.json`
- `.env`

Commit only examples such as `.env.example`.

Bitwarden **Secrets Manager** (`bws` CLI) is the shared local secret store for development agents on Richard's machines. This is **not** the password-manager CLI (`bw`). Full multi-machine setup (Windows vs macOS, install paths, troubleshooting): [`docs/agent-bitwarden-secrets.md`](docs/agent-bitwarden-secrets.md).

Rules for agents:

- Use **`bws`**, never `bw login`, for QueenZone App Service–style secrets.
- Authenticate with user-scoped **`BWS_ACCESS_TOKEN`**; do not ask the user to paste the token into chat; never print tokens or secret values (key names and value lengths only).
- Machine account: **`windows-codex`** on Windows, **`mac-codex`** on Macs (separate tokens per host).
- Project: **`Queenzone Development`** (`1c16fd2d-4bfb-4eb7-8357-b49400233490`).
- **This Windows workstation:** `bws` lives at `%USERPROFILE%\bin\bws.exe` with `%USERPROFILE%\bin` on the User `Path`; token is User env `BWS_ACCESS_TOKEN`. Restart agent shells after Path changes.

ImageSharp 4 builds require `SIXLABORS_LICENSE_KEY`. On an authorised Windows or
macOS machine, import it from Bitwarden without displaying the value:

```powershell
. ./scripts/Import-SixLaborsLicense.ps1
```

Use `-PersistForUser` only on Windows when new IDE/agent processes need the value;
restart them afterward. macOS agents import it into each new `pwsh` session.
Hosted agents receive the key through their platform secret manager, never through
a copied local Bitwarden machine token. External contributors must obtain their
own Six Labors licence. See `docs/agent-bitwarden-secrets.md` for renewal and
troubleshooting. Never commit `sixlabors.lic` or print the licence value.

```powershell
$env:BWS_ACCESS_TOKEN = [Environment]::GetEnvironmentVariable("BWS_ACCESS_TOKEN", "User")
bws secret list "1c16fd2d-4bfb-4eb7-8357-b49400233490"
```

App Service setting names are the canonical secret keys in Bitwarden, including `ConnectionStrings__QueenZoneLegacy`, `ConnectionStrings__BlobStorage`, `AzureAd__*`, `Authentication__*`, `Admin__AllowedEmails__*`, `APPLICATIONINSIGHTS_CONNECTION_STRING`, `MobileAuth__SigningKey`, and `OPENROUTER_API_KEY`. Azure App Service settings are a separate store: updating Bitwarden does not update Azure App Service, except for `MobileAuth__SigningKey`, which the deployment workflow deliberately reconciles before deploying. GitHub Actions fetches its deploy secrets (`AZURE_WEBAPP_PUBLISH_PROFILE`, `QUEENZONE_LEGACY_MIGRATION_CONNECTION_STRING`, and `MOBILE_AUTH_SIGNING_KEY`) from this same Bitwarden project at workflow runtime via `bitwarden/sm-action` — see `docs/bitwarden-secrets.md`. When credentials rotate, update every authoritative target deliberately and verify by name plus value length, not by printing values.

The deployed App Service runtime database setting is `ConnectionStrings__QueenZoneLegacy`. The current production route uses SQL authentication, stored in Azure App Service configuration, not in the repository.

`QUEENZONE_LEGACY_MIGRATION_CONNECTION_STRING` is fetched by repository and `prod-data-read` workflows from the Canada East Bitwarden secret `ConnectionStrings__QueenZoneLegacyCanadaEast`; `prod-release-gated` exposes the same secret through the `_CANADA_EAST` output alias used by `deploy.yml`. Updating that Bitwarden secret does not update the live `ConnectionStrings__QueenZoneLegacy` App Service runtime setting, which is configured separately. When database credentials rotate, update both places as needed and restart `queenzone-prod` before verifying production.

For production debugging (log stream, Azure CLI, Azure MCP tenant setup, and forum smoke checks), see `docs/agent-handoff-cheatsheet.md`.

Admin Entra app registration, App Service `AzureAd__*` settings, and **client secret rotation** (renew by 2028-07-01): `docs/architecture/entra-admin-auth.md`.

Hosting scale/cost: production is **single-instance B1** with **no Redis**; see `docs/architecture/hosting-scale-and-cache.md` before proposing multi-instance or distributed cache work.

For local SQL MCP access through Azure Data API Builder, see `docs/sql/data-api-builder-mcp.md`. Keep the MCP surface narrow and read-oriented by default.

News agent worker and admin review queue: see `docs/architecture/news-agent.md`. OpenRouter key goes in `src/QueenZone.NewsAgent.Worker/appsettings.Local.json`. Manual OpenRouter smoke test: `scripts/Smoke-NewsAgent.bat`. Admin review UI: `/admin/news-discovery` (requires `Admin:AllowedEmails` from App Service or `appsettings.Local.json` — committed `appsettings.json` ships an empty allowlist; member OAuth at `/account/login` is unrelated).

Never log secrets (connection strings, client secrets, storage keys, OpenRouter keys, or Six Labors licence values) into issues, PR text, or application telemetry properties.

## Media Serving

Two Cloudflare hostnames serve Azure Blob Storage content. They are **not interchangeable** — pick the right one for the content type.

| Hostname | Type | Can set response headers? | Use for |
| --- | --- | --- | --- |
| `cdn.queenzone.org` | Straight CDN proxy | No | Photos and images (`PhotoImageUrl`) |
| `cdn2.queenzone.org` | Cloudflare Worker proxy (script `pictures-queenzone-org` on `cdn2.queenzone.org/*`) | Yes (cache/CORS/nosniff) | Returns 404 for `/songfiles/*` and `/attachments/*`. |

Fan-performance audio is **not** a public CDN object. Signed-in members stream through `/fan-performances/{id}/audio`, which reads the private `songfiles` container and sets `Content-Disposition`. Do not emit `cdn2.queenzone.org/songfiles/…` or raw blob URLs in HTML.

Legacy forum attachments are **not** a public CDN object. Signed-in members download through `/forum/attachment/legacy/{postId}`, which reads the private `attachments` container and sets `Content-Disposition: attachment`. Do not emit `cdn2.queenzone.org/attachments/…` or raw blob URLs.

`pictures-queenzone-org` is the Worker **script name**, not a DNS hostname. The public host is `cdn2.queenzone.org`. Retired `pictures.queenzone.org` is a compatibility hostname only (Worker `pictures-legacy-redirect` → `cdn`); do not use it for new media URLs. New forum uploads live in private `ugc-forum` and download via `/forum/attachment/{postId}/{attachmentId}` (member-only, app-streamed).

## Migration Principles

- Preserve public content first.
- Keep the public archive read-only for visitors.
- Allow deliberately designed editorial workflows for new approved news articles.
- Do not port Web Forms architecture.
- Keep all SQL Server access inside `QueenZone.Data` (no ad-hoc SQL in page models/tools). See ADR 0006 for the Dapper/EF matrix: new writes default to EF; complex legacy/projected reads may keep SQL/procs; target direction is EF Core as the single client library while retaining stored procedures for hot paths.
- The legacy database (`queenzone-db`) is the permanent production database, not an import source for a separate future one (ADR 0021) — legacy schema may be altered through the same reviewed-migration discipline as modern tables. Forum public reads use modern projected tables by default; other public content may keep reading legacy tables unless performance or safety problems appear.
- Prefer clean, stable, search-friendly canonical URLs over preserving legacy URL shapes.
- Never expose private, hidden, deleted, moderated, or credential-related data by default.

## Cursor Cloud specific instructions

Environment: .NET 10 SDK is preinstalled at `/usr/local/dotnet` and symlinked to `/usr/local/bin/dotnet` (already on `PATH`). The startup update script runs `dotnet restore QueenZone.sln` and `dotnet tool restore`; standard build/test/run commands live in `README.md` and above.

Because the startup restore runs before normal task work, Cursor Cloud must inject
`SIXLABORS_LICENSE_KEY` through its encrypted environment secrets before startup.
Do not place a local `BWS_ACCESS_TOKEN` in Cursor Cloud. If the licence secret is
absent, the ImageSharp 4 restore/build is expected to fail; ask the user to
configure the environment rather than exposing the key in chat or repository files.

No database is required for local development. When `ConnectionStrings:QueenZoneLegacy` is empty (the default), the app uses in-memory/sample data, so `dotnet run --project tests/QueenZone.TestHost/QueenZone.TestHost.csproj -- --environment Development --urls http://localhost:5146` starts with zero external services (defaults to `Development` at `http://localhost:5146`). `dotnet run` builds `Debug` by default; do not pass `--no-build` unless you have already built the `Debug` configuration (the `--configuration Release` builds live under `bin/Release`).

Exercising admin editorial routes locally without real Entra: admin routes require Microsoft Entra sign-in unless `AzureAd:ClientId` is blank, in which case a test-header auth fallback is active. `appsettings.json` ships a placeholder `ClientId`, so create a git-ignored `src/QueenZone.Web/appsettings.Local.json` that sets `AzureAd:ClientId` to `""` and lists an allowed admin email under `Admin:AllowedEmails`. Run the dedicated `QueenZone.TestHost`; the production web executable contains no header handlers (ADR 0024). Then authenticate admin requests by sending the `X-Test-User-Email: <allowed-email>` header. Admin POSTs need the `__RequestVerificationToken` antiforgery field, so fetch the form first and reuse its token plus cookie. The news article body is validated as plain text (HtmlSanitizer), so a body containing HTML tags is rejected with "Article body must be plain text."

<!-- development-standards:begin -->
## Shared development standards

Read `docs/testing.md`, `docs/coverage.md`, `docs/verification.md`, and `docs/suppressions.md`. Project architecture and operating details stay in the project’s own guide. Run the matching profile in `scripts/verify.mjs`; commands and floors live in `development-standards.json` and `config/typescript-coverage.json`.

- Assert observable behavior, including boundaries, validation, permissions, state transitions, and error paths. Avoid tests that merely repeat implementation or execute code without meaningful assertions.
- Add a regression test for a behavior bug when practical. Test pure logic without I/O; use deterministic integration tests for routes and composition; keep browser/device journeys focused on critical behavior. Choose tests by risk, not by an urge to maximize test count.
- Follow `When to write a property test` in `docs/testing.md` for pure logic with an invariant.
- Default tests must run without production credentials, network services, or real databases. Put provider-specific behavior in opt-in probes against a safe test database. Fakes and SQLite do not establish SQL Server locking, mapping, or retry behavior.
- Cover shared repository behavior through the interface against each implementation. Document intentional differences beside provider-specific tests.
- Run the same build, formatting, tests, and coverage gates locally and in CI. Merge overlapping coverage by file/line hits. Include unexecuted production files; do not manufacture coverage by omitting them.
- Read CRAP hotspots before changing complex methods; add useful tests or simplify the method. A passing coverage percentage does not replace useful assertions.
- Do not add suppressions, exclusions, retries, or weaker assertions merely to pass a gate. Any necessary exception needs a reason and an issue for its removal on the same line. Lower the suppression baseline after removals; never raise it without explicit reviewed justification.
- Search for existing shared helpers before adding another. Fix mistakes in code first, then automated checks, then rules, then skills, then review guidance. On a repeated finding, prefer a code fix or enforceable check.
- UI work must identify affected feature-map IDs and capture actual browser/device evidence. Desktop or Expo web execution does not prove native mobile behavior. Upload screenshots and passing test reports for the current commit using the project producer. Local paths and Not verified do not pass the required gate. Missing evidence needs an explicit maintainer waiver: no-ui-verification plus a visible Verification-skip-reason. Do not self-waive without authorization.
- Do not push feature work directly to the default branch. Use `{agent}/{task}` branches, fetch the current base before a PR, and include the authoring agent, change summary, checks, real-data probe status, skipped checks, and a plain-text link to an existing issue.
- Finish authorized work, verify it, commit, push, and open a PR unless the user explicitly reserves those steps. Follow the project’s merge policy and protected checks; do not bypass them.
<!-- development-standards:end -->

## QueenZone mapping for the shared standards

The section above is managed by `node scripts/update.mjs` in the development-standards kit; put QueenZone guidance outside the markers. Where the shared rules name a generic location, QueenZone uses:

- Feature map: `docs/feature-map/` (checked by `node scripts/check-feature-map.mjs`), not `config/feature-map.json`. PR proof uses the `## Verification` fields in `.github/pull_request_template.md`.
- Mobile (TypeScript) floors: `scripts/mobile-coverage-floors.json`, named by `typescript.floors` in `development-standards.json` and enforced by `scripts/Test-TypeScriptCoverageGate.mjs`, not `config/typescript-coverage.json`.
- Suppression rationale: `docs/architecture/workaround-audit.md` and the [Workarounds and suppressions](#workarounds-and-suppressions) rules above.
- Test layers, CI jobs, and real-data probes: `docs/architecture/testing-policy.md` and this file. The `scripts/verify.mjs` profiles do not replace e2e, mobile preflight, Expo Doctor, native builds, device proof, EF migration checks, or mirror probes.

`docs/architecture/development-standards.md` records every managed file's adoption decision and the update procedure.
