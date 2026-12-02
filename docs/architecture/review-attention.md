# Review attention and mobile boundaries

CI's change-classification job reports concrete reasons to inspect security,
schema/SQL, API, native and delivery changes. `scripts/review-risk.mjs` supplies
the tested rules; CI publishes the matched files in its job summary and exposes
`review_attention` and `review_reasons` outputs. Deleted and renamed-away paths
are included using `--no-renames` against the immutable event base.

These flags are advisory. They do not approve a PR, enforce a human-review gate,
or authorize auto-merge. A path outside these patterns can still introduce a
security, privacy, concurrency or data-loss defect. Keep existing CODEOWNERS,
branch protection, merge queue, tests and uploaded UI-proof requirements. Review
payment/webhook, authorization and synchronization implementations as well as
their assertions. Do not decide that a UI or endpoint change is safe by its path.

## Mobile boundaries

Screen/UI modules, including colocated hooks, use typed feature APIs. ESLint
blocks raw transport imports from `api/client` and the API barrel,
AsyncStorage, SecureStore and React Native's raw bridge registries. Type-only
transport imports, typed feature APIs and test doubles remain supported.
`scripts/boundaries.test.mjs` exercises the real ESLint configuration in preflight.

Account transport lives in `src/api/account.ts`. Deletion-receipt persistence and
widget-tip preferences live in focused `src/storage` modules, preserving their
existing keys and failure behaviour. The deletion receipt remains in the existing
AsyncStorage backend; this extraction does not claim a storage-security upgrade.

This is a narrow import boundary, not a whole-program dependency analysis. Direct
`fetch` used by other existing feature paths and dynamic module loading are not
covered by this rule. Expand boundaries through measured refactors with behaviour
tests rather than adding blanket exclusions or banning all feature API imports.
