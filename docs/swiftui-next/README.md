# SwiftUI Next complete move

The iOS project now references only SwiftUI Next. Old `App/` and `Features/`
sources remain as migration references but are excluded from the iOS build,
as are the old rendering helpers and `NativeSystemState`'s UIKit access.
The macOS head is unchanged. This branch is not a release.

`src/SentenceStudio.Native.iOS/Next/` contains the new entry adapter and the
sign-in, sync-readiness and Voice & Quiz components. They reuse `NativeServices`,
`NativeAuthPresenter` and `SettingsCoordinator`; those services are unchanged.
The current entry deliberately blocks sign-in until the runtime supplies secure
input, scene phase, adaptive navigation/tabs/splits and theme support. The
prepared feature components are not yet mounted or verified with real controls.
There is no plaintext-password or old-runtime fallback.

The local preview package is
`lib/swiftui-next/Microsoft.SwiftUI.Next.0.2.0-next.20261204.2.nupkg`.
Its SHA-256 is
`539e53a35b8db293802f2450ed0201043e1b8cd9b246c1af4dab1ad5671dbf83`.
The iOS project uses this worktree-owned feed through its local NuGet config.
No global NuGet configuration or shared local feed was changed.

## Pending slice acceptance

- Connect the secure/revealed input row, control enablement, scene-phase callback,
  navigation paths, tabs and adaptive Settings split when the runtime package arrives.
- Keep the existing source style roles, stable IDs and English/Korean resources.
- Run sign-in, Settings navigation, real voice loading, modality validation,
  Save and relaunch on the dedicated simulator. Capture the matching after images.
- Preserve the source's Remember Me behavior and auth readiness/Onboarding outcomes.
  Settings entry is owner-gated, but the unchanged preference values are device-wide,
  not account-specific.
- The new Debug entry compiles; this is not end-to-end slice acceptance.
- The current iOS host suite passes 554 of 555 tests. The remaining failure
  requires the app-entry scene-phase callback, which package `.2` does not expose.
- The focused shared `NativeQuizSettingsTests` pass 3 of 3 tests.
- The old SwiftUI view-host tests remain reference coverage only; they do not
  validate the Next app's rendering. Lifecycle coverage remains blocked until
  the new runtime callback is connected; no failing gate is skipped.

The iOS build uses `bin/Next/` to keep old app outputs separate.
`scripts/ios-build.sh` checks the Next framework against its package and rejects
an app that also contains the old bridge.

## Baseline and evidence

- [Old Voice & Quiz screen](before-voice-quiz.png).
- [Old save feedback](before-voice-quiz-saved.png): the feedback is in a
  separate section below Save Preferences.
- [Next-only startup](next-only-startup-pending.png): the dedicated simulator
  runs the new entry and shows the runtime dependency. This is not an after
  image of Voice & Quiz or proof of the sign-in/settings journey.
- The old screen was reached after registering the canonical Squad test account
  through the native app against the isolated backend. The old screen showed
  the Korean voice selection.
- The prototype compiled in an earlier, temporary dual-reference build. It was
  never hosted or run. There is no after screenshot and no proof of its behavior.
- The native iOS test suite passed 555 tests and the shared native suite passed
  1,800 tests during that temporary build. The full validation profile timed out
  in its macOS view-host run. Release NativeAOT was not verified; its EF setup
  is assigned separately.

## Isolated test environment

The dedicated simulator is `SentenceStudio SwiftUI Next 964121a6`, iPhone 18 Pro
on iOS 27.0, UDID `B6FA1D06-2D62-4B69-ACA7-56C4DE01145D`. The installed Debug
app uses `com.simplyprofound.sentencestudio.native.debug`. The Next-only app
has been installed over the reference app without uninstalling it or clearing data.
Its startup screen was captured; the authenticated shell is not mounted yet.
The prior app and a verified `slice1-simulator-data-backup.tar.gz` archive are
kept in this session's files. An earlier ZIP backup stalled on temporary app
files and was stopped before installation; it is not a valid backup.

The worktree's separate stack was started with `scripts/session-stack.sh up`.
At capture time its API was `http://localhost:50689`, its web app was
`http://localhost:50688`, and its database volume was
`sstack-20261204102355-43840-db`. These ports can change. Run
`scripts/session-stack.sh urls` to read the current addresses, and use the
canonical account in `.squad/test-accounts.md`; do not copy credentials here.

Do not run `scripts/session-sim.sh up`: it uninstalls the app and resets the
simulator keychain. `scripts/session-stack.sh down` removes the stack's data
volumes. Either action requires the Captain's permission and a verified backup.
Do not reset, erase, uninstall, or deploy to a physical device.
