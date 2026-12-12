# SwiftUI Next complete move

> This is the record of the move, with the names of that time. The `Next/` folder, the
> `Next*` and `Source*` types and the `bin/Next/` output were renamed afterwards;
> `docs/ios-ui-structure.md` gives the current layout and maps the old names.

> Evidence images are not kept in the repository. Image paths in this file
> (for example `parity/...png`) are relative to
> `docs/swiftui-next/` in the session evidence archive
> (`files/evidence/repo-png-archive/` of Copilot session `964121a6`).
> Paths that start with `files/evidence/` are in the same session.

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
`lib/swiftui-next/Microsoft.SwiftUI.Next.0.2.0-next.20261204.32.nupkg`. Its SHA-256 is
`cff17742993d76b68390812690f7705f96c0a821884f04b4953a61ac6220feab` (runtime commit `69256b6`).
Status on `.32`: progress — not accepted.
The iOS project uses this worktree-owned feed through its local NuGet config.
No global NuGet configuration or shared local feed was changed.

## Slice 9 integration pass

Route, restart, owner, locale, accessibility, theme and NativeAOT results are in
[slice9-integration.md](slice9-integration.md). Status: progress — not accepted.
Its open items include: the in-app Display Language is not applied to the UI
culture. Sam Notices is ported (progress — not accepted; see "Sam Notices" below).

## Sam Notices

Status: progress — not accepted. Pairs: `parity/README.md`, "Sam Notices pairs".

- `Next/NextApplicationController.Notices.cs` ports
  `App/ApplicationController.Notices.cs`: the shared `NativeNoticeCenter`
  (owner-scoped; an empty owner gives no notices and no write), unread count,
  mark-read on open, the toast for a notice that just began, Sync now
  (single-flight), and the reason alert.
- `Next/NoticesComponent.cs`: the pushed Notices page (`native.notices.list`)
  and the Notifications sheet alone (`native.notices.alone`,
  `native.notices.close`), with Needs attention / Earlier sections, the empty
  state and the InfoAlert (Body2) alerts.
- `Next/SamComponent.cs`: the bell first in Sam's header (`native.sam.notifications`).
- `Next/NextAppComponent.cs`: the toast over the tabs and the sheet.
- Not reached on the isolated API: the bell and the pushed page (Sam is
  `NotOffered`, `CoachAvailabilityPolicy.cs:48-80`). Runtime gaps: see above.

## Parity decision rules

Captain-directed (2026-12-06). These rules replace the earlier rule that only
Captain accepts parity. Older "progress — not accepted" labels below are
historical; they are not a request for Captain's acceptance.

1. The agent decides parity for each state with evidence: an expected result
   written from the source first, labeled pairs (released build and Next), a
   behavior check, and an independent source-first review. When the evidence
   agrees, the agent records a matched verdict.
2. Each UI report has the label "In progress" or "Completed (reviewed)" and
   states the scope it covers and does not cover (for example, the global
   navigation and tab bar). An approval covers only the elements shown.
3. The agent decides reversible engineering questions and testable iOS
   behavior. Only product or design choices go to Captain.
4. Captain reviews one final summary: matches, approved deviations and limits.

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

On packages `.6`-`.10` the slice 1-3 screens, Skills, Vocabulary (list, word,
duplicates), Minimal Pairs, Appearance and the slice 8 Settings/Profile screens
use the theme palette, theme fonts, Bootstrap buttons, cards and row surfaces.
The tab bar is hidden on pushed pages, as in the source.
Before/after pairs against the released old-bridge build, and every
difference found: `parity/README.md`. Each pair is a dated observation; see "Parity decision rules" for
how parity is decided.

Verified on the dedicated simulator (Debug): a theme, mode or text-size change
restyles the running app (tab bar included) and is kept after a relaunch
(`parity/dashboard-seoulpop-dark-150-after-relaunch.png`, and the `.5`
evidence `parity/appearance-sketchy-light-150-after-relaunch.png`). The
simulator was set back to Seoul Pop, Dark, 100%.

## Runtime gaps

Sam Notices (found in the notices port, `0.2.0-next.20261204.17`; markers
"Waits for Next runtime" in the code):

1. Bell badge: closed in `.32`. Source `Features/Sam/NoticesView.cs` `Bell`
   uses `.WithBadge(unread)`. `.32` adds `ActionButton.BadgeCount`; the bell
   and the Sam entry pass the unread count (see R8-11). A badge above 0 is not
   runtime-checked yet.
2. Toast single tap. Source `OpenNoticesFromToast` opens the notifications on a
   tap. Next `Toast` has only `Dismissed`, `DoubleTapped` and `SwipeSelected`
   (`Next/NextAppComponent.cs:163`). The code takes a `Dismissed` reason
   "tapped" as the tap if a runtime reports one; `.17` does not (not seen).
   Need: `Toast.Tapped` (`Action<string>`), or a `Dismissed` reason "tapped".
3. Toast vertical offset. Source `App/ApplicationScene.Sam.cs:491-511` places
   the toast 8 pt below the top on a phone and 72 pt on iPad (under the
   floating tab bar). Need: a `Toast` top offset or inset.

Study statistics (found in the dashboard statistics port,
`0.2.0-next.20261204.18`; markers "NEXT-RUNTIME-GAP" in
`Next/DashboardStatistics.cs`):

4. Progress bar height and track color. Source
   `Features/Dashboard/DashboardLearningProgressView.cs:92-125` draws each
   number-context bar 8 pt high with a themed track
   (`WithProgressTrackColor`). Closed in `0.2.0-next.20261204.25`:
   `NextStyle.Bar` sets `Progress.Height` and `TrackLight` / `TrackDark`
   (`@track`) with the source heights (plan 8, plan card 4, number context 8,
   quiz 3, conversation 4, Sam 4, reading 4).
5. Width of one view. Source `DashboardLearningProgressView.cs:144-158` puts
   the totals ("Total words", "7-day accuracy") in an adaptive stack
   (`WithAdaptiveStack(340)`): side by side when the card is 340 pt or wider,
   else stacked. Next has no per-view width callback. Next uses the viewport
   width minus the gutters and card insets, and stacks at Dynamic Type 4 and
   larger. Need: a `Surface.WidthChanged` (`Action<double>`) event, or an
   adaptive `Surface` with a width threshold.
6. Symbol image scale. The old shim draws `Image(systemName:)` with
   `.imageScale(.large)` at the body font
   (`MicrosoftSwiftUIShim/SwiftUINode.swift:2082-2090`). Closed in
   `0.2.0-next.20261204.28` (runtime commit `d3fc7ab`): the inline-message
   icon, the Numbers glyphs, the brand glyph and the eye icon set
   `Symbol.ImageScale = "large"` (`NextStyle.SourceImageScale`) with no fixed
   size.
7. Prominent label color. Source `NativeForm.Prominent`
   (`Styling/NativeForm.cs:146-152`) draws an OnPrimary label. Closed in
   `.28`: `NextStyle.Prominent` is one `borderedProminent` `ActionButton` with
   `ForegroundLight` / `ForegroundDark` = OnPrimary. The Minimal Pairs Check
   Answer, Replay and Done buttons and the empty Vocabulary Add your first word
   button use the source's Bootstrap `PrimaryButton` / `LabelButton`
   (`NextStyle.Button`), not `Prominent`.

Future runtime change (watch item): the runtime ignores `Alignment = "top"`
on a horizontal `Surface`. The released source centres these rows, so the
current result has the same alignment as the source. When a package starts to
apply `top`, read the source and make same-state pairs. Then remove the setting
where the source centres the row: `Next/ActivityLogComponent.cs:196`,
`Next/NumberDrillComponent.cs:490`, `Next/TranslationComponent.cs:190`,
`Next/WritingComponent.cs:142` and `:165`. The Activity Log weekday label
alignment is an app-port choice, not a confirmed runtime gap.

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
and `4cb866e6`). This is progress toward the released app, not parity (see
"Parity decision rules"):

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
.9"). Each item is progress (see "Parity decision rules").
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

API adopted in `.10` (package commit `cace08f2`, adoption in commit
"feat(ios): plain lists, submit, alignment, reading gestures on Next .10").
Each item is progress (see "Parity decision rules").
Evidence: `parity/README.md`, "Package `.10` pairs".

- `ListStyle = "plain"`, bottom-bar search placement and `SearchKeepsToolbar`
  on Vocabulary, Resources, Skills and Minimal Pairs (the source lists are
  plain there; Settings and the Library home are grouped in the source and stay
  grouped); pairs p10-resources-list-seoulpop-dark, p10-vocab-scrolled-seoulpop-dark,
  p10-skills-list-seoulpop-dark, p10-vocab-search-seoulpop-dark show the change
  (progress — not accepted).
- Swipe actions with `AccessibilityText` and the id `{id}.delete`; pairs
  p10-vocab-swipe-seoulpop-dark and p10-minimal-pairs-swipe-seoulpop-dark show
  the change (progress — not accepted). VoiceOver not checked.
- `TextEditor.HidesBackground` and its own accessibility label; pair
  p10-vocab-word-mnemonic-keyboard-seoulpop-dark shows the change (progress —
  not accepted).
- `Toast` with `KindLabel`, `CloseLabel` and `Placement = "inset"` (Minimal
  Pairs, Import Content, Scene, Reading); pair
  p10-minimal-pairs-created-toast-seoulpop-dark shows the change (progress —
  not accepted).
- `TextField.Submitted` and `SubmitBehavior`: Scene Return grades, Quiz Return
  submits, Register Return closes the keyboard once; pairs
  p10-scene-return-transition-seoulpop-dark and
  p10-scene-return-result-seoulpop-dark show the change (progress — not
  accepted). Register Return is not verified at runtime.
- `TextAlignment = "trailing"` on Profile, Register and resource field values;
  pairs p10-profile-seoulpop-dark and p10-resource-detail-seoulpop-dark show
  the change (progress — not accepted).
- `Progress` with no title; pair p10-scene-grading-seoulpop-dark shows the
  centered spinner (progress — not accepted).
- `PhotosPicker.BorderRadius` and `Sheet.DragIndicator = "hidden"` (Scene
  gallery, Reading word sheet); pair p10-scene-gallery-seoulpop-dark shows the
  change (progress — not accepted).
- `Page.DismissKeyboardOnTap` on Scene; after image
  `parity/p10-scene-tap-dismiss-seoulpop-dark-after.png` (no before image;
  progress — not accepted).
- Reading: `Divider`, `StyledText.Underline`, `ScrollTarget`/`ScrollAnchor`/
  `ScrollAnimated`, `DoubleTap*` and `Toast` for success notices; pair
  p10-reading-seoulpop-dark shows the divider (progress — not accepted).
  Underline, double-tap and scroll-to are not verified (no vocabulary words
  and no audio in the test passage).
- Hidden tab bar after Back (Study > Reading > Back, Study > Scene > Back):
  does not occur on `.10`; no app change.

API adopted in `.11` (runtime commit `1c024ae`, package commit
"build(ios): adopt Microsoft.SwiftUI.Next 0.2.0-next.20261204.11", adoption in
commit "feat(ios): file import and scroll-dismiss keyboard on Next .11"). Each
item is progress (see "Parity decision rules"). Evidence:
`parity/README.md`, "Package `.11` pairs".

- `FileImporter` on the resource form, around the bulk-import `Sheet`, as in
  the source (`App/ApplicationScene.cs:700-703`). Content types
  `public.plain-text;public.comma-separated-values-text`, one file, `MaxBytes`
  1048576. The Add Resource "Choose File" row (Vocabulary List type) and the
  edit-page Bulk import > Choose File both use it. Each file goes through the
  existing `NextResourcesBrowser` import parse, with the same owner checks.
  `readFailed`/`accessDenied`/`tooLarge` show the source messages. API adopted
  in `.11`; pairs p11-file-import-picker and p11-file-import-txt-result show
  the change (progress — not accepted). After-only images:
  p11-file-import-csv-result, p11-file-import-too-large, p11-file-import-cancel,
  p11-file-import-saved, p11-bulk-import-sheet.
- `Page.ScrollDismissesKeyboard = "interactively"` on the resource form
  (`LearningResourceView.cs:228`) and on the Next forms whose sources use
  `NativeForm.Page` (`Styling/NativeForm.cs:22`) or set it directly
  (`Features/Quiz/QuizView.cs`): Account, Sign-in, Import Content, Minimal Pairs, Onboarding, Skills,
  Vocabulary word, Quiz, Settings pages). API adopted in `.11`; pairs
  p11-resource-scroll-dismiss-keyboard and p11-resource-scroll-dismiss-dragged
  show the change (progress — not accepted). The old build keeps the keyboard
  after a drag; Next dismisses it.
- Tab bar minimize (check 1): both builds minimize to the selected tab when
  the list scrolls. The first tap on the minimized bar expands it; the second
  tap selects a tab. `MinimizeBehavior` is kept. Pairs p11-tabbar-minimized,
  p11-tabbar-expanded and p11-tabbar-selected (progress — not accepted). The
  old minimized bar also shows the Sam (샘) bubble; Next has no Sam tab.
- Hidden tab bar after Back (check 2, Study > Reading card > Back): does not
  occur on `.11`; no app change.
- Minimized tab bar carries over to the next page (R3-2, `.24` and `.25`):
  after a scroll minimizes the bar, a pushed page (Voice & Quiz, Back,
  Appearance) still shows the minimized bar until a tap. The released app
  expands it on the next page (slice-gate-20261205-r2 `R-save-reopen-bottom`).
  The app setting is the same in both: source
  `App/ApplicationScene.cs:321-322` (`OnScrollDown` on iPhone) and
  `Next/NextAppComponent.cs:170` (`MinimizeBehavior = "onScrollDown"` on
  iPhone since R4-7). The
  runtime applies only `.tabBarMinimizeBehavior(.onScrollDown)`
  (`Runtime.swift:1078-1085`, `Views.g.swift:2251` at `a27a6fef`); the
  difference is in its tab and navigation hosting. No app control; runtime
  gap, no workaround.
  `.30` (runtime commit `39063c3`) expands a minimized bar on navigation.
  An XCUITest probe on the phone simulator: after a scroll minimizes the bar
  on the Library list, a push to Vocabulary and a push to Voice & Quiz show
  the expanded bar. On Voice & Quiz the bar does not minimize in Next or in
  refiso, so that page no longer shows the symptom. R3-2 (the carry-over on
  a navigation push) is closed in `.30`; the evidence is the r32 probe pair.
- Tab bar expands after Back (R8-2): closed on `.32` (R8-2b, runtime fix:
  the expand waits 80 ms and is skipped while a page that hides the tab bar
  is on screen). No app change: the word editor already sets `TabBarHidden`
  on its Form (`VocabularyWordComponent.cs:49,63`). Check on `.32`, same
  steps as below: after Back, Next and refiso both keep the bar minimized (2
  tab bar buttons). Pairs: `r8-32/pair-r82b-v-{2-scrolled,3-pushed,4-back}.png`,
  bar notes `r8-32/v-{next,refiso}/v-*-bar.txt`. Rechecked on the 1d21dc31
  binary: the same result (both 2 buttons, frame 0,791,402,83, after Back);
  pairs `r8-32c/pair-r82-v-{2-scrolled,3-pushed,4-back}.png`. The probe assert
  "tab bar still minimized after Back" expects the pre-R8-2 behavior and is
  stale. Earlier result: the `.31` check ran on the phone simulator with Jayne
  signed in to both apps. Library > Vocabulary, two swipes up (the bar
  minimizes), tap a word, then Back. refiso keeps the bar minimized (2 tab
  bar buttons); Next `.31` expands it (4 buttons). Evidence:
  `r8-31-runtime/pair-r82-vocab-back.png`, `r82v-*/v-4-bar.txt`. The app has
  no change for this item; it goes back to the runtime queue. Earlier record: this is a
  separate item, not part of R3-2. After Library > Vocabulary > Back, refiso
  keeps the bar minimized and Next `.30` expands it. It is a side effect of
  the `.30` expand-on-navigation change, which also runs on a pop. The
  released evidence shows expansion only on a new page, and the source sets
  only `OnScrollDown`. No app control; it is in the runtime queue.
- Named segmented pickers became one accessibility element (R4-3, `.25`;
  closed in `.27`): `AccessibilityText` on a model that is not in the runtime's
  `isControl` list adds `.accessibilityElement(children: .combine)`
  (`Runtime.swift:1501-1519` at `a27a6fef`); `NXTPicker` is not in the list.
  This affects `native.settings.mode` (`Next/AppearanceComponent.cs:65`),
  `native.settings.learning-mode` (`Next/SettingsPagesComponents.cs:344`) and
  `native.settings.quiz.direction` (`Next/QuizSettingsComponent.cs:105`).
  VoiceOver may not reach each segment. The released bridge adds only
  `.accessibilityLabel` (`SwiftUINode.swift:2446-2451`). Without
  `AccessibilityText` the picker has no name, and `.25` Picker has no
  label-only property. The app keeps the name. Runtime gap; needs a
  label-only path for `NXTPicker`. `.27` (runtime commit `7c1736c`) sets
  only the label for Picker and Toggle `AccessibilityText`, and draws each
  iOS segmented Picker as a segmented control that keeps the key as its
  identifier, with one button per segment. An XCUITest probe on the
  simulator found every segment of the three pickers by
  `segmentedControls[key].buttons`, selected a second segment, and restored
  the original value. VoiceOver itself is not checked.
- Line height on iOS 26 (F-27): closed in `.29` (runtime commit `3b5441b`).
  `StyledText.LineHeight` now sets the line height as the released bridge
  does, so one-line text with `LineHeight` > 1 is taller. No app change: every
  text role drawn through `NextStyle.Text` already sets `LineHeight`. On the phone
  simulator the Sign In heading baselines moved by 2 px (at 3x) to the
  refiso positions; Dashboard and Voice & Quiz captions match refiso. Evidence
  is kept outside the repo (session evidence `r7-29`). Progress — not accepted.
- Button and Input line height: open runtime gap. The source applies the
  Button and Input role line height (1.5) to button labels and text/composer
  fields (`Styling/SourceUiStyle.cs:257-258,470-471,536-537,566-567`). In
  `.29` only `StyledText` has `LineHeight`; `ActionButton`, `TextField`,
  `SecureField` and `TextEditor` have none, so `NextStyle.Button` and
  `NextStyle.Input` cannot set it. At default sizes the 44 pt minimum touch
  height hides the difference; at larger Dynamic Type or with multi-line
  labels the source controls are taller.
  Closed in `.30` for buttons and app inputs: `NextStyle.Button` sets
  `LineHeight` from the role metrics, and `NextStyle.InputLineHeight` (1.5)
  is set on the activity field, the Sam field and composer, the Conversation
  composer, How Do You Say, the Quiz answer and sentence fields, the Scene
  input and URL field, and the Diary editor. Not changed: `NativeForm` and
  Sign In fields (they follow their own source style) and the `Page` search
  prompt (no `LineHeight` API; limitation). At accessibility-extra-large the
  Next Writing input grows to 76 pt and shows typed text without clipping.
  A same-state refiso pair is blocked: the refiso copy has no words for
  Writing (empty state), and its Diary editor is a container, not a field.
- Toggle switch does not change on a short tap (R4-1): not a runtime gap. A
  switch needs a 0.1-0.15 s press or an XCUITest `.tap()`. Captures now use a
  0.12 s press; on `.29` the Voice & Quiz Audio toggle turned on and was
  restored. Capture-procedure item, closed.
- Eye icon on Sign In: the glyph already uses the Primary role
  (`NextStyle.Glyph` default and the button tint,
  `Next/AccountComponents.cs:80-96`). Position: coordinator decision, keep
  the source layout. This is a reference-render divergence that Captain
  accepted (see below). The source (`Features/Authentication/SignInView.cs:128-150`) puts the show/hide
  button at the row end. The refiso capture shows it in the middle of the row,
  after a truncated placeholder, which is an old-bridge layout result. Next
  puts it at the row end. A probe with a fixed-size field reproduced the refiso
  position, but a long password then overflowed the row, so the app keeps the
  source layout.
  Captain's decision (2026-12-06, confirmed again with the sides labelled):
  keep the Next layout, with the eye at the trailing edge of the Password row
  and the full placeholder "Enter your password" (eye x 336, field 215 pt
  wide, no truncation). This is a user-accepted deviation from the released
  app, which puts the eye after the field and truncates the placeholder
  ("Enter your pas..."). No app change. Pairs (Next left, refiso right):
  `r8-32c/pair-eye-{f-0-signedout,f-2-failed-nokb,f-3-shown,f-4-hidden-again}.png`.
  Closed as an accepted deviation.
- The hidden `SecureField` is visible in the accessibility tree (R4-2): closed
  in `.30`. An XCUITest probe found one `native.auth.password` element, a
  `TextField`, after the reveal, and the typed value was kept.
- "Save Password?" after Show (R8-5): not a defect. After sign-out, type and
  reveal, iOS AutoFill shows the prompt in Next (2 of 3 runs) and in refiso
  (2 of 2 runs). It is iOS behavior, and the released app shows it too, so
  this is parity. Captain's decision; closed.
- Sam link buttons (R8-1, app-owned): copy, report and the evidence toggle now
  follow the source `TextLinkButton` (`Styling/SourceUiStyle.cs:243-275`) in
  the base themes: Button role in TertiaryText, underlined except in sketchy,
  a fixed-size glyph, spacing 4 and the minimum touch height. The evidence
  toggle fills the width, centred, padded 6/16; copy and report are as wide as
  their label, padded 6/0 (the second source `WithPadding` replaces the
  first). Runtime check: Sam was enabled for the isolated test account only
  (a local API user-secret cohort entry, reversible), and the question "When
  did I last practice?" gave a reply with evidence in both apps. XCUITest
  pairs at the default text size and at accessibility-extra-large: copy and
  report match the refiso labels, underline, colour and glyph size, and the
  glyph keeps its fixed size at AX-XL. The evidence toggle is centred and
  full width in both apps (frame 346 x 44 pt at x 28); it opens the same
  "Why this" card. Frames differ by less than 2 pt. Closed for the base
  theme (progress — not accepted). Two notes: evidence is kept in client
  memory only, so after a relaunch the toggle is not shown in either app;
  and with an empty composer the Next send arrow is dimmed and the refiso
  arrow is white. The source is a disabled Bootstrap button, which dims
  (`UI/Shared/Coach/CoachComposer.razor:33`), so Next follows the source and
  refiso differs. Open limitation: the brite and sketchy border, corners,
  hard shadow and 6/16 padding inside the border are not drawn in Next.
- Sam tab when Sam is not available: refiso shows the alert; Next shows the
  Notifications sheet with the reason row. Both follow the same source rule
  (`App/ApplicationController.Library.cs:585-597`,
  `Next/NextApplicationController.Sam.cs:220-230`): with notices to show,
  the notices open alone; with none, the alert. The Next copy has a "Synced"
  notice and the refiso copy has none, so this is a data-state difference,
  not a code difference.
- Diary today card height (R8-4, app-owned): the source draws every Diary
  symbol as a plain `Views.Image`, which the old shim scales large. Next drew
  them at the default (medium) scale. `DiaryComponent.SourceIcon` now sets
  `ImageScale = NextStyle.SourceImageScale` on the Diary glyphs and on the
  feedback symbol. At accessibility-extra-large, in the same state
  ("Continue today's entry. 0 words"), the card is 238.7 pt in Next and
  236.7 pt in refiso; the glyphs (53 x 53, chevron 24.3 x 42.7) and the label
  x position (106) match. The remaining 2 pt comes from text frames
  (1-1.3 pt each). The earlier 335/432.7 pt numbers came from two different
  states. Progress — not accepted.
- Diary editor on the first tap (R8-4): not a defect. Next and refiso both
  open the editor on the first tap at accessibility-extra-large. The probe
  reported "not opened" because `native.diary.editor` was missing from the
  tree (see R8-6).
- Toast replaces the page identifier (R8-6): runtime fix in `.31`, app
  change applied, Diary identifier check passed on `.31`; the visible toast
  and the other toast wrappers are still unchecked. `.31` no longer puts the toast key on
  the page, and `BottomInset` has an `Identifier` that names the content and
  the bar together. The Diary list toast now has its own key, so the list
  keeps `native.diary.list`. The viewer scroll carries `native.diary.viewer`
  (`DiaryScreen.cs:532-533`). The editor inset carries `native.diary.editor`,
  which covers the body and the editor bar, as the source does
  (`DiaryScreen.cs:289-293`). The tree check needs Diary data in a signed-in
  Next app. Checked on `.31` after the stack restarted: `native.diary.editor`
  is in the editor tree once and `native.diary.list` stays on the list. Diary
  raises no toast in the probe states, so a visible toast over the page was
  not captured. The other toast wrappers (Minimal Pairs, Import, Scene) are
  not checked yet.
- Image-only button symbols (R8-8): runtime fix in `.31`
  (`ActionButton.ImageScale`), app change applied, runtime pairs blocked.
  `NextStyle.Button` has an `imageScale` parameter. The source rule
  (`SourceUiStyle.cs:516-526`) is: a symbol beside a title gets the button
  font size, which the default scale matches; a symbol alone is a plain
  `Views.Image`, which the old shim scales large. Callers that now pass the
  large scale:

  | Page | Button | Source |
  |---|---|---|
  | Diary | New prompt (narrow, no title) | `DiaryScreen.cs:362-364` |
  | Diary | Font - and + | `DiaryScreen.cs:416,426` |
  | Diary | Save (width < 768, no title) | `DiaryScreen.cs:450-451` |
  | Number drill | Minus and plus | `NumberDrillScreen.cs:154,159` |
  | Scene | Grade, New scene | `SceneScreen.cs:319,327` |
  | Reading | Play/pause | `ReadingScreen.cs:366` |
  | Shadowing | Play/pause | `ShadowingScreen.cs:292` |
  | Writing | Shuffle, Translate, Grade (narrow only) | `WritingScreen.cs:241,260,268` |
  | Word association | Add | `WordAssociationScreen.cs:275` |

  Titled buttons (for example Diary Get feedback) keep the default scale.
  Activity pairs on `.31` (Jayne signed in to both apps, ChooseOwn > activity):
  Reading, Shadowing, Word association and Number drill are not same-state
  pairs. Each app has its own device data and resource selection: Reading
  shows "Resource has no transcript." in Next and "No reading content
  available." in refiso; Shadowing generates sentences in Next and shows "No
  sentences available" in refiso; Word association has vocabulary in Next
  and no resource in refiso; the Number drill Age tap did not open the drill
  in either app. So the image-only button pairs for these pages stay blocked
  by data differences. Evidence: `r8-31-runtime/pair-k-*.png`, `k-*-{next,refiso}`.

  Symbols built directly (not through `NextStyle.Button` or `Glyph`) were
  audited with the same rule (source paths under `src/SentenceStudio.Native.iOS`
  at `001c7f55`):
  - Large scale (plain `Views.Image`): Reading sentence previous/next and word
    panel close (`ReadingScreen.cs:356,412`) and vocab mark (`:441`); Scene
    gallery select/close and notices dismiss (`SceneScreen.cs:376,382`,
    `SourceUiMessages.cs:104`, shared `NextActivityParts` dismiss); Word
    association clue remove, previous, clock, result and alert icons
    (`WordAssociationScreen.cs:202,206,226,299,411,419`); Cloze and Translation
    chevrons (`ClozeScreen.cs:186,192`, `TranslationScreen.cs:332,336`);
    Conversation mic (`ConversationScreen.cs:453`); Flashcard result mark
    (`FlashcardScreen.cs:293`); Import option check, reason icon and badges
    (`ImportContentView.cs:681,725,750-754`); Minimal pairs waveform, checks
    and counts (`MinimalPairsScreen.cs:395,398,509,564,628,633,701`); Number
    drill verdict, info, alerts and count (`NumberDrillScreen.cs:185,403,423,438,488`);
    Quiz photo close, details icon and close, summary icon
    (`QuizView.cs:279`, `QuizLearningDetailsView.cs:22,27`, `QuizSummaryView.cs:70`);
    Vocabulary list marks (`VocabularyListView.cs:419,896`); YouTube badges
    (`YouTubeImportView.cs:516`, `YouTubeChannelView.cs:326`).
  - Titled exception: Number drill "I was correct" checkmark is large, because
    `SuccessOutlineSmallButton` does not call `SizeGlyphsBesideTitle`
    (`NumberDrillScreen.cs:455-460`, `SourceUiStyle.cs:398-401,510-513`).
  - Fixed size: Flashcard answer arrows beside a title use the Button font
    size (`FlashcardScreen.cs:253,264`, `SourceUiStyle.cs:516-526`).
  - Unchanged: `Views.Label` symbols (Import warning and complete, YouTube
    channel warning and saved, vocabulary sparkles), fixed sizes already set
    (Notices 20, YouTube 24), Diary sparkles (already large).
  - Found, not fixed (not scale): Minimal pairs count and chosen-word icons
    have no colour (source Success/Danger/Primary, `MinimalPairsScreen.cs:509,628,633`);
    the Quiz summary icon uses `.fill` names where the source uses
    `checkmark.circle`/`xmark.circle` (`QuizSummaryView.cs:70`). Recorded as R8-10.
- Symbol scale on other pages (R8-7, app-owned): progress, not accepted. The
  `Glyph` default is unchanged. Each of the 48 callers that used the default
  scale was checked against the source at `001c7f55`:
  - Plain `Views.Image` with colour only (old shim scales large): 46 callers
    now pass `imageScale: NextStyle.SourceImageScale`. These are in Account
    (rule line and mismatch triangle, `AccountViews.cs:148,171`), Activity log
    (`ActivityLogView.cs:32,395`), Conversation (`ConversationScreen.cs:367,437,495`),
    ChooseOwn and Plan insight (`ChooseOwnView.cs:108`,
    `ChooseOwnSelectorView.cs:55`, `PlanInsightView.cs:24,30,57,156,243`),
    plan card chevron (`PlanCardView.cs:71`), HowDoYouSay trash
    (`HowDoYouSayScreen.cs:238`), Import (`ImportContentView.cs:639`), the
    activity summary heading (`QuizSummaryView.cs:27`, `NextActivityParts.Heading`),
    NumberDrill (`NumberDrillScreen.cs:213,251,291-292`), Onboarding
    (`OnboardingView.cs:324,355`), Quiz result mark (`QuizQuestionView.cs:327`),
    Reading (`ReadingScreen.cs:175`), resource row (`LearningResourceRowView.cs:32`),
    Sam (`SamView.cs:470,512`), Scene (`SceneScreen.cs:196,260,281,296,451,463`),
    Skills (`SkillsView.cs:158`), Translation (`TranslationScreen.cs:178,196,224`),
    Vocabulary duplicates (`VocabularyDuplicatesView.cs:172,365`), Vocabulary
    list (`VocabularyListView.cs:834`), Matching
    (`VocabularyMatchingScreen.cs:141,149`) and Writing (`WritingScreen.cs:180`).
  - `WithFixedSymbolSize(22)`: Vocabulary duplicates group symbol
    (`VocabularyDuplicatesView.cs:279-280`) now uses size 22.
  - `Views.Label` (not a plain image): Import and resource form sparkles
    (`ImportContentView.cs:283`, `LearningResourceView.cs:79`) stay at the
    default scale.
  - The new-user Welcome `translate` symbol used size 40 with no source reason;
    the source is a plain image (`DashboardWelcomeView.cs:22-24`), so it now
    uses the large scale.
  - Callers that already set a size or scale were not changed.
  Same-state pairs (refiso left, Next right) were captured for Today, the open
  insight, ChooseOwn, Conversation, Scene, Translate, Writing, Practice log,
  Resources, Vocabulary and Skills. Symbol sizes match on all 12 states.
- Symbol colour and name (R8-10, app-owned, fixed; runtime check open):
  found in the R8-8 audit. Minimal pairs chosen-word icon is now Primary, the
  correct count Success and the incorrect count Danger
  (`MinimalPairsScreen.cs:509,628,633`). The Quiz summary icon now uses
  `checkmark.seal` (known), `checkmark.circle.fill` (ready to rotate out),
  `checkmark.circle` or `xmark.circle`, Success for known or correct and
  Danger otherwise (`QuizSummaryView.cs:70-81`). Not yet seen at runtime:
  the isolated account has no minimal pairs, and creating one or finishing a
  quiz writes data.
- Quiz summary and page structure (R8-12, app-owned, open): the source summary
  (`QuizSummaryView.cs`) has a `book.closed` Title1 heading, a card (max width
  500) with four statistics in one row (Correct and Mastered in Success),
  result rows of icon, bold word, "→" and meaning, and a docked footer with
  Continue (Primary) and Done (Secondary), side by side at 568 pt or wider.
  Next (`QuizComponent.Summary`) uses Form sections with statistic rows and a
  status caption, and the whole Quiz page is a Form (`QuizComponent.cs:54-64`).
  Not changed in this commit.
- Sam entry on activity pages (R8-11, app-owned, fixed; order closed on `.32`): the
  source puts "Ask {coach}" (`native.sam.toolbar`,
  `bubble.left.and.bubble.right.fill`) in the navigation bar of the
  activity, its child page and the quiz (`ApplicationScene.Activities.cs:87,91,217`,
  `ApplicationScene.cs:555`, `SamView.ToolbarEntry`). Next had no entry on
  these pages. `NextAppComponent.WithSamEntry` now adds it while Sam is
  available, disabled while his panel is open; it opens compact below
  992 pt (source `SamActions.Open`). Checked on Scene, Conversation,
  Translation, Writing and the Diary editor: the entry is present, opens the
  compact panel, and stays after Close, as in refiso. On `.31` Next drew the
  entry first in the bar. On `.32` the outer Sam toolbar sets
  `ItemsFollowContent = true`, so the entry comes after the page items, as
  the source Overlay does (`ApplicationScene.Sam.cs:77-86`). Check on `.32`:
  Scene (Image Gallery, then Ask) and Translation have the same item frames
  in Next and refiso. Pairs: `r8-32/pair-r811-{scene,translation}.png`.
  Unread badge: `.32` adds `ActionButton.BadgeCount`; the entry
  (`ApplicationScene.Sam.cs:115`) and the Sam header bell (`:398`) now pass
  the unread count, and the Sam tab already did (`:143`). The badge with a
  count above 0 is not runtime-checked: the source raises the sync notice
  only after 4 failed syncs, and with the API stopped through Aspire for
  100 s neither app showed a notice. With no unread notice, both apps show
  no badge on the tab, the entry and the bell (`r8-32/pair-b-*.png`).
  Earlier evidence: `r8-31-runtime/pair-r811-*.png`, `r811-next`, `r811s-*`.
  The fresh review of the `.32` range found that Study's Minimal Pairs page
  (an activity in the source, `ApplicationScene.Activities.cs:91`) and its
  child (`:217`), and the Library pairs child (`ApplicationScene.Library.cs:433`),
  had no entry. They now use `WithSamEntry`. Check: the Study pairs page,
  the Study create page and the Library create page have `native.sam.toolbar`
  in Next and refiso (`r8-32r/m-pairs/m-{1,2,3}-*-pair.png`). On the empty
  create page, Next dims Create, as the source does
  (`MinimalPairsScreen.cs:458`, `CanCreate`); the old bridge does not dim the
  toolbar button. This is a reference-render difference. The import word page
  (`ApplicationScene.Import.cs:108`) is not ported yet (see the open import
  word gap).
  Order rechecked on the 1d21dc31 binary: Scene has Back, Gallery (268.7)
  then Sam (331.7); Translation has Back then Sam (341.7); the frames are
  the same in Next and refiso. Pairs `r8-32c/pair-r811-{scene,translation}.png`.
- Message banners (R8-17, app-owned, fixed, found in the R8-11 Scene pair):
  the source `SourceUiMessages.MessageBanners` draws each error or warning
  with the kind icon and Body2 text, and one `xmark` dismiss
  (`Styling/SourceUiMessages.cs:33-53,89-111`). Next Scene drew the alert
  without the icon in Body1; Minimal Pairs drew coloured text and a titled
  Dismiss button; Import and YouTube (import and channel) drew the alert
  without the icon and a titled Dismiss button. All four now use
  `NextActivityParts.Banners`, as the other activities do. Runtime check on
  Scene (no images): icon, text and dismiss frames are the same as refiso
  (`r8-32c/pair-scene-banner-fixed.png`, `k2-next`). Not runtime-checked:
  Minimal Pairs, Import and YouTube banners (no state with this account
  shows one). Open: the source Import and YouTube banners are in an
  elevated card (padding 8, radius 8; `ImportContentView.cs:161`); Next
  keeps them in a form Section. Review fix: the outer banner element now has
  the source ID `native.message.banner` (`SourceUiMessages.cs:103,108`) for
  every activity, and the YouTube channel page uses the import page IDs
  (`native.import.youtube.message.*`, source `ApplicationController.YouTube.cs:314-317`).
  Scene recheck: `native.message.banner` (12,132,378x56) and the dismiss
  frame are the same as refiso (`r8-32c/k3-next`). Open: refiso exposes the
  row ID `native.scene.notice.0`; Next exposes only `.icon` and `.text` on
  that row (shared alert surface, all activities).
  Fresh review finding: Reading drew `style.Alert` directly; the source is
  `style.MessageBanners(state.Notice, text, NativeReadingAccess.Notice)`
  (`ReadingScreen.cs:191`). Reading now uses `NextActivityParts.Banners`.
  Not runtime-checked (no Reading notice state with this account).
- Submit row hit area (R8-18, runtime, fixed in `.33` for element taps): the source
  `NativeForm.CenteredRow` puts the prominent button in a full-width row
  (`Styling/NativeForm.cs:155-158`); `NextStyle.CenteredRow` is the same
  structure. Both apps expose `native.auth.submit` with the row frame
  (16,419,370x64). In refiso a tap at the row centre signs in; in Next only
  a tap on the visible pill (x 32-106) does, and a centre tap does nothing
  (no login request in the log). Evidence `r8-32c/h-next` (h-1 centre: no
  change; h-2 pill: Study dashboard, POST /api/auth/login). The probes now
  tap the pill. Failed sign-in pair after the probe change:
  `r8-32c/pair-f-{0-signedout,1-failed,2-failed-nokb}.png` (error
  `native.auth.error` and cleared password in both).
  These measurements are of the earlier `NextStyle.Prominent` pill. R8-19
  replaced Sign In with a full-width `NextStyle.Button`
  (`SignInComponent.cs:54-56`, `FlexibleWidth`), so on Sign In a centre tap
  probably lands on the button now. That is not runtime-checked yet. R8-18
  stays open for the shared `CenteredRow` hit area of the other
  `NextStyle.Prominent` callers and for the recheck with runtime `.33`.
  Runtime `.33` recheck: an element tap on `native.auth.submit` signs in on
  Next and on refiso (`testRSubmitHitArea`; Next frame 16,419,370x74, refiso
  16,419,370x64; pairs `r8-33/pair-h-{0,1-element-tap}.png`). The probes use
  element taps again, not pill taps. A finger tap on an empty row area
  beside a `borderedProminent` button does nothing in refiso and in default
  iOS too, so that is expected behavior, not a defect. Not runtime-checked:
  Onboarding `start`/`finish.starter`/`next` (the onboarding account is past
  Onboarding; a new account or reset is needed) and Duplicates
  `mergeall`/`resolveai` (the test account has no duplicates, so the rows
  are absent in both apps; the buttons write data, so they are not tapped).
  Not adopted: the app is reverted to `.33` because of the `.34` row-tap
  regression below; a runtime `.35` fix is requested. The `.34` record follows.
  Runtime `.34` (runtime commit `eae6e64f`): a tap on an empty area of a
  `Form` row that holds one button now presses that button. On `.34` the
  `native.auth.submit` element frame is the button (32,434 338x44), not the
  row (16,419 370x74 on `.33`; refiso 16,419 370x64), so an element tap
  lands on the button (`slice-gate-34/h-next`, signs in). Empty-row check
  (`testRSubmitEmptyRow`): a first run tapped x=22, but that point is on the
  visible refiso pill (about x=16-54), so it did not test an empty area in
  refiso (`slice-gate-34/he-*`). The second run taps x=378 on the button's
  mid line, inside the row (16-386) and outside the Next button frame
  (32-370) and the visible refiso pill. Refiso does nothing (stays on Sign
  In). Next signs in (`slice-gate-34/he2-{next,refiso}`, pairs
  `slice-gate-34/pairs/pair-he2-he-{0,1-after-empty-row-tap}.png`). So on
  `.34` an empty-row tap presses the button where the released app does
  nothing, the same as the earlier refiso result above. Open (runtime gap,
  reported): the `.34` row tap layer also makes the Duplicates merge-all,
  AI-resolve and group-merge rows and the Onboarding starter row act on an
  empty-row tap, which writes data without confirmation; and the submit
  accessibility frame now differs from refiso (button, not row).
  The slice recapture on `.34` (`slice-gate-34/`, 32 slice captures and the
  11 proxy captures for F-13/R8-16) shows no visible change from `.33`:
  below the status bar, 8 captures differ by at most 3 colour levels (most
  in the scroll-indicator column), and the rest are pixel-equal. The trees
  differ in 14 of 29 files: the submit frame change above, a new large
  `Other` element above the submit row, and an extra `Window` with two
  `Other` children at the end of `f-0` and eight Voice settings trees. F-15
  is unchanged: the runtime still does not expose
  `native.dashboard.scroll.content`.
- Slice recapture on `.33` (evidence `slice-gate-r8-33/`, 34 labeled pairs,
  released left, Next right):
  - Probe defect fixed: `press(forDuration:)` on a switch did not toggle it in
    either app (`testWSwitchDiag`: audio stayed 0). The probes now tap the
    switch knob (normalized 0.93, 0.5). With Text off, both apps restore Text
    and show "At least one question modality is required. Falling back to
    text." below the Save row, as the source does
    (`SettingsCoordinator.cs:478-487`). Pairs `pair-t-s-1b-fallback-feedback`
    and `pair-w-w-2-feedback`.
  - Slider: the same normalized positions give the same values in both apps
    (0.5 to 6, 0.48 to 4.5, 0.46 to 6, 0.52 to 6, 0.44 to 4). XCUITest cannot
    reach exactly 5.5 s, so both runs save 4 s. Both apps keep 4 s after
    reopen and relaunch, with Korean, Yuna, Text only and no feedback.
  - Minimum: Next gives 1 s. Refiso gave 5 or 5.5 s on the first adjust to
    the minimum (an old-bridge slider callback flake). Next
    follows the source.
  - Language: English gives Rachel at once in both apps; Korean then gives
    Yuna in both apps.
  - Fixture difference, not UI: the entry dashboard shows Learning Resources
    (1) on Next and (0) on refiso, because each install keeps its own local
    data (same in `r8-32c`).
  - Offline voices: a build of the same tree against `http://localhost:9`
    shows "Cannot reach the server. Please check your connection and try
    again." (`native.settings.quiz.voices.error`) below Voice, and Save stays
    enabled, as refiso does. Pairs `pair-x-voice-offline{,-bottom}`. The
    offline entry capture is not paired, because the refiso offline capture
    (r2) has different local data.
- Readiness (F-13, app-owned, fixed on `.33`): with a delay proxy on the
  isolated API (removed after the capture), the source readiness row is
  leading and its "Syncing..." progress has no visible title. Next
  `ReadinessComponent` now aligns leading and gives the progress only a
  spoken label. Pairs `slice-gate-r8-33/pairs/pair-y-y-{2-6s,4-76s}.png`.
- Study tile IDs (F-15, engineering decision): the Study page ID is fixed
  (9e4f44d3). Next keeps a unique ID on each Study tile, where the source
  reuses one ID. Reason: unique IDs make each tile reachable by automation
  and VoiceOver audits and do not change layout or behaviour. Recorded as an
  engineering deviation.
- Settings Profile row (F-27, app-owned, fixed on `.33`): Next drew the row
  79 pt high with the text 4 pt apart and at x 86.7. The source
  (`SettingsView.cs:199-212`) uses label spacing 2, row spacing 12 and the
  `person.crop.circle.fill` icon. Next `ProfileRow` now uses the same values.
  The row is 77 pt, the text is at x 90.7, and the Settings captures
  (`sh-1-settings`, `sh-2-back`) are pixel-equal to refiso below the status
  bar. Pairs `slice-gate-f27/pairs/pair-sh-{1-settings,2-back}.png`.
- Tests: the private feed returned 401, so the iOS tests ran with a temporary
  `nuget.config` outside the repository (`<clear/>` and the local package
  cache only): `dotnet restore tests/SentenceStudio.Native.iOS.Tests
  --configfile <tmp>`, then build and test with `--no-restore`/`--no-build`.
  721/721 pass on the current tree. No repository or global NuGet config
  changed.
- Sign In button style (R8-19, user-accepted deviation, Captain-directed): Captain
  said "fix that Sign In button. The style isn't a primary action styling as
  I would expect. It looks odd." The source `SubmitRow` draws
  `NativeForm.Prominent`, a system prominent pill at its own width at the
  leading edge (x 32-106) that iOS draws grey when disabled
  (`Features/Authentication/SignInView.cs:55-64,126`,
  `Styling/NativeForm.cs:146-158`). Next now draws `NextStyle.Button` with the
  Primary role (`SourceUiStyle.SourceButton`): full width in the submit row,
  theme Primary fill and border, OnPrimary label, Button text role. Disabled
  (empty fields or a request in progress), it keeps the Primary fill at the
  theme disabled opacity 0.65, so it reads as disabled but not as a grey
  placeholder. ID `native.auth.submit` and the enabled rule are the same.
  Only Sign In changes; other `NextStyle.Prominent` callers keep the source
  style. Before/after (before left, after right):
  `r8-32c/signin-ba-{f-0-signedout,f-0b-typed,f-2-failed-nokb,disabled}.png`
  (`sb-before`, `sb-after`). The before empty capture kept a password from an
  earlier run, so `signin-ba-disabled.png` pairs the before disabled state
  (request in progress) with the after empty state. Captain reviewed the
  before/after pairs and accepted this deviation from the source
  (2026-12-06). Closed as an accepted deviation.
- Study after the first resource save (D8, user-accepted deviation, user
  decision B relayed by the coordinator 2026-12-07): the released app keeps
  Study on the new-user Welcome page after the first resource save until a
  relaunch; its `ReturnToDashboardAfterResourceForm` only selects the tab
  (released `ApplicationController.cs:1076-1083`). Next reloads Study when a
  new resource is saved while Study shows the new-user page
  (`NextResourcesBrowser.Created`,
  `NextApplicationController.Resources.cs` `OnResourceCreated`); the trigger
  is the same for every create path (Study Welcome or Library). Checked on the
  simulator with a new test user: Welcome, Add a Resource, save, Study shows
  Today's Plan with the new resource and no relaunch
  (`evidence/d8/run/d8-{1-welcome,4-saved,5-study}.png`).
- List row surface (R8-9, app-owned, fixed): the source `ThemedList` and
  `BrowserPage.NativeList` use `ListRowSurface`, which is the page background
  (`SourceUiStyle.cs:110-113`, `BrowserPage.cs:310-337`); `GroupedForm` keeps
  `CardSurface`. Next now uses the Page row background on the Vocabulary,
  Resources, Skills and Minimal pairs lists, the ChooseOwn resource and skill
  selectors, the resource quick-add sheet and the Vocabulary filter chooser
  (`VocabularyListView.cs:370`; found by the `.32` range review; not
  runtime-checked, because the chooser opens only for a filter with more than
  30 values and the test account has none). Forms and the bulk sheet keep
  Card. Same-state pairs (Next left, refiso right) for Resources, Vocabulary,
  Skills, Minimal pairs and both selectors: the row colour matches on all
  (sampled pixels equal). Evidence: `r8-31-runtime/pair-r89-*.png`,
  `r89-next`, `r89-ref`.
- List observations (R8-13, app-owned, open, found in the R8-9 pairs):
  Resources draws separator lines above and below the list in Next and its
  cards are about 3 pt shorter; the Minimal pairs empty text has a larger top
  inset and indent in Next; the resource selector placeholder is "Search"
  where refiso shows "Search resources...", and Done has no Primary tint.
  The selector pair is not the same selection state, so row order was not
  compared. Each needs a source check.
- New-user Welcome (R8-14, app-owned, fixed; runtime-checked on `.31`): the
  Welcome card now uses the Title1 heading, the glyphs above the card titles
  and an Add button that opens the resource form from Study, as the source
  does. Pairs `r8-reset/pair-w-1..4.png` match. Observations, checked against
  the source on `.33`:
  - Form placeholder (fixed): the source `Field` sets no placeholder colour
    (`LearningResourceFieldsView.cs:19-28`), so iOS uses the system colour.
    Next `ResourceFormComponent.Field` no longer sets Tertiary. The editors
    keep Tertiary, as the source `Editor` does.
  - Library quick-add tiles (fixed): the source `BorderedCard` fills with
    `ListRowSurface`, the page background (`SourceUiAppearance.cs:58`). The
    tiles now fill with Page.
  - Sam entry on forms (fixed, found in the same pair): the source adds Sam's
    entry to the resource, skill, word, imported-word and YouTube-channel
    pages (`ApplicationScene.cs:436,731`, `ApplicationScene.Vocabulary.cs:234`,
    `ApplicationScene.Import.cs:108`, `ApplicationScene.YouTube.cs:105`). Next
    had none there, so its title was centred. Next now wraps these pages
    with `WithSamEntry`; the Add Resource items have the same frames in both
    apps (Save x 264.7, Sam x 331.7) and the title is leading.
  - Save tint (runtime gap, reported): a text-only toolbar `ActionButton`
    draws its title in the Theme tint; the old bridge and iOS draw a plain
    text toolbar button in the label colour and keep the tint for symbols.
    The app has no control for this (`ForegroundLight` applies only to
    bootstrap and prominent buttons). It affects every text toolbar button.
  Pairs (refiso left): `slice-gate-r8-33/pairs/pair-r814-l-{1-tiles,2-add}.png`,
  probe `testR814LibraryAdd`.
- Dashboard sync-retry (checked on `.31`, matches): with the API stopped
  through Aspire, both apps show `native.dashboard.sync.pending` with the
  same text and Retry at the same frame. Next also gives Retry an ID. After
  the API started again, both recovered to the Welcome. Pair:
  `r8-reset/pair-sync-retry.png`.
- Auth pending-sync (R8-16, `native.auth.retry`, not reached): this state needs a
  failed token refresh with a stored session
  (`NativeAuthPresenter.cs:94-106`). With a valid access token an offline
  launch goes to the dashboard pending state instead. Captured on `.33`
  without a keychain edit: a local proxy in front of the isolated API (mode
  `short`) made the refresh fail, so both apps showed the pending-sync state
  with Retry, and both reached the dashboard after Retry with the proxy in
  pass mode. Pairs `slice-gate-r8-33/pairs/pair-z-{1-pending,3-after-retry}.png`.
  The proxy was removed after the capture.
- Register and Onboarding (R8-15, app-owned, fixed; runtime-checked on `.31`):
  two isolated accounts were made through the app Register flow (see
  `.squad/test-accounts.md`). Their emails are malformed because a field kept
  text from an earlier attempt; the client and the API accept an email with
  more than one "@" (backend validation gap, out of scope). Onboarding fixes
  against `Features/Onboarding/OnboardingView.cs`: the heading is on the page
  (no card) and the welcome heading is centred (`Heading()`); the intro is
  Body2 Secondary (`NativeForm.Notice`, not an error); the step dots have
  spacing 4 (`StepDots`); Back and Next are a centred pair with ItemGap
  spacing. Pairs for steps 0-5: `r8-reset/pair-ob-0..5.png`. Approved
  disposition (Captain, user-directed): Onboarding keeps the source layout.
  The centred Get Started and Create Starter Content (`CenteredRow`; refiso
  draws them leading) and the centred Back/Next pair (refiso spreads it
  across the row) are an accepted deviation from the refiso render. This
  covers only the CenteredRow and Back/Next layout, not all of Onboarding. The pairs stop before the finish step,
  so no starter content was made.

Changes for `.12` (runtime commit `a4fef6d`, package commit
"build(ios): adopt Microsoft.SwiftUI.Next 0.2.0-next.20261204.12"). No new API.
`Sheet.Dismissed` and `Cover.Dismissed` now also run after a C# close, with
reason `"programmatic"`. Each item is progress, not accepted parity. Evidence:
`parity/README.md`, "Package `.12` pairs".

- Resource form Choose File: the button sets a flag and closes the bulk sheet;
  the sheet `Dismissed` handler opens the `FileImporter` when the reason is
  programmatic and the flag is set, as the source `onDismiss` does
  (`App/ApplicationScene.cs:693-703`,
  `LearningResourcesCoordinator.cs:285-302`). The `.11` workaround (close the
  sheet and open the importer in one update) is removed. A user close (swipe or
  Cancel) clears the flag and opens nothing. Pairs p12-sheet-dismiss-bulk-open,
  p12-sheet-dismiss-sheet-gone, p12-sheet-dismiss-files-picker and
  p12-sheet-dismiss-result (progress — not accepted).
- Handlers that only mirror a user close now ignore the programmatic reason,
  so a C# close does not run them a second time: Quiz overlay
  (`DismissQuizOverlay`), Reading, Scene, What's New, and the Vocabulary
  tag/chooser sheets. Helper: `Next/NextPresentation.cs`.

Adopted with `.14` (pairs: `parity/README.md`, "Package `.14` pairs";
progress — not accepted):

- `Tab.BadgeCount` on the Sam tab shows the shared `NativeNoticeCenter`
  unread count (`Next/NextApplicationController.Notices.cs`). Marker removed.
- `BlockingOverlay` around the app for the slow Sam slot check (Cancel) and
  for starter creation (no Cancel). `Cancelled` sets the phase so
  `IsPresented` becomes false. Marker removed; the Alert no longer stands in.

New gaps and differences found with `.14`:

- `BlockingOverlay` limits (runtime): it does not cover a sheet or an alert
  above it; the keyboard stays open; the VoiceOver exclusion is not verified.
- Next had no notices bell, Notices page or Notifications sheet at `.14`.
  This is now ported (see "Sam Notices"): reading the notices clears the
  badge, and the slot-check timeout opens the Notifications sheet
  (`App/ApplicationController.Library.cs`, `TryOpenNoticesAlone`).
- A `Form` row `Button` shows no press highlight in the captures in either
  style; the source dims the label.
- The Sam tab label: the old build showed "Sam" in the `.14` captures, Next
  shows the persona "쌤".
- Sam gating: the slot needs `Coach:Enabled`, the account in the Coach cohort
  (`__dev_all__` works only in Development) and `Coach:SamOverlay:Enabled`
  (`CoachAvailabilityPolicy`). The earlier "not available" for Jayne is most
  likely a stack that ran without the Development settings; not verified.

Adopted with `.15` (pairs: `parity/README.md`, "Package `.15` pairs";
progress — not accepted):

- `MaxWidth` and `FlexibleHeight` on box views. The source
  `WithFlexibleWidth(max, Center)` is `FlexibleWidth = true`, `MaxWidth = N`,
  `FrameAlignment = "center"`. Applied: Matching complete card 320 and grid
  1100 (in a `Surface` when the viewport is wider than 768), Cloze, Writing,
  Word Association and Translation stats cards 340 (`StatsCard` now takes the
  width), Translation intro card 560, Number Drill column 640, Flashcards
  column 560 and summary card 560, Quiz question frame and choices 500, and
  the Minimal Pairs session tile row (2 x 150 + 12, centred). Markers removed.
  On the 402-pt phone only the 320 and 340 cards and the Minimal Pairs row
  are narrower; the 500, 560, 640 and 1100 caps have no visible effect.
- `ActionButton.LineLimit`: Shadowing Previous, Next and the speed buttons
  keep to one line (source `ShadowingScreen.cs:340`, `Compact`). Marker
  removed. `Caption.LineLimit` is available; no Next site uses a `Caption`
  with a source line limit (the one-line texts use `StyledText.LineLimit`).
- The bootstrap `ActionButton` with `FixedWidth` and a `Title` now shows the
  icon and the title. The YouTube Import History Retry uses `FixedWidth = true`
  and `IconSpacing = 4` (the source label gap).
- `DisabledOpacity = 0.5` on plain buttons that the source disables:
  Conversation voice start, the Study plan card and the Scene gallery item
  (Cloze had it before). Not on the Choose My Own tile: the released app does
  not dim it (see "Package `.15` pairs").

New gaps and differences found with `.15`:

- A titled page that does not scroll: resolved with `.16` `Surface.Title`.
  The Matching board is a titled flexible `Surface` with row `Surface`s and
  flexible tiles; the tiles are about 79 pt in Next and 78 pt in the old
  build (see `parity/README.md`, "Package `.16` pairs"). The `.15` numbers
  (32 pt / 58 pt) are replaced.
- The Choose My Own Minimal Pairs tile is disabled on Next, because
  `NextActivities.SupportsRoute` does not include the route; the released
  app opens it. Product scope, not a runtime gap.
- `VGrid`, `Scroll`, `Toolbar` and `BottomInset` have no `MaxWidth`.
  (`Surface.Title` was added in `.16`.)

New runtime gaps found with `.16`:

- The fill of a titled `Surface` page does not go under the safe area: the
  band under the navigation bar (about 116 pt) and the home-indicator band
  (about 35 pt) are black (system) in Next; the released build is navy to
  the edges. The runtime draws the fill with `.background { shape.fill }`,
  which does not ignore the safe area. No app workaround.
  `.17` evidence (runtime `9927c4e`, `NextPageFillModifier`): the Matching
  board edges are (4,7,14) at the top and (6,9,19) at the bottom, with 0 pt
  of black, the same RGB as the old build; the iPad titled Matching page has
  no black pixels. The iPad Library split columns (not a titled `Surface`)
  are still black at the top (about 204 pt) and bottom (20 pt), the same as
  `.16`. `.18` evidence (runtime `1de55ef`: an untitled square `Surface`
  fill ignores the safe area): the iPad Library content and detail columns
  and the Resources detail placeholder are 96 / 0 pt black with a (6,9,19)
  bottom, the same as the old build (the 96 pt is the tab bar area in all
  builds). The Number Drill session footer now fills to the bottom edge, as
  in the old build. Open until the Captain accepts it (see
  `parity/README.md`, "Package `.17` pairs" and "Package `.18` pairs").
- Accessibility frame: a `Button` that is alone in a horizontal row
  `Surface` next to a flexible placeholder reports the full row width in the
  accessibility tree (378 pt; the visible tile is 187 pt). `.17` finding:
  the old build reports 187 pt, and an activation on the Next frame hit the
  tile in the other column. The trigger is `AccessibilityHidden = true` on
  the empty placeholder `Surface`; the app placeholder no longer sets it (the
  source placeholder does not hide). The runtime behavior with a hidden
  sibling stays open (see `parity/README.md`, "Matching accessibility").
- The accessibility tree did not show the English tiles that appear after a
  Korean tile is selected (UI dump and `ui_find`) until a later change.
  Not reproduced on `.17`; the old build shows them too. Open until a
  VoiceOver check.

New runtime gaps found with `.11`:

- A `Form` `Button` with the automatic style takes taps only on its label, not
  on the full row. `.14` finding: the default style is plain; Settings rows
  with an `HStack` and a `Spacer` take the tap on the full row in both styles
  (see `parity/README.md`, "Package `.14` pairs"). Repro: Library > Resources > Starter Vocabulary > tap the
  Bulk import row at its right side; nothing happens. Tap the label; the sheet
  opens. UI tests tap the label.
- `Sheet.Dismissed` was raised only when the user dismissed the sheet, not
  when C# closed it. API adopted in `.12`; pair
  [p12-sheet-dismiss-files-picker](parity/p12-sheet-dismiss-files-picker-pair.png)
  shows the change (progress — not accepted). On `.12`, `Sheet.Dismissed` and
  `Cover.Dismissed` also run after a C# close, with reason `"programmatic"`
  (`"dismissed"` for a user or system close), after the presentation is gone.
  Choose File now closes the bulk sheet and opens the `FileImporter` from the
  sheet `Dismissed` handler, as the source `onDismiss` does
  (`ApplicationScene.cs:693-703`). Handlers that only mirror a user close
  ignore the programmatic reason (`Next/NextPresentation.cs`).
- The Files picker takes about 8-14 s to appear on the simulator; while it is
  up, the accessibility dump of the app is empty (out-of-process view).

Open:

- Note: the Next `Button` default `DisabledOpacity` is still 1.0 on `.15`
  (opt-in); a disabled SwiftUI plain button draws at 0.5. Set it per button
  where the released app dims (see "Adopted with `.15`").
- R12: a disabled tinted `borderedProminent` button draws gray.
- R10: `ByteImage` rendered and failed callbacks (Quiz photo,
  `Next/NextApplicationController.Study.cs:296`).
- A search submit callback: the Resources quick-add words field is a page
  search; the source adds the words on Return
  (`LearningResourcesCoordinator.cs:381,399`). `.10` has `TextField.Submitted`
  but no search submit (marker in `Next/ResourceFormComponent.cs`).
- Reading viewport-width slider (`Next/ReadingComponent.cs:11`).
- `Text.LineLimit` / `StyledText.LineLimit` (SwiftUI `.lineLimit(n)`, tail
  truncation; 1 to below 10000 sets a limit, other values mean no limit):
  YouTube titles (`Features/Import/YouTubeImportView.cs:137,392`,
  `Features/Import/YouTubeChannelView.cs:262`). API adopted in `.13`; pairs
  [youtube-history-rows-n13 (dark)](parity/youtube-history-rows-n13-seoulpop-dark-pair.png),
  [youtube-history-rows-n13 (light)](parity/youtube-history-rows-n13-seoulpop-light-pair.png)
  and [youtube-channel-videos-n13](parity/youtube-channel-videos-n13-seoulpop-dark-pair.png)
  show the change (progress — not accepted). Also applied where a ported
  source screen uses `.lineLimit(`: Vocabulary rows
  ([vocabulary-list-n13](parity/vocabulary-list-n13-seoulpop-dark-pair.png),
  progress — not accepted), Resources, Skills, Minimal Pairs, Reading, Sam and
  the Study plan row (no pairs: the test data has no text long enough to
  truncate). A line-limited text next to a `Spacer` truncates at about half
  the row; the rows use a flexible-width `Surface` or `LayoutPriority`, as the
  source uses `WithFlexibleWidth`.
- `Toggle.LabelsHidden` (bool, SwiftUI `.labelsHidden()`, keeps the
  accessibility label): YouTube video rows
  (`Features/Import/YouTubeImportView.cs:155`,
  `Features/Import/YouTubeChannelView.cs:255`). API adopted in `.13`; pair
  [youtube-channel-videos-n13](parity/youtube-channel-videos-n13-seoulpop-dark-pair.png)
  shows the change (progress — not accepted). The video-row toggle is now on
  the left, as in the source.
- iPad regular width (package `.16`): the Library split view, the wide Browse
  grid width and the Settings split view are ported with `SplitView`
  (`Next/NextAppComponent.cs`, `Next/NextSplitLayout.cs`). Evidence:
  `parity/README.md`, "iPad regular width" (progress — not accepted). Gaps,
  with the exact API needed:
  1. Content column width: **covered by `.19`** for the content column.
     `SplitView.ContentMinWidth` / `ContentIdealWidth` / `ContentMaxWidth`
     set the source widths: 240 (200-300) with nothing open and 380 (300-560)
     with a place open (`App/SceneNavigation.cs:295-297`,
     `NextSplitLayout.ContentColumnWidth`). Measured in portrait: 432.5 pt
     right edge with nothing open and 380 pt with Resources open, the same as
     the released build (`.18`: about 340 pt). Still open: a detail column
     width (the source sets none, so no app change is needed now), and the
     Library sidebar width in "all" visibility.
  2. The horizontal size class: **covered by `.19`**.
     `SplitView.HorizontalSizeClassChanged` feeds
     `NextApplicationController.HorizontalSizeClass` and
     `NextSplitLayout.IsRegular` (the window-width estimate stays only as a
     fallback before the first report). `ToolbarItem.HiddenInCompactWidth`
     hides the detail-column Full Screen button in compact width
     (`App/SceneNavigation.cs:140-148`). Tab bar: **package `.20`**
     `SplitView.TabBarHiddenOnlyInCompactWidth` on the Library and Settings
     splits replaces the per-page `.19` flags. A split column root keeps the
     tab bar in regular width and hides it in compact width; a detail-stack
     push (import word, word from Duplicates, Add Channel) and the Study stack
     hide it in every width, as in the old shim (`SplitView.swift:91-108`,
     `SwiftUINode.swift:2611-2623`). A read smart resource keeps the tab bar
     (`NextSplitLayout.ResourceFormHidesTabBar`, `ApplicationScene.cs:731-753`).
     Pairs: [parity "Package `.20` pairs"](parity/README.md#package-20-pairs)
     (progress — not accepted). Still open: no smart resource or import word
     page was reached on a simulator; the resource form "opened from Study"
     (`ApplicationController.cs:1044-1073`) is ported: the Insight resource
     link opens the form in the Library, the tab bar hides in compact width,
     and Back returns to Study (parity "Study Insight resource pairs",
     progress — not accepted). Runtime gaps found on `.20`: the runtime
     commit says the split value reaches "pushed pages", but detail-stack
     pushes do not get it (the app behavior is still correct); `NXTSectionView`
     defaults the header color to `.secondary` (`Views.g.swift:1597-1599`), the
     source header is primary (the app sets `HeaderColorLight/Dark`); the Next
     `HStack` has no `Spacing` (`Elements.g.cs:2679`, the app uses a
     horizontal `Surface`); the nupkg has no XML docs.
  3. A per-view width report: a `WidthChanged` callback (SwiftUI
     `onGeometryChange(for: CGFloat.self)`). Needed for the Browse page width
     (`NextSplitLayout.PlacePageWidth` stands in) and for the width branches
     inside pages: QuizSummaryView 568, YouTubeImportView >=768 (padding
     482/490), Reading font slider >=768, DashboardLearningProgress grids,
     LearningResourceRowView metadata >=768, LearningResourceFieldsView:72,
     MinimalPairs/Skills single column, Recent lookups gutter. Not ported.
  4. Inspector: `.inspector(isPresented:)` and `.inspectorColumnWidth` for the
     Sam column (`App/ApplicationScene.Sam.cs:33,196-223`). Not ported. The
     Sam notices bell is ported (see "Sam Notices").
  5. An appear event (SwiftUI `onAppear`) for the Settings split, which opens
     on Profile on regular width. The tab change stands in
     (`Next/NextAppComponent.cs` SelectTab).
  6. A two-way column binding: `SplitView.VisibilityChanged` and
     `CompactColumnChanged` do not update the element's value, so the app
     renders the reported value and then the target value to send it again.
     A binding that updates the element would remove this. Slice 8B part 3
  ported Recent lookups, the Activity Log, and the Study This swipe on
  Vocabulary and Resources rows (the source Minimal Pairs rows have no Study
  This). Evidence: `parity/README.md`, "Slice 8B part 3 pairs".
- Slice 8B part 3 (package `.15`):
  - A `Menu` label colour: the Activity Log "More" ellipsis is in the tint;
    the source draws it in the secondary text colour
    (`Next/ActivityLogComponent.cs:73`).
  - A horizontal `Surface` ignores its vertical `Alignment`; the Activity Log
    day cells use `MinHeight` so the symbols line up
    (`Next/ActivityLogComponent.cs:221`).
  - A leading row swipe and the iOS 26 full-width back swipe compete: a
    synthetic right swipe on a Resources row starts the back gesture. The
    released old-bridge build does the same with the same tool, so this is not
    yet a proven Next gap. The Resources Study This swipe is not verified.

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
- Not ported (recorded in `parity/README.md`): the file importer (ported
  later with `.11`), YouTube Import and YouTube Channel, Create Pair and YouTube Quick add tiles,
  the iPad split view, the Study This swipe, `OpenImportedWord`, the Library
  error row.
- Pairs and differences: `parity/README.md`, "Slice 5 pairs". Every pair is
  progress — not accepted.
- Not verified: iPad split view, VoiceOver, Hangul typing, the conflict flow,
  a live two-account check on the simulator.

## Slice 5 leftovers evidence (Debug, Next `.11`)

- Ported: YouTube Import (My Channels, Single Video with transcript and save,
  History), YouTube Channel (add, edit, check for new videos, select and import
  videos), the Create Pair and YouTube Quick add tiles, `OpenImportedWord` from
  the Import Content results, and the resource conflict `Alert`. The controller
  (`Next/NextApplicationController.YouTube.cs`) uses the shared YouTube import,
  channel and transcript services of the old coordinator; an absent owner gives
  no data and no write.
- Test data: the channel `@My_easykorean` and the resource "Me at the zoo";
  both deleted, and a relaunch showed Resources 2 and no channels.
- Pairs and differences: `parity/README.md`, "Slice 5 leftovers". Every pair
  is progress — not accepted.
- Not verified: `OpenImportedWord` and the conflict `Alert` on the simulator,
  the iPad split view (not ported; no iPad simulator created), offline
  behavior of the YouTube pages, VoiceOver, Hangul typing, 150% text.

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
