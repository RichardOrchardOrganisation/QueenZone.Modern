# Updating React Navigation bottom tabs

The 7.22.1 patch keeps both TabBarIcon opacity layers as native views. A
patch-package warning can mean it applied to an unreviewed release. The
installed-version test deliberately rejects that situation. In #2671,
7.24.0 reached that test even though patch installation succeeded.

Dependabot excludes only this package from the two mobile minor/patch groups.
[Individual PRs remain eligible](https://docs.github.com/en/code-security/reference/supply-chain-security/dependabot-options-reference#groups).
Review security updates as soon as they arrive. An earlier grouped PR may
still contain the package until it is regenerated. Keep all unrelated packages
in their normal groups.

## Review one navigation change at a time

1. The mobile maintainer reviews upstream release notes, the TabBarIcon source
   and compiled module against 7.22.1. Revisit #2673 and the linked upstream
   report on each release or security alert. Check how both opacity layers
   behave when focus changes. Record the upstream revision and decision.
2. In a dedicated branch, update the exact version and lock. If the workaround
   remains necessary, regenerate it with the installed patch-package tool for
   that exact version after editing both src/views/TabBarIcon.tsx and
   lib/module/views/TabBarIcon.js. Remove the old patch. Update the reviewed
   version in TabBarIconPatch.test.tsx only after checking the installed code.
3. Run npm ci in src/QueenZone.Mobile. Inspect both installed files for
   collapsable disabled on the active and inactive layers. Run npm run
   preflight and npm run coverage. From the repository root run
   `node --test scripts/mobile-navigation-policy.test.mjs`.
4. Run Android smoke, journeys and the repeated navigation comparison from
   #2689 on fixed builds. Compare Home to Archive tab changes, reopening the
   crossword, repeated links, warning counts, process exit and native logcat
   with the patched control. Record the device, runtime, SHA and links. A
   single passing proof cannot establish that the crash has stopped.
5. Remove the patch, group exclusions and pin-specific checks together only
   after an upstream fix or removal of the affected layers is verified on
   device. Keep a behavioral regression test. If evidence is sparse, leave
   the workaround in place and record a review date on the tracking issue.
