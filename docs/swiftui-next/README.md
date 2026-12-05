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
`lib/swiftui-next/Microsoft.SwiftUI.Next.0.2.0-next.20261204.10.nupkg`.
Its SHA-256 is
`16954cdcd72db3ef4eaa14009a30d8fe3ac3fe67c6f6922dc5cdc7cb240236b6`.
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

On packages `.6`-`.9` the slice 1-3 screens, Skills, Vocabulary (list, word,
duplicates), Minimal Pairs, Appearance and the slice 8 Settings/Profile screens
use the theme palette, theme fonts, Bootstrap buttons, cards and row surfaces.
The tab bar is hidden on pushed pages, as in the source.
Before/after pairs against the released old-bridge build, and every
difference found: `parity/README.md`. Every pair is progress, not accepted
parity; only Captain accepts parity.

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

API adopted in `.8` (package commit `ba047a34`, adoption in commits `20a76af7`
and `4cb866e6`). This is progress toward the released app, not parity; only
Captain accepts parity:

- `SwipeActions`: Vocabulary list rows (Delete, asks first), Vocabulary word
  resource Remove, Skills rows and Minimal Pairs rows (Delete). The Minimal
  Pairs ellipsis button is removed.
- Page search (`SearchEnabled`, `SearchText`, `SearchPrompt`, `SearchTokens`,
  `SearchSuggestedTokens`): Vocabulary (with filter tokens; the `TextField`
  work-around is removed), Skills and Minimal Pairs.
- `NavigationSubtitle`: Vocabulary "{n} word(s)", Skills "{n} skill profile(s)"
  and Minimal Pairs "{n} pair(s)"; the caption rows are removed.
- `TextEditor`: the Vocabulary mnemonic story and the skill description.
- `HScroll`: the Vocabulary word badge row. `FitStack`: the Minimal Pairs tile
  row and action rows.
- `Toast`: Minimal Pairs create and delete notices.
- Accessibility (`AccessibilityText`, `AccessibilitySelected`,
  `AccessibilityHidden`, `Announcement`, `SpeechLanguage` `ko-KR`): Vocabulary
  list, word and duplicates; Minimal Pairs; Register password rules;
  Onboarding step dots, name field and language rows; Profile Save.
- Evidence: `parity/README.md`, "Package `.8` pairs".

API adopted in `.9` (package commit `d658f6e3`, adoption in commit
"feat(ios): inline titles, system-font controls, waveform and layout on Next
.9"). Each item is progress, not accepted parity; only Captain accepts parity.
Evidence: `parity/README.md`, "Package `.9` pairs".

- `TitleDisplayMode = "inline"` on every page where the source uses an inline
  title; pairs appearance-*, settings-*, voice-quiz-*, profile-seoulpop-dark
  show the change (progress — not accepted). `ThemedTitle` is not used: the
  released titles use the system font.
- `SystemFont = true` on Picker and Toggle rows and the segmented Pickers;
  pairs voice-quiz-sketchy-dark and appearance-sketchy-dark show the change
  (progress — not accepted).
- `StyledText.Strikethrough` and `Opacity` 0.75 on a completed plan card; pairs
  dashboard-* show the change (progress — not accepted).
- Icon-only `ActionButton` with `AccessibilityText` (Shadowing Play), and
  `BottomInset`, `Waveform`, `Flow` and a word-panel `Sheet` in Reading and
  Shadowing; pairs shadowing-seoulpop-dark and reading-seoulpop-dark show the
  change (progress — not accepted). The waveform is not verified: the isolated
  API speech endpoint fails.
- `DialogAction.IsEnabled = false` on the Profile delete alert Delete, as in
  the source; pair profile-delete-dialog-seoulpop-dark (progress — not
  accepted). Neither build draws Delete dimmed.
- The Appearance slider `Step` is removed (no tick marks; the released app has
  none). The controller snaps the value to 5%.

Open:

- R12: a disabled tinted `borderedProminent` button draws gray.
- Runtime requests (not in `.9`): plain list style, section spacing and row
  insets on `Form`/`List` (released Settings and Library lists are plain;
  Next draws inset cards); `TextField` text alignment (Profile values are
  trailing in the source); `Divider`; `StyledText` underline, scroll-to anchor
  and a double-tap accessibility action (Reading, `Next/ReadingComponent.cs:9`).
- Reading uses an inline alert for success notices; `Toast` exists since
  `.8` but is not adopted in Reading yet.
- R10: `ByteImage` rendered and failed callbacks (Quiz photo,
  `Next/NextApplicationController.Study.cs:296`).
- `.8` limits seen on the simulator: swipe buttons have no accessibility label
  (source "Delete {label}") and use the id `<key>.swipe.<id>` (source
  `{id}.delete`); the `TextEditor` takes its accessibility label from the
  placeholder and its background cannot be hidden; `Toast` has no kind prefix;
  on iOS 26 a search moves the field to the top and hides the navigation bar;
  selecting a token clears typed text.
- Slice 4 (Scene, Video Watching) uses `PhotosPicker`, `ByteImage` and `WebView`.
  Gaps seen: `TextField` has no submit callback (source grades on Return);
  `Progress` with no title keeps an empty label line, so an icon-sized spinner
  is above the center (`Views.g.swift:1802`). See "Slice 4 evidence".
- Slice 5 (Library resources, Import Content): no `FileImporter` node, so the
  vocabulary file row and Choose File are not ported
  (`Features/LearningResources/LearningResourcesCoordinator.cs:285-302,615-637,1506-1533`,
  `App/ApplicationScene.cs:700-703`); no `TextField` submit
  (`LearningResourcesCoordinator.cs:381`); no plain list style; no `TextField`
  alignment; no `ScrollDismissesKeyboard` (`LearningResourceView.cs:228`).
- Not ported on Next yet (product scope): Vocabulary Recent lookups
  (`Next/VocabularyListComponent.cs:103`), Choose My Own from a Vocabulary row
  swipe (`:350`) or a Minimal Pairs row, Sam (coach row and tab).

Earlier evidence (Debug, `.5`, dedicated simulator) stays in `slice6/` and
`slice8/`.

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

## Slice 4 evidence (Debug, Next `.9`)

- Test data: one throwaway resource ("Slice 4 Test Video", a YouTube URL and a
  short Korean transcript) and two plan rows (Scene, Video) were inserted into
  the simulator owner database after a backup, and deleted at the end.
- The Scene card opened Describe a Scene. The gallery sheet opened from the
  toolbar. Choose Photo opened the system PhotosPicker; a pick saved the photo
  through `SceneImageService` and showed it with `ByteImage`. Selecting it made
  it the current scene.
- A typed English description and Grade returned a real AI grade (85% and 95%
  in two runs) with the result card. The keyboard closes on Grade.
- The Video card opened Video Watching. The YouTube embed loaded inline in
  `WebView`; Play started inline and the frame advanced once on the simulator.
  Show/Hide toggled the transcript. Open in YouTube was not tapped.
- Pairs and differences: `parity/README.md`, "Slice 4 pairs". Every pair is
  progress — not accepted.
- Not verified: sustained YouTube playback (device needed), VoiceOver, Hangul
  typing, the Scene grade error banner on Next.

## Slice 5 evidence (Debug, Next `.9`)

- Ported: the Library Resources row and count, the Resources list (search,
  type/language filter menu, swipe Delete, empty and no-match states), the
  resource detail and edit form, add with validation, the delete confirmation,
  and Import Content (paste, preview, import, result). The screens use the shared
  `NativeResourcePresenter` and the same repositories and import service as the
  old coordinator (`Next/NextResourcesBrowser.cs`).
- Owner scoping: each presenter call resolves the active user; an empty user
  gives no data and no write. `LearningResourceRepository.DeleteResourceAsync`
  refuses an empty user and an unowned resource (`:723-746`). Tests in
  `tests/SentenceStudio.Native.Tests/NativeResourcePresenterTests.cs` cover owner
  loss, owner switch during reads and writes, and stale completions (lines 193,
  267, 436, 852, 1132, 1244, 1485).
- Test data: throwaway resources and words only; all were deleted, and a
  relaunch showed Resources 2 and Vocabulary 100 (the counts before the tests).
- A stale Library resource count after an import was found and fixed
  (`Next/NextApplicationController.Import.cs`, `RefreshResourceCount`).
- Not ported (recorded in `parity/README.md`): the file importer (runtime gap),
  YouTube Import and YouTube Channel, Create Pair and YouTube Quick add tiles,
  the iPad split view, the Study This swipe, `OpenImportedWord`, the Library
  error row.
- Pairs and differences: `parity/README.md`, "Slice 5 pairs". Every pair is
  progress — not accepted.
- Not verified: iPad split view, VoiceOver, Hangul typing, the conflict flow,
  a live two-account check on the simulator.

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
