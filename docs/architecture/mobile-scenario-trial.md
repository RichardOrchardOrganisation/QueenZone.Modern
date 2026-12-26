# Isolated device trial

Use a dedicated booted emulator or simulator and the development Release embed from
the [device smoke instructions](../../src/QueenZone.Mobile/README.md).
The runner installs and clears the app. Do not use a personal device. This is an
opt-in comparison under #2687. Scheduled smoke, journeys and feature proofs keep
their existing entry points and cross-screen assertions.

```sh
node scripts/run-mobile-scenarios.mjs android smoke 04
node scripts/run-mobile-scenarios.mjs android smoke reverse --skip-build
node scripts/run-mobile-scenarios.mjs ios journeys all
node scripts/run-mobile-scenarios.mjs ios journeys 11 --skip-build
```

Choose android or ios, smoke or journeys, then a two-digit ID, all or reverse.
Use --skip-build only with the matching binary already built for this platform.
A batch builds once, then starts a new Testing host and installs the same app
for each case. The host writes an independent fixture outside the artifact
tree. The runner deletes it on return. No external database is involved.
The app data reset removes navigation, cache, scroll, theme and crossword
progress. The smoke embed skips keychain restore. The journeys harness clears
the Android package or uninstalls on iOS **before** copying the attachment.
Never clear app storage a second time between that copy and case 10.

| ID | Initial state and fixture | Assertions retained in the original flow |
| --- | --- | --- |
| 01 | Fresh signed-out launch | Home, hero and environment banner |
| 02 | 01 | News, photos, archive, forum and Home tabs |
| 03 | 01 with hero visible | Hero to article, seeded title and back |
| 04 | 01 | News 1003, article destination, headline and back |
| 05 | 01 | Photo category and viewer navigation |
| 06 | 01 | Archive hub and search results |
| 07 | 01 | Forum board and thread navigation |
| 08 | 01 | Signed-out profile and gated compose |
| 09 | 01 then Home masthead | Authenticated member, inbox and seeded conversation |
| 10 | Clean install with attachment, own launch and sign-in | Upload, read back and open attachment |
| 11 | 01 then masthead and explicit member sign-in | Published article to linked forum thread and reply affordance |
| 12 | 01 then own sign-in | One unread conversation from Contract Other |
| 31 | Clean install, own launch | Fill, check, pause, resume and reopen crossword |
| 32 | Clean install, own launch | Large crossword, cell selection, zoom and fit |
| 33 | 01 then Home masthead | Appearance and repeated crossword link in both themes |

Inspect maestro-results/isolated under the mobile project. Each run gets a fresh
directory, a scenarios.json summary and a subdirectory per case with the entry
file, JUnit, attempt record and diagnostics. A failed or missing report stops
the batch. Run later IDs individually after investigating. A run that stops
early has no observations for the remaining IDs.

## When the first case stops before Maestro

Every batch starts with a Release build of QueenZone.TestHost, including when
`--skip-build` reuses the native binary. The runner never substitutes an old
host after a failed build. It starts a fresh process and fixture per case.
A failed compile stops the batch with `failurePhase` set to `host-build`,
the original exit status and a null invocation in `scenarios.json`. When the
compiler supplies one, `firstError` contains a diagnostic code and, for supported
source locations, a filename and position. The console has the full error.
Keep raw build logs private. Never count a build exit as an app failure.

If many unchanged pages suddenly report RZ1021 followed by duplicate member
errors, record the first location, `dotnet --info` and the selected SDK path.
See [the Razor diagnosis](https://github.com/dotnet/roslyn/issues/85656#issuecomment-6969645202)
and [#2741](https://github.com/RichardOrchardOrganisation/QueenZone.Modern/issues/2741).
The .NET 10 JIT fix shipped in runtime 10.0.13. Use a current serviced .NET 10
SDK as described in the [setup guide](../../README.md#local-development).
Check genuine markup errors separately. Do not restart shared compiler servers
or repeat a failed assertion to obtain a pass.

## Rollout evidence

Record the SHA, runner, device, versions and total duration. Compare the same
binary in the original suite, individually and in reverse on both platforms.
Compare warm runs separately from the initial build. Repeat 10 and 12 to check
that the attachment and unread state reset. Keep each cross-screen journey intact.
For negative controls, use the existing #2471 photos navigation and attachment
download defects in disposable trial builds. Require the photos destination
and attachment-opened assertions respectively to fail. Keep those runs outside
the reliability sample. Do not replace the scheduled suites until these
controls, elapsed cost, fixture isolation and both platform runs are recorded.
