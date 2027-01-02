# Testing Policy

## Objective

QueenZone Modern should have enough automated coverage to make the migration safe without making everyday development slow.

The first release is archive-first and visitor read-only, with news as the first protected editorial workflow. The highest-risk areas are:

- Legacy data mapping.
- Stable canonical URL behavior.
- Public/hidden content rules.
- News publication safeguards.
- Unsafe legacy HTML rendering.
- Deployment and configuration drift.
- Crawlable public pages.

Use a layered test suite. Keep the default local and CI test path fast, deterministic, and independent of the restored legacy database.

This document is QueenZone's own test and CI contract. The shared, project-neutral rules from the [development-standards](development-standards.md) kit are in [`docs/testing.md`](../testing.md), [`docs/coverage.md`](../coverage.md), [`docs/verification.md`](../verification.md), and [`docs/suppressions.md`](../suppressions.md). They still apply; this document adds the QueenZone layers, jobs, environments, and probes. Numeric coverage floors live only in `development-standards.json` (C#) and the `typescript.floors` file it names (mobile).

## Failure triage

Use this process for a failed check, a timeout or an unexpected cancellation. Record the first result even if the harness recovers automatically. A superseded run cancelled by design is separate from a test failure.

1. **Save the first attempt.** Record the commit under test, command or Actions run and attempt link, job, runner, platform, suite, failing step and a short sanitised error. Use `gh run view RUN_ID --attempt 1 --log-failed` for the original workflow attempt. Within a job inspect earlier invocations too. Keep credentials, session links, member data and raw logs out of PR text.
2. **Find where it stopped.** Compare the same revision, inputs and runner with a known good run. For Maestro, inspect `harness.log`, the first `attempt.json`, JUnit, screenshot, hierarchy and crash logs in the device artifacts before changing a selector. Distinguish a product defect, test or fixture defect, infrastructure failure, configuration or access problem, and unknown cause. A job that never acquired a runner has no app result. A selector miss alone cannot establish the cause.
3. **Act on the evidence.** Reproduce the failure with the smallest relevant test. Fix product or test defects at source. Show the test fails against the defect and passes after the fix, then rerun the affected suite. Record any unavailable control as NOT RUN with the reason. Preserve all required checks, journeys, coverage and proof. Never rerun an unchanged assertion or crash to obtain a pass. Allow bounded recovery only for a named infrastructure symptom. Keep its first failure, reason, attempt count and final result separate.
4. **Track what remains.** Search for the same failing step, selector or stack in existing issues. Link or reopen the matching issue on recurrence. For a distinct unresolved or recurring failure, file an issue with evidence, owner or responsible team, next investigation and review date. If filing is unavailable, include those details in the handoff. Keep unrelated causes separate. A green rerun alone leaves the diagnosis open. Apply the [correction hierarchy](../../AGENTS.md#correction-hierarchy) to repeat defects.
5. **Report before handoff.** Add the first result, evidence, classification, fix or issue link, and verification including any recovery to the PR and next agent's handoff. Update the record if CI fails later. Separate expected negative controls from unexpected failures.

For example, a missing `EXPO_WEEKLY_APP_CLIENT_ID` repository variable or a rejected App federation policy blocks the [weekly PR publisher](expo-weekly-update.md) before the dependency check. Report the blocked check, the public configuration name and the repository administrator or organization owner action. Check existing credential mappings and least privileges before proposing another token. Never print secrets, request values in chat, expand unrelated credentials or bypass the check. Verify the affected workflow after provisioning.

For a cancelled `Compile iOS Simulator app` (#2764, #2770), inspect the
original **compile** job and its check annotations. The Ubuntu result job
cannot establish the cause. A hosted allocation failure requires an unassigned
`macos-26` job with zero steps and GitHub annotations confirming both missing
runner acquisition and arm64 capacity. Save the original evidence first.
When this is the only problem on a current PR and local capacity is returning,
one targeted recovery can rerun the successful **Choose iOS runner** job
(`gh run rerun RUN_ID --job SELECTOR_JOB_ID`). Use its `databaseId` from
`gh run view RUN_ID --json jobs`. This reselects a runner and
rebuilds dependent jobs. Rerunning just the compiler would reuse the old
choice. Check the PR and queue state before acting. Never repeat a product
failure, duplicate an active build or change branch protection. A displaced
merge group needs the usual queue process.

## Test Layers

### Unit Tests

Use unit tests for pure logic with no web host, filesystem, network, or database dependency.

News agent library unit tests (discovery, triage, draft generation, OpenRouter, SSRF URL safety) live in `tests/QueenZone.NewsAgent.Tests`. Web HTTP integration, Razor composition, and admin UI tests stay in `tests/QueenZone.Web.Tests`. Prefer `QueenZoneWebApplicationFactory` for Testing-environment hosts instead of re-applying `UseEnvironment("Testing")` in every class.

Good targets:

- Slug generation.
- Canonical route generation.
- Canonical URL parsing.
- Pagination calculations.
- Content visibility rules such as `DISPLAY = 1`.
- Editorial publication rules for new news items.
- Date and metadata formatting helpers.
- HTML sanitisation helpers when they are introduced.

Unit tests must run on every build and in every pull request.

#### Repository contract tests

When a repository interface has both an in-memory implementation used by route tests and an EF implementation, put observable behavior in an abstract test class. Keep each `[Fact]` in that base class and derive one concrete class for the in-memory repository and one for EF over SQLite. The subclasses supply the repository and equivalent seed members; xUnit runs every inherited case against both implementations. See `PrivateMessageRepositoryContractTests` and `QuizQuestionSubmissionRepositoryContractTests`.

Assert results through the interface (ordering, paging, validation, state transitions, and visibility). Keep provider-specific checks such as SQL persistence, execution strategies, locking, and audit rows in the concrete class. If a behavior cannot pass for both, document the intentional difference beside its provider-specific test rather than silently duplicating or skipping the case. SQLite contract coverage does not replace the opt-in SQL Server probes for provider-specific mappings and writes.

Code coverage is reported for the default automated test suite. Treat coverage as a review signal, not as a replacement for useful assertions. New or changed pure logic should normally include targeted unit coverage, especially for canonical routes, pagination, visibility rules, date formatting, and HTML sanitisation.

#### Mutation testing

Mutation testing is an **opt-in check of assertion quality**. There is no minimum mutation score, required CI mutation job or recurring schedule.

Consider a small run when:

- Changing permissions, publication/visibility rules, validation or URL safety.
- Changing cache invalidation, concurrency or other complex branching.
- Refactoring logic where useful assertions are uncertain.
- Investigating repeated defects or high coverage that still misses incorrect behaviour.

A reviewer may request a targeted run. Agree the module and test scope, then run it or disclose the gap and reason in the PR. Reserve mutation runs for changes to tested logic; documentation, formatting and appearance changes alone do not justify one.

Use Stryker.NET for C# and StrykerJS for TypeScript/JavaScript. Run existing deterministic tests without production services or real databases. Mobile pure `.test.ts` files use Node's test runner; component `.test.tsx` files use Jest with `jest-expo`. Select the actual tests covering the module rather than assuming Jest includes both suites.

For each run:

1. Keep the source scope small and confirm the normal selected tests pass first.
2. Record the command/configuration, tool version, source commit, test selection, worker count, elapsed time and cache/setup conditions in the PR. Report killed, survived, uncovered, timed-out and invalid/excluded mutations separately.
3. Review survivors against observable behaviour. Recheck suspicious survivors without coverage optimisation where supported before accepting them as equivalent or reporting a test gap.
4. Strengthen assertions for meaningful gaps. Explain equivalent, unreachable or internal-cleanup mutations; record unresolved behavioural gaps and their follow-up. Do not add private-structure assertions, exclusions or suppressions just to improve a score. Existing suppression rules still apply.
5. Rerun the selected normal tests after cleanup. A mutation score does not replace coverage, integration tests, provider probes or browser/device verification.

Scheduled advisory runs or merge gates need a separate reviewed change, measured runtime on the intended runner and an agreed approach to survivors. The [October 2026 pilot assessment](mutation-testing-pilot.md) records the initial findings and costs; its selected-module scores are not repository-wide baselines.

#### Property-based tests

Use CsCheck for .NET, centrally versioned in `Directory.Packages.props` and referenced only by test projects and the shared test utility. Mobile TypeScript uses fast-check as a devDependency through the existing Jest and Node runners; mobile wiring comes in a later PR.

Write a property test for high-risk pure logic with a clear invariant: pagination tiling, slugs, HTML sanitisation, search normalisation and similar rules. Use an independent oracle, not the production implementation to calculate expected values. Example tests alone are not enough for these invariants. The `ArchivePagination.GetTotalPages` integer overflow (#2524) is an example of a bug that example tests missed and a property would have caught.

Use `PropertyRun` from `tests/QueenZone.TestUtilities` with a fixed per-property seed, 100 iterations by default and 1,000 for cheap properties such as pagination. `QZ_PROPERTY_SEED` overrides the seed to replay failures. Failure output includes the property name, seed and shrunk input. Random-seed runs are local or opt-in only. A failing seed found locally becomes a named example test next to the property.

Properties run in the existing unit jobs. Keep the total budget under 60 seconds and aim for about 2 seconds per property. Do not add a CI job or required check. A real bug found by a property gets its own bug issue and fix PR, with the property landing alongside the fix. Never loosen an invariant, add `Skip` or narrow a generator just to pass.

### Web Integration Tests

Use ASP.NET Core integration tests for route and page behavior. These tests should use fake, in-memory, or sample repositories by default so they can run in CI without SQL Server.

Good targets:

- `/` renders latest news.
- `/news` renders the news archive.
- `/news/{id}/{slug}` renders detail pages.
- Wrong slugs redirect to canonical slugs.
- Missing or hidden records return 404.
- Canonical URLs are emitted in page links.
- Basic health and error behavior.

These tests are the default place to cover user-visible route behavior.

#### Mutation abuse-control contract

`MutationEndpointInventoryTests` is an endpoint-data-source contract: after the
Testing host starts, it inventories `POST`/`PUT`/`PATCH`/`DELETE` routes and
requires a named rate-limit policy, a documented read-only classification, or a
typed persistent-control exception. See
[mutation-rate-limiting.md](mutation-rate-limiting.md) for how to classify a new
mutation. Evaluator logic stays in `MutationAbuseControlContractTests` (no
per-test `WithWebHostBuilder` host). Authentication alone is not throttling.

`appsettings.Testing.json` gives mutation policies a 1,000-request allowance so browser/device suites sharing a loopback IP do not consume each other's production-sized burst budget. Production defaults stay unchanged. `MutationRateLimitRouteTests` uses explicit low-limit host variants to verify rejection, partition isolation and Retry-After behaviour.

**Output cache:** environment `Testing` disables public HTML output caching so cases stay deterministic. Production-shaped hit/miss, compression, static-asset cache headers, and mobile-auth startup coverage share one Production-environment host via `ProductionHostCollection` / `ProductionHostFixture`. Tests that read cache or counting-repository state call `ResetAsync()` (start the host, evict output-cache tags, then zero counters). Fail-closed Production settings live on `ProductionHostSettings`; a different Production boot (for example no mobile signing key) is a named variant in `WebHostVariants.cs`, not a per-test host. No extra secrets or env vars are required for a normal `dotnet test` run.

Admin editorial routes also have a second HTTP integration layer that wires `EfAdminNewsRepository` and `EfNewsDiscoveryRepository` through SQLite (`AdminNewsEfRoutesTests`, `AdminNewsDiscoveryEfRoutesTests`). Use that layer for create/edit/publish/promote persistence checks that in-memory fakes cannot catch.

Negative antiforgery coverage belongs in the default HTTP integration suite: at least one admin news action and one discovery action should return `400` when `__RequestVerificationToken` is missing.

#### Behavior-first HTML assertions

For route/page integration tests, prefer assertions that change only when behavior changes.

- Prefer status codes, redirect targets, canonical links, and user-visible domain text.
- Prefer model/repository state checks after POST actions when possible.
- Avoid assertions on CSS class names unless the class itself is a product contract.
- Avoid exact raw markup snapshots for common tags (`<title>`, exact anchor shape, container `<div>` structures).
- If structure matters, parse and assert semantically (or use a shared helper) instead of brittle raw string fragments.

Examples:

- Avoid: `Assert.Contains("archive-pagination-prev is-disabled", body);`
- Prefer: `Assert.DoesNotContain(TestSiteConfiguration.PrevLink("/news"), pageOne);`

- Avoid: `Assert.Contains("<title>QueenZone news &#x2013; Page 2</title>", body);`
- Prefer: `TestHtmlAssertions.AssertPageTitle(body, "QueenZone news – Page 2");`

Exception: exact markup assertions are still appropriate when markup sanitization or security output is the contract under test (for example, ensuring disallowed attributes are stripped).

Parse with `TestHtmlAssertions` (backed by AngleSharp) rather than matching raw markup: `AssertPageTitle`, `MetaName` / `MetaProperty` / `AssertMetaProperty`, `LinkHref`, `Select` and `SingleElement`. They ignore attribute order, quoting and whitespace.

Do not read source files as text to assert on behaviour. If the text really is the contract (for example a hand-written SQL script that only runs on SQL Server, or an architecture rule that can't be reflected), narrow the test to that one thing and say why in a comment. Architecture rules should check types by reflection (constructor parameters, field types), as `AdminNewsActionLayeringTests` does. When a test needs a repo file, use `RepoPaths.Combine(...)`, and for a `SqlException` use `SqlExceptionFactory.Create(number, message)`; do not add local copies.

### Test naming

New tests use `Method_Scenario_Result` (for example `IncrementDownloadCountAsync_MissingAttachment_DoesNotThrow`). The codebase also has `sentence_case` and `PascalSentence` names; leave those alone, don't mass-rename, and follow the convention of the file you're editing only when it is the only one there. A test with no assertion must say what it expects, for example `Assert.Null(await Record.ExceptionAsync(...))`.

### Data Integration Tests

Use data integration tests for the real restored legacy SQL Server database. These are opt-in unless a controlled test database is available in CI.

Good targets:

- `NEWS_T` queries return only published rows.
- Archive ordering matches the intended legacy behavior.
- Direct SQL and stored procedure mappings populate the modern read models correctly.
- Raw SQL projections over legacy tables materialize successfully against SQL Server column types.
- Nulls, unusual characters, and legacy HTML do not crash the mapping layer.
- Oldest, newest, and sample records can be loaded for each migrated content area.

Gate these tests behind explicit configuration such as:

```text
RUN_LEGACY_DB_TESTS=true
ConnectionStrings__QueenZoneLegacy=...
```

Do not require these tests in normal CI until the project has a known, repeatable test database.

The legacy probes run automatically each night through
`.github/workflows/nightly-legacy-checks.yml`. This is separate from normal CI: it is not a PR gate,
does not block merges, and runs only on a schedule or through `workflow_dispatch`.

They run against a same-day SQL Express mirror on the self-hosted Windows runner.
`scripts/Sync-LegacyDbToSqlExpress.ps1` refreshes it from live Azure SQL via a `sqlpackage`
extract/publish. Transient live-DB TCP/transport drops (forcibly closed, connection reset,
transport timeout) retry the failed Extract or Publish phase a small fixed number of times;
exhausted retries fail the Sync job with a named TCP/transport error instead of a silent
cancel (#1453). Before reading production, the Sync job runs the script's process-wrapper self-test
under the Windows runner account and shell. It publishes into a staging database and replaces the
named mirror only after a successful publish and required-table check. A failed extract or publish
therefore leaves the previous mirror intact. Read probes then run from the macOS runner over the LAN.
`apply-ef-migrations-mirror` runs after Sync (in parallel with those read probes) and
before write probes so Express has pending EF columns that production Azure SQL may not
have yet (#1722). Self-cleaning write probes stay hard — they do not skip on a missing
EF column — and run locally on Windows after the read checks and that migrate pass:

| Probe surface | How nightly runs it |
| --- | --- |
| `EfAdminNewsRepositoryLegacyProbeTests` | Mac `legacy-read-probes` |
| `EfAdminPhotoRepositoryLegacyProbeTests` (read-only `PIC_FILES_T` / `PIC_CAT_T` admin reads) | Mac `legacy-read-probes` |
| `EfBiographyRepositoryLegacyProbeTests` (read-only `Q_BIO_LIST_SP` / `Q_BIO_DISPLAY_SP`) | Mac `legacy-read-probes` |
| `EfArticlesRepositoryLegacyProbeTests` (read-only legacy article archive queries) | Mac `legacy-read-probes` |
| `EfPhotoRepositoryLegacyProbeTests` (read-only public gallery SQL) | Mac `legacy-read-probes` |
| `EfFanPerformanceRepositoryLegacyProbeTests` (read-only `Q_STAGE_T` public reads) | Mac `legacy-read-probes` |
| `EfAdminFanPerformanceRepositoryLegacyProbeTests` (read-only `Q_STAGE_T` admin list/get) | Mac `legacy-read-probes` |
| `EfNewsFullTextSearchLiveProbeTests` (`EfNewsRepository.SearchAsync` via SQL Server full-text procedure) | Mac `legacy-read-probes`, with `RUN_NEWS_FTS_PROBE=true` |
| `EfSiteSearchFullTextSearchLiveProbeTests` (`EfSiteSearchService` via `dbo.SearchDocument_Search`) | Mac `legacy-read-probes`, with `RUN_SITE_SEARCH_FTS_PROBE=true` |
| `EfNewsRepositoryLegacyProbeTests` (read-only public archive/count/page/by-id/sitemap/decade + `LegacyNewsSchema` COL_LENGTH) | Mac `legacy-read-probes` |
| `ModernForumRepositoryLiveProbeTests` (`ModernForumRepository` category/topic/sitemap reads and real `SearchForumAsync`) | Mac `legacy-read-probes` |
| `EfLegacyForumRepositoryLegacyProbeTests` (read-only legacy `Q_FORUM_T` / topic / `Q_FORUM_*_SP` reads; topic surfaces skip when `Q_FORUM_TOPIC_T` is absent on the sync mirror) | Mac `legacy-read-probes` |
| `EfNewsSectionLiveProbeTests` public read Fact | Mac `legacy-read-probes` |
| `EfAdminNewsRepositoryLegacyWriteProbeTests` | Windows `legacy-write-probes` via `Probe-AdminNewsLegacyWrites.ps1` |
| `EfNewsSectionLiveProbeTests` `Admin_news_*` write Facts | Same script (rollback visibility + full lifecycle) |
| `EfNewsDiscoveryPromotionLiveProbeTests` | Same script (self-seeds disposable candidate, promote inside rollback, then deletes seed) |
| URL ingestion / private messaging / forum / content submission (incl. photo promotion → `PIC_FILES_T`) / member-account write probes | Dedicated Windows probe scripts |
| Real-data Playwright UI suite (see "Nightly UI Regression (Real Data)" below) | Windows + Mac `ui-e2e-realdata` via `scripts/Run-E2E.ps1 -Mode RealData` |

Their scripts reject Azure SQL, remote servers, and databases other than `queenzone_legacy_sync`. A
final marker scan fails the workflow if probe or leaked web-test residue remains. The optional full
URL fetch probe is manual through the workflow's `run_full_url_probe` input.

### Modern-Schema SQL Server Tests

`tests/QueenZone.SqlServerTests` covers modern EF-managed query paths that only run against a real
SQL Server — most commonly because EF Core's SQLite provider (used by the default `QueenZone.Web.Tests`
suite) cannot translate `DateTimeOffset` comparisons at all, not just in complex queries. Repositories
split those methods into an in-memory SQLite fallback (covered by `QueenZone.Web.Tests`, matches
default CI behavior) and a separate SQL-Server-only method with a short comment pointing here — see
`EfNewsSuggestionRepository.GetDashboardCountsViaSqlAggregateAsync` for the pattern.

Like `tests/QueenZone.Web.E2E`, this project is **not part of `QueenZone.sln`**, so the default
`dotnet test QueenZone.sln` (the local equivalent of the CI gate) stays DB-free. Unlike the opt-in
legacy data integration tests above, it does run on **every pull request** in CI — as its own job
(`sql-server-tests` in `.github/workflows/ci.yml`) against a throwaway `mcr.microsoft.com/mssql/server`
Docker service container, not the SQL Express mirror used by `ef-migrations` or the Azure SQL used by `deploy.yml` migrate. Its
coverage is merged into the same union report as the `test` matrix shards, so these methods count
toward both coverage gates like any other code.

Run it locally against SQL Server LocalDB (no container needed):

```powershell
dotnet test tests/QueenZone.SqlServerTests/QueenZone.SqlServerTests.csproj
```

Set `ConnectionStrings__SqlServerTest` to point at a different SQL Server instance (for example the
CI container's `Server=localhost,1433;User Id=sa;Password=...;TrustServerCertificate=True`) if LocalDB
isn't available. Each test creates and drops its own uniquely named scratch database, so tests can run
in parallel and never touch the legacy or Azure SQL databases.

#### Production SQL paths: no new SQLite branches (#1672)

Do not add another `IsSqliteDatabase()` branch or `[ExcludeFromCodeCoverage]` to get production SQL
through the SQLite suite. New reads use one SQL shape. When that shape cannot run on SQLite (legacy
tables, `DateTimeOffset` ordering, full-text), cover it in two places:

1. A test in `tests/QueenZone.SqlServerTests` that creates the tables it needs in a scratch database.
   For legacy tables, copy the column types from the mirror (`sys.columns` on `queenzone_legacy_sync`)
   so `smallint`, `tinyint` and nullable columns match production. It uses `ConnectionStrings__SqlServerTest`
   (LocalDB when unset).
2. A read-only probe in `QueenZone.Web.Tests` that returns early when `ConnectionStrings__QueenZoneLegacy`
   is unset, added to the nightly `legacy-read-probes` filter.

Worked examples, each of which removed `[ExcludeFromCodeCoverage]`:

- `EfAdminPhotoRepository` and `EfPhotoRepository`: `AdminPhotoRepositorySqlServerTests` and
  `PhotoRepositorySqlServerTests` share the mirror's picture DDL in `LegacyPhotoSchema`. Their probes
  are `EfAdminPhotoRepositoryLegacyProbeTests` and `EfPhotoRepositoryLegacyProbeTests`.
- `EfBiographyRepository`: `BiographyRepositorySqlServerTests` copies the legacy stored procedures
  verbatim. Its probe is `EfBiographyRepositoryLegacyProbeTests`.
- `EfNewsRepository` archive reads and `LegacyNewsSchema` COL_LENGTH probes:
  `NewsRepositorySqlServerTests` runs the production constructor against scratch `NEWS_T` typed from
  the mirror (including date-desc `ROW_NUMBER` dedupe). Its probe is
  `EfNewsRepositoryLegacyProbeTests`. Full-text is not installed in LocalDB or the CI container, so
  `NewsSearchSqlServerTests` asserts the migration's procedure SQL as a string, then runs that
  procedure with only the `FREETEXTTABLE` source swapped for LIKE. Real full-text matching stays with
  `EfNewsFullTextSearchLiveProbeTests` (`RUN_NEWS_FTS_PROBE=true`). There is no SQLite `LIKE`
  search branch.
- `EfSiteSearchService` (`dbo.SearchDocument_Search`): full-text is not installed in LocalDB or
  the CI container, so `SearchDocumentSearchSqlServerTests` asserts the migration's procedure SQL
  against the 2026-09-30 mirror `OBJECT_DEFINITION`, then creates it with only the
  `FREETEXTTABLE` sources swapped for LIKE. Scratch `SearchDocument` types and indexes come from
  that dump (`SearchDocumentSchema`). Rank caps, tribute filters, `#Page` paging, and
  `@TotalRecords` run as shipped. Real full-text matching stays with
  `EfSiteSearchFullTextSearchLiveProbeTests` (`RUN_SITE_SEARCH_FTS_PROBE=true`).
- `EfFanPerformanceRepository` and `EfAdminFanPerformanceRepository`: `FanPerformanceRepositorySqlServerTests`
  and `AdminFanPerformanceRepositorySqlServerTests` share the mirror's `Q_STAGE_T` DDL in
  `LegacyFanPerformanceSchema` (ad-hoc SQL only; no `Q_STAGE_*_SP` procs). Their probes are
  `EfFanPerformanceRepositoryLegacyProbeTests` and `EfAdminFanPerformanceRepositoryLegacyProbeTests`.
- `ModernForumRepository` and `EfForumWriteRepository` read-stat maintenance: base forum tables are
  `ExcludeFromMigrations`, so `ModernForumRepositorySqlServerTests` /
  `EfForumWriteReadStatsSqlServerTests` install a scratch schema from `docs/sql/004` / `006` plus
  later visibility, `nvarchar(max)`, sequence, and poll columns. Search substitutes only the four
  `FREETEXTTABLE` sources for LIKE. Real full-text matching stays with
  `ModernForumRepositoryLiveProbeTests`.
- `LegacyForumRepository`: `LegacyForumRepositorySqlServerTests` creates `Q_FORUM_T` from the sync
  dump and `Q_FORUM_TOPIC_T` / views from QueenZoneLocal (those objects are not on
  `queenzone_legacy_sync`), plus the sync `OBJECT_DEFINITION` of `Q_FORUM_VIEW_PAGE_SP` and
  `Q_FORUM_TOPIC_NEW_SP`. Its probe is `EfLegacyForumRepositoryLegacyProbeTests`.

The next excluded repository you touch should get the same pair before further edits.

When EF Core `SqlQueryRaw` maps legacy columns into typed row classes, do not rely only on in-memory route tests. The legacy schema uses many `smallint` and `bit` columns; SQL Server returns those as `System.Int16` and `bool`, not `int`. Either cast projected values to the row model type in SQL (for example, `CAST(Q_LINK_CAT_ID AS int) AS CategoryId`) and cover that SQL shape with a deterministic test, or run an opt-in read-only legacy database probe before deployment to prove the projection materializes.

For admin write checks, run `scripts/Probe-AdminNewsLegacyWrites.ps1` with `ConnectionStrings__QueenZoneLegacy` pointing to the local `queenzone_legacy_sync` SQL Express mirror and `RUN_LEGACY_WRITE_PROBE=true`. The script refuses other targets. It runs `EfAdminNewsRepositoryLegacyWriteProbeTests`, the `EfNewsSectionLiveProbeTests.Admin_news_*` write Facts, and the self-seeding `EfNewsDiscoveryPromotionLiveProbeTests` (promote inside a rolled-back transaction, then delete seed rows).

For private messaging IDENTITY `SortKey` and conversation write-lock checks, use the same SQL Express mirror with `scripts/Probe-PrivateMessaging.ps1` and `RUN_PRIVATE_MESSAGE_PROBE=true`. The script refuses Azure SQL and remote servers. The probe creates throwaway members, exercises concurrent first-sends and replies, asserts tip `LastMessageSortKey` consistency, and deletes the probe rows.

For modern forum thread/post writes (SQL Server sequences + read stats), use `scripts/Probe-ForumWrites.ps1` with `RUN_FORUM_WRITE_PROBE=true`.

For photo and article submission lifecycles (including photo-submission promotion into legacy `PIC_FILES_T` / `PIC_CAT_T`), use `scripts/Probe-ContentSubmissions.ps1` with `RUN_CONTENT_SUBMISSION_PROBE=true`. The promotion Fact self-seeds a disposable submission, writes a visible gallery row through `EfAdminPhotoRepository.CreateAsync` + `EfPhotoSubmissionRepository.PromoteAsync` (the repository path used by `PhotoSubmissionPromotionService`, without blob copy), asserts the `PIC_FILES_T`/`PIC_CAT_T` join, and deletes probe rows.

For member account create + external login, use `scripts/Probe-MemberAccounts.ps1` with `RUN_MEMBER_ACCOUNT_PROBE=true`.

For the member public activity feed (`/members/{id}`, `/following`), use `scripts/Probe-MemberActivity.ps1` with `RUN_MEMBER_ACTIVITY_PROBE=true`. This one is **read-only** — it seeds nothing and deletes nothing. It exists because the SQLite unit tests cannot cover the production ordering: SQLite cannot `ORDER BY` a `DateTimeOffset`, so it takes a client-side sort branch while SQL Server orders and pages the `UNION ALL` over `ArticleSubmissions` / `NewsSuggestions` / `PhotoSubmissions` server-side. Run it when changing that repository or the timestamp mapping of any source it reads.

For admin URL ingestion and run-request queue checks, use the same SQL Express mirror with `scripts/Probe-NewsAgentUrlIngestion.ps1` and `RUN_NEWS_AGENT_URL_INGESTION_PROBE=true`. Default mode exercises SQL queue, claim, and completion. Pass `-Full` to fetch a public URL and triage through the local worker stack; an optional `OPENROUTER_API_KEY` enables AI triage. Both modes delete their requests, heartbeats, and related discovery records before returning. The full mode never publishes.

### Migration And Content Validation

Each migrated content area needs validation beyond ordinary unit tests.

For every content area, produce a repeatable validation check or report that covers:

- Count of public legacy records.
- Count of rendered, imported, or projected modern records.
- Canonical URL coverage.
- Broken internal links and media references.
- Encoding and legacy HTML edge cases.
- Private, hidden, deleted, or moderated fields are not exposed.
- Spot checks for oldest, newest, and random records.

These checks may live as test projects, import-tool reports, or validation scripts, but the output must be readable enough to support a release decision.

### End-To-End Tests

UI PR evidence is enforced by the existing required `e2e-test` job after browser tests. Uploaded screenshots and passing reports must match the current PR head and declared features; only an explicit label-plus-reason waiver permits missing proof. See [the UI proof contract](ui-proof.md) for automatic uploads, PR links, native evidence and merge-queue checks.

Use Playwright for a small browser-level smoke suite once the UI has stable pages.

For agent-driven feature verification, use `pwsh -File scripts/Verify-Web.ps1 -Feature <web-feature-id>` on Windows. Add `-KeepRunning` for subsequent interactive inspection. This runs all mapped deterministic fixtures against an isolated Testing host and produces separate screenshot, behavioural-test, and visual-inspection statuses; zero tests or skips cannot pass. The [shared guide](../../.cursor/skills/verify-queenzone/SKILL.md) applies to all agents and describes browser-tool selection and evidence. `scripts/Run-E2E.ps1` remains the entry point for the full suite and its Deterministic, RealData, LiveSite and DevJourney modes.

The suite lives in `tests/QueenZone.Web.E2E` (not part of `QueenZone.sln`, so default `dotnet test QueenZone.sln` stays DB-free and server-free).

Good targets (covered or expanding):

- Homepage, news archive (including pagination), and news detail (canonical + body).
- Forum index, category, and topic (posts + breadcrumbs).
- Articles, biography, photography, and search (form submit, known result, type filter, empty state).
- Mobile viewport + open mobile nav menu.
- Curated high-value public and member pages: hard-fail 390px overflow, visible encoding artifacts, and skip-link keyboard access (#1597).
- axe-core accessibility smoke on those curated pages: **critical** always fails; **serious** fails unless a triaged legacy/UGC pair is listed in `AxeSeriousExceptions` (see [Axe serious policy](#axe-serious-policy)).
- Admin news list and create-draft flow with `X-Test-User-Email` test auth in the `Testing` environment.
- Editorial discovery promote → publish → public visibility journey.
- Forum post report → moderator review, including own-post denial and duplicate-report handling.

Keep the PR-gate end-to-end suite small. It should prove critical user journeys and browser behavior, not duplicate all route integration tests, and it must stay small, deterministic, and in-memory — see "Nightly UI Regression (Real Data)" below for the separate tier that intentionally trades that speed for real-data coverage.

On failure, tests write screenshots and Playwright traces under `test-results/e2e/` (gitignored). CI uploads that folder as an artifact when the e2e job fails.

#### Axe serious policy

The deterministic PR-gate axe smoke (`AccessibilitySmokeTests`) fails on **critical** and on **serious** WCAG 2 A/AA findings. Serious is fail-closed by default so chrome regressions cannot hide in log output.

Narrow exceptions live in `tests/QueenZone.Web.E2E/AxeSeriousExceptions.cs` as `(path prefix, rule id)` pairs. A prefix of `/` is exact-only. `*` is allowed only for a single already-triaged rule.

Current triaged rows:

- `*` / `color-contrast` — muted meta (`--text-muted`, 3.46:1 on white) and dark-band footer links (2.2:1). Design-token debt, not a new chrome regression. Raise the tokens in a design follow-up; do not reuse `*` for other rules.
- `/news/` / `link-in-text-block` — editorial/sample article HTML inlines links without underline.

Add a row only after triaging the finding as known design-token debt or **legacy/UGC content**. Allowed serious findings are still logged. New serious rules (button-name, link-name, and so on) still fail the PR gate.

The sampled live-site / nightly sitemap sweep (`SitemapPublicRouteSweepTests`) keeps the older **critical-only** axe rule and logs serious findings. That sweep stays read-only and sampled on purpose: promoting every archive URL to serious-fail or hard 390px overflow would make the PR gate brittle against legacy UGC (#1597).

#### Curated mobile layout and encoding gate

`CuratedPageLayoutSmokeTests` is the hard 390px / encoding / keyboard set. It is a small catalog in `CuratedLayoutPages` (home, news list/detail, forum index/topic, sign-in, messages, following). Overflow and unrendered HTML-encoding artifacts fail those tests. The sitemap sweep continues to log the same signals as `SOFT:` on sampled archive URLs and is not a PR merge gate.

CI `e2e-test` stays `scripts/Run-E2E.ps1 -Mode Deterministic`. Do **not** promote `RealData` (nightly mirror or live-site sweep), `DeployedAuth` (dev member cookie), or `DevJourney` (deployed DEV journey) to required PR checks. Those stay scheduled or on-demand.

### Browser route coverage

The feature map workflow compares every Razor Page with [browser-routes.json](../feature-map/browser-routes.json), including pages inside pending admin areas. Keep one row for each page and route template. Preserve constraints, optional parameters and catch-alls. Conventional Index pages have both the directory and Index routes. Feature aliases share the page's coverage. Handler links may open the parent form, while the inventory records the handler route itself.

Use `page-load`, `workflow`, `redirect` or `confirm-only` for the strongest behaviour actually asserted. Supply the exact suite and NUnit `Fixture.Case` name, including parameter values shown by `dotnet test tests/QueenZone.Web.E2E --list-tests`. A new exception requires a specific reason and a follow-up issue. Replace the exception fields when adding coverage. Keep file-level specs for Verify-Web. Reviewers should check that each named test actually exercises the route. Discovery verifies the reference, not the assertion's meaning.

For the independently reviewed PRs under #2816, `whenMapped` records a proposed exact replacement. Until the sibling feature mapping lands the route remains an exception. The mapping must name the same page and deterministic fixture, or the exact `realDataCases` method for that page (including explicitly listed `realDataPages`). Discovery fails if the case and mapping disagree. Once both have landed, flatten the replacement into the row and remove the exception fields. For new work add an unconditional case with its tests in the same PR.

- Run `node scripts/check-feature-map.mjs --routes` for the outstanding exceptions and changed routes. Use `--write` to refresh the generated feature index. It never approves routes automatically.
- Run `node --test scripts/check-feature-map*.test.mjs` and `dotnet test tests/QueenZone.Web.E2E -c Release --filter FullyQualifiedName~BrowserRouteCoverageTests` with the normal build licence. Discovery checks all suites without starting a browser, accessing SQL or running any mapped journey.

### Nightly UI Regression (Real Data)

> **Nightly UI regression (real data)** — extensive browser coverage against the SQL Express mirror in the `E2E` environment. Not a PR gate. Assertions must be shape-based, not content-based, because mirror data changes nightly. All writes must be marked `uie2e-` and self-cleaning, and covered by `EfLegacyProbeResidueTests`. The PR-gate e2e suite stays small, deterministic, and in-memory.

This is a second, separate layer from the End-To-End Tests above, sharing the same `tests/QueenZone.Web.E2E` project but running under the `E2E` hosting environment (real SQL Express mirror + test auth, see `AGENTS.md`) instead of `Testing` (in-memory). It runs nightly through `.github/workflows/nightly-legacy-checks.yml`, not on pull requests.

`SitemapPublicRouteSweepTests` (`[Category("RealData")]`, `[Category("ReadOnly")]`) discovers URLs at runtime from `/sitemap.xml` (sampling first/last/seeded-random per section, capped and logged for reproducibility), plus a fixed list of routes not in the sitemap, and asserts page *shape* rather than content — HTTP 200, a single non-empty `<h1>`, a single matching canonical link, and no actionable console errors. Horizontal overflow at 390px and unrendered HTML-encoding artifacts are **logged as `SOFT:`** on this sweep so legacy archive UGC cannot fail the nightly or live-site job (#1597); those signals hard-fail only on the curated Deterministic catalog. It also checks the negative cases (unknown path → styled 404, stale slug → redirect) and runs the axe-core **critical-only** check on one representative page per section (serious findings are logged). It performs no writes and passes with `E2E_READONLY=true`, so the live-site job can reuse it unchanged.

**Live-site read-only public sweep** (`.github/workflows/livesite-readonly-sweep.yml`, issues #551 / #2195): its own scheduled workflow (06:23 UTC daily, plus `workflow_dispatch`) on the Mac runner against `https://www.queenzone.org` via `scripts/Run-E2E.ps1 -Mode LiveSite`. Separate from `nightly-legacy-checks.yml` so it needs no database and does not wait on mirror sync. A first job `deploy-quiet-gate` polls `deploy.yml` run state (any unfinished status, or completed in the last 10 minutes) for up to 30 minutes instead of sharing a concurrency group with production deploy — GitHub keeps one pending slot per group, so a queued sweep could cancel a queued release tag. `deploy.yml` stays untouched. If the bound is hit the sweep job is skipped (grey) with a `::warning::`, not failed or run mid-deploy. Manual dispatch can set `ignore_deploy_gate`. Before `Run-E2E`, the sweep waits up to 5 minutes for `/warmup` to return 200 (hard fail with `Production /warmup not ready` if not). That mode sets `E2E_READONLY=true`, filters to `TestCategory=RealData&TestCategory=ReadOnly` (currently `SitemapPublicRouteSweepTests` + `LiveSiteMediaCdnTests` + `*LiveSiteContentApiTests`), refuses a localhost base URL, and caps NUnit to one worker so production rate limiting is not tripped. Write-capable RealData fixtures throw at setup under `E2E_READONLY` (`RealDataWriteGuard`). In LiveSite mode only, a 5xx main-document response or Playwright navigation timeout is rechecked once after `/warmup` is 200 again (bounded ~3 minutes, at least ~90s since the failure) with the same asserts; 4xx, shape, and assertion failures are not retried, and there are no blanket `--retry` / timeout bumps. Sitemap HTTP fetches and Playwright `goto` still retry once immediately on `TaskCanceledException` / socket cancel (connection reset, `ERR_EMPTY_RESPONSE`, and the rest of the #1543 class) when `E2E_READONLY` is set — same spirit as the #1432 harness retry. Playwright navigation timeouts are not part of that immediate goto retry; they use the warmup recheck. The 120s sitemap discovery budget and shape asserts stay unchanged, and nightly RealData does not retry (#1543). Failures are production/CDN signal (messages prefix `PRODUCTION LIVE-SITE`), not mirror/code-path signal — continuous only, never a PR gate.

**Deployed dev member authentication** (`.github/workflows/dev-member-auth-e2e.yml`, issue #1594) runs daily at 07:00 UTC and on demand against `https://dev.queenzone.org`. It uses the synthetic member from the curated dev snapshot and its password from Bitwarden. It checks anonymous access, password sign-in, cookie persistence across reload, sign-out, and denial after sign-out.

This is a separate `DeployedAuth` Playwright category, not a PR gate or production test. The target guard accepts only the exact dev HTTPS origin. The fixture records no Playwright trace or screenshot because those could contain the password form.

The workflow skips scheduled runs with a summary while `DevSnapshot__Ready` is false; a manual run fails early in that state. Repository variable `BITWARDEN_DEV_AUTH_E2E_SECRETS` maps only the existing `DEV_SNAPSHOT_MEMBER_PASSWORD` Bitwarden secret. A planned Google OAuth job ([#1614](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/1614)) will use a separate repository variable `BITWARDEN_DEV_AUTH_GOOGLE_E2E_SECRETS` (see [`docs/bitwarden-secrets.md`](../bitwarden-secrets.md)); values are not live until a dedicated 2FA-off Google account exists.

**Deployed DEV journey** (`.github/workflows/dev-journey-e2e.yml`, issue #2170) is the third production tip gate. It is a sibling workflow, not a second job inside `dev-member-auth-e2e.yml`. The `DevJourney` Playwright category runs against `https://dev.queenzone.org` only (`DeployedAuthTarget.RequireDevUrl`), never starts a local app, and is filtered as `TestCategory=DevJourney` with a single NUnit worker. Local/docs entry is `scripts/Run-E2E.ps1 -Mode DevJourney`; Actions may call `dotnet test --filter TestCategory=DevJourney` the same way DeployedAuth does. The fixture signs in once in `[OneTimeSetUp]` with the shared helper (`DeployedAuthTarget.MemberEmail` + `DEV_AUTH_E2E_PASSWORD`), asserts signed-in chrome, and reuses that Playwright storage state for every test context. Each test `[SetUp]` opens `/` and hard-expects the Sign out button; if the session is gone it fails rather than signing in again. It does not re-assert the full sign-in/reload/sign-out matrix — that remains the DeployedAuth tip gate. It then discovery-walks home (200, one non-empty `h1`, Latest-news chrome, env banner must not say `LOCAL`), search (query taken from live DEV content, not Testing seed titles), the first real `/forum/topic/…` link, `/articles`, and `/discography` (`DiscographyRoutes.GetIndexPath()`). Fixtures are not marked `RealData`, `ReadOnly`, `Deterministic`, or `DeployedAuth`, so LiveSite and the PR gate cannot pick them up.

Write coverage is skipped for Ship A: the curated DEV snapshot is shared across tip runs and `refresh-dev-snapshot`; a forum or private-message write would race other tip gates and pollute the snapshot. Nightly RealData keeps write probes. Revisit only with an idempotent, uniquely-prefixed probe that self-deletes.

Password / artifact rule matches DeployedAuth: no Playwright trace or video that could capture the password form. Failure screenshots are taken only after sign-in, on journey pages. The workflow fetches the same `BITWARDEN_DEV_AUTH_E2E_SECRETS` mapping as member-auth. It skips scheduled runs with a summary while `DevSnapshot__Ready` is false; `workflow_dispatch` fails loud when Ready is false or the connection is missing; when Ready is true, a failed journey fails the run.

### Production tip gates

A `v*` tag (or a production `workflow_dispatch` of `deploy.yml` against that same `v*` tag) is allowed only when **all three** tip gates are green on the **exact deploy SHA**. No waives. The process, override path, and rollback steps live in [`docs/release/README.md`](../release/README.md). `scripts/release/check-gates.mjs` is the fail-closed enforcer in `deploy.yml`; it is not a pull-request check.

1. **Nightly RealData** — local Playwright host + SQL Express mirror (`.github/workflows/nightly-legacy-checks.yml`, `Run-E2E.ps1 -Mode RealData`). Unchanged: full prod-shaped data, including write probes.
2. **DEV member-auth** — `DeployedAuth` / `.github/workflows/dev-member-auth-e2e.yml` against `https://dev.queenzone.org`. Dedicated password and cookie matrix.
3. **DEV journey** — `DevJourney` / `.github/workflows/dev-journey-e2e.yml` against `https://dev.queenzone.org`. Azure-hosted chrome (App Settings, cookies, HTTPS, CDN, snapshot connection).

None of these is a required pull-request check (#1597). CI `e2e-test` stays Deterministic.

`*LiveSiteContentApiTests` are five HTTP (not Playwright page) shape-sweep fixtures split by discovery/OpenAPI, content lists/details, photo galleries, forum topics, and unknown-path Problem Details. They share the abstract `LiveSiteContentApiTestBase` and remain `RealData` + `ReadOnly`. Together they cover the shape of the public mobile JSON API: discovery document, OpenAPI, `/api/v1/content/*` list envelopes, one detail per resource using an id from that list (never hardcoded), and Problem Details 404 for an unknown `/api/v1` path. They do not call `/api/v1/auth` or `/api/v1/admin`. The same fixtures also run in the nightly RealData suite against the SQL Express mirror. In-memory contract tests stay in `QueenZone.Web.Tests` (`ApiV1RoutesTests`, `ContentApi*Tests`). Post-deploy smoke (`scripts/Smoke-LiveSite.ps1` / `scripts/Invoke-PostDeploySmoke.sh`) hits `GET /api/v1` and one content list as a cheap deploy canary.

`CommunitySubmissionWorkflowTests` (`[Category("RealData")]`, write-capable — **not** `ReadOnly`) covers the member-facing content submission pipeline against the SQL Express mirror: photo submission (title, description, category, upload) through to a Pending status badge on `/account/my-submissions`; article submission through the shared Quill editor (`Shared/_RichTextEditor.cshtml`) including an attached cover image, through to a Submitted status; news suggestion submission through to the admin suggestion queue (`/admin/news-suggestions`) as Pending; trivia fact submission through to `/account/my-submissions?tab=trivia` and `/admin/trivia-submissions`, plus one reject that persists for the member; fan-performance submission through to `/account/my-submissions?tab=performances` and `/admin/fan-performance-submissions`, plus one reject (approve/publish is out of this fixture — it would write `Q_STAGE_T` and copy audio); an account settings display-name change that persists across a subsequent submission; and one validation case per form (missing required field or wrong-type upload), asserted on the user-visible `asp-validation-for` copy. It seeds a real `MemberAccounts` row per test via direct EF access (`QueenZone.Data`, referenced only by the E2E project, not the web app) before impersonating that member with `X-Test-Member-Id`/`-Name`/`-Email`, since the submission and account pages look the member up through `MemberAccountService`/the submission repositories rather than trusting the test-auth claim alone. Every row it creates carries a `uie2e-{runId}-{fixture}-{n}` marker (`RealDataMarkers`/`RealDataPageTest`); teardown deletes them via the same EF context, and `EfLegacyProbeResidueTests` in `QueenZone.Web.Tests` also scans for that marker as a nightly backstop (including `TriviaFactSubmissions` / `FanPerformanceSubmissions` and their audit logs).

`ForumBlockWorkflowTests` uses two marked mirror member accounts to create a thread through the browser, block its author from the post actions, and verify the post stays collapsed after reload. Teardown removes the thread, block, and members; the nightly residue check catches any leaked markers.

Run it on demand with `scripts/Run-E2E.ps1 -Mode RealData` (requires `ConnectionStrings__QueenZoneLegacy` pointing at the local SQL Express mirror; see `docs/architecture/self-hosted-e2e-runner.md`). RealData applies pending EF migrations to that mirror before the E2E host starts (`dotnet ef database update` in `Run-E2E.ps1`, plus `E2EMirrorMigrationHostedService` at E2E startup). Sync/skip_sync copies production Azure SQL and can leave Express without modern tables such as `QuizSprintRuns`; the nightly workflow also has a Windows-only `apply-ef-migrations-mirror` job before the OS matrix. Nightly runs the suite on both self-hosted runners (`ui-e2e-realdata` job, one shard per OS) so the UI suite itself gets coverage on both operating systems, even though the mirror database only lives on the Windows box.

#### Selector conventions

The [behavior-first principle](#behavior-first-html-assertions) for HTML integration tests applies to Playwright locators too, with one addition specific to browser-level tests: prefer, in order —

1. **`GetByRole`** (with an accessible name) — matches how a user or assistive tech finds the element and survives markup/styling refactors.
2. **`data-testid`** — add one to the markup when role-based targeting isn't specific enough (e.g. picking one of several similar rows, or targeting a third-party widget's internals). This is a project-owned contract: renaming or removing it is a deliberate, reviewable change, unlike a CSS class that can shift for styling reasons alone.
3. **Project-owned CSS classes** (e.g. `qz-*`, `admin-*`) — acceptable when the class is effectively a stable hook, but prefer promoting it to a `data-testid` if the test starts chaining `.Filter(HasText: ...)` or nested class selectors to disambiguate.

Avoid:

- Selecting on **third-party library internals** (for example Quill's own `.ql-editor` class). A library upgrade can rename or restructure these with no relation to a code change in this repo. Tag the element you actually need with `data-testid` instead — see `quill.root.setAttribute("data-testid", "rich-text-editor")` in `wwwroot/js/editor/rich-text-editor.js`, used by `Page.Locator("[data-testid='rich-text-editor']")` across `tests/QueenZone.Web.E2E`.
- **Full-sentence `GetByText` matches on product copy** (e.g. a whole validation or confirmation message). A copy edit unrelated to the behavior under test then breaks the test. Prefer matching a shorter, structural fragment, or asserting via a `data-testid`d status element instead of the sentence itself.
- Deeply chained locators that combine several fragile signals at once (class → text filter → nested class) — each link is a separate way for the test to break for reasons unrelated to the behavior it's meant to prove.
- **Substring accessible-name matches on short words that also appear in the chrome.** Playwright's `GetByLabel("Message")` and `GetByRole(..., Name = "Message")` match `aria-label="Messages"` (and `Messages, N unread conversations`) unless you pass `Exact = true`. The signed-in masthead always exposes that control, so compose/reply fields must use a unique role — typically `GetByRole(AriaRole.Textbox, new() { Name = "Message", Exact = true })` — not `GetByLabel("Message")`. The PR-gate Deterministic suite never renders the compose textarea next to that masthead icon (no in-memory recipient), so this class of collision only shows up in nightly RealData. After changing RealData locators, dispatch `nightly-legacy-checks.yml` with `skip_sync=true` and `category_filter` set to the fixture instead of waiting for 03:00 UTC.
- **Bare JavaScript expressions in `WaitForFunctionAsync` / `Evaluate*Async`.** Pass a function (`"() => navigator.serviceWorker.controller !== null"`), not an expression. Playwright re-`eval`s a bare expression on every `WaitForFunctionAsync` poll, and polls after the first are blocked by the site's nonce CSP (`EvalError: ... 'unsafe-eval'`), so the test fails only when the condition isn't already true. `PlaywrightEvaluationGuardTests` enforces this.

### Frontend performance checks (advisory)

Use Lighthouse via `scripts/Measure-FrontendPerformance.ps1` when a change may affect end-user load cost on public pages (homepage, news, forum).

**How often:** not every PR and not daily CI. Run **before/after** frontend or static-asset changes; optionally after deploys that touch the public shell; optionally about **quarterly** for drift. Skip pure backend/docs/test work. Full cadence table: `docs/performance/frontend-performance-checks.md` (section **When to run**).

Good targets:

- LCP, CLS, total transfer size, and request count on key public routes.
- Before/after summaries attached to performance-related pull requests.
- Optional repeat-load pass when validating cache headers or static asset changes.

These checks are **opt-in and advisory**. They are not a merge-blocking CI gate. Documented budgets live in `docs/performance/frontend-performance-budgets.json`. Workflow detail: `docs/performance/frontend-performance-checks.md`.

```powershell
powershell -File .\scripts\Measure-FrontendPerformance.ps1 -StartLocalApp -FormFactor mobile
```

## Continuous Integration

Every pull request must run (local equivalent of the CI gate):

```powershell
dotnet restore QueenZone.sln
dotnet build QueenZone.sln --configuration Release --no-restore
dotnet format QueenZone.sln --verify-no-changes
dotnet test QueenZone.sln --configuration Release --no-build
```

CI enforces formatting against the root `.editorconfig` via `dotnet format … --verify-no-changes` in its own `format` job (runs in parallel with `build`/`test`, not as a step inside `build` — see "Other CI jobs" below). If that step fails, run `dotnet format QueenZone.sln` locally and commit the result.

Line endings: `.editorconfig` requires CRLF. Root `.gitattributes` sets `* text=auto eol=crlf` so Linux CI and Windows agents share the same working-tree endings. Without that, Linux checkouts stay LF and fail `ENDOFLINE` while Windows with `core.autocrlf=true` stays green.

CI also collects coverage from the deterministic test suite (merged across Web.Tests shards) and publishes an HTML/Cobertura report artifact. The coverage report is expected to help reviewers spot untested risk.

### Pull request and merge-group checks

`ci.yml` runs on `pull_request` and on `merge_group.checks_requested` for `main`.
The latter checks GitHub's temporary combined commit, possibly containing multiple
PRs. `changes` compares `origin/main...HEAD` and classifies the union of changed
paths. Docs-only candidates use success stubs for required test and mobile check
names; mobile-only candidates run mobile gates without the web suite; web and
migration candidates run their respective gates. A manual `workflow_dispatch`
run conservatively enables all gates. `scripts/Test-MergeGroupChangeRange.sh`
checks the docs, mobile, web, migration, and multi-PR path cases.

The global and changed-line C# coverage gates apply to web changes in
both event types, and the gate fails if its base is missing or is not an
ancestor of the checked-out commit. Merge groups (and manual runs) pass
`origin/main`, so a candidate must provably contain `main` and the diff covers
every PR in the group. Pull requests pass `github.event.pull_request.base.sha`
instead: the `refs/pull/N/merge` checkout is built against that base, while the
full-history fetch sees the current `origin/main`, which may already have moved
on. Comparing a PR with the live `origin/main` failed the ancestor check whenever
another PR merged in between, so a moving `main` alone must not fail `coverage`.
A merge-group
run uses the queue SHA for its build stamp. The SQL Express migration job runs
for same-repository PRs and merge groups when migration paths change. Each
queue SHA has its own concurrency group so a later candidate cannot cancel a
required check already running. Artifact cleanup only deletes artifacts from
its own run. Dev and production deploy workflows have no `merge_group` trigger.

The organization-owned, exact `main` branch protection rule requires a pull
request and merge queue, with strict up-to-date branches disabled because the
queue tests each candidate on the latest base. The queue uses squash, build
concurrency 3, a maximum of three PRs per merge, a 120-minute required-check
timeout and the all-green strategy (observed 28 December 2026). Its minimum
merge count is 1, with no additional wait. Overlapping groups can contend for
the same Mac. The [iOS selector](self-hosted-e2e-runner.md) rechecks a busy
eligible runner before hosted fallback for PR and merge-group builds (#2764).
The rule retains admin enforcement, forbids force pushes and deletions, and
requires the following GitHub Actions checks (source App ID `15368`): `build`,
`test (0)`, `test (1)`, `sql-server-tests`, `coverage`, `smoke-test`,
`e2e-test`, `Verify formatting`, `Small test projects (Tools/Storage/NewsAgent)`,
`Mobile typecheck and unit tests`, `Mobile Android build`, and `Mobile iOS build`.
The workflow also runs `test (2)` through `test (5)` and conditionally runs
`ef-migrations`, `Mobile API consumer contracts`, and `Design token sync check`;
those names are not in the required list. Re-read the live rule when changing
CI because check names or sources can change.

Use `gh pr merge --auto --squash` while PR checks are pending, or
`gh pr merge --squash` after they pass. GitHub then places the PR in the queue
and checks the temporary merge-group SHA. The PR page's **Remove from queue**
control withdraws a queued PR. Changing its head branch also removes it and
restarts checks. A failed, timed-out, or conflicting merge group leaves the PR
unmerged and records the reason in its timeline; inspect the run, fix the
cause, and enqueue it again. Avoid queue jumping because it rebuilds later
candidates. A merge-group event never deploys; the merged `main` push starts
the normal dev deploy once. Production remains tag/manual only.

If a queued PR waits for a check, inspect the merge-group run and its `changes`
output, then compare the exact required check name and GitHub App source in the
`main` branch rule with the job or success stub. A missing run usually means
the `merge_group` trigger is absent or the workflow on the queued commit does
not contain it. A missing job can mean its condition skipped it without a
matching success stub. Requeue after fixing the workflow; do not remove a
required check to get a candidate through.

### CI test sharding (Web.Tests)

`QueenZone.Web.Tests` dominates suite wall-clock (~85%). CI runs it as **mixed shards** in parallel so each GitHub-hosted runner keeps a blend of light unit tests and heavier `WebApplicationFactory` tests.

| Piece | Role |
| --- | --- |
| `scripts/Get-WebTestShardFilter.ps1` | Discovers `*Tests` classes and assigns them with greedy balance. Checked-in observed class durations take precedence; new classes fall back to case count × host-kind heuristics. Emits an xUnit `--filter`. |
| `scripts/Invoke-WebTestsShard.ps1` | Runs one shard's filtered Web.Tests (`-SmallProjectsOnly` runs just the Tools/Storage/NewsAgent projects instead) |
| `scripts/Update-WebTestDurations.ps1` | Merges shard TRX timings into a noise-damped class-duration map. CI uploads the suggested map (`web-test-class-durations-<run id>` artifact from the `coverage` job); commit it to `scripts/web-test-class-durations.json` when shard times drift apart or after large test changes. Without that file every class falls back to heuristics and shards skew badly (330s vs 630s in September 2026). |
| `.github/workflows/ci.yml` jobs `test` + `small-projects-tests` + `coverage` | Matrix `shard: [0, 1, 2, 3, 4, 5]` for Web.Tests, a separate parallel job for the small projects, then merge Cobertura, update observed timings, and run the coverage gate |

The `build` job uploads `src/**/bin/Release`, `tests/**/bin/Release`, and `src/QueenZone.Web/obj/Release`. Keep PDBs — Coverlet maps executed lines from them, so a `--no-build` shard without symbols collapses global coverage. Keep `*.xml` — NewsAgent tests copy fixture XML into the output directory and `--no-build` shards read those files from disk. Shards must keep the QueenZone.Web `obj` tree — ASP.NET Core’s `WebApplicationFactory` resolves compressed static web assets under `src/QueenZone.Web/obj/.../compressed/`. Uploading only `bin` causes `DirectoryNotFoundException` in Development-environment host tests (for example `StaticAssetCacheHeadersTests`). Other project `obj` trees are not required for `--no-build` shard runs.

**Do not** split CI as “all unit tests in job A / all WAF integration tests in job B”. That was measured in [#442](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/442) and **regressed** wall-clock: isolating every `WebApplicationFactory` host onto one runner increases contention, and that job became slower than the old single-suite run. Mixed shards are required.

**Local development:** keep using `dotnet test QueenZone.sln` (full suite, no filter). Sharding is a CI wall-clock optimization, not a new project layout. To inspect or time shards locally:

```powershell
powershell -File ./scripts/Get-WebTestShardFilter.ps1 -SelfTest
powershell -File ./scripts/Get-WebTestShardFilter.ps1 -ShardCount 6 -List
dotnet build QueenZone.sln --configuration Release
powershell -File ./scripts/Invoke-WebTestsShard.ps1 -ShardIndex 0 -ShardCount 6 -NoBuild -NoRestore
# ...repeat for -ShardIndex 1 through 5
powershell -File ./scripts/Invoke-WebTestsShard.ps1 -SmallProjectsOnly -NoBuild -NoRestore
```

(issue #496: the small projects used to ride along on shard 0, making it consistently slower than shard 1 even though the Web.Tests weight split itself was even. `-SmallProjectsOnly` now runs them as CI's own parallel `small-projects-tests` job instead. A later even class-weight split still parked every `Admin*EfRoutes` host on shard 1 because they all had weight 5 and sorted together; case-count × kind multipliers exist so those hosts spread.)

When adding Web.Tests classes: no shard manifest to update — discovery is automatic. Prefer `QueenZoneWebApplicationFactory` for HTTP tests; keep true unit tests free of `WebApplicationFactory` so they stay cheap filler in every shard.

#### Web.Tests host sharing (final pattern)

Default is **one host per class** via `IClassFixture<TFactory>` (xUnit v2: classes run in parallel, tests inside a class stay serial). Do not call `factory.WithWebHostBuilder(...)` or `new QueenZoneWebApplicationFactory(...)` inside a test or constructor — xUnit constructs the class once per test, so that boots a new host for every case.

- **One variant:** take that factory type as the class fixture (`QueenZoneWebApplicationFactory`, `ExternalCookieWebApplicationFactory`, `InspectableBlobWebApplicationFactory`, an `AdminEf*` factory, and so on).
- **Two or more variants:** take `IClassFixture<WebHostVariantCache>` and `variants.Get(WebHostVariants.NamedVariant)`. Every variant is a `static readonly WebHostVariant` in `WebHostVariants*.cs`. Service swaps live in `HostServiceProfile` / `WebHostVariants.Apply`. There are no `Action<IServiceCollection>` keys and no ad-hoc lambdas in tests.
- **Production environment cases** share one host through `[Collection(ProductionHostCollection.Name)]` / `ProductionHostFixture`. That is the only shared collection.
- **Per-test isolation:** create rows with `TestIds.For(...)`. Assertions look at the test's own ids (`Assert.Contains`, deltas), not global counts. Classes that read mutable singletons call `IResettableHostFixture.ResetAsync()` from `IAsyncLifetime.InitializeAsync`. `ResetAsync` clears in-memory members, device tokens, blobs (`InMemoryBlobStorageBackend` / `MemoryBlobUploadService`, restoring any seeded blobs), forum write rows, search/editorial stores, recorders, fake clocks, and output-cache tags.
- **Shard weights:** `IAsyncLifetime` on an in-memory reset class is ordinary WAF weight. Only real EF/SQLite hosts (`UseSqlite`, `AdminEf*` factories, `Admin*EfRoutesTests`-style classes) get the heavy EF-WAF multiplier.
- **Guard:** `scripts/Test-WebHostConstruction.ps1` plus shrink-only `config/web-host-allowlist.txt`. The only remaining private-host exception is `AdminSearchIndexTests` (it owns the in-process search-reindex job singleton). Do not add allowlist rows.

`QueenZoneWebApplicationFactory.WithServices` and per-test host constructors are gone. New testing configuration is a named `WebHostVariants` entry, not a lambda.

If CI wall-clock grows again, prefer (in order): thin theory-heavy smoke HTTP tests; raise `ShardCount` / matrix size with the same mixed algorithm; paid larger runners. Avoid unit-vs-WAF project splits and raising xUnit `maxParallelThreads` (more threads worsened contention in #442). Smaller parked ideas (format `--include`, EF migrations bundle, extra shards today) live in [#657](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/657).

### Coverage gates (enforced on pull requests and merge groups)

Implemented in `scripts/Test-CoverageGate.ps1` and invoked from the `coverage` job in `.github/workflows/ci.yml` after all `test` matrix shards finish. The gate unions every `coverage.cobertura.xml` under the downloaded results (see the script’s union logic).

| Gate | Threshold | What it measures |
| --- | --- | --- |
| **Global line coverage** | `dotnet.globalLine` | Line coverage across the union of Cobertura reports from all shards / test projects |
| **Changed-line coverage** | `dotnet.changedLine` | Coverable `.cs` lines added or modified in the PR or combined queue diff against `main` |

Rules:

- The thresholds live in `development-standards.json`. The gate reads them when `-GlobalLineThreshold` / `-ChangedLineThreshold` are omitted, and neither CI nor the documented local commands pass them. Raising a floor is a reviewable edit to that file; lowering one needs an explicit justification.

- Changed-line coverage is computed from `git diff <base>...HEAD` for `*.cs` files only, where `<base>` is the PR event's base SHA on pull requests and `origin/main` on merge groups (see [Pull request and merge-group checks](#pull-request-and-merge-group-checks)). Locally, pass `-BaseRef origin/main` after `git fetch origin main`.
- Only lines that appear in the Cobertura report count as coverable. Non-executable lines, some boilerplate, and excluded files do not count.
- If a candidate changes no coverable C# lines, the changed-line gate is skipped.
- `coverlet.runsettings` excludes `**/obj/**/*.cs` and `**/Migrations/**/*.cs` from coverage collection.

These gates are guardrails, not a replacement for useful assertions. New or changed pure logic should still normally include targeted unit coverage, especially for canonical routes, pagination, visibility rules, date formatting, and HTML sanitisation.

### Mobile coverage gates (#871)

`npm test` coverage is a third layer, not a substitute for consumer contracts or device smoke:

```text
npm test coverage (#871)  ≠  #869 contracts  ≠  #872 Maestro smoke
```

Contracts (`npm run test:api-contracts` / `mobile-api-contracts`) and Maestro device smoke (#883) stay **out** of these totals. Do not fold host-backed contract execution into the coverage gate.

**Collection.** `src/QueenZone.Mobile` runs two host-free suites. Both contribute:

| Suite | Runner | Report |
| --- | --- | --- |
| Pure TypeScript | Node test runner (`*.test.ts`) | `coverage/node/lcov.info` (V8 / `--experimental-test-coverage`) |
| Component / hook | Jest + `jest-expo` (`*.test.tsx`) | `coverage/jest/coverage-final.json` + Cobertura |

Jest `collectCoverageFrom` includes every production `src/**/*.{ts,tsx}` file, not only modules a test imported. Narrow exclusions only: `*.test.ts(x)`, `src/test/**` fixtures, `*.d.ts`, and generated native (`ios/` / `android/`). Screens, session, API clients, and hooks stay in the totals.

The merged aggregate overlays Node/V8 hits onto the Jest/Istanbul coverable universe (union by file and line; do **not** sum overlapping reports). V8 emits a DA row for almost every physical line; a naive union of those line sets with Istanbul statements inflates global % because well-tested files gain extra covered V8 lines while untested screens keep only Istanbul's smaller uncovered set. Job summaries always publish **separate** suite totals **and** the merged aggregate. Never drop a suite to inflate the number. Missing or malformed reports fail closed.

**Enforcement.** Floors live in `scripts/mobile-coverage-floors.json`, which `typescript.floors` in `development-standards.json` names, and are applied by `scripts/Test-TypeScriptCoverageGate.mjs`. They are **not** Jest `coverageThreshold` values — Jest is only one runner. Changing a floor is an explicit, reviewable edit to that JSON. Later ratchets are separate PRs, not silent bumps. The development-standards kit's suggested new-project TypeScript floors do not apply here.

Measured baseline on 2026-08-24 from `61eab2b` (after #833 / #883), then enforced as no-regression floors rounded down one decimal to absorb single-line jitter. The table records that measurement; the JSON holds the active floors:

| Gate | Floor | Measured | What it measures |
| --- | --- | --- | --- |
| **Global line** | **≥ 42.8%** | 42.88% (1249/2913) | Merged coverable production lines |
| **Global branch** | **≥ 16.1%** | 16.19% (382/2360) | Jest/Istanbul branch map across all production files (V8 `BRDA` keys do not overlay) |
| **Changed-line** | **≥ 70%** | n/a (new-code bar) | Coverable `src/QueenZone.Mobile/src/**/*.{ts,tsx}` lines in `git diff origin/main...HEAD` |

Changed-line starts at 70% because the #833 component/hook harness can cover TSX; it is **not** a copy of the web C# changed-line floor without evidence. The global floor is the measured mobile baseline (42.8%), not the web C# global floor. If a pull request changes no coverable mobile TypeScript/TSX lines, the changed-line gate is skipped. Paths are normalized to POSIX `src/QueenZone.Mobile/...` so Windows and Linux reports match.

**CI.** `mobile-js` (same path triggers as preflight, plus the coverage script/floors files) runs the #837 npm advisory gate after `npm ci`, then typecheck, lint, `npm run test:coverage`, the coverage gate, and Expo Doctor. It writes a job summary with line/branch/function/statement totals for both suites and the merge, plus uncovered changed coverable lines. Artifacts: machine-readable merged Cobertura + `summary.json` (3-day) and a short HTML report (1-day). Do not commit `coverage/` output.

Local commands from `src/QueenZone.Mobile`:

```powershell
npm run test:coverage
node ../../scripts/Test-TypeScriptCoverageGate.mjs
# or: npm run coverage
node ../../scripts/Test-TypeScriptCoverageGate.mjs --self-test
```

**CRAP report.** After the gate, `mobile-js` runs `scripts/Get-MobileCrapReport.mjs`. It ranks each function by CRAP (`complexity² × (1 − statement coverage)³ + complexity`). Complexity comes from ESLint's core `complexity` rule, and coverage from Jest's `coverage-final.json` plus Node lcov hits. Each statement counts toward the innermost function that contains it, and anonymous callbacks show as `<parent>::lambda`. The job adds the top 20 to the job summary and puts `coverage/crap/crap-report.csv` in the machine-readable artifact. Above 30 means a function is too complex for the tests it has. JSX `&&` and ternaries count as branches, so large screens rank high. The last `mobile-js` step enforces the CRAP ratchet against `config/crap-baseline.mobile.json`. It fails on a function above 30 that isn't in the baseline, or a baselined one whose score rose. Baseline keys are `file|function`, and several callbacks in one parent share their highest score. The report also writes `coverage/crap/crap-baseline.proposed.json`, which only lowers or drops entries. Run it locally after `npm run test:coverage` with `node ../../scripts/Get-MobileCrapReport.mjs --baseline ../../config/crap-baseline.mobile.json`. Add `--enforce` to run the check, or `--write-baseline` to apply the proposal. Rules for agents: AGENTS.md, "Change risk (CRAP)".

### Other CI jobs

| Job | Purpose | Blocks merge? |
| --- | --- | --- |
| `build` | Restore, build, upload binaries + Linux publish artifact | Yes |
| `format` | `dotnet format --verify-no-changes`, runs in parallel with `build`/`test` instead of blocking artifact upload | Yes |
| `test` | Mixed Web.Tests shards with Coverlet | Yes |
| `small-projects-tests` | Tools/Storage/NewsAgent test projects, in parallel with the `test` shards | Yes |
| `sql-server-tests` | `QueenZone.SqlServerTests` against a Docker `mssql` service container | Yes |
| `coverage` | Merge shard + SQL Server + small-projects Cobertura reports, HTML summary, coverage gates | Yes |
| `ef-migrations` | When migration-related paths change: snapshot check + `database update` on the SQL Express mirror (no production Azure SQL) | Yes (same-repo PRs and merge groups; skipped otherwise) |
| `smoke-test` | Published app, curl `/health`, `/`, `/news` (starts after `build`, overlaps shards/coverage) | Yes |
| `e2e-test` | Deterministic Playwright suite on a self-hosted `e2e` runner (`Run-E2E.ps1 -Mode Deterministic` only; starts after `build`, overlaps coverage). RealData, DeployedAuth, and DevJourney are not required PR checks (#1597). | Yes (required PR merge gate) |
| `mobile-js` | `npm ci` + `scripts/check-npm-advisories.mjs` + typecheck + `npm run lint` + `npm run test:coverage` + `scripts/Test-TypeScriptCoverageGate.mjs` + Expo Doctor in `src/QueenZone.Mobile` | Yes — required on `main` after #870; skip-success stub when that tree is unchanged |
| `mobile-android` | Unsigned debug APK compile (GitHub-hosted Linux) | Yes — required on `main` after #870; skip-success stub when that tree is unchanged |
| `mobile-ios` and `mobile-ios-ok` | Unsigned Simulator compile on an idle `ios-build` Mac or hosted `macos-26`, followed by one Ubuntu result | Yes. Only the final result reports the required `Mobile iOS build` name (#2770). |
| `mobile-api-contracts` | Testing-host consumer contracts: real `/api/v1` responses through the mobile `fetchJson` / domain clients plus runtime zod schemas (#869 Option A) | Independent of native jobs; skip-success stub when contract paths are unchanged |
| `mobile-android-smoke` / `mobile-ios-smoke` | Maestro device smoke against a Release-embedded build baked at the local Testing contract host (#872 Option A / #1322). Android smoke uses the ARM64 self-hosted Mac and an isolated AVD/port (#1454); iOS smoke prefers an idle `ios-build` Mac and falls back to hosted `macos-26` before Android smoke starts. | **No (Phase 1).** `.github/workflows/mobile-device-smoke.yml` is `workflow_dispatch` + weekday 04:00 UTC only. Do not add these names to branch protection yet. |
| `mobile-android-journeys` / `mobile-ios-journeys` | On-demand Maestro journeys (forum attach, news discussion, masthead unread, crossword play 31–33; #1071 / #2160) | **No.** Same workflow family, separate jobs. `workflow_dispatch` (`suite=journeys` or `both`) + weekday 16:00 UTC. Not a required check until soak. |
| `mobile-android-release` / `mobile-ios-journeys` (`suite=release`) | P0 release Maestro suite (private-message lifecycle, forum topic/reply, news suggestion tracking; #1411) | **No.** Manual release acceptance on both platforms. Android uses the ARM64 self-hosted Mac; iOS uses the same idle-Mac / `macos-26` probe as smoke (hosted when Android already has the Mac). It uses the deterministic Testing host and is not scheduled or required for PRs. |

Local mobile validation from `src/QueenZone.Mobile` is a clean `npm ci` then `npm run preflight`. `npm test` discovers every `src/**/*.test.ts` and `src/**/*.test.tsx` file (no package.json path list) and self-checks that unlisted Node and Jest probes still run. Pure `*.test.ts` files use Node's test runner; `*.test.tsx` files use Jest + `jest-expo` + React Native Testing Library (no devices, Metro, or production services). `npm run preflight` is typecheck + lint + those tests + `npm run doctor` (lockfile-pinned `expo-doctor` binary; the SDK package-version check uses Expo's current native-module list and can fail after a same-day Expo patch) and stays host-free / coverage-free. CI `mobile-js` runs the #837 npm advisory gate + typecheck + lint + `npm run test:coverage` + the documented coverage gate + Doctor instead of `preflight` so tests are not executed twice. Publish workflows still use `npm run preflight`. Device smoke is a separate Maestro suite (#872 / #883); it is not part of `npm test`, `npm run preflight`, or coverage totals.

### Mobile npm advisory policy (#837)

`mobile-js` parses `npm audit --json` for the **full** graph after `npm ci` (`src/QueenZone.Mobile/scripts/check-npm-advisories.mjs`). Do **not** use `--omit=dev` as the only gate, and never run `npm audit fix` / `npm audit fix --force`.

- **High/critical:** fail closed unless the GHSA is in `src/QueenZone.Mobile/npm-advisory-allowlist.json`.
- **Moderate/low:** print; do not fail this gate.
- **Allowlist:** one row per GHSA with `ghsa`, `package`, `via`, `exploitability` (one sentence), `owner`, and `expires` (`YYYY-MM-DD`). Expired or malformed allowlists fail. Missing audit output fails.
- Add an exception only after an Expo-compatible upgrade or a narrow `overrides` pin cannot move the graph without breaking SDK 57. How-to: `src/QueenZone.Mobile/npm-advisory-allowlist.md`.

These four **GitHub check names** (the job `name:` values in `ci.yml`) must be required contexts on protected `main`. A workflow file cannot enable branch protection; a human with repo admin access has to add them after this change merges:

- `Mobile typecheck and unit tests`
- `Mobile Android build`
- `Mobile iOS build`
- `Mobile API consumer contracts`

**Required-context migration:** after this workflow reaches `main`, add `test (3)` to protected `main`. Keep `test (0)`, `test (1)`, and `test (2)`. Do not require `test (3)` before this change merges — other open PRs still run three shards and would stay blocked. A workflow file cannot update branch protection itself.

Android and iOS are equal: when native inputs change, both native compile jobs run. Pure TypeScript/TSX changes run the JS, coverage, Doctor, and relevant contract checks without recompiling either native project. The `mobile-ios-ok` check waits for classification, runner selection and compilation. It accepts an explicit non-native classification only if both native jobs skipped. It requires successful selection and compilation for native changes. Missing classification, cancellation or a failed prerequisite fails the check. Never give a skipped placeholder the same name as the required iOS check (#2770). Other PRs receive JS and Android skip-success stubs (`mobile-js-ok`, `mobile-android-ok`). `mobile-api-contracts-ok` is the matching stub for `Mobile API consumer contracts`.

**Layers (do not collapse these):**

```text
unit / component (npm test, #833)
  ≠ npm test coverage (#871)
  ≠ consumer contracts (Testing host + real mobile parsers, #869)
  ≠ native compile (mobile-android / mobile-ios unsigned Debug)
  ≠ device smoke (Maestro + Testing host, #872 / #883)
```

Node + Jest tests (`npm test`, fast, no native toolchain) are not a substitute for `mobile-android` / `mobile-ios` compile, and those unsigned CI compiles are not device coverage — they never boot the binary. Static TypeScript and generated OpenAPI → TS types are not a substitute for the consumer-contract suite: `src/api/client.ts` uses `fetch` plus `as T`, so a renamed JSON field still typechecks. Device smoke does not re-test #833 state permutations and does not replace #869 contracts.

**Android build dependencies (#2774).** The Ubuntu debug job restores the Gradle wrapper and caches saved by Android journeys using the same OS and mobile lockfile hash. Keep the paths and key in sync. Only journeys writes this cache. A miss runs a normal online build. If plugin resolution fails, record the restore result, plugin coordinates, repositories, Java and Gradle versions before any recovery. Temurin 17 is installed explicitly, but the included React Native build still resolves its Foojay plugin during settings evaluation.

### Mobile device smoke (#872 Option A)

The opt-in [mobile device reliability pilot](mobile-reliability-pilot.md) defines a bounded before/after experiment for photos and attachments on both platforms. It preserves first-attempt evidence, separates infrastructure failures from app outcomes, and requires deliberate defect checks before adopting broader rules. Its historical job inventory is not a controlled flake rate; no new merge gate is introduced.

Maestro drives the same short journey on Android emulator and iOS Simulator. The smoke path rebuilds a **Release-embedded** binary (`assembleRelease` / `-configuration Release`) with `EXPO_PUBLIC_API_BASE_URL` baked for the runner (`http://10.0.2.2:<port>` on Android, `http://127.0.0.1:<port>` on iOS) because that origin is bake-time (`apiEnvironments.cjs` / `app.config.ts`). Debug / expo-dev-client APKs wait for Metro and never reach `home-screen` (#1322). Do not host Metro in Actions. Sideloaded compile-only artifacts aimed at production cannot talk to the local Testing host. Staging/production publish recipes are unchanged. Generated `android/` and `ios/` stay uncommitted. Local `expo start` + Debug remains for developers.

The backend is the same Testing contract host as #869: `ASPNETCORE_ENVIRONMENT=Testing`, `QUEENZONE_MOBILE_CONTRACT_HOST=1`, connection-string env vars unset. Signed-out flows use the real signed-out UI. One authenticated step injects the Testing-seeded access token through `queenzone://smoke-auth` — that handler is enabled when `appEnv` is development and either `__DEV__` is true or `smokeEmbed` was baked at prebuild. The Release smoke embed starts signed out and holds this seeded token in memory, bypassing SecureStore so a freshly cleared simulator keychain cannot stall the isolated harness. Debug and staging/production builds keep the normal persisted session lifecycle. This is not a staging/production store Release bypass and uses no real member credentials.

**Phase 1 (this change):** `.github/workflows/mobile-device-smoke.yml` runs on `workflow_dispatch` and weekdays at 04:00 UTC. Android and iOS jobs are equal; both must pass for that workflow run to be green. Scheduled Android smoke runs on the ARM64 self-hosted Mac (`[self-hosted, macOS, ARM64, queenzone]`) against an isolated `QueenZone_CI_Smoke_API_36` AVD on emulator port 5558 (serial `emulator-5558`), distinct from the P0 `QueenZone_CI_API_36` / 5556 path (#1454). iOS smoke and journeys use the shared `choose-ios-runner` probe (same `IOS_RUNNER_ADMIN_TOKEN` listing as `ci.yml`): each picks an idle `ios-build` Mac or falls back to hosted `macos-26`. When combined, iOS smoke runs first, then iOS journeys, then Android smoke. A skipped or failed suite does not block the remaining evidence. Release retains the Android Mac reservation. Hosted Android journeys stay on `ubuntu-latest`. Maestro app assertions are **not** retried. GitHub Actions owns device recovery. The harness disables its internal reconnect and reboot retries in CI. The Android smoke job may retry an emulator image, AVD or boot fault once. Android smoke and journeys may restart a device that failed the pre-install ADB or package manager probe. A transport fault after Maestro starts cannot prove that no writes ran, so CI records it and stops. Hosted journeys use API 34, emulator channel `stable`, 3 cores / 4096M RAM / 512M heap and `-no-snapshot` on both attempts (#1458). Transport-death artifacts include streaming `logcat.txt` plus `emulator-host.txt` (adb/qemu/dmesg/AVD config) because a post-death `adb logcat -d` is empty once the device is gone (#1454). Failure logs name transport death, APP_CRASH (a `Fatal signal` / crash_dump / tombstone whose crashing process is `org.queenzone.mobile`), versus a selector miss. pidof alone is not a crash and must not drop the transport retry. Crashes and selector misses are not retried; the `logcat -b crash` buffer and a readable tombstone stay in the journey artifact (#2138). An iOS smoke job may create one fresh simulator after an explicit XCTest startup timeout with no JUnit or flow evidence. Neither invocation can retry inside the harness. A non-responsive simulator boot or expired install deadline fails setup. Device steps log `device_phase=` JSON with duration and exit code (124 for a deadline). The ten successful hosted smoke jobs reviewed in #2683 took 100–596 seconds to create a simulator. Hosted boot, readiness and optional notification adjustment have separate 180, 720 and 120 second deadlines. Local and self-hosted limits are 60, 300 and 30 seconds. The SpringBoard recheck is bounded to 60 seconds. Creation has a 20-minute ceiling including setup overhead, or 22 minutes when deleting the previous device first. The 90-minute smoke job budget still applies. Android uses the emulator alias and iOS runs a temporary simulator-only health client against the loopback Testing port before starting Maestro. The host must return HTTP 200. No product timeouts change. The authenticated smoke flow may repeat only the iOS smoke-auth deep link when the profile explicitly remains signed out after accepting the system Open prompt; it does not repeat a failed app assertion. Failures upload `src/QueenZone.Mobile/maestro-results/` (screenshots, JUnit, runner/app logs). A forced assertion is `workflow_dispatch` with `prove_failure=true` (runs `maestro/prove-failure.yaml`).

**On-demand journeys (#1071 / #2160):** `maestro/journeys.yaml` is the weekday extended set: forum attach + open, news story → discussion, masthead unread (#1071), plus crossword play 31–33 (#2160). `smoke.yaml` stays the 9 #872 flows. Journeys run as `mobile-android-journeys` / `mobile-ios-journeys` on `workflow_dispatch` (`suite=journeys` or `both`) and weekdays at 16:00 UTC. They do not run at 04:00 and are not a PR gate. Both platforms must pass. Dispatch `suite=both` lets iOS smoke take the probe's primary runner and keeps iOS journeys on hosted `macos-26` so the two jobs do not serialize on the Mini. App assertions are not retried; the same Android transport-death retry (including one fresh-emulator job retry) and pre-flow iOS driver-startup exceptions apply. Failure uploads the same `maestro-results/` tree.

**Writing device flows that fail only for real reasons.** Most device-suite failures have been iOS, and the repeat signatures were state leaking between flows (`home-search` off-screen after an earlier scroll), launch readiness, and runner/simulator leftovers, not app defects. Follow these rules for every Maestro flow:

1. **A suite flow sets up its own starting state.** A flow listed in `smoke.yaml`, `journeys.yaml` or `release.yaml` starts with `launchApp`, `openLink`, or a launch helper (`common/launch-home.yaml` or `open-smoke-auth.yaml`). It must not depend on the tab, scroll position or nested stack the previous flow left behind. Running it alone must give the same result as running it in the suite.
2. **Wait for an outcome, not for time.** Wait on the destination's screen testID before acting on it. Every `extendedWaitUntil` states a `timeout` of at most 60s. Prefer testIDs that render only once data has loaded, and give error states their own testID so a failure names the state the app actually reached. Use unique testIDs, and keep taps clear of the keyboard (`hideKeyboard` first), overlays and the persistent tab bar.
3. **Required outcomes are never optional.** `optional: true` is allowed only in OS-prompt helper subflows (for example the iOS "Open in QueenZone?" sheet), never in a suite flow.
4. **Retry infrastructure, not assertions.** A `retry:` block has `maxRetries: 1` and a comment above it naming the infrastructure symptom it recovers from (for example the read-only "Try again" action after loopback starvation). Driver-startup and emulator transport retries live in the harness, keep the first attempt's evidence, and are classified. Never retry an assertion miss. Maestro 2.14.0 can omit the individual commands from its JUnit console. Treat a suite-wait message, commands.json or JUnit file as evidence that a flow may have run. A later device disconnect cannot authorize replay. Local Android recovery requires the sole device-selection error for the same explicit emulator in `MAESTRO_TARGET_DEVICE` and `ANDROID_SERIAL`. Wait only for that emulator. Shared proof (`QZ_SMOKE_SHARED_ADB=1`) stops immediately. Never restart the shared ADB daemon. Keep recovery commands in the same file in plain block YAML. CI rejects compact retry bodies, file calls and nested `assert*` commands inside `retry`. Keep the required assertion after the block.
5. **Prove a new assertion can fail.** When adding a flow, break the feature once on a throwaway branch (or use `prove_failure=true`) and confirm the flow fails at the intended assertion.
6. **Leave the machine as you found it.** Jobs own a named simulator (`QueenZone-CI-iOS-<run>-<job>`) and delete it in an `always()` step. Creating one also sweeps job simulators abandoned more than 6h ago by killed runs. The harness stops the whole Testing host process tree and refuses to start when port `SMOKE_PORT` is already in use. On a shared Mac (the self-hosted runner is also a developer machine) a local iOS run with more than one booted Simulator must set `IOS_SIM_UDID`; the harness will not guess.
7. **Classify before you fix.** Read the failing flow and selector the harness prints to the job summary, plus the screenshot and hierarchy, before changing a flow. A selector miss alone is not proof the test is flaky. Do not raise timeouts or add retries without a named cause.

`node scripts/check-maestro-flows.mjs` enforces rules 1–4 (Scripts tests workflow). There are no flow exceptions. The isolated scenario runner invokes only the requested scenario, including in reverse order. A helper that taps a tab on an existing screen does not establish a starting state. For a manual order check, dispatch `suite=smoke` with `reverse_smoke=true`. This runs all nine calls in reverse on one device. Scheduled runs keep their normal order. See the [reliability pilot](mobile-reliability-pilot.md) for controlled defect checks.

**iOS installation (#2747)**. The simulator must install the app and resolve its app container before Maestro. Installation has at most 120 seconds. Hosted macOS can spend the remaining part of the combined 140 seconds on container lookup. Other runners retain the 20-second lookup cap. Each command runs once. Check the two `device_phase` records and the `ios-install-failure` marker for the failing phase and exit code. Preserve exit 124 as a setup timeout. No assertion has run.

**Android network readiness (#2754)**. Boot completion does not guarantee a route to the Testing host. Before sending the single HTTP health request, check `adb shell ip route get 10.0.2.2`. Only an explicit unreachable network can keep the readiness check waiting, for up to nine seconds inside the existing 15-second device phase. Missing or unverifiable routes produce `android-route-unavailable` (connection, exit 69) without HTTP or recovery. Explicit pre-response ADB loss retains the separate transport marker (exit 76). A non-200 response still fails the host check.

**Android package isolation (#2718)**. Self-hosted smoke, its infrastructure retry and release acceptance each use a private `ANDROID_AVD_HOME` in runner temporary storage. The wrapper stops the emulator before removing the attempt directory. The SDK and system image remain cached. An earlier dispatch may start after a newer scheduled build. A shared package store can then reject the older version code before Maestro starts. Disabling snapshot saves or clearing app data does not remove the installed APK. Keep the normal package version checks and the separate reserved emulator ports.

**Android transport (#2751)**. On the Apple Silicon runner, smoke, stress and release acceptance use the same Google APIs ARM64 image from `scripts/mobile-device-pins.sh`. API 36 r7 dropped guest-to-host transfers even without an app or Maestro. Before changing this pin, boot a fresh private AVD and run `ANDROID_SERIAL=emulator-5558 node scripts/check-android-transport.mjs` using its actual serial. The probe reads 16 independent 8 MiB blocks of zeroes and stops on the first error, short read or corrupt payload, even with exit code 0. Compare fresh devices with the same host tools, then verify the actual smoke flow separately. Never restart shared ADB or replay an interrupted flow.

**P0 release acceptance (#1411):** `maestro/release.yaml` is manually selected
with `suite=release` and runs on both platforms through `mobile-android-release`
and the iOS extended-suite job. Android runs on the ARM64 self-hosted Mac against
a dedicated `QueenZone_CI_API_36_1` AVD, isolated on emulator port 5556 and explicitly
targeted by Maestro. The wrapper creates that AVD from the installed API 36.1 r4 ARM64
system image when needed and fails early if another emulator is active, preventing
host resource contention from being reported as an app failure. GitHub-hosted
Linux was rejected for P0 acceptance after
Emulator 35.6.11, 36.3.10, and 36.5.11 all exited as Maestro attached under
software rendering; the same suite passes with host-GPU rendering. Each flow
clears app state, injects only the Testing fixture token, and
owns its deterministic writes. It verifies private-message
compose/reply/archive/unarchive, forum topic creation and reply, and news
suggestion submission plus visibility in My submissions. It is intentionally
not scheduled and does not replace signed-build OAuth/session acceptance (#1412).

**Phase 2 (later, do not do this silently):** after pass rate and duration are known, add `mobile-android-smoke` / `mobile-ios-smoke` to `ci.yml` that run only when `mobile=true` (binary/UI changes — **not** API-only PRs, which stay on #869 contracts), each `needs` its compile job or rebuilds the Release-embedded smoke binary, and emit skip-success stubs when mobile is unchanged (same pattern as `mobile-android-ok` / `mobile-ios-ok`). Then a human adds the two **check names** as required contexts on `main` and records the date on #872. Broader journeys stay nightly/on-demand.

Local (repo root; no production credentials):

```bash
# Android emulator must already be running (API 36). Maestro on PATH.
./scripts/run-mobile-device-smoke.sh --platform android

# iOS Simulator (macOS only)
./scripts/run-mobile-device-smoke.sh --platform ios
```

Linux agents cannot boot the iOS Simulator; ship the iOS workflow and Maestro flows anyway and treat iOS execution as CI-only.

Local consumer contracts (no secrets, no real database; run twice to prove determinism):

```powershell
# Linux / macOS / GitHub Actions
bash ./scripts/run-mobile-api-contracts.sh

# After a Release web build already exists:
bash ./scripts/run-mobile-api-contracts.sh --no-build
```

The script starts `QueenZone.Web` with `ASPNETCORE_ENVIRONMENT=Testing` and `QUEENZONE_MOBILE_CONTRACT_HOST=1` on a loopback ephemeral port, then runs `npm run test:api-contracts` in `src/QueenZone.Mobile`. Failures name the endpoint and expected field or status. A renamed server JSON property (for example `NewsListItemDto.Title` → `Headline`) or a tightened consumer schema (for example `title: z.number()`) must fail with a message such as `Contract GET /api/v1/content/news failed: items.0.title: ...`. Revert those probes; do not commit them.

**Publish preflight:** `.github/workflows/publish-android-google-play.yml` and `.github/workflows/publish-ios-testflight.yml` run `npm ci` + `npm run preflight` against `github.sha` in a job with no signing secrets. The signing/upload job `needs` that preflight and runs only when `needs.preflight.result == 'success'`. A failed or cancelled preflight skips publication.

CI/CD uses three workflows. `.github/workflows/ci.yml` runs the pull-request build, deterministic tests, coverage gates, conditional `ef-migrations`, smoke test, and required e2e merge gate. After merge, `.github/workflows/deploy-dev.yml` deploys qualifying web changes automatically to the isolated dev environment; workflow/docs-only and mobile-only changes skip the web deploy. Dev temporarily uses deterministic sample data and skips migrations while separate work completes its legacy database baseline. Once the exact commit is verified on dev **and all three production tip gates are green on that tip SHA** (Nightly RealData, DEV member-auth, DEV journey; see "Production tip gates" above and [`docs/release/README.md`](../release/README.md)), a `v*` tag triggers `.github/workflows/deploy.yml` for deliberate production promotion; an operator can re-dispatch that same `v*` tag from the Actions page (`gate_only` dry-runs the check; `gate_override_reason` is the approved skip path). The production workflow resolves the selected commit's associated PR head (merge second parent, or the commit→PR association for squash/rebase) and **reuses** that `ci.yml` `web-publish` artifact only when the PR-head git tree equals the release commit's tree (`git rev-parse $sha^{tree}`). A stale PR head whose tree differs is never reused. If resolve cannot find a tree-matching `web-publish` and a website Deploy is still required, it publishes from the checked-out `main`/tag SHA and stamps that SHA (issue #1370). It does **not** rebuild on every Deploy, and it does **not** walk back to an older web tip. `workflow_dispatch` classifies tip vs previous `main` commit; `v*` tags classify the previous-tag…this-tag span (`scripts/Resolve-DeployChangeRange.sh`). Mobile-only / docs-only / workflow-only ranges skip resolve/migrate/deploy/smoke. It runs `migrate` → `deploy` (zip-pushes, Kudu recycle, polls `/warmup` **and** `data-build-version` on `/`) → `post-deploy-smoke`. Migrations follow the same classifier (no dispatch fail-closed). Resolution keys off a non-expired `web-publish-*` artifact for that head SHA (`scripts/Resolve-CiPublishRun.sh` soft-outputs `found=true|false`), not overall workflow `conclusion == success`: mixed web+mobile PRs keep `ci.yml` in_progress on native Mobile iOS/Android builds after required web checks (and often merge) already passed, which previously failed deploy on #860 / #866 even though the zip existed. Deploys use plain extract mode (`WEBSITE_RUN_FROM_PACKAGE` was removed after it repeatedly served stale builds post-deploy); #688 showed that skipping the extra Kudu recycle after the zip push leaves `/warmup` on HTTP 500 regardless, so keep the restart. Skipping migrate must not skip smoke: `post-deploy-smoke` uses `if: always()` and requires `deploy` to have succeeded. Smoke requires `data-build-version` on `/` to match the reused PR-head stamp or the fallback checkout SHA, `/health/ready` status `Healthy` (whitespace-tolerant), and `/health` plus `/warmup` status `ok`. The PR `ef-migrations` job applies to the SQL Express mirror only (issue #1377 Option B). Production Azure SQL `database update` is `deploy.yml` migrate after merge / tag / dispatch. Express ≠ Azure (filegroups, collation, DTU-bound DDL); those failures move to the post-merge migrate. See [`github-environments.md`](github-environments.md). It does not replace the outstanding dev baseline work.

Five further workflows run on a schedule and/or `workflow_dispatch` and never gate a PR merge: `.github/workflows/nightly-legacy-checks.yml` (legacy read/write probes, then the real-data Playwright UI suite, then a residue check — see "Data Integration Tests" and "Nightly UI Regression (Real Data)" above), `.github/workflows/livesite-readonly-sweep.yml` (the live-site read-only sweep), `.github/workflows/dev-member-auth-e2e.yml` (deployed DEV member sign-in tip gate, when the curated snapshot is connected), `.github/workflows/dev-journey-e2e.yml` (deployed DEV journey tip gate, when the curated snapshot is connected), and `.github/workflows/mobile-device-smoke.yml` (weekday/on-demand Maestro Android + iOS smoke at 04:00 UTC, plus weekday/on-demand journeys at 16:00 UTC, #872 / #1071). Nightly RealData, DEV member-auth, and DEV journey are the three production tip gates: red on the exact tip SHA of `main` means no `v*` tag (no waives). They are not PR merge gates and do not revert a deploy automatically.

Pull requests that do not change the website skip `build` / `test` / coverage / smoke / e2e. Classification lives in `scripts/classify-pipeline-changes.sh`:

- **Non-web** when **every** changed file is under `docs/`, `infra/`, `design/`, `.github/` (except `.github/workflows/ci.yml`), a root `*.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, or `src/QueenZone.Mobile/`.
- Changing `ci.yml` itself still runs the full .NET suite.
- `src/` (except the mobile client), `tests/`, `scripts/`, project files, and `wwwroot` stay on the full web path.
- A mobile-only PR runs `mobile-js` (npm advisory gate, typecheck, lint, discovered unit tests with coverage, the #871 coverage gate, pinned Expo Doctor). `mobile_native=true` additionally runs both native compiles when package manifests, Expo app configuration, native config plugins, generated native icons/splash assets, native widget entry points, Google services configuration, or `ci.yml` changes. Other TypeScript/TSX changes skip both compiles. Changing `scripts/Test-TypeScriptCoverageGate.mjs` or `scripts/mobile-coverage-floors.json` sets `mobile=true` but not `mobile_native=true`.
- `mobile_api_contracts=true` is **independent of** `mobile=true` and `mobile_native=true`. Server-only `/api/v1` changes (and json-api docs, mobile `src/api` / config / session helpers, the contract host/scripts, or `ci.yml`) run `mobile-api-contracts` without requiring Android/iOS compilation.
- Mixed mobile + web PRs run both pipelines. Mixed API + mobile client PRs run contracts **and** native jobs.
- Deploy / Deploy-dev use the same classifier on the range from `scripts/Resolve-DeployChangeRange.sh` so an infra-only or mobile-only merge (or a dispatch/tag whose classified span is non-web) does not zip-deploy. They skip rather than walk back to an older web tip. Mixed web+mobile merges still deploy the website; `resolve-ci-run` must not wait for Mobile iOS/Android to finish the overall `ci.yml` conclusion (see `scripts/Resolve-CiPublishRun.sh`).

Skipped non-matrix jobs still report under their required check names, which GitHub treats as satisfied. The `test` matrix is different: skipping it entirely would report a single `test` check and never create the required `test (0)` / `test (1)` / `test (2)` / `test (3)` checks, leaving the PR blocked forever. `ci.yml` therefore runs a lightweight `test-docs-ok` matrix on non-web PRs that emits success for those exact names without running the .NET suite. Mobile jobs similarly emit skip-success stubs when their JS or native inputs are unchanged. `mobile-api-contracts-ok` does the same for `Mobile API consumer contracts` when contract paths are unchanged.

### EF migration consistency

When a change adds, removes, or changes an EF-mapped entity in `QueenZoneDbContext`, verify the model snapshot is current before opening the pull request:

```powershell
dotnet ef migrations has-pending-model-changes --project src/QueenZone.Data/QueenZone.Data.csproj --startup-project src/QueenZone.Web/QueenZone.Web.csproj
```

This check is required even when the migration itself is hand-written SQL. EF still compares the runtime model to `QueenZoneDbContextModelSnapshot` during `dotnet ef database update`; if the snapshot does not include the model change, deployment fails with `PendingModelChangesWarning`.

For hand-written idempotent SQL migrations, add the normal EF migration designer/snapshot metadata as well. If the SQL migration already performs the real DDL, the follow-up sync migration should be a deliberate no-op in `Up`/`Down` whose purpose is only to advance EF's model snapshot.

**SQL Server batch binding:** do not put `ALTER TABLE ... ADD column` and a later `CREATE INDEX` / `UPDATE` / DML that references that new column in the same `migrationBuilder.Sql(...)` string. SQL Server compiles the whole batch before execution and fails with error 207 (`Invalid column name`). Use a separate `migrationBuilder.Sql` call (separate batch) for each dependent step. Filtered indexes and `CREATE OR ALTER PROCEDURE` that need to avoid ambient transactions may still use `suppressTransaction: true` on their own call.

## Pre-pull request checklist

Before opening a pull request, run the full local gate—not only `dotnet test`:

```powershell
git fetch origin main
dotnet restore QueenZone.sln
dotnet build QueenZone.sln --configuration Release --no-restore
dotnet format QueenZone.sln --verify-no-changes
dotnet test QueenZone.sln --configuration Release --no-build --collect:"XPlat Code Coverage" --settings coverlet.runsettings --results-directory ./TestResults
powershell -File ./scripts/Test-CoverageGate.ps1 -Reports ./TestResults -BaseRef origin/main
```

`node scripts/verify.mjs --profile dotnet --base-ref origin/main` runs the same restore, build, format, coverage collection, and gate, then the CRAP report, suppression check, and feature-map check. It is a convenience wrapper; the migration, e2e, mobile, and probe checks below still apply.

If the pull request touches `QueenZoneDbContext`, entity mappings, or files under `src/QueenZone.Data/Migrations/`, also run:

```powershell
dotnet ef migrations has-pending-model-changes --project src/QueenZone.Data/QueenZone.Data.csproj --startup-project src/QueenZone.Web/QueenZone.Web.csproj

$env:ConnectionStrings__QueenZoneLegacy = "<migration connection string>"
dotnet ef database update --project src/QueenZone.Data/QueenZone.Data.csproj --startup-project src/QueenZone.Web/QueenZone.Web.csproj
```

CI will re-run both steps on the SQL Express mirror for same-repo PRs. Production Azure SQL apply is `deploy.yml` migrate after merge. Prefer fixing snapshot and SQL Server batch-binding failures on the mirror before merge; Azure-only failures (filegroups, collation, DTU-bound DDL) still surface on the post-merge migrate.

Use `pwsh` instead of `powershell` on Linux or macOS.

### When changed-line coverage fails

1. Read the script output. It prints `Changed-line coverage: X%` and up to 20 uncovered `file:line` entries.
2. Add tests that execute the uncovered paths. Prefer:
   - Unit tests for pure logic (no I/O).
   - Fake HTTP clients, in-memory repositories, or SQLite EF tests for data-access and service code.
   - Web integration tests for Razor route behavior.
3. Re-run the checklist until changed-line coverage meets `dotnet.changedLine` in `development-standards.json`.
4. Do not rely on live network, OpenRouter, or legacy SQL for default tests.

Optional manual checks (report skipped in PRs when not run):

- News agent OpenRouter smoke: `scripts/Smoke-NewsAgent.bat` (Windows). See `docs/architecture/news-agent.md`.
- Frontend performance (Lighthouse): `scripts/Measure-FrontendPerformance.ps1`. See `docs/performance/frontend-performance-checks.md`.

Common gaps: new repository implementations, console/worker entry points, DI registration-only code (cover via integration tests that resolve services), and error branches.

For local HTML coverage inspection:

```powershell
dotnet tool restore
dotnet test QueenZone.sln --configuration Release --collect:"XPlat Code Coverage" --settings coverlet.runsettings --results-directory ./TestResults
dotnet tool run reportgenerator -reports:".\TestResults\**\coverage.cobertura.xml" -targetdir:".\coverage-report" -reporttypes:"HtmlInline;Cobertura;MarkdownSummary"
```

Do not commit generated `TestResults/` or `coverage-report/` output.

To rank change-risk hotspots, run `pwsh ./scripts/Get-CrapReport.ps1 -Reports ./TestResults`. It scores every method by CRAP (`complexity² × (1 − line coverage)³ + complexity`), unions line hits across reports, and writes `coverage-report/crap/crap-report.csv` and `crap-summary.md`. Scores above 30 mean a method is too complex for the tests it has: add tests or split it before changing it. The CI `coverage` job writes the same summary to the run's step summary and uploads `coverage-report-<run id>` (1-day retention). That artifact also includes the ReportGenerator HTML and its Risk Hotspots table. The job's last step enforces the CRAP ratchet against `config/crap-baseline.dotnet.json`. It fails on a method above 30 that isn't in the baseline, or a baselined one whose score rose by more than 0.1. Baseline keys are `file|type|method`, with compiler-generated type segments (`<>c__DisplayClass…`, `<M>d__N`) dropped so unrelated edits don't churn them; overloads and lambdas keep their highest score. Each run writes `crap/crap-baseline.proposed.json` into the artifact. It only lowers or drops entries, so committing it over the baseline locks in improvements without hiding new debt. A local run lacks the SQL Server shard and won't match CI coverage, so use the CI file, or rebuild from a downloaded report with `-FromCsv <crap-report.csv> -Baseline ./config/crap-baseline.dotnet.json -WriteBaseline`. Rules for agents: AGENTS.md, "Change risk (CRAP)".

Playwright browser smoke tests live in `tests/QueenZone.Web.E2E` and run in CI on whichever self-hosted runner carrying the `e2e` label is available (currently Windows or macOS), avoiding GitHub Actions minutes. This job is a required pull-request merge gate; the deploy workflow does not rerun it. See `docs/architecture/self-hosted-e2e-runner.md` for runner setup and operational notes.

## Test Selection Rules

- Pure logic belongs in unit tests.
- High-risk pure invariants need [property-based tests](#property-based-tests) with independent oracles.
- Route and page behavior belongs in web integration tests.
- SQL mapping belongs in opt-in data integration tests.
- Migration confidence belongs in content validation reports.
- Browser behavior belongs in a small, deterministic, in-memory Playwright end-to-end suite that runs as a PR gate.
- Extensive real-data browser coverage belongs in the nightly-only `E2E`-environment Playwright tier, never a PR gate.
- End-user load cost belongs in the advisory frontend performance workflow, not in every PR.

## Pull Request Expectations

Every pull request should state:

- What was changed.
- Which test layers were run.
- Whether legacy database tests were run or intentionally skipped.
- Any remaining manual checks.

If a change touches legacy data access, canonical routes, content rendering, or publication rules, it should include tests or validation evidence for the affected behavior.

Pull requests should mention any meaningful coverage movement when the change adds risky logic or intentionally leaves a path untested.
