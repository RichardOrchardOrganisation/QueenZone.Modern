# Workaround audit

Agents treat the codebase as their memory. Once a workaround exists, it becomes the pattern, and every copy makes the next copy more likely. This page lists each known workaround with its location, why it exists, and a decision. `AGENTS.md` ("Workarounds and suppressions") holds the short "do not copy" rules. `node scripts/check-suppressions.mjs` enforces them in CI.

Audited on 2026-09-26 for [#1801](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/1801).

The audit searched tracked source files for `eslint-disable`, `@ts-ignore` / `@ts-expect-error` / `@ts-nocheck`, `#pragma warning disable`, `NOSONAR`, `SuppressMessage`, `ExcludeFromCodeCoverage`, `NuGetAuditSuppress`, `istanbul` / `c8 ignore`, and `HACK` / `FIXME` / "TODO workaround" comments. It also covered `NoWarn` and `.editorconfig` severity overrides, version pins and `overrides`, and duplicated private helpers. It skipped EF-generated `Migrations/`, vendored `wwwroot/lib/`, `design/` and `docs/`.

There are none of these: `NOSONAR`, `@ts-ignore` / `@ts-expect-error`, `HACK` / `FIXME`, `NoWarn`, `.editorconfig` severity overrides, or `SuppressMessage`. The only `TODO` strings in code are the `AzureAd:ClientId` placeholder value, which `AzureAdClientId` treats as unset on purpose.

## Decisions

**Remove now** means it was done in [#1823](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/pull/1823) (suppressions and pins), [#1825](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/pull/1825) (submission helpers), or [#1843](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/pull/1843) (remaining duplicated helpers from #1822). **Remove with #N** means it stays until that issue lands. **Keep** means it stays, with the reason given, and the ratchet stops new copies.

### Removed now

| Location | What it was | Why it could go |
| --- | --- | --- |
| `src/QueenZone.Mobile/src/hooks/usePagedContent.ts` | 3 × `react-hooks/exhaustive-deps` disables around `applyPageMeta` | `applyPageMeta` only touches refs and setters, so a stable `useCallback` can be listed. |
| `InboxScreen.tsx`, `ArchivedScreen.tsx`, `ForumScreen.tsx` | 5 × `exhaustive-deps` disables for `paged.refresh` / `forumStats.reload` | Destructure the function and list it. |
| `src/QueenZone.Mobile/eslint.config.js` | 8 React Compiler rules turned off, pointing at the closed #1143 | No violations. |
| `src/QueenZone.Web/Pages/Submit/News.cshtml.cs` | `#pragma warning disable CS8509` | Every failure renders the same page, so an `is Accepted` check is enough. |
| `Directory.Build.props` | `NuGetAuditSuppress` for AngleSharp 0.17.1 (GHSA-pgww-w46g-26qg) | HtmlSanitizer 9.2.1039 resolves AngleSharp 1.7.2. |
| `QueenZone.Data.csproj`, `Directory.Packages.props` | Direct `System.Security.Cryptography.Xml` pin | No package in the graph references it any more. |
| Six `InMemory*Repository` classes and `EfHelpRequestRepository` | Private copies of `NormalizeOptional(value, maxLength)` | Identical to `SubmissionInput.NormalizeOptional` (#1788). |
| `EfDeviceTokenRepository`, `EfHomePollRepository`, `EfPrivateMessageRepository` | Pass-through `IsUniqueConstraintViolation` wrappers | Callers use the `DbUpdateExceptionExtensions` extension directly. |
| Article, forum, trivia, news-agent, and idempotency code ([#1822](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/1822)) | Private `HtmlTagRegex`, `ToOffset`, `EnsureRowVersion`, trivia normalisation, and unique-violation helpers | [#1843](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/pull/1843) consolidated them into shared helpers while preserving the intentional row-version and null-handling differences. |
| `ModernForumRepository` 14 × `[ExcludeFromCodeCoverage]` (13 methods + `ForumSearchRow`) | SQL Server stored-procedure reads | #1892 covers them with `ModernForumRepositorySqlServerTests` plus `ModernForumRepositoryLiveProbeTests`. |
| `EfForumWriteRepository` 2 × `[ExcludeFromCodeCoverage]` (`ApplyCreateThreadStatsAsync`, `ApplyCreatePostStatsAsync`) | SQL Server read-stat maintenance | #1892 covers them with `EfForumWriteReadStatsSqlServerTests`. |
| `EfSql` class-level `[ExcludeFromCodeCoverage]` | SQL Server-only ADO.NET glue | #1896 covers remaining helpers with `EfSqlSqlServerTests`; existing photo/biography/news/forum SqlServerTests already hit query/scalar/non-query/procedure paths. |
| `EfProductionSql` class-level `[ExcludeFromCodeCoverage]` | Production SQL Server query text | #1896: existing `*RepositorySqlServerTests` plus `PublicReadSqlShapeTests` string-shape facts exercise the factories; `EfSqlSqlServerTests` covers unused `CreatePhotoQueries`. |
| `LegacyForumRepository` 13 × `[ExcludeFromCodeCoverage]` | SQL Server legacy forum reads | #1891 covers them with `LegacyForumRepositorySqlServerTests` plus `EfLegacyForumRepositoryLegacyProbeTests`. |
| `src/QueenZone.Mobile/package.json` `overrides.image-size` and `npm-advisory-allowlist.json` (2 GHSAs) | Stale 1.2.1 override and expired image-size advisory exceptions | Expo 58 / Metro 0.87 dropped the dependency. The two expired allowlist rows blocking the gate and the stale override were removed (#2552). |

### Remove with a linked issue

| Location | What | Why it exists | Issue |
| --- | --- | --- | --- |
| `src/QueenZone.Mobile/patches/expo-modules-autolinking+58.1.1.patch` | Explicit Swift file inputs for unsigned CI Simulator builds | The native directory walk shares a 5s deadline with parsing. Keep Expo validation and timeout. Remove the patch and three Xcode settings once upstream provides reliable discovery on hosted builds. | #2771 |
| `src/QueenZone.Mobile/package.json` | `react-native-reanimated` 4.5.1 and `react-native-worklets` 0.10.1 exact pins | Expo SDK 57 matrix. Worklets 0.12.2 (GHSA-5fj2-4frq-gpxm) needs SDK 58. | [#1782](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/1782) |
| `src/QueenZone.Mobile/src/screens/photos/ZoomableArchiveImage.tsx` and its test | Pinch and double-tap run on the JS thread (`runOnJS`), locked by a test | Works around a native Reanimated worklet abort on SDK 57. Re-test after the upgrade. | [#1782](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/1782) |
| `src/QueenZone.Mobile/eslint.config.js` | 3 React Compiler rules still globally `off` (`refs` 58, `set-state-in-effect` 30, `immutability` 22); `purity` is off only for the serialized iOS widget | Mostly the "latest ref" `fetcherRef.current = fetcher` pattern in the server-state hooks. | [#1821](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/1821) |
| Mobile renderer overrides in `package.json` | `domutils@3` → direct 4.1.2 and `css-what@6` → ^8.1.0 | Native HTML and SVG selectors still request affected versions. Remove when upstream ranges allow patched releases. Recheck native rendering, the installed tree and the advisory gate. | [#2467](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/2467) |
| `GHSA-vfj7-8cjw-p6xm` braces exception | Remove (2026-10-31) | GitHub withdrew the advisory on 2026-10-23 as not practically exploitable; the current full-graph npm audit no longer reports braces. Removed only that allowlist row before its 2026-11-01 00:00 UTC / 08:00 Perth expiry block. No dependency patch, expiry extension or gate change. The [21 October review](braces-sdk58-review-2026-10-21.md) is historical. | [#2016](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/2016) |
| `src/QueenZone.Mobile/package.json` security overrides | glob ~14.0.9 for affected glob >=9 consumers; minimatch 11.0.10 for affected minimatch >=7 consumers; xcode uuid 11.1.1 | Fix Dependabot alerts while upstream ranges lag. Preserve legacy glob 7/minimatch 3 APIs. Remove when upstream ranges accept patched versions. Zod upgraded to 4.6.7 and its exception removed on 2026-11-11. | [#2467](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/2467) |
| `src/QueenZone.Mobile/npm-advisory-allowlist.json` (`GHSA-fc5q-39xc-vjpf`) | Temporary picomatch exception through 4.0.7, expires 2027-02-16 | No published patched release on 2026-11-18. Current graph uses picomatch from Expo CLI, Jest, tinyglobby, and micromatch; application source has no picomatch imports. Remove with a patched Expo-compatible release. | [#2538](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/2538) | <!-- pragma: allowlist secret -->

### Keep

| Location | Count | Why it stays |
| --- | --- | --- |
| `[ExcludeFromCodeCoverage]` on `src/QueenZone.Data/Repositories/*`, `Sql/*`, `Storage/AzureBlobStorageBackend` | 56 | These are SQL Server- and Azure-only paths (stored procedures, `COL_LENGTH` probes, legacy tables) that SQLite unit tests can't run. They're covered by the in-memory repositories plus the opt-in SQL Express probes (see `AGENTS.md`). This is not a keep-forever licence for every SQL-only method: when a path can run in `QueenZone.SqlServerTests` (scratch schema or procedure substitution), remove the exclusion and add the #1672 pair instead, as #1892 did for `ModernForumRepository` and forum read-stat maintenance. New code should reach coverage through SQLite, in-memory, or that SQL Server project. Only add the attribute with a `Justification` naming the probe that covers it. |
| `[ExcludeFromCodeCoverage]` on `src/QueenZone.Data/Entities/*` | 46 | EF entity property bags. Newer entities don't carry it, so don't add it to new ones. |
| `[ExcludeFromCodeCoverage]` on `src/QueenZone.Tools/*` commands and `DevSnapshot` | 15 | One-shot operator tools against production SQL and blobs. Their pure logic is tested in `QueenZone.Tools.Tests`. |
| `[ExcludeFromCodeCoverage]` on thin SDK adapters in `QueenZone.Web` (`SmtpEmailSender`, `GoogleAnalyticsDataClient`, auth/telemetry registration, `UgcHtml` sanitizer wiring) | 5 | Each wraps a third-party client behind an injectable seam that is tested. |
| `src/QueenZone.Data/Repositories/EfAdminNewsRepository.cs` `#pragma warning disable EF1003` | 3 | The raw SQL comes from fixed schema-detection branches (`LegacyNewsSchema`), not user input. Parameters still go through `{0}` placeholders. Don't copy this for SQL built from request data. |
| `src/QueenZone.Web/Api/Member/MemberApiEndpoints.cs` `#pragma warning disable CS8509` | 1 | Maps each closed `SubmitOutcome` variant to a different HTTP result. C# can't prove the hierarchy is closed, and a throwing discard arm would be dead code. If every failure is handled the same way, use an `is` check instead (see `Submit/News.cshtml.cs`). |
| `@typescript-eslint/no-require-imports` disables in mobile | 29 | Three legitimate cases: Jest `jest.mock` factories (they must `require`), CommonJS files Expo loads in Node (`app.config.ts`, `apiEnvironments.cjs`, config plugins), and platform-gated lazy native modules (`widgetSync`, `androidWallpaper`, AsyncStorage in `offlineQueue` / `share`). Each line already gives its reason. |
| `ZoomableArchiveImage.tsx` `react-hooks/exhaustive-deps` | 2 | Reanimated shared values are stable refs, but the lint rule can't tell. |
| `navigation/types.ts` `no-empty-object-type` | 1 | React Navigation's `RootParamList` augmentation must be an interface. |
| `uploadFile.native.test.tsx` `import/first` | 1 | `jest.mock` has to run before the import under test. |
| `src/QueenZone.Mobile/package.json` `overrides` for `react-dom` / `react-test-renderer` 19.2.3 | 2 | Keeps peer React packages on the exact `react` version Expo SDK 57 ships. Move them with `react`. |
| Exact mobile versions such as `@react-native-async-storage/async-storage` 2.2.0 and `react-native-svg` 15.15.4 | — | These are the SDK 57 bundled versions written by `npx expo install`. Expo Doctor enforces them. |

### .NET 11 dependency alignment (#2796)

Keep the direct `Microsoft.Bcl.Cryptography` 11.0.1 reference in
`QueenZone.Data` while SqlClient 8.0.0 otherwise resolves vulnerable 10.0.15.
Remove this direct reference once the SQL client dependency graph supplies a
patched version without it. The .NET 11 upgrade also removes the project-local
Pkcs 10.0.15 overrides; remaining Pkcs references use the central 11.0.1 version.

## Keeping this current

- `config/suppression-baseline.json` holds the per-file count of **unlinked** suppressions. `node scripts/check-suppressions.mjs` runs in the `Suppression check` workflow and fails when:
  - a file gains a suppression that doesn't name an issue on the same line (`(#1234)` or an issue URL), or
  - a file drops below its baseline. Run `node scripts/check-suppressions.mjs --write` and commit the lower baseline. The ceiling only goes down.
- `node scripts/check-suppressions.mjs --list` prints every unlinked suppression with its line.
- When a "remove with" issue lands, delete its row here. When you add a "keep", add a row with the reason.

## Native forum player boundary (#1958)

Keep `react-native-webview` at Expo SDK57's supported 13.16.1. The native renderer keeps htmlparser2 10 and domhandler 5. See the renderer overrides above for domutils (#2467). No advisory exception, coverage exclusion or suppression was added. `withForumWebViewBoundary.cjs` is a guarded CNG patch for native fullscreen signaling, disabling Android downloads and preserving Android frame/gesture navigation with fail-closed timeouts. Remove it when the maintained integration exposes those guarantees; re-audit on every WebView upgrade. Details and unverified platform limits: `docs/mobile-forum-youtube.md`.
