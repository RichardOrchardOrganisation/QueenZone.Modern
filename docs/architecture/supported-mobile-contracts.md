# Supported mobile consumer contracts

CI runs the current consumer suite and immutable historical mobile clients against
the proposed backend's dedicated Testing host. Historical source, schemas, tests
and package locks come from the commits in `config/supported-mobile-clients.json`.
They never import the working branch's client implementation.

The initial baselines are the latest confirmed Google Play internal-testing upload
(2 November 2026) and TestFlight upload (5 November 2026). The registry links the
successful upload runs. This is evidence of distribution to testing channels, not
public store approval, installation counts, or coverage of every earlier build.

## Running and maintaining the checks

After building the Release Testing host and installing current mobile packages:

```bash
export MOBILE_CONTRACT_BASE_SHA="$(git rev-parse origin/main)"
bash scripts/run-supported-mobile-contracts.sh
```

Fetch full Git history first. The runner extracts each historical mobile tree into
a temporary directory, installs its locked dependencies without lifecycle scripts,
and runs its original consumer suite through the current portable launcher. Each
client gets a fresh Testing host and synthetic fixture. No production credentials,
database, native runtime, or store connection is needed. Missing commits, failed
installs and incompatible responses fail the job; there is no skip fallback.

The existing **Mobile API consumer contracts** CI check includes these runs on PRs
and merge groups. The registry is read from both the immutable base and candidate:
removing or replacing a baseline cannot avoid testing it in that same change.
The registry and runner are covered by existing CODEOWNERS entries.

After a successful mobile upload, add its exact source SHA and upload-run URL in
a reviewed PR. Keep earlier supported clients. Remove a baseline only through an
explicit support-retirement decision; a new upload alone does not retire installed
builds. Expand the initial registry when support for older distributions is confirmed.

These checks cover the journeys and assertions present in each historical suite.
They do not prove every endpoint, semantic compatibility beyond those assertions,
native behaviour, or production database behaviour. Extend current consumer tests
as features ship; retain their release commits. Breaking changes still require a
new API version under ADR 0019.
