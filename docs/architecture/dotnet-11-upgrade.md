# .NET 11 upgrade and rollout

Issue: #2796. Provider prerequisite: PR #2797.

The application and test hosts target `net11.0`. `global.json` selects stable
.NET 11 SDKs from 11.0.101 onward. ASP.NET Core, EF Core, the EF CLI and OAuth
providers move together. Keep .NET 10 installed alongside .NET 11 for the
pinned SQLPackage tool; a private installation must contain both runtimes.

## Infrastructure and release order

1. Merge the separate AzureRM 5.15.0 prerequisite. Review the trusted read-only
   infrastructure plan before approving any apply. Provider upgrades remain
   separate from application changes, as required by the OpenTofu runbook.
2. Review the application PR's plans for **both** production and dev. The web
   module changes only `application_stack.dotnet_version` from 10.0 to 11.0.
   Preserve resource IDs, B1 capacity, ingress rules and lifecycle protection.
   Reject unexplained replacements or deletes.
3. Coordinate the approved runtime apply with application deployment. The
   automatic DEV application deployment can arrive before the approval-gated
   infrastructure apply; its runtime prerequisite check deliberately stops it.
   Use `OpenTofu apply` manual dispatch with `root: dev` to validate DEV first;
   leave the automatic production apply awaiting approval until DEV is verified.
   After applying the reviewed DEV plan, rerun the DEV deployment for the same
   merged commit and verify health, login, archive pages and `/api/v1` contracts.
4. Before cutting the first .NET 11 production `vYYYY.MM.DD.N` tag, install the
   **.NET 11** win-x64 runtime on Glory11, available to the News Agent
   scheduled-task account. The News Agent is published framework-dependent
   (see [Glory11 News Agent](../ops/glory11-newsagent.md)). Without this runtime,
   the updater will promote the new zip and the News Agent will stop processing
   jobs. Keep the .NET 10 win-x64 runtime installed for previous releases and
   rollback.
5. Prepare the production release package before changing production's runtime.
   Apply the reviewed production runtime plan during the release window, then
   deploy the DEV-verified release tag through the existing production gates.
   The single-instance B1 plan has no deployment slot; allow for a restart and
   a possible interruption between runtime switching and package deployment.
   Do not assume the .NET 11 image can run the previous .NET 10 binary.
6. Roll back the runtime configuration **and** application package together if
   needed. Use a reviewed revert/plan for infrastructure and the previous known
   good release package. Never use a resource replacement as rollback.

No Azure runtime changes or production deployments are performed by preparing
this PR. Infrastructure approval remains in the existing apply workflow.

## Compatibility checks

- .NET 11 is listed as a non-preview Linux runtime by Azure's `webAppStacks`
  API. The older CLI `list-runtimes` result can lag that API.
- EF 11 defaults to SQL compatibility level 160. The local
  `queenzone_legacy_sync` mirror was read-only checked at 160. Confirm the
  production database level through approved read-only access before release.
- EF reports no pending model changes. A framework upgrade alone must not
  generate a schema migration.
- `ExecuteSqlAsync` replaces the obsolete `ExecuteSqlInterpolatedAsync` API;
  interpolated values remain parameters.
- A decimal test fixture now parses an invariant decimal string instead of
  converting a binary floating-point approximation. The expected value and
  exact equality assertion are unchanged.
- Sample gallery images use row span fills instead of per-pixel branches,
  avoiding millions of coverage-instrumented operations per test host while
  preserving the four color quadrants and crop dimensions.
- `Microsoft.Bcl.Cryptography` is explicitly aligned to 11.0.1 because
  SqlClient 8.0.0 otherwise resolves vulnerable 10.0.15 in non-web projects.

See Microsoft's [.NET 11 compatibility notes](https://learn.microsoft.com/dotnet/core/compatibility/11),
[ASP.NET Core migration guide](https://learn.microsoft.com/aspnet/core/migration/100-to-110?view=aspnetcore-11.0)
and [EF 11 breaking changes](https://learn.microsoft.com/ef/core/what-is-new/ef-core-11.0/breaking-changes).
