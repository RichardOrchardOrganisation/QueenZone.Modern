# Weekly Expo publisher

The mobile maintainer owns the weekly alignment branch and reviews its PR. A repository administrator manages the publisher credential and records its expiry in the team's credential rotation calendar. The scheduled run starts on Sunday at 21:00 UTC.

## Provisioning and rotation

1. Use a dedicated publishing identity with access to QueenZone.Modern. Create a fine-grained personal access token limited to this repository with Contents and Pull requests read/write. Obtain any required organization approval. The workflow needs to push its branch, label and maintain its PR and trigger normal validation.
2. Set the Actions repository secret `EXPO_WEEKLY_PR_TOKEN` through the GitHub settings UI. Keep its value out of chat, logs, files and command arguments. Keep the same publishing identity during rotation so the existing PR still matches the ownership check.
3. Run **Expo weekly update** on `main` after provisioning or rotation. Verify the result below before revoking the old token. Rotate before expiry and when ownership changes. An identity change requires reviewing any existing weekly PR first.

## Diagnosing failures

The first job has no checkout. It checks for an empty secret and makes a read-only request for the authenticated user. If that request fails, check GitHub availability, expiry and revocation. It cannot establish repository write access. For a later 403, check token permissions, organization approval and branch policies. Keep the credential out of the dependency job and preserve Expo Doctor and the PR advisory gate.

On a change, confirm there is one open PR from `deps/expo-weekly` into `main` and CI starts on its new commit. With no changes, confirm there is no new PR and that only a matching same-repository PR from the publisher is closed. Record the run URL and the next scheduled result in the tracking issue.
