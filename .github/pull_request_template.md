## Agent

<!-- Which tool authored this PR? Examples: Grok, Claude Code, Codex, Cursor Composer -->

**Agent:**

## Summary

<!-- What changed and why: the problem and the resulting behavior. -->

## Testing

<!-- e.g. dotnet test QueenZone.sln --configuration Release -->

- [ ] `dotnet restore QueenZone.sln`
- [ ] `dotnet build QueenZone.sln --configuration Release --no-restore`
- [ ] `dotnet test QueenZone.sln --configuration Release --no-build`
- [ ] Coverage gate passed locally (`scripts/Test-CoverageGate.ps1 -Reports ./TestResults -BaseRef origin/main`; floors come from `development-standards.json`), or `node scripts/verify.mjs --profile dotnet --base-ref origin/main`
- [ ] If this PR changes `src/QueenZone.Mobile`: `npm ci` + `npm run preflight` (combined typecheck of app + tests via `tsconfig.test.json`, lint, unit tests, **Expo Doctor** — not app typecheck + Jest alone)
- [ ] Route/page tests avoid brittle CSS class or exact markup assertions unless markup shape is the contract
- [ ] If this PR touches EF migrations / `QueenZoneDbContext` / `Entities/`: `dotnet ef migrations has-pending-model-changes` passed, and CI **EF migrations (SQL Express mirror)** is green (or you ran `dotnet ef database update` against the SQL Express mirror locally). Production Azure SQL apply is `deploy.yml` migrate after merge.

### Failed or recovered checks

<!-- Follow docs/architecture/testing-policy.md#failure-triage. Include later CI failures.
Remove this subsection when no checks failed. Keep sensitive data out of evidence. -->

- First failure, commit, platform and evidence link or command
- Cause or unknowns, fix or tracking issue and owner
- Regression check, any retries and final result

## Legacy database checks

<!-- Were opt-in legacy SQL Server / provider probes run? State RUN or NOT RUN, with the reason. -->

- [ ] Not required for this change
- [ ] Ran with `RUN_LEGACY_DB_TESTS=true`
- [ ] Skipped (explain below)

## Verification

<!-- Required for PRs that change mobile screens/navigation/UI or web Pages/Views/wwwroot.
Declare affected docs/feature-map IDs. CI uploads web proof and a bot posts artifact links.
For mobile, dispatch mobile-device-smoke suite=proof at this branch for each feature, platform=both.
Evidence must match the current commit. Local paths and Not verified do not pass the gate.
Missing evidence requires an explicit maintainer waiver: label plus visible reason below. -->

- Feature ids:
- Command:
- Platform(s):
- Result:
- Proof: <!-- See the bot's Uploaded UI verification comment or paste its artifact links. -->
- Not verified:

<!-- Explicit maintainer waiver only: no-ui-verification label AND a visible, non-empty reason. -->
<!-- Verification-skip-reason: -->

## Review findings

<!-- Orchestrator pastes the reviewer's visible line + qz-finding tag verbatim (see .cursor/agents/reviewer.md). The gardener parses the tags. Leave empty when there are no findings. Nits also stay in Follow-up. -->

## Issue

Issue:

<!-- Required. Put one of these on its own line as plain text (N = an existing issue, not a PR).
     Never wrap the line in backticks or a code block — check-issue-link strips those,
     and GitHub will not auto-close from a code span.
     Correct: Relates to #1863
     Wrong: the same phrase inside backticks or a fenced code block.
     N must be an issue, not a pull request. The check fails if any keyword
     line (e.g. Relates to #N) references a PR. To mention a related PR,
     write it without a link keyword, e.g. Related PR: #1788.
     Closes / Fixes / Resolves close the issue on merge.
     Part of / Relates to do not.
     Issue-less PRs: apply the `no-issue` label. Dependabot is exempt.
     A prose "Implements #N" does not close the issue. -->

- Closes #N
- Fixes #N
- Resolves #N
- Part of #N
- Relates to #N

## Follow-up

<!-- Skipped checks (each with its reason), known limitations, and post-merge work -->
