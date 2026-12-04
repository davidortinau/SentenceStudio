# SwiftUI Next complete move

The iOS project now references only SwiftUI Next. Old `App/` and `Features/`
sources remain as migration references but are excluded from the iOS build,
as are the old rendering helpers and `NativeSystemState`'s UIKit access.
The macOS head is unchanged. This branch is not a release.

`src/SentenceStudio.Native.iOS/Next/` contains the new entry adapter and the
sign-in, sync-readiness and Voice & Quiz components. They reuse `NativeServices`,
`NativeAuthPresenter` and `SettingsCoordinator`; those services are unchanged.
`NextAppComponent` mounts the slice 1 journey: launch progress, sign-in,
sync readiness, a tab shell (Study and Settings tabs, each with its own
navigation stack) and the Voice & Quiz destination. There is no old-runtime fallback.

Since package `.4` the password row uses `SecureField` with a reveal button in
every configuration; the Debug plain-text password is removed. Forgot password
and registration are hidden until their screens move (slice 8). Package `.5`
closed the determinate progress, button style/role/tint, image-from-bytes,
toolbar, sheet, cover and countdown-ring markers in the Dashboard and Quiz.
Code still marked "Waits for Next runtime" is listed in "Runtime gaps" below.

The local preview package is
`lib/swiftui-next/Microsoft.SwiftUI.Next.0.2.0-next.20261204.8.nupkg`.
Its SHA-256 is
`e782bf7df141812e04a2ba717389c47b5ebc264f7bb1277a27da7db7bd75350c`.
The iOS project uses this worktree-owned feed through its local NuGet config.
No global NuGet configuration or shared local feed was changed.

## Pending slice acceptance

- Done with `.4`: secure/revealed input row, control enablement (text fields,
  toggles, action buttons), scene-phase callback, navigation paths and tabs.
  The adaptive Settings split is for iPad and is not connected yet.
- Keep the existing source style roles, stable IDs and English/Korean resources.
- Preserve the source's Remember Me behavior and auth readiness/Onboarding outcomes.
  Settings entry is owner-gated, but the unchanged preference values are device-wide,
  not account-specific.
- Debug journey verified on the dedicated simulator against the isolated API (see
  "Package .4 evidence"). Release is not accepted: NativeAOT is blocked by the
  separate EF work.
- The iOS host suite passes 555 of 555 tests.
- The focused shared `NativeQuizSettingsTests` pass 3 of 3 tests.
- The old SwiftUI view-host tests remain reference coverage only; they do not
  validate the Next app's rendering.

The iOS build uses `bin/Next/` to keep old app outputs separate.
`scripts/ios-build.sh` checks the Next framework against its package and rejects
an app that also contains the old bridge.

## Appearance and visual parity

`docs/swiftui-next/visual-system.md` maps the released theme system (10 themes,
Light/Dark/System, font scale 0.85-1.5, theme fonts) to Next. `NextStyle` builds the
root `Theme` (palette with `@role` colors, theme fonts, `FontScale`) and the type,
button, card and row roles from the source catalog; `AppearanceComponent` is the
Settings > Appearance screen on Next.

On package `.6` the slice 1-3 screens, Skills, Vocabulary (list, word,
duplicates), Minimal Pairs, Appearance and the slice 8 Settings/Profile screens
use the theme palette, theme fonts, Bootstrap buttons, cards and row surfaces.
The tab bar is hidden on pushed pages, as in the source.
Before/after pairs against the released old-bridge build, and every remaining
difference with its blocking gap: `parity/README.md`.

Verified on the dedicated simulator (Debug): a theme, mode or text-size change
restyles the running app (tab bar included) and is kept after a relaunch
(`parity/dashboard-seoulpop-dark-150-after-relaunch.png`, and the `.5`
evidence `parity/appearance-sketchy-light-150-after-relaunch.png`). The
simulator was set back to Seoul Pop, Dark, 100%.

## Runtime gaps

Closed by `.6`: R1-R4 (theme palette, page background, row/card surfaces,
`StyledText` and theme fonts, box/buttonBox/rows/page groups, `Surface`,
`Circle`, `VGrid`, `Scroll`), symbol tint and size, multi-line `TextField`
(mnemonic story, skill description), sheet side padding (box group), and tab
bar hidden on pushed pages (page group `TabBarHidden`). R12 is closed: graded
quiz tiles keep the Success/Danger fill
(`parity/quiz-graded-seoulpop-dark-after.png`). Items below that name these
are history; the code markers for them are removed.

Closed by `.7` (package commit `d575853a`, adoption in commit
"feat(ios): dialogs, menus, secure reveal and focus on Next .7"):

- R11 `Menu`: Vocabulary filter menu and select actions, Vocabulary word
  example actions and Add to Resource, Skills filter menu and Quiz More menu.
- R13 `ConfirmationDialog`/`Alert`: Skills delete, Vocabulary word delete,
  Vocabulary bulk delete, Minimal Pairs delete (alert) and Profile delete
  (alert). The `Sheet` work-arounds are removed.
- `IsEnabled` on `Picker`: Vocabulary word pickers, Onboarding preferences,
  Profile pickers and Learning Mode ignore input while busy, as in the source.
- `SecureField` `Revealed` and `ContentType` (`password` on sign-in,
  `newPassword` on register): reveal keeps one field, so iOS no longer shows
  "Save Password?" when Show is tapped
  (`parity/signin-reveal-seoulpop-dark-pair.png`; the old build shows the prompt).
- `Focused`/`FocusChanged`: the Onboarding name field takes focus as in the
  source. Sign-in Return does not move focus in the source, so it is unchanged.
- Evidence: `parity/README.md`, "Dialogs, menus and secure fields (`.7`)".

Open:

- R12: a disabled tinted `borderedProminent` button draws gray (still open on
  `.7`).
- `IsEnabled` on a `DialogAction`: the source Profile delete alert keeps Delete
  disabled (`SettingsPagesComponents.cs:15`); on Next it looks enabled and only
  closes the alert (no delete). The old build also draws it enabled.

- The segmented Picker and the large navigation title use the system font
  (known `.6` gap; the runtime does not use a UIKit appearance proxy).
- Navigation title display mode: the source uses an inline title on every
  pushed page (`App/ApplicationScene.Activities.cs:73,212`); Next shows a large
  title.
- Button accessibility label: icon-only buttons (Shadowing Play
  `Next/ShadowingComponent.cs:168`, Quiz prompt info) keep a title.
- Strikethrough and opacity on a completed plan card
  (`Next/DashboardSections.cs:220`).
- R10: `ByteImage` rendered and failed callbacks (Quiz photo).
- `BottomInset` (pinned footer), the Shadowing waveform, `StackingWhenTooWide`
  and a flow layout (`Next/ReadingComponent.cs:9-18`,
  `Next/ShadowingComponent.cs:9-15`); `HorizontalGrid`
  (`Next/VocabularyWordComponent.cs:650`).
- `Searchable` (Vocabulary and Library search). Vocabulary uses a controlled
  `TextField` in a `Section`, without filter tokens
  (`Next/VocabularyListComponent.cs:59,601`).
- PhotosPicker and WebView (slice 4).
- Slice 6 Vocabulary (all marked `// Waits for Next runtime:` in
  `Next/Vocabulary*.cs`; R11 `Menu` and R13 dialogs are closed by `.7`):
  - `SwipeRow` (swipe actions): list row Study/Delete and resource Remove
    (`VocabularyListComponent.cs:382`, `VocabularyWordComponent.cs:815`).
  - Multi-line text editor (`TextEditor`) for the mnemonic story
    (`VocabularyWordComponent.cs:375`).
  - Navigation subtitle (`VocabularyListComponent.cs:51`); the count shows in a
    caption section.
  - Accessibility label, selected trait and announcement
    (`VocabularyListComponent.cs:347,415`, `VocabularyWordComponent.cs:199,266`,
    `VocabularyDuplicatesComponent.cs:186`).
  - R2 surfaces and a horizontal grid for badges
    (`VocabularyWordComponent.cs:634`); R1-R4 for duplicate rows
    (`VocabularyDuplicatesComponent.cs:13`).
  - Not ported on Next yet: Recent lookups (`VocabularyListComponent.cs:123`)
    and Choose My Own study from a row (`VocabularyListComponent.cs:406`).
  - Evidence (Debug, `.5`, dedicated simulator): `slice6/vocab-list.png`,
    `vocab-search.png`, `vocab-filter.png`, `vocab-edit.png`, `vocab-edited.png`,
    `vocab-relaunch.png`, `vocab-relaunch-tag.png`, `vocab-add.png`,
    `vocab-added.png`, `vocab-added-row.png`, `vocab-delete-confirm.png`,
    `vocab-deleted.png`, `vocab-duplicates.png`.
- Slice 6 Minimal Pairs (all marked `// Waits for Next runtime:` in
  `Next/MinimalPairsComponents.cs`):
  - `Searchable`: the list search is a controlled `TextField` (`:55,130`).
  - `SwipeRow`: row Study/Delete show from the row's ellipsis button (`:55,338`).
  - Delete asks in an `Alert` (closed by `.7`).
  - Navigation subtitle "{n} pair(s)"; the count shows in a caption (`:122`).
  - Toast overlay: success/info notices show inline as a caption (`:17`).
  - Accessibility label, selected trait, speech language `ko-KR`, and `Hidden`
    (keep the checkmark space) (`:304,325,386,521`).
  - R1/R12: rounded tile surfaces with a coloured border, and a disabled tinted
    tile. Tiles stay enabled and a `CanSelect` guard ignores late taps
    (`:521,656`).
  - Stack the tile row when it is too wide (`:521`).
  - The source has no edit-pair page and no Study plan type for Minimal Pairs.
    Choose My Own and Library quick-add launch are not ported on Next yet.
  - Evidence (Debug, `.5`, dedicated simulator): `slice6/pairs-library-row.png`,
    `pairs-empty.png`, `pairs-create.png`, `pairs-list.png`,
    `pairs-relaunch-count.png`, `pairs-session.png`,
    `pairs-session-audio-notice.png`, `pairs-feedback.png`, `pairs-summary.png`,
    `pairs-delete-sheet.png`, `pairs-deleted.png`,
    `pairs-relaunch-after-delete.png`. The isolated API did not answer
    `/api/v1/speech/synthesize` within 10 s, so the audio notice shows and no
    playback was heard.
- Slice 8 Account, Onboarding, Profile and Settings (all marked
  `// Waits for Next runtime:`):
  - R2/R4 symbol tint: Register envelope and password-rule icons; the rule text
    carries the Success/Danger color (`Next/AccountComponents.cs:74`).
  - Accessibility label on each password-rule row (`AccountComponents.cs:75`),
    on the current onboarding step dot and name field
    (`OnboardingComponent.cs:15`), and "Save profile" on Save
    (`SettingsPagesComponents.cs:17`).
  - R3/R4 centered rows and hidden row backgrounds for the onboarding start
    button, Back/Next pair and step dots; R2 tint for progress markers
    (`OnboardingComponent.cs:13`).
  - Accessibility selected trait on the chosen language row
    (`OnboardingComponent.cs:241`).
  - `Picker` `IsEnabled` and the Profile delete dialog are closed by `.7`.
  - Onboarding is not a paged `TabView` in the source either; no new gap.
  - Coach (Sam) row is not ported: Sam is not on Next yet.
  - Evidence (Debug, `.5`, dedicated simulator, isolated API): `slice8/`
    `settings-home.png`, `learning-mode-practice-led.png`, `about-whats-new.png`,
    `profile-saved.png`, `profile-relaunch.png`, `profile-delete-confirm.png`,
    `sign-out.png`, `register-validation.png`, `register-success.png` (opens
    onboarding), `onboarding-welcome.png`, `onboarding-native.png`,
    `onboarding-name.png`, `onboarding-preferences.png`, `onboarding-finish.png`,
    `onboarding-shell.png`, `forgot-sent.png`, `signin-restored.png`,
    `learning-mode-reopen.png`.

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

## Slice 1 evidence (Debug, Next `.2`)

- Real sign-in with the canonical account opened the shell; a relaunch restored
  the session to the [shell](after-shell-restored.png). Logout returned to sign-in.
- [Voice & Quiz](after-voice-quiz.png) loaded the real Korean voice (Ji-Young).
- With all modalities off, the coordinator turned Text back on and showed
  ["At least one question modality is required"](after-voice-quiz-modality-rule.png)
  in a separate section below Save, as on the old screen.
- Prompt language, slider (2 s to 5 s) and Save gave
  ["Preferences saved"](after-voice-quiz-saved.png) in the same location.
- A Language change replaced the voice row with a loading row, then reloaded the
  list with that language's stored voice (French: Adam).
- Back closed the destination. After relaunch the [saved values](after-voice-quiz-relaunch.png)
  were kept (Native language, Text only, 5 s). The Language picker opens on Korean,
  as on the old screen (`NativeQuizSettings.Read` defaults to Korean).
- Test note: on the iOS 27 simulator a synthesized tap does not flip a SwiftUI
  Toggle; a short drag across the switch does. Pickers and buttons accept taps.
- Package `.3` (same source commit) adds only a UIKit `NextHost`; it is not used.

## Slice 2 evidence (Debug, Next `.2`)

- The canonical test account is a new learner, so the Dashboard showed the
  [Welcome page](slice2/01-welcome-next.png). Create Starter Resource made the owned
  starter resource and loaded [Today's plan](slice2/02-plan-next.png).
- The Vocabulary Review card opened the [quiz](slice2/03-quiz-next.png). A choice
  showed ["Correct!" and Next](slice2/04-quiz-feedback-next.png). Ten turns reached
  the [Session Summary](slice2/05-quiz-summary-next.png); Done returned to the plan with the
  card [completed](slice2/06-plan-completed-next.png) and a 1-day streak. The values were kept
  [after relaunch](slice2/07-plan-after-relaunch-next.png).
- Back in the middle of a quiz saved the run and [returned to the plan](slice2/08-back-mid-quiz-next.png).
  A save failure on Back keeps the quiz open with Retry, as in the old head.
- Waits for Next runtime: determinate progress (the plan track), tinted buttons, images from bytes, toolbar and sheets, the timer ring.
  Only Vocabulary Review cards open; the other activities come in later slices.
- Text-entry quiz turns and autoplay audio were not reached with the starter data.
- Waits for slice 3: a learner with no target language sees a message instead of Onboarding.

## Slice 3 evidence (Debug, Next `.2`)

- Test data: one owned transcript resource ("Slice 3 Test Passage") and two plan rows
  (Reading, Shadowing) were inserted into the simulator database only (inserts, after a
  backup). The starter resource has no transcript.
- The Reading card opened [Reading](slice3/reading-next.png): title, passage sentences,
  and per-word buttons. Play/Previous/Next are disabled while there is no audio.
  A word tap opened the [word panel](slice3/reading-word-panel-next.png) with the real
  AI definition, Remember This Word and Close. Close removed the panel; Back returned
  to the refreshed plan.
- The Shadowing card opened [Shadowing](slice3/shadowing-next.png). Next moved to 2 of 4
  and Slow showed the [checkmark](slice3/shadowing-next-slow.png).
- The isolated backend has no speech service, so both screens show the audio-failure
  text. Playback, seek, and the playing sentence highlight were not reached.
- Waits for Next runtime: flow/wrap layout for word rows, sheet for the word panel,
  scroll-to, bottom inset, typography and tint, several buttons in one row,
  determinate progress, waveform and adjustable accessibility actions, toast,
  viewport width.

## Package .4 evidence (Debug)

- [Launch](slice1-4/01-launch.png) restored the session into the tab shell.
- Settings > [Voice & Quiz](slice1-4/02-voice-quiz.png); Mixed + Save showed
  ["Preferences saved"](slice1-4/03-voice-quiz-saved.png).
- The Study tab opened [Reading](slice1-4/04-reading-in-study-tab.png) while Voice & Quiz
  stayed open in the Settings tab. Back in each tab returned to its
  [root](slice1-4/05-study-after-back.png).
- Home then relaunch logged "The app left the foreground" and "returned to the
  foreground" from the scene-phase callback. After terminate and relaunch,
  [Mixed was kept](slice1-4/06-voice-quiz-after-relaunch.png).
- Logout showed the [SecureField sign-in](slice1-4/07-sign-in-secure.png), the
  [masked](slice1-4/08-password-masked.png) and [revealed](slice1-4/09-password-revealed.png)
  password. Sign-in returned to the [Study tab](slice1-4/10-signed-in-study-tab.png).
- Test notes: the tab bar is not in the accessibility tree (tap by position).
  The reveal swap removes the SecureField, so iOS offers "Save Password?" before
  sign-in; dismiss it with Not Now.

## Isolated test environment

The dedicated simulator is `SentenceStudio SwiftUI Next 964121a6`, iPhone 18 Pro
on iOS 27.0, UDID `B6FA1D06-2D62-4B69-ACA7-56C4DE01145D`. The installed Debug
app uses `com.simplyprofound.sentencestudio.native.debug`. The Next-only app
has been installed over the reference app without uninstalling it or clearing data.
Build and launch it with `scripts/ios-sim.sh <UDID> --api <isolated API URL>`.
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
