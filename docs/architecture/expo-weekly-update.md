# Weekly Expo publisher

The mobile maintainer reviews the weekly dependency PR. **Expo weekly update** runs on Sunday at 21:00 UTC (Monday 05:00 in Perth). An organization owner manages the private [QueenZone Expo Weekly App](https://github.com/organizations/RichardOrchardOrganisation/settings/apps/queenzone-expo-weekly). Repository administrators maintain its installation and the public client ID.

## Trust and provisioning

1. Install the organization-owned App only on `RichardOrchardOrganisation/QueenZone.Modern`. Grant repository Contents and Pull requests read/write and mandatory Metadata read. Leave webhooks, account and organization permissions off.
2. Under Credentials → Workload federation, restrict the GitHub Actions policy to this repository, `.github/workflows/expo-weekly-update.yml`, branch `main`, and events `schedule` and `workflow_dispatch`. Keep GitHub's default issuer and audience. Review every policy because any matching policy grants access. [GitHub's workload federation feature](https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/creating-a-workload-federation-policy-for-a-github-app) is in public preview.
3. Set the repository Actions **variable** `EXPO_WEEKLY_APP_CLIENT_ID` to the App's public client ID. The workflow needs no personal token, private key, client secret or Bitwarden entry. Do not copy a login or deployment credential. Keep the App slug `queenzone-expo-weekly` stable. Changing its identity requires reviewing the workflow and any outstanding weekly PR.
4. Dispatch **Expo weekly update** on `main` and record the URL, first result, publication outcome and next scheduled run in #2680.

Only the preflight and publisher jobs can request GitHub Actions OIDC tokens. Preflight requests a read-only App token and checks PR access before dependency work. The alignment job runs npm and Expo Doctor with read-only checkout and no federation permission. Only after alignment passes does the publisher request its own installation token with write access. The pinned [GitHub token action](https://github.com/actions/create-github-app-token) revokes each token at job completion. Keep the action at v3.5.0 or later with OIDC support.

## Failure and recovery

- Follow [first-failure triage](testing-policy.md#failure-triage). For a missing variable, verify its name and scope. For a token exchange failure, check the installation, workflow path, ref, event, client ID and federation policy. For a later 403, check the App's granted permissions and repository rules. A successful read cannot establish write access.
- Keep Expo Doctor and advisory checks mandatory. A dependency failure is independent of publisher authentication.
- With changes, verify exactly one PR from `deps/expo-weekly` into `main` by `queenzone-expo-weekly[bot]` and normal CI on its commit. With no changes, only the App's matching open PR may close. A changed or unrecognized branch can cause a rejected push. Review its head and ownership before intervening. Never force past a rejected lease.
- For suspected misuse, suspend the installation, stop active runs and review the organization audit log and App policies before restoring access. No scheduled credential rotation is required.
