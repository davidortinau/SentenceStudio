# SwiftUI Next prototype handoff

The complete iOS app will move to SwiftUI Next. The single-screen integration
has stopped; the current app still uses the old bridge. `QuizSettingsComponent.cs`
is an unconnected prototype, not part of any project or a working screen. It
uses the existing localized strings and accepts the existing settings state and
callbacks. It has not been exercised with the real coordinator.

The local preview package is
`lib/swiftui-next/Microsoft.SwiftUI.Next.0.2.0-next.20261204.2.nupkg`.
Its SHA-256 is
`539e53a35b8db293802f2450ed0201043e1b8cd9b246c1af4dab1ad5671dbf83`.
No application project or NuGet configuration references it.

## Baseline and evidence

- [Old Voice & Quiz screen](before-voice-quiz.png).
- [Old save feedback](before-voice-quiz-saved.png): the feedback is in a
  separate section below Save Preferences.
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
app uses `com.simplyprofound.sentencestudio.native.debug`. The simulator was
booted and the app signed in when this handoff was written.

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
