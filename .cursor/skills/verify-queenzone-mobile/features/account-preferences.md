# Account and local preferences

Feature: `mobile.account.preferences`. Use the dedicated Testing host and a
Release-embedded app. The flow set covers settings reads, account appearance
writes, deletion confirmation and the iOS-only home widget-tip preference.

Run `capture-proof -Feature mobile.account.preferences -Platform android` using
the mobile skill helper, or dispatch `mobile-device-smoke.yml` with `suite=proof`,
`feature=mobile.account.preferences`, `platform=both` at the PR head.

`18-account-settings-proof.yaml` checks display-name and messaging controls.
`39-appearance-storage-proof.yaml` resets app state, dismisses the iOS widget tip,
signs in with the synthetic fixture and selects the account's Dark appearance.
`40-deletion-boundary-proof.yaml` opens deletion details and submits an empty
confirmation; it must stay on the confirmation form without deleting the member.

Inspect the uploaded screenshots for visible controls and errors on both
platforms. Component tests separately cover successful writes, receipt storage,
sign-out and transport failures. This proof does not submit an actual deletion.
