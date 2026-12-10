# iOS parity progress: old bridge (before) and Next `.6`-`.10` (after)

> Evidence images are not kept in the repository. The image files named in
> this file are in the session evidence archive at
> `files/evidence/repo-png-archive/docs/swiftui-next/parity/` of Copilot
> session `964121a6`. The JSON dumps stay here.

Status: every pair in this file is **progress — not accepted**. Visual and
behavioral parity with the released app is not achieved. Parity is decided as in
`../README.md`, "Parity decision rules" (Captain-directed 2026-12-06). Each section lists the differences that were found, from the pairs and
from the old source.

## Method

- BEFORE: the released old-bridge iOS head, reference commit `001c7f55`, Debug,
  `iossimulator-arm64`.
- AFTER: this branch on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.6` (theme
  pairs), `.7` (dialog, menu and secure-field pairs) and `.8` (swipe, search,
  toast, text editor and signed-out pairs) and `.9` (the pairs listed in
  "Package `.9` pairs"; they replace the earlier after images of the same
  name) and `.10` (the `p10-*` pairs in "Package `.10` pairs"), Debug,
  installed with `scripts/ios-sim.sh B6FA1D06-2D62-4B69-ACA7-56C4DE01145D --api http://localhost:50689`.
- The two builds were installed over each other on the same simulator
  (`B6FA1D06-2D62-4B69-ACA7-56C4DE01145D`, bundle id
  `com.simplyprofound.sentencestudio.native.debug`). Install-over keeps the data
  container, so both builds show the same data: the Squad test account on the
  isolated API `http://localhost:50689`.
- Theme, mode and text size were set on each app's own Settings > Appearance
  screen. The two builds read the same stored preference. The simulator was set
  back to Seoul Pop, Dark, 100% at the end.
- Files: `<screen>-<theme>-<mode>[-150]-before.png` and `-after.png` (full
  resolution, 1206x2622), and `-pair.png` (half resolution; before on the left,
  after on the right).

## Pairs

| Screen | seoulpop dark | seoulpop light | sketchy dark | flatly dark | seoulpop dark 150% | Status |
|---|---|---|---|---|---|---|
| Study dashboard | [pair](dashboard-seoulpop-dark-pair.png) | [pair](dashboard-seoulpop-light-pair.png) | [pair](dashboard-sketchy-dark-pair.png) | [pair](dashboard-flatly-dark-pair.png) | [pair](dashboard-seoulpop-dark-150-pair.png) | progress — not accepted |
| Library (tab bar) | [pair](library-seoulpop-dark-pair.png) | [pair](library-seoulpop-light-pair.png) | [pair](library-sketchy-dark-pair.png) | [pair](library-flatly-dark-pair.png) | [pair](library-seoulpop-dark-150-pair.png) | progress — not accepted |
| Voice & Quiz | [pair](voice-quiz-seoulpop-dark-pair.png) | [pair](voice-quiz-seoulpop-light-pair.png) | [pair](voice-quiz-sketchy-dark-pair.png) | [pair](voice-quiz-flatly-dark-pair.png) | [pair](voice-quiz-seoulpop-dark-150-pair.png) | progress — not accepted |
| Vocabulary list | [pair](vocab-list-seoulpop-dark-pair.png) | [pair](vocab-list-seoulpop-light-pair.png) | [pair](vocab-list-sketchy-dark-pair.png) | [pair](vocab-list-flatly-dark-pair.png) | [pair](vocab-list-seoulpop-dark-150-pair.png) | progress — not accepted |
| Appearance | [pair](appearance-seoulpop-dark-pair.png) | [pair](appearance-seoulpop-light-pair.png) | [pair](appearance-sketchy-dark-pair.png) | [pair](appearance-flatly-dark-pair.png) | [pair](appearance-seoulpop-dark-150-pair.png) | progress — not accepted |
| Vocabulary quiz | [pair](quiz-seoulpop-dark-pair.png) | [pair](quiz-seoulpop-light-pair.png) | | | | progress — not accepted |
| Reading | [pair](reading-seoulpop-dark-pair.png) | [pair](reading-seoulpop-light-pair.png) | | | | progress — not accepted |
| Shadowing | [pair](shadowing-seoulpop-dark-pair.png) | [pair](shadowing-seoulpop-light-pair.png) | | | | progress — not accepted |
| Settings | [pair](settings-seoulpop-dark-pair.png) | [pair](settings-seoulpop-light-pair.png) | | | | progress — not accepted |
| Profile | [pair](profile-seoulpop-dark-pair.png) | [pair](profile-seoulpop-light-pair.png) | | | | progress — not accepted |
| Skills | [pair](skills-seoulpop-dark-pair.png) | [pair](skills-seoulpop-light-pair.png) | | | | progress — not accepted |
| Skill edit | [pair](skill-edit-seoulpop-dark-pair.png) | [pair](skill-edit-seoulpop-light-pair.png) | | | | progress — not accepted |
| Vocabulary word | [pair](vocab-word-seoulpop-dark-pair.png) | [pair](vocab-word-seoulpop-light-pair.png) | | | | progress — not accepted |
| Vocabulary duplicates | [pair](vocab-duplicates-seoulpop-dark-pair.png) | [pair](vocab-duplicates-seoulpop-light-pair.png) | | | | progress — not accepted |
| Minimal Pairs | [pair](minimal-pairs-seoulpop-dark-pair.png) | [pair](minimal-pairs-seoulpop-light-pair.png) | | | | progress — not accepted |

Other AFTER evidence (no BEFORE pair):

- `dashboard-seoulpop-dark-150-after-relaunch.png`: 150% is kept after the app
  is installed again and started again.
- `quiz-graded-seoulpop-dark-after.png`: graded quiz tiles keep the Success and
  Danger fill (R12 closed).
- `appearance-sketchy-light-150-after-relaunch.png`,
  `appearance-seoulpop-light-150-after.png`: the `.5` Appearance journey.

Sign-in, register, forgot password and onboarding are captured in "Package `.8`
pairs". Not captured: sync readiness (it shows for less than a second).

## Dialogs, menus and secure fields (`.7`)

All in Seoul Pop, Dark, 100%. Each pair is before (old bridge) on the left and
after (Next `.7`) on the right.

| State | Pair | Observed | Status |
|---|---|---|---|
| Vocabulary filter menu open | [pair](vocab-filter-menu-seoulpop-dark-pair.png) | Both show Sort, one submenu per filter, Clear All. | progress — not accepted |
| Vocabulary filter Status > Known applied | [pair](vocab-filter-applied-seoulpop-dark-pair.png) | Both show "no words match"; Clear All restores 100 words. | progress — not accepted |
| Vocabulary select mode, ellipsis menu | [pair](vocab-select-menu-seoulpop-dark-pair.png) | Both show Set Status, Set Language, Add Tags and Delete. | progress — not accepted |
| Vocabulary bulk delete dialog | [pair](vocab-bulk-delete-dialog-seoulpop-dark-pair.png) | Both show a popover; a tap outside cancels and keeps the word. | progress — not accepted |
| Vocabulary word delete dialog | [pair](vocab-delete-dialog-seoulpop-dark-pair.png) | Both show a popover; a tap outside cancels and keeps the word. | progress — not accepted |
| Skill edit delete dialog | [pair](skills-delete-dialog-seoulpop-dark-pair.png) | Both show a dialog; Cancel keeps the skill; Delete removed a throwaway skill. | progress — not accepted |
| Profile delete alert | [pair](profile-delete-dialog-seoulpop-dark-pair.png) | Both show an alert; Cancel closes it. Delete was not confirmed. | progress — not accepted |
| Sign-in password revealed | [pair](signin-reveal-seoulpop-dark-pair.png) | The old build shows "Save Password?" on Show; Next keeps one field and shows no prompt. Sample text only. | progress — not accepted |

Each state was opened on both builds. iOS 26 shows a confirmation dialog as a
popover, in both builds.

## Package `.8` pairs

All in Seoul Pop, Dark, 100%, on the Squad test account (signed-out pairs on a
throwaway account on the isolated API). Before (old bridge) on the left, after
(Next `.8`) on the right. Each journey was done on both builds; the
"Observed" column records what was seen during the journey, not only the
still image. Throwaway words and pairs were created for the swipe and delete
journeys and deleted after.

| State | Pair | Observed differences | Status |
|---|---|---|---|
| Vocabulary list | [pair](vocab-list-seoulpop-dark-pair.png) | Old: plain list, no large title at the top, Recent lookups (clock) toolbar item, Sam (쌤) tab. Next: rows in an inset card, title with "100 word(s)" subtitle, tags wrap to a second line. | progress — not accepted |
| Vocabulary scrolled | [pair](vocab-scrolled-seoulpop-dark-pair.png) | Both minimize the tab bar on scroll. Old: the search field stays at the bottom beside the minimized tab bar, the title collapses. Next: no search field shows, the inline title and subtitle stay. | progress — not accepted |
| Vocabulary search, typed query | [pair](vocab-search-seoulpop-dark-pair.png) | Old: the search field stays at the bottom, the navigation bar stays, filter icon is filled. Next (iOS 26 searchable): the field moves to the top and the navigation bar hides. `.10`: see p10-vocab-search-seoulpop-dark (field at the bottom, navigation bar kept). | progress — not accepted |
| Vocabulary search, filter token | [pair](vocab-search-token-seoulpop-dark-pair.png) | Old: the filter is a query text (`status:learning`). Next: a token; selecting it dismisses the keyboard and clears the typed text. | progress — not accepted |
| Vocabulary word, mnemonic editor | [pair](vocab-word-mnemonic-seoulpop-dark-pair.png) | Old: the page scrolls so the editor and its text stay above the keyboard; the editor has no placeholder. Next: the keyboard covers most of the editor; the editor background and inset differ. Before has typed text; after is an empty editor on an existing word (no change saved). | progress — not accepted |
| Vocabulary delete dialog | [pair](vocab-delete-dialog-seoulpop-dark-pair.png) | Both show a popover with Cancel hidden. Old: the first delete threw `ObjectDisposedException` (old-build bug). | progress — not accepted |
| Minimal Pairs create | [pair](minimal-pairs-create-seoulpop-dark-pair.png) | Old: inline title, Create button enabled look differs, divider rows. Next: large title, fields in cards, Create disabled until two words. Old dismisses the keyboard after a word is selected; Next keeps it up. | progress — not accepted |
| Minimal Pairs created | [pair](minimal-pairs-created-toast-seoulpop-dark-pair.png) | Old: no toast shows, although the source has a toast layer (`App/ApplicationScene.Library.cs:489-511`). Next: green capsule toast over the Focus/Mixed picker, no "{Kind}:" prefix, no close button. Next list: inset card and row card; old: plain list. `.10`: see p10-minimal-pairs-created-toast-seoulpop-dark (inset toast, close button, kind label). | progress — not accepted |
| Minimal Pairs list | [pair](minimal-pairs-list-seoulpop-dark-pair.png) | As above, without the toast. | progress — not accepted |
| Minimal Pairs row swipe | [pair](minimal-pairs-swipe-seoulpop-dark-pair.png) | Old: red circle with a trash icon and a "Delete" caption below. Next: red capsule with icon and "Delete" title; the row content is clipped at the leading edge. Next swipe button has no accessibility label (source "Delete {label}") and id `<key>.swipe.delete` (source `{id}.delete`). `.10`: see p10-minimal-pairs-swipe-seoulpop-dark and p10-vocab-swipe-seoulpop-dark (id `{id}.delete`, accessibility label). | progress — not accepted |
| Minimal Pairs delete dialog | [pair](minimal-pairs-delete-dialog-seoulpop-dark-pair.png) | Old: no title, centered message. Next: title "Confirm Delete", left-aligned message, Delete drawn in the accent color. | progress — not accepted |
| Minimal Pairs deleted | [pair](minimal-pairs-deleted-seoulpop-dark-pair.png) | Old: no toast. Next: "Pair deleted." toast over the empty-state text; the empty page shows an inline title after delete, a large title on first open. | progress — not accepted |
| Skills list | [pair](skills-seoulpop-dark-pair.png) | Both: inline title "Skill Profiles" with "4 skill profile(s)", filter and + toolbar. Old: plain list with bold titles. Next: inset card, regular-weight titles. Swipe tint: Next `DangerButtonFill`, source `Danger`. `.10`: see p10-skills-list-seoulpop-dark (plain list). | progress — not accepted |
| Sign In | [pair](signin-seoulpop-dark-pair.png) | Old: centered large logo, bold "SentenceStudio", large centered heading, no card; Sign In is a small left capsule. Next: header card row with a small gray logo, regular text and a divider; Sign In is a full-width row with an arrow. Old secure-field dots are black on the dark card; Next dots are white. | progress — not accepted |
| Register (validation) | [pair](register-seoulpop-dark-pair.png) | Old: values aligned to the right of labels, eye icon in the accent color, taller rule card; the eye toggle clears the Password field; the page does not scroll the rules above the keyboard. Next: values follow labels, gray eye icon, different rule inset. After shows Password "a" and Confirm "aa", so it has an extra "Passwords do not match." row. Return: old dismisses; Next moves focus first, a second Return dismisses. A tap outside does not dismiss the keyboard in either build. `.10`: Return closes the keyboard once (`SubmitBehavior = "dismiss"`); not verified at runtime. | progress — not accepted |
| Forgot password | [pair](forgot-password-seoulpop-dark-pair.png) | Old: centered header, no card; Send Reset Link is a small left capsule with dark text. Next: header card, full-width button in a card with white text. | progress — not accepted |
| Onboarding, welcome | [pair](onboarding-welcome-seoulpop-dark-pair.png) | Old: centered "Welcome" title with no card, secondary subtitle color, Get Started without a card and with dark text. Next: title in a card, aligned left, primary subtitle color, Get Started in a card with white text; step dots spaced wider (8 vs source 4). | progress — not accepted |
| Onboarding, native language | [pair](onboarding-language-seoulpop-dark-pair.png) | Old: Next button near the center, apart from Back; title without a card. Next: Next beside Back; title in a card. | progress — not accepted |

Other behavioral differences found during the `.8` journeys:

- Logout: the old build stays on the Profile page until a relaunch; Next goes
  to Sign In at once.
- Navigation push and pop: both builds use the system push; on Next, Library
  tab re-selection keeps the pushed page (old build not checked).
- Vocabulary row swipe: the leading Study swipe of the source is not on Next
  (Choose My Own is on Next since slice 8B part 2; the swipe is not ported).
- Minimal Pairs session: the tile stays enabled after Check (a `CanSelect`
  guard ignores late taps); the source draws a disabled tinted tile (R12).
- Shadowing Play kept a title on `.8`; on `.9` it is icon-only, as in the
  source (pair shadowing-seoulpop-dark, progress — not accepted).
- VoiceOver: the `ko-KR` speech voice (`SpeechLanguage`) and the swipe and
  toast announcements were not checked with VoiceOver on.

## Package `.9` pairs

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.9` (package commit
`d658f6e3`). The before images are the existing old-bridge images; the state
on both builds is the same. Every pair is **progress — not accepted**.

| Pair | .9 API used | Observed differences | Status |
|---|---|---|---|
| [appearance-seoulpop-dark](appearance-seoulpop-dark-pair.png) | `TitleDisplayMode = "inline"`, segmented Picker `SystemFont` | Theme tiles are shorter; less space above the segment and the slider. | progress — not accepted |
| [appearance-seoulpop-light](appearance-seoulpop-light-pair.png) | as above | As dark. | progress — not accepted |
| [appearance-sketchy-dark](appearance-sketchy-dark-pair.png) | as above; slider `Step` removed | Inline title in the system font on both builds. The released app has no slider tick marks; the `.8` after had tick marks from `Step`, `.9` has none (the controller snaps to 5%). Still different: 4-tab bar on the released app (Study, Library, Settings, 쌤) and 3 tabs on Next (Sam is slice 7, not ported); tiles shorter; the section card is shorter and its bottom inset is smaller; less space between the tiles, segment and slider. | progress — not accepted |
| [appearance-seoulpop-dark-150](appearance-seoulpop-dark-150-pair.png) | as above | The segment uses the system size in both builds. Tiles shorter. | progress — not accepted |
| [settings-seoulpop-dark](settings-seoulpop-dark-pair.png), [settings-seoulpop-light](settings-seoulpop-light-pair.png) | inline title | The released app has the "Sam, your learning coach" row (slice 7). Next rows are shorter. | progress — not accepted |
| [voice-quiz-seoulpop-dark](voice-quiz-seoulpop-dark-pair.png), [light](voice-quiz-seoulpop-light-pair.png), [sketchy-dark](voice-quiz-sketchy-dark-pair.png), [dark-150](voice-quiz-seoulpop-dark-150-pair.png) | inline title; Picker and Toggle labels `SystemFont` | Labels in the system font, as released. Small section spacing difference. | progress — not accepted |
| [dashboard-seoulpop-dark](dashboard-seoulpop-dark-pair.png), [light](dashboard-seoulpop-light-pair.png), [sketchy-dark](dashboard-sketchy-dark-pair.png), [dark-150](dashboard-seoulpop-dark-150-pair.png) | `StyledText.Strikethrough`, `Opacity` 0.75 on the completed plan card | Completed card: title struck through and dimmed, as released. Still different: Next has no toolbar (calendar, wand, refresh), no Today's Plan / Choose My Own segment and no Study Insight card (not ported); Next shows "Welcome, {name}!" (Sketchy heading font in Sketchy). | progress — not accepted |
| [shadowing-seoulpop-dark](shadowing-seoulpop-dark-pair.png) | `BottomInset` footer, icon-only `ActionButton` Play with `AccessibilityText`, `Waveform` (shown only when audio is ready) | Next shows the audio failure alert (speech endpoint fails on the isolated API). Next buttons are filled and the selected speed is filled, from the source (`Features/Activities/ShadowingScreen.cs:263`); the old build draws them outlined. The sentence differs (generated content). | progress — not accepted |
| [reading-seoulpop-dark](reading-seoulpop-dark-pair.png) | `Flow` passage, `BottomInset` footer, word `Sheet` (`fraction:0.45`) | Next footer is dimmed (`CanNavigate` is false while audio fails). The released Play box is wider. | progress — not accepted |
| reading-word-sheet (`reading-word-sheet-seoulpop-dark-after.png`, after only) | word-panel `Sheet` | No before: the old build was not opened on this state. | progress — not accepted |
| [profile-seoulpop-dark](profile-seoulpop-dark-pair.png) | inline title, theme page background, Picker `SystemFont` | Text field values: leading on Next, trailing on released (no `TextField` alignment API). The Save toolbar color differs (accent on Next, white on released). `.10`: see p10-profile-seoulpop-dark (trailing values). | progress — not accepted |
| [profile-delete-dialog-seoulpop-dark](profile-delete-dialog-seoulpop-dark-pair.png) | `DialogAction.IsEnabled = false` on Delete, as the source | The released alert does not draw Delete as disabled either. Delete was not confirmed. On Next the first Cancel tap did not close the alert; a second tap (by identifier `native.profile.delete.cancel`) closed it (possibly tap timing; not reproduced). | progress — not accepted |

Not captured again on `.9`: the light Profile, Reading and Shadowing after
images are from `.8`. Not compared: at 150% the Settings profile card wraps the
name and subtitle on Next ("Jayne / Test", "English / → Korean"); no released
150% Settings image exists.

The `StyledText` system-font bug that the runtime session investigates was not
observed in any `.9` image in this file.

Behavior seen during the `.9` journeys: push and pop use the system transition
on both builds; the Next tab bar minimizes on scroll; the alert and the word
sheet open and close as system presentations. Keyboard, empty and loading
states were not compared again on `.9`.

## Package `.10` pairs

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.10` (package commit
`cace08f2`). Files are `p10-<state>-before.png`, `-after.png` and `-pair.png`;
the earlier pairs of the same state stay as history. Before images: the
existing old-bridge images, or new old-bridge images (`slice1-reference`,
`001c7f55`, installed over the same app) where no before image of that state
existed (vocab-swipe, vocab-word-mnemonic-keyboard, scene-typed,
scene-return-transition, scene-return-result). All in Seoul Pop, Dark, 100%,
unless the name says light. Every pair is **progress — not accepted**.

| Pair | .10 API used | Observed differences | Status |
|---|---|---|---|
| [p10-settings-seoulpop-dark](p10-settings-seoulpop-dark-pair.png), [light](p10-settings-seoulpop-light-pair.png) | none new (the source Settings is a grouped list, `Features/Settings/SettingsView.cs`; it stays grouped) | Next rows are a few points shorter. The released app has the "Sam, your learning coach" row and the 쌤 tab (slice 7, not ported). | progress — not accepted |
| [p10-library-seoulpop-dark](p10-library-seoulpop-dark-pair.png), [light](p10-library-seoulpop-light-pair.png) | none new (the source Library home is grouped; it stays grouped) | Quick add has 3 tiles on Next and 5 on the released app (Create Pair, YouTube Import not ported). The "Quick add" header is gray on Next, white on the released app. Row heights differ by a few points. | progress — not accepted |
| [p10-resources-list-seoulpop-dark](p10-resources-list-seoulpop-dark-pair.png) | `ListStyle = "plain"`, `SearchPlacement = "bottomBar"`, `SearchKeepsToolbar`; swipe Delete `AutomationId` `{id}.delete` and `AccessibilityText` | The released rows show as separate rounded cards with space between them; Next plain rows are one full-width band with separators. Next wraps a long title onto 2 lines; the released app truncates it. The search pill is behind the tab bar on both builds until a scroll. | progress — not accepted |
| [p10-resource-detail-seoulpop-dark](p10-resource-detail-seoulpop-dark-pair.png) | `TextField.TextAlignment = "trailing"` on the field values | Values are trailing on both builds. Section spacing differs. | progress — not accepted |
| [p10-profile-seoulpop-dark](p10-profile-seoulpop-dark-pair.png) | `TextAlignment = "trailing"` on Name and Email | Values are trailing on both builds. The Save toolbar color differs (accent on Next, white on the released app). | progress — not accepted |
| [p10-skills-list-seoulpop-dark](p10-skills-list-seoulpop-dark-pair.png) | `ListStyle = "plain"`, bottom-bar search, swipe `AutomationId`/`AccessibilityText` | Next plain rows are on the row surface (navy); the released rows are on the page background. The released title is bold and the description is on one line; on Next the title is regular weight and the description wraps. | progress — not accepted |
| [p10-vocab-scrolled-seoulpop-dark](p10-vocab-scrolled-seoulpop-dark-pair.png) | `ListStyle = "plain"`, `SearchPlacement = "bottomBar"` | Both show the search beside the minimized tab bar. Next rows are navy, the released rows are black. Next metadata wraps onto 2 lines; the released metadata is 1 line. | progress — not accepted |
| [p10-vocab-search-seoulpop-dark](p10-vocab-search-seoulpop-dark-pair.png) | `SearchPlacement = "bottomBar"`, `SearchKeepsToolbar = true` | The navigation bar and the toolbar stay while the user types, and the field is at the bottom on both builds. The released toolbar has the Recent lookups (clock) item; Next shows the title "Vocabulary / 1 of 100 words" (not ported: Recent lookups). | progress — not accepted |
| [p10-vocab-swipe-seoulpop-dark](p10-vocab-swipe-seoulpop-dark-pair.png) | `SwipeAction` red circle with caption, `AccessibilityText`, `AutomationId` | Both show a red circle with a trash icon and a "Delete" caption. Next draws the circle on the navy row surface; the released app on black. | progress — not accepted |
| [p10-vocab-word-mnemonic-keyboard-seoulpop-dark](p10-vocab-word-mnemonic-keyboard-seoulpop-dark-pair.png) | `TextEditor.HidesBackground`, its own `AccessibilityText`, keyboard avoidance | The editor stays above the keyboard on both builds. Next scrolls the editor higher than the released app. Different words (before 배우다, after 내일); the typed text was not saved on either build. | progress — not accepted |
| [p10-minimal-pairs-swipe-seoulpop-dark](p10-minimal-pairs-swipe-seoulpop-dark-pair.png) | `ListStyle = "plain"`, swipe `AccessibilityText`/`AutomationId` | The after image is a full swipe: Next draws a wide capsule with the icon and title; the released short swipe is a circle with a caption. Next rows are navy. Next shows the bottom search; the released app shows the tab bar. | progress — not accepted |
| [p10-minimal-pairs-created-toast-seoulpop-dark](p10-minimal-pairs-created-toast-seoulpop-dark-pair.png) | `Toast` `KindLabel`, `CloseLabel`, `Placement = "inset"`, `CornerRadius` | The Next toast is inset under the navigation bar and pushes the Focus/Mixed picker down, so the picker stays visible. It has a close button; the kind prefix is a VoiceOver label (not checked with VoiceOver). The released build shows no toast. | progress — not accepted |
| [p10-scene-gallery-seoulpop-dark](p10-scene-gallery-seoulpop-dark-pair.png) | `Sheet.DragIndicator = "hidden"`, `PhotosPicker.BorderRadius` | No drag indicator on either build. Choose Photo is a rounded rectangle on both builds. Header glyphs are still smaller on Next. | progress — not accepted |
| [p10-scene-grading-seoulpop-dark](p10-scene-grading-seoulpop-dark-pair.png) | `Progress` with no `Title` | The spinner is centered in the Grade box on both builds (no empty label line). The New scene glyph is smaller on Next. | progress — not accepted |
| [p10-scene-typed-seoulpop-dark](p10-scene-typed-seoulpop-dark-pair.png) | `TextField.SubmitBehavior`, `Submitted` | Text typed, keyboard up, filled send button on both builds. | progress — not accepted |
| [p10-scene-return-transition-seoulpop-dark](p10-scene-return-transition-seoulpop-dark-pair.png) | `Submitted` grades | Return grades on both builds; the field clears and the spinner shows. | progress — not accepted |
| [p10-scene-return-result-seoulpop-dark](p10-scene-return-result-seoulpop-dark-pair.png) | as above | Both show the result card after Return. The AI score and wording differ between runs (85% before, 80% after). | progress — not accepted |
| scene-tap-dismiss (`p10-scene-tap-dismiss-seoulpop-dark-after.png`, after only) | `Page.DismissKeyboardOnTap` | A tap on the image closes the keyboard on Next. No before image. | progress — not accepted |
| [p10-reading-seoulpop-dark](p10-reading-seoulpop-dark-pair.png) | `Divider`, `ScrollTarget`/`ScrollAnchor`/`ScrollAnimated`, `StyledText.Underline`, `DoubleTap*`, `Toast`, word `Sheet` `DragIndicator = "hidden"` | The footer divider is the system divider on both builds. The Next footer is dimmed (audio fails on the isolated API, so `CanNavigate` is false). The released Play box is wider. Underline, double-tap and scroll-to are not shown: this passage has no vocabulary words and no audio. | progress — not accepted |

Behavior seen during the `.10` journeys:

- Tab bar after Back: Study > Reading > Back (2 runs) and Study > Scene > Back
  show the tab bar on Next `.10`. The earlier hidden tab bar after Back does
  not occur on `.10`; the app was not changed for it.
- Scene: Return grades on both builds. A tap outside the field closes the
  keyboard on Next.
- Register: Return in each field now closes the keyboard once
  (`SubmitBehavior = "dismiss"`, `Next/AccountComponents.cs`), as the source
  has no `OnSubmit`. Not verified at runtime (it needs a sign-out).
- Resources quick-add words: Return does not add the words yet. The quick-add
  sheet uses the page search, and `.10` has no search submit callback
  (`LearningResourcesCoordinator.cs:381,399`); this gap stays open.
- Resource form: a scroll did not close the keyboard on `.10`. `.11` adds
  `ScrollDismissesKeyboard`; see "Package `.11` pairs".
- Not verified: Reading double-tap, underline and scroll-to (no audio and no
  vocabulary words in the test passage), VoiceOver labels of the swipe actions
  and the toast kind prefix, Hangul typing, 150% text, Sketchy theme.

## Package `.11` pairs

Package `0.2.0-next.20261204.11` (runtime `1c024ae`). Old build: the
released old-bridge reference (`001c7f55`), installed over the same bundle
ID. Theme seoul-pop, Dark, 100%. Each row is progress — not accepted; parity is decided as in `../README.md`, "Parity decision rules".

| Pair | Change | Differences | Status |
| --- | --- | --- | --- |
| [p11-file-import-picker](p11-file-import-picker-pair.png) | `FileImporter` (Add Resource > Vocabulary List > Choose File) | Both show the system Files picker with the plain-text and CSV types. Next takes about 8-14 s to present it on the simulator. | progress — not accepted |
| [p11-file-import-txt-result](p11-file-import-txt-result-pair.png) | one `.txt` file imported to the form | NOT like-for-like: the old shot used the Comma delimiter and shows the source text "No new vocabulary words found in file (may be duplicates or wrong format)"; the Next shot used Tab and shows "2 words from p11-vocab.txt". | progress — not accepted |
| [p11-resource-scroll-dismiss-keyboard](p11-resource-scroll-dismiss-keyboard-pair.png) | resource form, keyboard up | Same start state. | progress — not accepted |
| [p11-resource-scroll-dismiss-dragged](p11-resource-scroll-dismiss-dragged-pair.png) | `ScrollDismissesKeyboard = "interactively"` after a slow drag | Next closes the keyboard; the old build kept the keyboard after the same drag. | progress — not accepted |
| [p11-tabbar-minimized](p11-tabbar-minimized-pair.png) | tab bar after a scroll | Both minimize to the selected tab. The old bar also shows the Sam (샘) bubble; Next has no Sam tab. | progress — not accepted |
| [p11-tabbar-expanded](p11-tabbar-expanded-pair.png) | first tap on the minimized bar | Both expand the bar; no tab change. | progress — not accepted |
| [p11-tabbar-selected](p11-tabbar-selected-pair.png) | second tap | Both select the tapped tab. | progress — not accepted |

After-only images (Next `.11`; no old shot in the same state):
[p11-file-import-csv-result](p11-file-import-csv-result-after.png),
[p11-file-import-too-large](p11-file-import-too-large-after.png),
[p11-file-import-cancel](p11-file-import-cancel-after.png),
[p11-file-import-saved](p11-file-import-saved-after.png),
[p11-bulk-import-sheet](p11-bulk-import-sheet-after.png).

Behavior checked on the simulator (Next `.11`):

- `.txt` (UTF-8, Tab) and `.csv` (Comma): the words show in the form; Save
  created the resource and its words; they stayed after a relaunch. The
  throwaway resource and its words were then deleted (Library: Resources 2,
  Vocabulary 100 after a relaunch).
- A `.csv` larger than 1 MB: `tooLarge`; the form shows the source too-large message and
  imports nothing.
- Cancel in the picker: the picker closes, the form keeps its state, and Choose
  File opens the picker again.
- Edit page > Bulk import > Choose File: the sheet closes and the picker opens;
  Cancel returns to the page with no change. After the sheet closes, SwiftUI
  gives focus back to the Translation editor; the keyboard comes up and the
  next tap (for example Back) only closes it. The old build does not do this.
- A `Form` button with the automatic style takes taps only on its label (runtime
  gap; see `../README.md`).
- Hidden tab bar after Study > Reading > Back: not reproduced on `.11`.
- Not verified: VoiceOver on the picker rows, Hangul file content, 150% text,
  Sketchy theme, `readFailed`/`accessDenied` (no way to cause them on the
  simulator).

## Package `.12` pairs

Package `0.2.0-next.20261204.12` (runtime `a4fef6d`). Old build: the old-bridge
reference (`001c7f55`), installed over the same bundle ID. Theme seoul-pop,
Dark, 100%. Flow: Library > Resources > P12 Throwaway (edit page) > Bulk import
> Tab > Choose File > `p12-vocab.txt` (UTF-8, Tab, 2 lines). Each row is
progress — not accepted; parity is decided as in `../README.md`, "Parity decision rules".

| Pair | Change | Differences | Status |
| --- | --- | --- | --- |
| [p12-sheet-dismiss-bulk-open](p12-sheet-dismiss-bulk-open-pair.png) | bulk-import sheet open, Tab selected | Next shows a grabber, an accent-tinted Cancel, a disabled (gray) Import while the text is empty, and gray section labels. The old build shows white Cancel/Import and white labels. | progress — not accepted |
| [p12-sheet-dismiss-sheet-gone](p12-sheet-dismiss-sheet-gone-pair.png) | Choose File: the sheet closes before the picker opens | Both close the sheet first, then show the page under it. Next slides the sheet down in about 0.4-1.1 s after the tap. The old capture started late; the sheet was already gone in the first frame. NOT like-for-like: the old page already had 2 words (from the after run); the Next page had 0 words. | progress — not accepted |
| [p12-sheet-dismiss-files-picker](p12-sheet-dismiss-files-picker-pair.png) | `FileImporter` opened from the sheet `Dismissed` handler (reason `"programmatic"`) | Both show the system Files picker ("On My iPhone", `p12-vocab`). The picker appeared about 4.4 s after the tap on Next and about 4 s on the old build (old timing is approximate). | progress — not accepted |
| [p12-sheet-dismiss-result](p12-sheet-dismiss-result-pair.png) | file imported to the form | NOT like-for-like: the old build already had the 2 words and shows "No new vocabulary words found in file (may be duplicates or wrong format)." at the top of the form, scrolled to the top. Next shows "Imported 2 words from p12-vocab.txt" inline under Bulk import and the 2 words; the form scrolls up by part of a screen. | progress — not accepted |

After-only images (Next `.12`; no old shot in the same state):
[p12-sheet-dismiss-closing](p12-sheet-dismiss-closing-after.png) (sheet
sliding down),
[p12-sheet-dismiss-bulk-cancel](p12-sheet-dismiss-bulk-cancel-after.png),
[p12-sheet-dismiss-bulk-swipe](p12-sheet-dismiss-bulk-swipe-after.png),
[p12-sheet-dismiss-tags-sheet](p12-sheet-dismiss-tags-sheet-after.png).

Behavior checked on the simulator (Next `.12`):

- Choose File: the sheet closes, then the picker opens. The `.11` focus jump to
  the Translation editor (keyboard up after the sheet closes) does not occur.
- Bulk sheet Cancel (C# close) and swipe down (user close): no picker, no
  reopen of the sheet; the Tab delimiter stays selected when the sheet opens
  again.
- Vocabulary > select mode > one word > ⋯ > Add Tags: Cancel (C# close) and
  swipe down (user close) each close the sheet once; no reopen after 11 s; the
  "1 selected" state stays.
- The import saved; the throwaway resource and its words were then deleted.
- Not verified: Quiz overlays, Reading word panel, Scene gallery and What's New
  close paths on `.12` (code audit only); VoiceOver; Hangul file content; 150%
  text; Sketchy theme; the old Cancel/swipe behavior.

## Package `.13` pairs

Package `0.2.0-next.20261204.13` (runtime `6421120`). New API:
`Text.LineLimit`, `StyledText.LineLimit` and `Toggle.LabelsHidden`. Old build:
the old-bridge reference (`001c7f55`), installed over the same bundle ID.
Theme seoul-pop, 100%. Test data: one throwaway YouTube channel ("My Easy
Korean"), deleted after the captures; the channel list was empty after a
relaunch. Each row is progress — not accepted; parity is decided as in `../README.md`, "Parity decision rules".

| Pair | Change | Differences | Status |
| --- | --- | --- | --- |
| [youtube-channel-videos-n13-seoulpop-dark](youtube-channel-videos-n13-seoulpop-dark-pair.png) | video rows: toggle on the left with `LabelsHidden`, title `LineLimit = 1` | Same row order as the source. Next rows are tighter; the separator insets differ; Select None is a wider trailing pill on Next. | progress — not accepted |
| [youtube-history-rows-n13-seoulpop-dark](youtube-history-rows-n13-seoulpop-dark-pair.png) | Import History titles `LineLimit = 1` | Both truncate the title at the tail. Next rows are tighter; the Failed badge is smaller; Retry shows the icon left and the text right (the old build centers them) and the pill is shorter. | progress — not accepted |
| [youtube-history-rows-n13-seoulpop-light](youtube-history-rows-n13-seoulpop-light-pair.png) | same, Light | Same differences as Dark. | progress — not accepted |
| [youtube-channels-list-n13-seoulpop-dark](youtube-channels-list-n13-seoulpop-dark-pair.png) | channel title `LineLimit = 1`, monitor toggle `LabelsHidden` | Row height and separator insets differ. | progress — not accepted |
| [youtube-channels-list-n13-seoulpop-light](youtube-channels-list-n13-seoulpop-light-pair.png) | same, Light | Same differences as Dark. | progress — not accepted |
| [vocabulary-list-n13-seoulpop-dark](vocabulary-list-n13-seoulpop-dark-pair.png) | word rows `LineLimit = 1`, flexible-width text column | Next has the card-colored list background and tighter rows; Next has no Recent lookups (clock) toolbar button; Next shows the title "Vocabulary / 100 word(s)", the old build shows no title. | progress — not accepted |

No old shot in the same state: the channel videos in Light (the Next after is
not committed).

Behavior checked on the simulator (Next `.13`):

- Long YouTube titles show one line with a tail ellipsis.
- The video-row toggle has no visible label and is on the left of the row.
- Retry on a Failed history row shows the icon and the title. With
  `FixedWidth = true` on a bootstrap `ActionButton` with a `Symbol` and a
  `Title`, `.13` draws the icon only (runtime gap; see `../README.md`).
- A line-limited text next to a `Spacer` truncates at about half the row
  width; Vocabulary, Skills and Minimal Pairs rows use a flexible-width `Surface`.
- Not verified: VoiceOver on the hidden toggle labels; Resources, Sam,
  Reading, Skills and Minimal Pairs line limits (the test data has no text long
  enough to truncate, so no pairs); 150% text; Sketchy theme; whether the
  icon-only `FixedWidth` button also occurs on `.12`. The 20 failed imports of
  the throwaway channel stay on the isolated server (no delete endpoint).

## Package `.14` pairs

Package `0.2.0-next.20261204.14` (runtime `5f11a42`). New API:
`Tab.BadgeCount`, `BlockingOverlay` (`IsPresented`, `Status`, `CancelTitle`,
`CancelIdentifier`, `ScrimOpacity`, `Cancelled`), and the finding that the
default `Button` style in a `Form` is plain. Old build: the old-bridge
reference (`001c7f55`), installed over the same bundle ID; the data stayed.
Theme seoul-pop Dark, 100%, iPhone 402x874. Account: the Squad test account
(Jayne). Each pair image has the old build on the left and Next on the right.
Each row is progress — not accepted; parity is decided as in `../README.md`, "Parity decision rules".

Test state for the badge and the overlay: the Aspire resource `api` was
stopped, so requests hang. One throwaway word ("zzqtest") was added to the
test account; its change waits to sync, so the shared sync monitor raises the
"Changes waiting to sync" notice (unread count 1). Both builds read the same
notice store (per owner, on the device). After the captures, `api` was started
again and the word was deleted in the old build.

| Pair | Change | Differences | Status |
| --- | --- | --- | --- |
| [p14-sam-badge-seoulpop-dark](p14-sam-badge-seoulpop-dark-pair.png) | Sam `Tab.BadgeCount = NoticeUnread` | Both show the red badge "1" on the Sam slot. The old build shows it at launch; Next showed it about 3 min after the word was added (when the sync monitor raised the notice). Tab label: old build "Sam", Next "쌤" (persona name). Study content differs (Next has no toolbar, no Today's Plan / Choose My Own switch, no Study Insight; Next shows "Welcome, Jayne Test!" and a centered title). | progress — not accepted |
| [p14-overlay-visible-seoulpop-dark](p14-overlay-visible-seoulpop-dark-pair.png) | `BlockingOverlay` around the app while the slow Sam slot check runs | Both: spinner, "Checking whether … is available...", scrim over the content and the tab bar, badge visible under the scrim. Old build: "Sam" in the text and a plain white "Cancel" text. Next: "쌤" in the text and a gray capsule Cancel button. | progress — not accepted |
| [p14-overlay-timeout-seoulpop-dark](p14-overlay-timeout-seoulpop-dark-pair.png) | after about 10 s with no answer | Different behavior. Old build: opens the Notifications sheet with the banner "Sam could not be reached…" and a "Needs attention" card ("Changes waiting to sync", Sync now), and the badge clears (the notices are marked read). Next: an alert "쌤 could not be reached. Check your connection and try again." with Close; the badge stays. | progress — not accepted |
| [p14-settings-row-seoulpop-dark](p14-settings-row-seoulpop-dark-pair.png) | Settings `Form` rows, default (plain) style kept | Same rows and order. Icon size, icon-to-text gap and row height differ a little. | progress — not accepted |
| [p14-settings-row-press-seoulpop-dark](p14-settings-row-press-seoulpop-dark-pair.png) | long press on the Appearance row blank area (x 300) | Old build: the row label dims while pressed. Next: no press feedback in the capture (same pixels as at rest). Release opens Appearance in both. | progress — not accepted |
| [p14-sam-tabbar-seoulpop-dark](p14-sam-tabbar-seoulpop-dark-pair.png) | Sam slot, no badge, no sheet (replaces the invalid `sam-tabbar-seoulpop-dark`) | Same state: Study selected, no Sam panel, no badge. Old build label "Sam", Next "쌤". Study content differs as in the badge pair. | progress — not accepted |

Next only: [p14-overlay-cancelled-seoulpop-dark-after](p14-overlay-cancelled-seoulpop-dark-after.png),
after Cancel on the overlay: the overlay closes, the check stops with no
alert, and the badge stays. No old-build pair: the old-build Cancel is not
verified (see below).

Form button style (`.14` finding):

- Settings NavRow and the Profile row were tried with `Style = "automatic"`
  and with the default (plain). In both styles a tap on the blank area of the
  row (right of the title, x 300) opened the page (Appearance, Profile). The
  row content is an `HStack` with a `Spacer`, so the full row takes the tap.
- Neither style showed a press highlight in the capture; the old build dims
  the label. `automatic` gave no better appearance, so the rows keep the
  default (plain), as the source does (`SettingsView.cs:163,220`).
- Sign out uses `ActionButton` and was not changed.
- Not verified: the `.11` Bulk import row repro (Library > Resources >
  Starter Vocabulary) with `automatic`.

Behavior checked on the simulator (Next `.14`):

- The badge shows the shared `NativeNoticeCenter` unread count, only when the
  Sam slot shows; 0 hides it.
- The overlay shows after the source delay (about 300 ms) and closes on
  Cancel (`Cancelled` calls `CancelSamSlotCheck`, so `IsPresented` becomes
  false). Starter creation uses the same overlay with no Cancel.
- No `NEXT_RENDER_ERROR` and no exception in the log of the final run.

Limits of `BlockingOverlay` on `.14` (runtime): it does not cover a sheet or
an alert above it; the keyboard stays open; the VoiceOver exclusion of the
content is not verified.

Not verified:

- The old-build overlay Cancel. Two simulated taps on "Cancel" went through
  to the Study content under the scrim (Vocabulary Quiz opened), and the
  Notifications sheet showed 10 s later. The source Cancel is not in the
  accessibility tree. Captures in `.scratch/p14` only.
- Starter-creation overlay in both builds (needs an account with no
  resources).
- VoiceOver, 150% text, Light, other themes, iPad.
- The deletion of "zzqtest" reached the server (the delete was confirmed in
  the old build; the sync was not checked separately).

## Package `.15` pairs

Package `0.2.0-next.20261204.15` (runtime `00680d3`). New API: `MaxWidth`
and `FlexibleHeight` on box views, `Caption.LineLimit`,
`ActionButton.LineLimit`, and the fix for the bootstrap `ActionButton` with
`FixedWidth` and a `Title` (all bootstrap `ActionButton`s now draw the icon
and the title in one row, with `IconSpacing`). Old build: the old-bridge
reference (`001c7f55`), installed over the same bundle ID with
`xcrun simctl install`; the data stayed. Theme seoul-pop Dark, 100%, iPhone
402x874. Account: the Squad test account (Jayne). Each pair image has the old
build on the left and Next on the right; the full-size `-before` and `-after`
images are next to it. Each row is progress — not accepted; parity is decided as in `../README.md`, "Parity decision rules".

Width: on the 402-pt phone only the 320 and 340 caps and the Minimal Pairs
tile row make a visible change. The 500 (Quiz), 560 (Translation intro,
Flashcards), 640 (Number Drill) and 1100 (Matching grid) caps are wider than
the content, so these pairs show no change from the caps. No iPad or
landscape capture: `mobile_device_rotate` failed with an MCP error, so a cap
that only acts on a wide screen is not verified.

| Pair | State | Differences | Status |
| --- | --- | --- | --- |
| [p15-matching-board-seoulpop-dark](p15-matching-board-seoulpop-dark-pair.png) | Vocabulary Matching board, 0/8, hide native on (blank cells are hidden English tiles) | The old-build tiles fill the height below the status row (about 58 pt each); the Next tiles are about 32 pt, with empty space below (gap: a titled page that does not scroll). The words are random on each load, so the words and the blank cells differ. The old-build score icons are a little larger. Grid cap 1100: no visible effect. | progress — not accepted |
| [p15-translation-nosentences-seoulpop-dark](p15-translation-nosentences-seoulpop-dark-pair.png) | Translate, the AI returns no sentences (the intro card cannot show: the test stack AI fails) | Same banner, text and Go Back button. The Next banner text has a larger line height. The intro card (560) and the stats card (340) are not reached. | progress — not accepted |
| [p15-numberdrill-setup-seoulpop-dark](p15-numberdrill-setup-seoulpop-dark-pair.png) | Number Drill setup, Any + Listen & Type, 10 items | Column cap 640: no visible effect. The Next chips are larger, with more space between them and between the rows; the old-build chips touch. The Next "Due items only" label is larger. The Next card is taller. | progress — not accepted |
| [p15-flashcards-card1-seoulpop-dark](p15-flashcards-card1-seoulpop-dark-pair.png) | Flashcard Preview from the plan insight, Card 1 / 15 (운전하다) | Column cap 560: no visible effect. Next draws "← Incorrect" red and "Correct →" green; the old build draws both in the neutral text color. Same card size and layout. | progress — not accepted |
| [p15-wordassoc-round-seoulpop-dark](p15-wordassoc-round-seoulpop-dark-pair.png) | Word Association, Word 2 of 5 | The words differ (random: 일어나다 / 읽다). The Next help text has a larger line height. The old-build back button in the footer is a filled capsule; Next draws a smaller circle. The Next input row and footer are lower. | progress — not accepted |
| [p15-wordassoc-summary-seoulpop-dark](p15-wordassoc-summary-seoulpop-dark-pair.png) | Word Association, Round Complete, all 0 | The stats card is 340 wide and centred in both (change with `.15`). The Next numbers and labels are closer together; the old-build card is a little taller. The Next Play Again and Done buttons are a little higher. | progress — not accepted |
| [p15-youtube-history-seoulpop-dark](p15-youtube-history-seoulpop-dark-pair.png) | YouTube Import > Import History, 20 failed imports | Retry: icon and title in both, yellow outline, natural width (`FixedWidth`, `IconSpacing = 4`; on `.13` `FixedWidth` showed only the icon). The old-build Retry and Failed badges are larger (taller, larger text); the Next rows are more compact. Next truncates the titles later ("He Read Korean For 6 Years B…"). | progress — not accepted |

Bootstrap `ActionButton` regression check (the `.15` icon and title row
changes every bootstrap `ActionButton`):

| Pair | State | Differences | Status |
| --- | --- | --- | --- |
| [p15-plan-insight-seoulpop-dark](p15-plan-insight-seoulpop-dark-pair.png) | Today's Plan, Study Insight open, "Preview plan vocabulary" (outline, icon + title) | The button has the icon and the title in one row in both; same size and gap. Not part of the button: the Next "Today's Study Insight" title wraps to two lines; the Next resource link is dimmed (not ported); the Next line height is larger; the old build has the toolbar (calendar, wand, refresh) and no "Welcome, Jayne Test!"; the progress tracks differ in color. In the old-build capture the tab bar is minimized. | progress — not accepted |
| [p15-dashboard-chooseown-seoulpop-dark](p15-dashboard-chooseown-seoulpop-dark-pair.png) | Choose My Own, not scrolled | Learning Resources, Skill Profile and See All buttons: same look in both. Next has "Welcome, Jayne Test!" and no toolbar; the old build has calendar and refresh. The Next tiles are a little shorter. A Next Minimal Pairs tile is disabled (not in `SupportsRoute`); the old build enables it. `DisabledOpacity` is not set on the tile, because the old build does not dim it. | progress — not accepted |
| [p15-profile-bottom-seoulpop-dark](p15-profile-bottom-seoulpop-dark-pair.png) | Profile, scrolled to the bottom | Logout (full-width, red text): same in both. The old-build "Change Password" row is blue (enabled look); the Next row is gray (disabled). The Next Save is blue; the old-build Save is white. Logout and Delete were not tapped. | progress — not accepted |
| [p15-resource-vocab-seoulpop-dark](p15-resource-vocab-seoulpop-dark-pair.png) | Slice 3 Test Passage, scrolled to Vocabulary (0 words) | The Generate, Add and Bulk import rows look the same. The Next Save is blue; the old-build Save is white. | progress — not accepted |

Other bootstrap `ActionButton`s seen on Next `.15` with no layout change from
`.14`: Flashcards Incorrect and Correct (icon and title), Word Association
Play Again and Done, Number Drill chips, Translation Go Back (see the pairs
above). Not checked on `.15`: Sign out on Settings, the Skills
buttons, an activity Check button.

Not verified:

- iPad and landscape (rotation failed), so the 500, 560, 640 and 1100 caps.
- The Translation intro card and stats card, the Cloze, Writing and Matching
  stats cards, the Quiz frame, the Minimal Pairs session row and Shadowing
  `LineLimit`: no pair in this set.
- `DisabledOpacity` on Conversation voice start, the plan card and the Scene
  gallery item: no capture of the disabled state.
- VoiceOver, 150% text, Light, other themes.

## Package `.16` pairs

Package `0.2.0-next.20261204.16` (runtime `c07ddf4`). New API:
`Surface.Title`, for a titled page that does not scroll. The Matching board
now uses the runtime p16 pattern: a titled flexible `Surface` page, a
flexible vertical board, one horizontal `Surface` for each row, and
flexible-height tiles and placeholders (`MinHeight` 44). The loading,
summary and empty states keep `Scroll`. The tile `DisabledOpacity` is now
0.5 (the old build dims every disabled tile). Old build: the old-bridge
reference (`001c7f55`), built with the local API URL and installed over the
same bundle ID with `xcrun simctl install`. Theme seoul-pop Dark, iPhone
402x874, the Squad test account (Jayne). Each pair image has the old build
on the left and Next on the right. Each row is progress — not accepted; parity is decided as in `../README.md`, "Parity decision rules".

The words are random on each load, so the words and the hidden (blank)
cells differ in every pair. Tile heights are measured from the cyan border
in the screenshots (outer edge to outer edge); the UI dump agrees for Next.

| Text size | Old build tile | Next tile | Old row pitch | Next row pitch |
| --- | --- | --- | --- | --- |
| Default (`large`) | 78.0 pt | 78.6 pt (dump 79) | 82.3 pt | 83.0 pt |
| `accessibility-large` | 75.0 pt | 76.3 pt (dump 76.7) | 79.3 pt | 80.6 pt |

The p15 numbers (old about 58 pt, Next about 32 pt) are replaced: on `.16`
the tiles fill the height in both builds.

| Pair | State | Differences | Status |
| --- | --- | --- | --- |
| [p16-matching-board-seoulpop-dark](p16-matching-board-seoulpop-dark-pair.png) | Board at the start, 0/8, hide native on | Next has a black band under the navigation bar (about 116 pt) and at the home indicator (about 35 pt); the old build is navy to the edges (runtime gap: the page fill does not go under the safe area). The Next status icons are smaller; the Next board starts at y 163.7, the old board at y 169.7. Tile height: see the table. | progress — not accepted |
| [p16-matching-selected-seoulpop-dark](p16-matching-selected-seoulpop-dark-pair.png) | One Korean tile selected, English tiles shown | Same selected fill (primary blue), same border colors (cyan for Korean, dim for English). The black bands on Next. The selected tile and the English tiles have the same size in both. | progress — not accepted |
| [p16-matching-matched-seoulpop-dark](p16-matching-matched-seoulpop-dark-pair.png) | One correct pair, 1/8, Misses 0 | Matched tiles dim in both (0.3 × disabled 0.5 on Next). The black bands on Next. Different words and positions (random). | progress — not accepted |
| [p16-matching-wrong-seoulpop-dark](p16-matching-wrong-seoulpop-dark-pair.png) | Wrong pair, during the feedback | Both builds dim the whole board while they check the pair, and show both tapped tiles with the selected fill. Next fades the second tile to the selected fill over about 0.9 s and keeps the feedback for about 1.6 s; the old-build video has about 2 frames a second, so its timing is not verified (0.9 s or less). The old capture shows 1/8 Misses 0 (counter not yet changed); Next shows 0/8 Misses 0. | progress — not accepted |
| [p16-matching-board-largetext-seoulpop-dark](p16-matching-board-largetext-seoulpop-dark-pair.png) | Board, content size `accessibility-large` | Both builds make the tile text, the status row and the title larger, and both truncate the title ("Vocabulary Match…"). The tiles get a little shorter in both (see the table). The black bands on Next. Same counts (1/8, Misses 1), different words and hidden cells. | progress — not accepted |
| [p16-matching-complete-seoulpop-dark](p16-matching-complete-seoulpop-dark-pair.png) | All pairs matched, Matched 8, Misses 1 | Same heading, line, card and Play Again (44 pt). The old-build stats card is taller (about 87 pt; Next about 79 pt): the old numbers and labels are farther apart. The Next Play Again is about 12 pt higher (center y about 318; old 330). The summary uses `Scroll`, so the black bands are not there. | progress — not accepted |

Interaction:

- Tap target: the tile only. A tap on a hidden (placeholder) cell does
  nothing in Next. Next tiles are 187 pt wide in both builds.
- Next accessibility frames: a tile that is alone in its row (the other cell
  is a hidden placeholder) reports the full row width (378 pt) in the UI
  dump. The visible tile and the tap target are 187 pt. Not compared with
  the old build.
- Next accessibility tree: after a Korean tile is selected, the shown
  English tiles were not in the UI dump or in `ui_find` until the next
  change. A coordinate tap works.
- Selection feedback: same fill and border in both.
- Animation: Next fades the fill of the second tapped tile (about 0.9 s).
  The old timing is not verified (low frame rate).

Not verified:

- iPad and landscape: the 1100 grid cap.
- The old-build animation timing.
- VoiceOver, Light, other themes.

## Package `.17` pairs

Package `0.2.0-next.20261204.17` (runtime `9927c4e`, SHA256
`076b4743a6329f0f4225fac171bb9f1c7651c7819deb6f3881848291c1a2f8d1`). No new
API. A titled `Surface` now draws its page fill under the safe areas
(`NextPageFillModifier`, `background(_:ignoresSafeAreaEdges: .all)`);
untitled cards do not change. Old build: the old-bridge reference
(`001c7f55`), installed over the same bundle ID with `xcrun simctl install`.
Theme seoul-pop Dark, iPhone 402x874, the Squad test account (Jayne). Each
pair image has the old build on the left and Next on the right. The words are
random on each load, so the words and the hidden cells differ in every pair.
Every row is **progress — not accepted**; parity is decided as in `../README.md`, "Parity decision rules".

Titled `Surface` pages in `Next/`: only `VocabularyMatchingComponent.cs:109`
(the Matching board). The other titled pages are `Scroll`, `Form` or `Page`,
and the iPad split columns do not use a titled `Surface`.

Edge colours (`xcrun simctl io` screenshot, 3x, pixel column x = 3; RGB and
the length of the black (0,0,0) run from the edge):

| Capture | Top edge | Bottom edge | Black at top | Black at bottom |
| --- | --- | --- | --- | --- |
| Old build board (`p17-matching-board-…-before`) | (4,7,14) | (6,9,19) | 0 pt | 0 pt |
| Next `.16` board (`p16-matching-board-…-after`) | (0,0,0) | (0,0,0) | 116 pt | 34 pt |
| Next `.17` board (`p17-matching-board-…-after`) | (4,7,14) | (6,9,19) | 0 pt | 0 pt |
| Old build summary | (4,7,14) | (6,9,19) | 0 pt | 0 pt |
| Next `.17` summary (`Scroll`) | (4,7,14) | (6,9,19) | 0 pt | 0 pt |
| Next `.17` Study dashboard (no titled `Surface`) | (11,13,25) | (6,9,19) | 0 pt | 0 pt |

| Pair | State | Differences | Status |
| --- | --- | --- | --- |
| [p17-matching-board-seoulpop-dark](p17-matching-board-seoulpop-dark-pair.png) | Board at the start, 0/8, hide native on | The black bands of `.16` are not there: Next is navy under the navigation bar and at the home indicator, the same RGB as the old build (see the table). The Next status icons are still smaller and the Next board starts about 6 pt higher. | progress — not accepted |
| [p17-matching-selected-seoulpop-dark](p17-matching-selected-seoulpop-dark-pair.png) | One Korean tile alone in its row selected, English tiles shown | Same selected fill and borders. No black bands. | progress — not accepted |
| [p17-matching-matched-seoulpop-dark](p17-matching-matched-seoulpop-dark-pair.png) | One correct pair, 1/8, Misses 0, after the feedback | Matched tiles dim in both; the English tiles hide again in both. | progress — not accepted |
| [p17-matching-wrong-feedback-seoulpop-dark](p17-matching-wrong-feedback-seoulpop-dark-pair.png) | Wrong pair, during the feedback | Both builds dim the board and show both tapped tiles with the selected fill; 1/8, Misses 0 in both (counter not yet changed). | progress — not accepted |
| [p17-matching-wrong-seoulpop-dark](p17-matching-wrong-seoulpop-dark-pair.png) | Wrong pair, after the feedback, 1/8, Misses 1 | The Korean tile is not selected, the English tiles hide again, the miss counter is 1 in both. | progress — not accepted |
| [p17-matching-complete-seoulpop-dark](p17-matching-complete-seoulpop-dark-pair.png) | All pairs matched, Matched 8, Misses 1 | Same as `.16`: the old stats card is taller and the old Play Again is lower. | progress — not accepted |

Interaction on `.17` (Next, phone): select a tile, a correct match, a wrong
match (Misses 1) and the complete state work. Same in the old build.

iPad (`1BC8CDDA-73E9-4939-8E7D-FFF809956DD1`, portrait, Next only, no new
reference capture):

- [p17-ipad-matching-board-next-portrait](p17-ipad-matching-board-next-portrait.png):
  the titled Matching page is navy to every edge (0 black pixels in 3 columns).
- [p17-ipad-library-empty-next-portrait](p17-ipad-library-empty-next-portrait.png):
  the Library split. The content and detail columns are still black from the
  top to about 204 pt and for 20 pt at the bottom. The `.16` capture
  (`ipad-library-empty-next-portrait.png`) has the same values. The
  reference is navy there. Not changed by `.17` (the split does not use a
  titled `Surface`), so not a `.17` regression; the gap stays open.

Regressions found on `.17`: none on the phone Matching page, the summary or
the Study dashboard. No `Exception` and no `NEXT_RENDER_ERROR` in the phone
and iPad logs.

### Matching accessibility

Status: open. Tool: the mobile-canvas `ui_dump`, `ui_find` and `ui_tap`
(identifier) tools on the phone simulator. `ui_tap` taps the centre of the
reported accessibility frame, which is also the default VoiceOver activation
point. Note: `ui_tap` and `ui_find` match an identifier as a substring
(`native.matching.tile.1` also finds `tile.15`); use a unique identifier.

(b) A tile alone in its row reports the full row width.

- Repro: open Study > Choose My Own > See All > Vocabulary Matching (hide
  native on). Find a row where one cell is a hidden English tile (for
  example `native.matching.grid.row0`). Run `ui_dump`, then
  `ui_tap identifier native.matching.tile.<N>` for the lone Korean tile.
- Next `.17` before the fix: the lone tiles report x 12, width 378 (the
  drawn tile is 187). The frame stays 378 after the English tiles appear.
  `ui_tap` on `tile.15` hit the English tile in the other column and counted
  a miss. Evidence:
  [p17-a11y-next-before-fix-board-dump.json](p17-a11y-next-before-fix-board-dump.json),
  [p17-a11y-next-before-fix-selected-dump.json](p17-a11y-next-before-fix-selected-dump.json),
  [p17-a11y-next-before-fix-uitap-tile15.png](p17-a11y-next-before-fix-uitap-tile15.png).
- Old build: every tile reports width 187, also a lone tile. `ui_tap` on the
  lone `tile.15` selected the correct tile. Evidence:
  [p17-a11y-old-board-dump.json](p17-a11y-old-board-dump.json),
  [p17-a11y-old-selected-dump.json](p17-a11y-old-selected-dump.json).
- Cause in the app port: the Next placeholder set
  `AccessibilityHidden = true`; the source placeholder is an empty
  `VStack` without it. A different placeholder key alone did not change the
  frame; removing `AccessibilityHidden` alone did.
- Next after the fix (`VocabularyMatchingComponent.Placeholder` without
  `AccessibilityHidden`): every tile reports width 187, the placeholders are
  not in the tree, and `ui_tap` on a lone tile selected that tile.
  Evidence:
  [p17-a11y-next-after-fix-board-dump.json](p17-a11y-next-after-fix-board-dump.json),
  [p17-a11y-next-after-fix-selected-dump.json](p17-a11y-next-after-fix-selected-dump.json),
  [p17-a11y-next-after-fix-uitap-tile8.png](p17-a11y-next-after-fix-uitap-tile8.png).
- Runtime note (probable runtime issue, for the runtime session): a
  horizontal `Surface` row with a flexible `Button` and a flexible empty
  `Surface` with `AccessibilityHidden = true` gives the `Button` an
  accessibility frame of the full row width, and the frame does not update
  when the hidden cell is later replaced by a `Button`.

(a) English tiles not in the tree after a Korean tile is selected.

- Repro: the same board; `ui_tap` a Korean tile, then `ui_dump` at once,
  after 1 s and after 4 s.
- Next `.17`: all 16 tiles are in the dump at once, after 1 s and after
  4 s (before the fix), and in the after-fix dump, with the English labels.
  Not reproduced on `.17`.
- Old build: all 16 tiles are in the dump after the selection.
- Classification: not reproduced on `.17`; same as the old build in the
  captured states. Open until a VoiceOver check.

VoiceOver: not verified. The simulator has no VoiceOver key
(`com.apple.Accessibility VoiceOverTouchEnabled` does not exist), so no
setting was written. `ui_tap` at the frame centre is the proxy. Neither
build reports `selected` in the dump (`AccessibilitySelected` is set in
both).

## Package `.18` pairs

Package `0.2.0-next.20261204.18` (runtime `1de55ef`, "Next: untitled square
Surface fill goes under the safe area (.18)", SHA256
`638e78fb190fbbe11c2a463bb99b50ee045fe9b256d4d4d164fe987ce283a62c`, hash
checked before use). No new API. The runtime adds `NextBoxShape.isSquare`
and an `edgeFill` parameter on `NextBoxModifier`. `NXTSurfaceView` calls
`.nextBox(model, edgeFill: model.title.isEmpty)`, and the fill gets
`.ignoresSafeArea(edges: edgeFill && shape.isSquare ? .all : [])`. Thus
only an **untitled** `Surface` with a fill and **no corner radius** changes.
Titled `Surface` pages (`.17` page fill) and rounded cards do not change.

Old build: the old-bridge reference (`001c7f55`), Debug,
iossimulator-arm64, installed over the same bundle ID with
`xcrun simctl install`. `.17` build: the app built from `92a92a53`. Theme
seoul-pop Dark, English, the Squad test account (Jayne). Phone
`B6FA1D06-2D62-4B69-ACA7-56C4DE01145D` (402x874), iPad
`1BC8CDDA-73E9-4939-8E7D-FFF809956DD1` (834x1210, portrait). Every row is
**progress — not accepted**; parity is decided as in `../README.md`, "Parity decision rules".

Untitled square filled `Surface`s in `Next/` (the `.18` scope):
`ConversationComponent.cs:457` (footer), `DiaryComponent.cs:563` (bar),
`NextActivityParts.cs:224` (`DockedBar`), `NextAppComponent.cs:639`
(`ColumnPlaceholder`, the iPad Library placeholders),
`NextAppComponent.cs:788` (the Settings detail placeholder),
`NumberDrillComponent.cs:588` (session footer, Card fill),
`SamComponent.cs:1129` (composer), `SceneComponent.cs:505` (input bar),
`ShadowingComponent.cs:244` (footer). The stats cards, the Dashboard cards
and the Flashcard card have a corner radius, so `.18` does not change them.

### iPad split edges

Pixel columns x = 60, 300 and 650 pt (sidebar, content, detail). Values:
black (0,0,0) run from the top / from the bottom, and the bottom RGB. The
96 pt at the top is the floating tab bar area; it is black in all three
builds.

| State | Old build | Next `.17` | Next `.18` |
| --- | --- | --- | --- |
| Library, nothing selected | all columns 96 / 0 pt, bottom (6,9,19) | sidebar 96 / 0; content and detail **204 / 20 pt**, bottom (0,0,0) | all columns 96 / 0 pt, bottom (6,9,19) |
| Library > Resources | all columns 96 / 0 pt | detail placeholder **204 / 20 pt** | all columns 96 / 0 pt |
| Library > resource selected | 96 / 0 pt (tab bar stays) | 32 / 0 pt (Next hides the tab bar) | 32 / 0 pt |
| Settings | 96 / 0 pt; detail bottom (18,27,51) | 96 / 0 pt; detail bottom (18,27,51) | 96 / 0 pt; detail bottom (18,27,51) |

| Pair | State | Differences | Status |
| --- | --- | --- | --- |
| [p18-ipad-library-empty-seoulpop-dark](p18-ipad-library-empty-seoulpop-dark-trio.png) | Library, nothing selected (old, `.17`, `.18`) | The `.17` black bands in the content and detail columns are not there in `.18`; the edges are the same RGB as the old build. Next Quick add labels break in a word ("Resour ce", "Conten t", "YouTub e"); the old labels do not. The old sidebar is wider and the old placeholder text wraps in a narrower content column. | progress — not accepted |
| [p18-ipad-library-resources-seoulpop-dark](p18-ipad-library-resources-seoulpop-dark-trio.png) | Library > Resources, no resource selected | `.18` detail placeholder is navy to the edges. The old resource rows are rounded cards; the Next rows are square. | progress — not accepted |
| [p18-ipad-library-selected-seoulpop-dark](p18-ipad-library-selected-seoulpop-dark-trio.png) | Library > Resources > "Slice 3 Test Passage" | No change from `.17` to `.18`. The old build keeps the tab bar and shows the title inline with an expand button; Next hides the tab bar. The detail scroll offset differs by about 29 pt between runs (timing). | progress — not accepted |
| [p18-ipad-settings-seoulpop-dark](p18-ipad-settings-seoulpop-dark-trio.png) | Settings split | `.17` and `.18` are the same (only the clock differs). Against the old build: the old sidebar rows are a little taller and the old Sam row truncates ("Sam, your learning coa…", also in the iPad regular width section); the old Save text is white and the Next Save text is accent blue; the old "Change Password" row is accent blue and the Next row is dimmed. | progress — not accepted |
| [p18-ipad-numberdrill-session-seoulpop-dark](p18-ipad-numberdrill-session-seoulpop-dark-pair.png) | Number Drill session, 1 / 10, keyboard closed (`.17`, `.18`) | `.17`: the Card footer stops 20 pt above the bottom edge, navy (6,9,19) below it. `.18`: the Card fill (18,27,51) goes to the bottom edge (69.5 pt run). The footer content does not move. | progress — not accepted |

### Phone regression pairs

Each pair: Next `.17` on the left, Next `.18` on the right, the same state.
The pixel diff uses a threshold of 24 per channel; a diff box of
(189..303, 77..117) px is the clock only.

| Pair | State | Differences | Status |
| --- | --- | --- | --- |
| [p18-phone-numberdrill-session-seoulpop-dark](p18-phone-numberdrill-session-seoulpop-dark-trio.png) | Number Drill session, 1 / 10 (old, `.17`, `.18`) | `.17`: a 34 pt navy (6,9,19) strip below the Card footer. `.18`: the Card fill goes to the bottom edge (83 pt run); the diff is only y 2320–2422 px. The old build also fills to the bottom (88.3 pt run). The old footer is about 5 pt taller, and the old body spacing is a little larger. | progress — not accepted |
| [p18-phone-numberdrill-seoulpop-dark](p18-phone-numberdrill-seoulpop-dark-pair.png) | Number Drill setup | Clock only. | progress — not accepted |
| [p18-phone-dashboard-seoulpop-dark](p18-phone-dashboard-seoulpop-dark-pair.png) | Today's Plan, insight expanded | Clock only (rounded cards, out of `.18` scope). | progress — not accepted |
| [p18-phone-flashcard-seoulpop-dark](p18-phone-flashcard-seoulpop-dark-pair.png) | Preview plan vocabulary, card 1 / 15 | Clock only (rounded card). | progress — not accepted |
| [p18-phone-diary-editor-seoulpop-dark](p18-phone-diary-editor-seoulpop-dark-pair.png) | Diary, today's entry, prompt expanded | Clock only. The bottom bar uses the page fill, so `.18` gives no visible change. The Diary list is also the same except the clock. | progress — not accepted |
| [p18-phone-conversation-seoulpop-dark](p18-phone-conversation-seoulpop-dark-pair.png) | Conversation, first AI turn | Only the generated greeting text differs. The footer is the same: page fill (6,9,19) at the bottom, input field (18,27,51). | progress — not accepted |
| [p18-phone-matching-seoulpop-dark](p18-phone-matching-seoulpop-dark-pair.png) | Matching board (titled `Surface`, the `.17` page fill) | The random words differ. The header, the counters and the edges (0 / 0 pt black, bottom (6,9,19)) are the same: no `.18` regression of the `.17` titled fill. | progress — not accepted |

Logs (both simulators, after the captures): 0 `NEXT_RENDER_ERROR`. The phone
log has HTTP sync timeouts (`The sync server did not respond within 10
seconds`) at 08:02–08:03 during app relaunches; the API health check returns
200 after them. No other `Exception`.

Still different, or not verified:

- The Choose My Own view on Next has no Vocabulary stats section and no
  "Numbers — Mastery" section; the old build has both (known gap, out of
  scope; not caused by `.18`).
- The Next Library sidebar and Quick add labels (see the iPad pairs), the
  square resource rows, the hidden tab bar on selection, and the Settings
  row heights, Save colour and Change Password colour.
- The old Number Drill footer is about 5 pt taller.
- Not captured on `.18`: Sam composer, Scene input bar, Shadowing footer and
  `DockedBar` pages. Landscape, Light, other themes and VoiceOver.

## Package `.19` pairs

Package `0.2.0-next.20261204.19` (runtime `985d41b`) adds
`SplitView.ContentMinWidth`/`ContentIdealWidth`/`ContentMaxWidth`,
`SplitView.HorizontalSizeClassChanged`, `ToolbarItem.HiddenInCompactWidth` (and
`HiddenInCompactWidth` on other views), and `TabBarHiddenOnlyInCompactWidth`
on `Page`/`Form`. The app uses them for the Library content column widths
(source `App/SceneNavigation.cs:295-297`), the detail-column Full Screen
button (`App/SceneNavigation.cs:125,140-170,178-195,259-268`), the
regular/compact rule (`NextSplitLayout.IsRegular`) and the resource form tab
bar (`App/ApplicationScene.cs:731-753`).

Old build: the old-bridge reference (`001c7f55`), Debug, iossimulator-arm64,
API `http://localhost:50689`, installed over the same bundle ID with
`xcrun simctl install`. Next build: `cdb0fcc7` on `.19`. Theme Seoul Pop Dark,
English, the Squad test account (Jayne). Content size: large on both
simulators. Orientation: portrait only. Landscape was not captured: the
simulator reports no rotate capability and Simulator.app is not installed, so
no orientation change was possible. A compact-width iPad window (Split View or
Slide Over) was also not possible for the same reason. iPad
`1BC8CDDA-73E9-4939-8E7D-FFF809956DD1` (834x1210 pt), phone
`B6FA1D06-2D62-4B69-ACA7-56C4DE01145D` (402x874 pt). Widths are measured from
the screenshot pixels (the vertical divider, pt = px / 2 on iPad). The `.18`
width is measured from the `p18-ipad-library-*-trio.png` images. Every row is
**progress — not accepted**; parity is decided as in `../README.md`, "Parity decision rules".

Content column right edge (pt, portrait):

| State | Released | `.18` | `.19` |
|---|---|---|---|
| Library, nothing open (sidebar + content) | 432.5 | about 463 | 432.5 |
| Library > Resources (content beside the hidden sidebar) | 380 | about 340 | 380 |
| Library > Resources > resource selected | 380 (detail 454) | about 340 | 380 (detail 454) |
| Settings split (detail starts) | about 340 | not measured | about 340 |

| Pair | State (anchor) | Observed differences | Status |
|---|---|---|---|
| [p19-ipad-library-empty](p19-ipad-library-empty-seoulpop-dark-pair.png) | iPad, Library, nothing open; anchor top of the sidebar | Content edge at 432.5 pt in both. The Next sidebar rows do not truncate ("Vocabulary", "Minimal Pairs"); the old rows truncate ("Vocabu…", "Minimal P…"). The Next "Quick add" header is gray; the old header is bold white. | progress — not accepted |
| [p19-ipad-library-resources](p19-ipad-library-resources-seoulpop-dark-pair.png) | iPad, Library > Resources, no item; anchor top of the list | Content column 380 pt in both. The old rows are rounded cards; the Next rows are a plain list with a full-width background. | progress — not accepted |
| [p19-ipad-library-selected](p19-ipad-library-selected-seoulpop-dark-pair.png) | iPad, Library > Resources > "Slice 3 Test Passage"; anchor top of the form | Content 380 pt and detail 454 pt in both. The tab bar stays visible in both (`TabBarHiddenOnlyInCompactWidth`). The Full Screen button (expand arrows) is in the detail toolbar in both. Next tints "Save" blue; the old "Save" is white. The Next Media URL placeholder is lighter. | progress — not accepted |
| [p19-ipad-library-fullscreen](p19-ipad-library-fullscreen-seoulpop-dark-pair.png) | Same, after a tap on Full Screen | Detail only in both, with the sidebar toggle at the left and the exit symbol (arrows in). The tab bar stays. | progress — not accepted |
| [p19-ipad-library-exit-fullscreen](p19-ipad-library-exit-fullscreen-seoulpop-dark-pair.png) | Same, after a second tap (exit) | Two columns again, divider at 380 pt in both, expand symbol back. The Next image is from the same Next session (9:22 AM); the state is the same. | progress — not accepted |
| [p19-ipad-settings](p19-ipad-settings-seoulpop-dark-pair.png) | iPad, Settings tab, first visit; anchor top | Both open on Profile with the Jayne Test row checked. Detail starts at about 340 pt in both. The old sidebar truncates "Sam, your learning coa…"; Next does not. The Next "Save" is blue and the disabled "Change Password" row is dimmer. | progress — not accepted |
| [p19-phone-resource-detail](p19-phone-resource-detail-seoulpop-dark-pair.png) | Phone, Library > Resources > "Slice 3 Test Passage" (compact push); anchor top of the form | The tab bar is hidden in both. No Full Screen button in both (`HiddenInCompactWidth`; the phone is not in a split). Next tints "Save" blue; the Next Media URL placeholder is lighter. Nothing was edited or saved. | progress — not accepted |

Logs: no `Exception` and no `NEXT_RENDER_ERROR` from the Next build on either
simulator during these captures.

## Package `.20` pairs

Status: **progress — not accepted**. Every row below is progress only; parity is decided as in `../README.md`, "Parity decision rules".

Package `Microsoft.SwiftUI.Next 0.2.0-next.20261204.20` (SHA256
`b4f24d23d9ff466451204c7d5b7d19d69fbedd572a8b90a8a23d48f3ee6427e9`, matched
before and after the copy; runtime commit `ab2c1dea`). Commits: `0090e904`
(package), `5474bdc7` (split rule), `9c3b15e8` (Library sidebar).

`.20` API, as found in the runtime source (the nupkg has no XML docs):
`SplitView.TabBarHiddenOnlyInCompactWidth`. `NXTSplitViewView.column(i)` sets
the environment value `nextSplitColumnKeepsTabBar` on each column root. A page
computes `hidesTabBar = tabBarHidden && (!(onlyCompact || inSplitColumn) || compact)`.
So a column root with `TabBarHidden` keeps the tab bar in regular width and
hides it in compact width. The runtime commit says "including pushed pages",
but a page pushed on the detail stack does not get the value: it hides the tab
bar in every width. This is the same as the old shim, which sets
`msuInSplitColumn` only on the columns (`SplitView.swift:91-108`,
`SwiftUINode.swift:2611-2623`). Runtime UI test:
`test3SplitViewKeepsTabBarInRegularWidth`.

Decision: the Library split (`Next/NextAppComponent.cs`, about line 586) and the
Settings split (about line 884) set `TabBarHiddenOnlyInCompactWidth = true`.
The per-page `TabBarHiddenOnlyInCompactWidth` flags on the word, Skills, Minimal
pairs and Resource form pages are removed; these pages set only `TabBarHidden`.
`NextSplitLayout.WordPageHidesTabBarOnlyInCompactWidth` and its test are removed
(the split rule makes the decision). `NextSplitLayout.ResourceFormHidesTabBar`
and its tests stay: a read smart resource keeps the tab bar in every width.

| Page | Library split (iPad, regular) | Study stack | Phone (compact) | Source | Change |
| --- | --- | --- | --- | --- | --- |
| Vocabulary word from the Library list | shown, both ([pair](p20tb-ipad-vocabword-seoulpop-dark-pair.png)) | not opened from Study | hidden, both ([pair](p20tb-phone-vocabword-seoulpop-dark-pair.png)) | `ApplicationScene.Vocabulary.cs:231` | Per-page flag removed; split rule |
| Vocabulary word from Import, Duplicates or Lookups (detail-stack push) | hidden in every width (not captured) | — | hidden | `ApplicationScene.Import.cs:106` | Per-page helper removed; the word from Duplicates now hides it in regular width too, as in the source |
| Skill add and edit | shown, both ([pair](p20tb-ipad-skill-seoulpop-dark-pair.png)) | not opened from Study | hidden, both ([pair](p20tb-phone-skill-seoulpop-dark-pair.png)) | `ApplicationScene.cs:437` | Per-page flag removed; split rule |
| Create Minimal Pair | shown, both ([pair](p20tb-ipad-pair-seoulpop-dark-pair.png)) | hidden, both ([pair](p20tb-ipad-studypaircreate-seoulpop-dark-pair.png)) | hidden, both ([pair](p20tb-phone-pair-seoulpop-dark-pair.png)) | `ApplicationController.Library.cs:430` | Per-page flag removed; `TabBarHidden = IsStudyPairsOpen` on the list |
| Minimal Pairs list | content column, shown | hidden, both ([pair](p20tb-ipad-studypairs-seoulpop-dark-pair.png)) | hidden | `ApplicationScene.cs` (Study push, `WithTabBarHidden`) | Unchanged |
| Import Content | shown (`.19` pair) | — | shown | `ApplicationScene.Import.cs:62-63` | Unchanged |
| YouTube Channel (Add Channel) | hidden, both ([pair](p20tb-ipad-ytchannel-seoulpop-dark-pair.png)) | — | hidden | `ApplicationScene.YouTube.cs:102` | Unchanged |
| Resource form | shown (detail root) | shown in regular width, hidden in compact width, both ([pairs](#study-insight-resource-pairs)) | hidden | `ApplicationScene.cs:731-753`, `ApplicationController.cs:139` | Per-page flag removed; `ResourceFormHidesTabBar` takes `fromStudy` |
| Settings pages | shown | — | hidden | `SettingsView.cs` (split) | Split rule added |

Resource form opened from Study: the source opens it from the Study insight
buttons (`ApplicationController.cs:1044-1073`) in the Library tab, and
`IsResourceFormFromStudy` hides the tab bar (`ApplicationScene.cs:748`). The
released iPad capture shows the top tab bar in regular width, so the hide
applies only in compact width on the released build too. Next ports this rule;
see "Study Insight resource pairs".

Library sidebar (commit `9c3b15e8`):

- Truncation: the source rows are an `HStack` with spacing 12 and a title with
  `.WithLineLimit(1).WithFlexibleWidth()` and no `Spacer`
  (`App/ApplicationScene.Library.cs:206-245`, line 240; `Features/Settings/SettingsView.cs:146-161`).
  The flexible title takes the free space and truncates in the narrow sidebar.
  Next `NavRow` now uses a horizontal `Surface` with spacing 12 and a flexible,
  one-line title. The Next `HStack` has no `Spacing` property
  (`Elements.g.cs:2679`): runtime gap.
- Quick add header: the old shim renders a `Section` header as a plain system
  `Text`, bold, primary color (`SwiftUINode.swift:2591-2598`). The Next
  `NXTSectionView` defaults the header color to `.secondary`
  (`Views.g.swift:1597-1599`): runtime gap. The app sets
  `HeaderColorLight`/`HeaderColorDark` to `NextRoles.Text`.

Capture: iPad `1BC8CDDA-73E9-4939-8E7D-FFF809956DD1`, phone
`B6FA1D06-2D62-4B69-ACA7-56C4DE01145D`, content size `large` on both, portrait,
Seoul Pop Dark, English, Jayne. The old build is the old-bridge reference
(`001c7f55`), installed over the same bundle ID; Next was installed again after.
The `p20tb-ipad-empty` pair uses the `p19` old capture.

| Pair | Observed differences | Status |
| --- | --- | --- |
| [p20tb-ipad-vocabword](p20tb-ipad-vocabword-seoulpop-dark-pair.png) | Same word (남자). The tab bar shows in both. | progress — not accepted |
| [p20tb-ipad-skill](p20tb-ipad-skill-seoulpop-dark-pair.png) | The tab bar shows in both. The Next list rows have a filled background; the old rows do not. | progress — not accepted |
| [p20tb-ipad-pair](p20tb-ipad-pair-seoulpop-dark-pair.png) | The tab bar shows in both. The Next content header is higher (y 78 against 115 in the 700-px image). Next Create is disabled (gray). | progress — not accepted |
| [p20tb-ipad-ytchannel](p20tb-ipad-ytchannel-seoulpop-dark-pair.png) | The tab bar is hidden in both (detail-stack push). | progress — not accepted |
| [p20tb-ipad-studypairs](p20tb-ipad-studypairs-seoulpop-dark-pair.png) | The tab bar is hidden in both. The old empty state has more top and side inset; Next shows separators. | progress — not accepted |
| [p20tb-ipad-studypaircreate](p20tb-ipad-studypaircreate-seoulpop-dark-pair.png) | The tab bar is hidden in both. Next Create is disabled (gray). | progress — not accepted |
| [p20tb-ipad-empty](p20tb-ipad-empty-seoulpop-dark-pair.png) | The rows truncate in both ("Vocabu…" against "Vocabul…", "Minimal P…" in both). Quick add is bold white in both. The old glyphs are about 30% larger and the old rows are about 3 px taller. | progress — not accepted |
| [p20tb-phone-vocabword](p20tb-phone-vocabword-seoulpop-dark-pair.png) | Same word (남자). The tab bar is hidden in both. Next shows "Play audio" with a label. | progress — not accepted |
| [p20tb-phone-skill](p20tb-phone-skill-seoulpop-dark-pair.png) | The tab bar is hidden in both. | progress — not accepted |
| [p20tb-phone-pair](p20tb-phone-pair-seoulpop-dark-pair.png) | The tab bar is hidden in both. Next Create is disabled. | progress — not accepted |

Other observations:

- After Study > Library on the iPad, the old build slides the sidebar about
  55 px off the left edge with three columns visible. Next shows a similar
  slide during the tab change; it settles in about 4 s. After Study > Library,
  the Next content header sits higher (about 106 px).
- The Next Quick add "Create Pair" did not respond while a Skill detail was open.
- The Settings sidebar on `.20` renders with the tab bar shown; the Next row
  titles do not line up exactly (the icons have no fixed width).
- Not reached: a read smart resource (Jayne has none), the import word page.
- Logs: no `Exception` and no `NEXT_RENDER_ERROR` on either simulator.

## Slice 4 pairs (Scene, Video Watching)

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.9`
(`Next/SceneComponent.cs`, `Next/VideoWatchingComponent.cs`). Before images are
from the old-bridge reference build (`slice1-reference`, `001c7f55`), installed
over the same app on the same simulator. Test data: one throwaway resource
("Slice 4 Test Video", Big Buck Bunny YouTube URL, short Korean transcript) and
two plan rows, inserted after a backup and deleted at the end. Every pair is
**progress — not accepted**.

| Pair | Next API used | Observed differences | Status |
|---|---|---|---|
| [scene-selected-seoulpop-dark](scene-selected-seoulpop-dark-pair.png) | `ByteImage` (same `byte[]` between renders), `BottomInset` input bar, `NextStyle.InputBox`, custom-availability buttons | The SF Symbol glyphs in New scene and Grade are smaller than the source (source sizes the glyph beside the title). The Results heading and the hint are 1-2 pt higher. | progress — not accepted |
| [scene-selected-seoulpop-light](scene-selected-seoulpop-light-pair.png) | as above | As dark. | progress — not accepted |
| [scene-gallery-seoulpop-dark](scene-gallery-seoulpop-dark-pair.png) | `Sheet`, `PhotosPicker`, gallery grid of `ByteImage` tiles | Next sheet shows a drag indicator; the source does not. Header glyphs (select, close) are smaller and closer together. "Choose Photo" is a system capsule on Next; the source is the FilledSecondary button with the theme radius. The URL row is 8 pt higher on Next. `.10`: see p10-scene-gallery-seoulpop-dark (no drag indicator, rounded Choose Photo). | progress — not accepted |
| [scene-grading-seoulpop-dark](scene-grading-seoulpop-dark-pair.png) | Grade replaced by an outlined `Surface` with `Progress`; `TextField.Focused = false` closes the keyboard | The row height is the same, but the spinner is above the center: `Progress` with no title still renders an empty label line (runtime `Views.g.swift:1802`, `ProgressView(model.title)`). The New scene glyph is smaller. `.10`: see p10-scene-grading-seoulpop-dark (spinner centered). | progress — not accepted |
| [scene-result-seoulpop-dark](scene-result-seoulpop-dark-pair.png) | result card, `More` toggle | **Different states.** Before: the reference build got HTTP 500 from the local grade endpoint and shows the source error banner ("Could not grade your description. Please try again."). After: Next got a real AI grade (95%) and shows the result card. The two result layouts are not compared. | progress — not accepted |
| scene-typing (`scene-typing-seoulpop-dark-after.png`, after only) | `BottomInset`, keyboard avoidance | No before image. On the reference build the input bar was seen to rise above the keyboard; Next does the same. | progress — not accepted |
| scene-empty (`scene-empty-seoulpop-dark-after.png`, after only) | empty gallery and empty image state | No before image. | progress — not accepted |
| [video-loaded-seoulpop-dark](video-loaded-seoulpop-dark-pair.png) | `WebView` (`Html` + `BaseUrl`, `Referer`, `AllowedHosts`, `InlineMedia`, `Height`), Open in YouTube | The source embed was still black at capture time (no thumbnail yet); Next shows the YouTube thumbnail and controls. Embed height and the title row are the same within 1-2 pt. | progress — not accepted |
| [video-transcript-seoulpop-dark](video-transcript-seoulpop-dark-pair.png) | transcript card, Show/Hide toggle with `MinHeight` 44 | Transcript text wraps at about 75% of the card width on both builds. Next header was 44 pt after the fix; small differences remain in the Hide glyph size. | progress — not accepted |

Behavior seen during the slice 4 journeys:

- Push and pop use the system transition on both builds.
- The gallery opens as a system sheet on both builds; Next adds the drag indicator.
  On `.10` Next has no drag indicator (`DragIndicator = "hidden"`); see p10-scene-gallery-seoulpop-dark.
- PhotosPicker: the iOS 26 grid runs out of process. A pick added the photo to
  the gallery through the real `SceneImageService`. Cancel was not checked.
- Grade: the keyboard closes on Next when Grade is tapped. A tap outside the
  field and a scroll do not close the keyboard on Next (not compared on the source).
- Return in the field grades on the source (`OnSubmit`); on Next Return does
  nothing, because `TextField` has no submit callback (runtime gap). API adopted
  in `.10`; pairs p10-scene-return-transition-seoulpop-dark and
  p10-scene-return-result-seoulpop-dark show the change (progress — not accepted).
- The field clears after a grade on both builds (presenter behavior).
- Results are in memory only on both builds.
- Video: the source has no transcript seek, so `Script`/`ScriptRequest` is not
  used. Inline play started on the simulator and the frame advanced once;
  sustained playback is not verified (simulator limit, device check needed).
- After Back from Scene or Video, the Next tab bar is hidden (pre-existing; also
  after Reading). Relaunch restores it. On `.10` this does not occur (see
  "Package `.10` pairs").
- Not compared: VoiceOver, Korean (Hangul) typing, 150% text, Sketchy theme,
  the Scene error banner on Next, the gallery select-mode and Delete pair.

## Slice 5 pairs (Library resources, Import Content)

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.9`
(`Next/ResourcesListComponent.cs`, `Next/ResourceFormComponent.cs`,
`Next/ImportContentComponent.cs`, `Next/NextResourcesBrowser.cs`,
`Next/NextApplicationController.Resources.cs`, `Next/NextApplicationController.Import.cs`).
Before images are from the old-bridge reference build (`slice1-reference`,
`001c7f55`), installed over the same app on the same simulator (iPhone, 402x874).
The browser uses the shared `NativeResourcePresenter` and the same resource,
vocabulary and import services as `Features/LearningResources/LearningResourcesCoordinator.cs`
and `Features/Import/ImportContentView.cs`.
Test data: throwaway resources ("Slice 5 Test Resource", "Slice 5 Import Test",
"Slice 5 Count Test") and their imported words, all deleted at the end. A
relaunch showed Resources 2 and Vocabulary 100, the same as before the tests.
Every pair is **progress — not accepted**.

| Pair | Next API used | Observed differences | Status |
|---|---|---|---|
| [library-home-seoulpop-dark](library-home-seoulpop-dark-pair.png) | grouped rows with count values, Quick add `VGrid` | Shot before the slice 5 leftovers: Next Quick add had 3 tiles; see library-quickadd-seoulpop-dark for 5 tiles. Row heights and tile padding differ by a few points. | progress — not accepted |
| [resources-list-seoulpop-dark](resources-list-seoulpop-dark-pair.png) | `Page` with `NavigationSubtitle`, `SearchEnabled`, toolbar `Menu` (filter), `SwipeActions` (Delete) | The source is a plain list; Next draws the rows in one grouped inset card (no plain list style on `Form`/`List`). The filter is a toolbar `Menu` on Next; the source opens a filter panel. The title truncates on Next when a filter is active. `.10`: see p10-resources-list-seoulpop-dark (plain list). | progress — not accepted |
| [resources-list-seoulpop-light](resources-list-seoulpop-light-pair.png) | as above | As dark. | progress — not accepted |
| [resources-filter-seoulpop-dark](resources-filter-seoulpop-dark-pair.png) | toolbar `Menu` with Picker sections | Source: filter panel/sheet with type and language selectors. Next: a system menu. The selected values and the filter behavior (presenter) are the same. | progress — not accepted |
| [resource-detail-seoulpop-dark](resource-detail-seoulpop-dark-pair.png) | `Form`, `TextField`, `TextEditor`, `Picker` with `SystemFont`, inline title | Field values are leading on Next; the source draws them trailing (no `TextField` alignment). Grouped section spacing differs. The Save tint is the system tint. `.10`: see p10-resource-detail-seoulpop-dark (trailing values). | progress — not accepted |
| [resource-detail-seoulpop-light](resource-detail-seoulpop-light-pair.png) | as above | As dark. | progress — not accepted |
| [resource-add-seoulpop-dark](resource-add-seoulpop-dark-pair.png) | new-resource form | Shot taken on `.9`, before the file row. `.11` adds the file row and the `FileImporter`; see "Package `.11` pairs". | progress — not accepted |
| [resource-add-error-seoulpop-dark](resource-add-error-seoulpop-dark-pair.png) | validation notice section | The same presenter message. The notice section is a grouped card on Next. | progress — not accepted |
| [resources-saved-seoulpop-dark](resources-saved-seoulpop-dark-pair.png) | status rows in the list | Next shows "Sync: Pending" and the feedback line as grouped rows above the list; the source shows them in the plain list header. | progress — not accepted |
| [resource-delete-seoulpop-dark](resource-delete-seoulpop-dark-pair.png) | `ConfirmationDialog` (Delete tinted with `DangerButtonFill`) | On iPhone both builds show a popover from the trash button. After Delete, Next shows the change 4-6 s later (the presenter delete and sync); during that time the form stays visible. | progress — not accepted |
| [import-content-seoulpop-dark](import-content-seoulpop-dark-pair.png) | `Form`, `TextEditor`, `Picker`, `Progress` | Step layout is close; grouped spacing differs. The released Import Content screen has no file row (`Features/Import/ImportContentView.cs`); the source file chooser is on the resource form only. | progress — not accepted |
| resources-empty (`resources-empty-seoulpop-dark-after.png`, after only) | empty state with a filter that matches nothing | No before image. | progress — not accepted |
| resources-search (`resources-search-seoulpop-dark-after.png`, after only) | `SearchText`, `SearchChanged` | No before image. The search field moves to the top after a pull-down on Next. | progress — not accepted |
| resource-edit (`resource-edit-seoulpop-dark-after.png`, after only) | edit form with typed changes | No before image. | progress — not accepted |
| import-preview (`import-preview-seoulpop-dark-after.png`, after only) | preview rows | No before image. After Preview, the Content Type and Delimiter pickers show as disabled on Next. | progress — not accepted |
| import-result (`import-result-seoulpop-dark-after.png`, after only) | Import Complete section | No before image. | progress — not accepted |
| resources-deleted (`resources-deleted-seoulpop-dark-after.png`, after only) | list after a delete | No before image. | progress — not accepted |
| [youtube-import-seoulpop-dark](youtube-import-seoulpop-dark-pair.png) | `Page`, segmented `Picker`, empty state | See "Slice 5 leftovers" below. | progress — not accepted |

Behavior seen during the slice 5 journeys:

- Push and pop use the system transition. During a push on Next both pages show
  side by side for a short time.
- After Back to the Library home, the Next tab bar can stay hidden
  (pre-existing). A relaunch restores it. On `.10` this does not occur.
- Search: the field shows at the top after a pull-down on Next.
- Keyboard: Return in the quick-add words field does nothing on Next; the
  source adds the words (`Features/LearningResources/LearningResourcesCoordinator.cs:381,399`,
  `OnSubmit(SubmitAddWords)`; still open on `.10`, which has no search submit
  callback). Scroll did not close the keyboard on Next `.9`/`.10` (the
  source uses `ScrollDismissesKeyboard.Interactively`,
  `Features/LearningResources/LearningResourceView.cs:228`); `.11` adds it.
- Edit: a changed title and Save persisted after a relaunch.
- Import: a pasted word list, Preview and Import created a resource and its
  words (Import Complete, Created N). The Library counts update after Back
  (the stale count was fixed in `NextApplicationController.Import.cs`).
  A transient overlap frame shows during the import.
- Delete: a resource delete keeps its words; they show as "Orphaned" in
  Vocabulary (`LearningResourceRepository.cs:766-772`, same on both builds).
- Error, loading and empty: the empty state and the add validation error are
  captured; `LibraryErrorText` is not shown on Next; the loading row shows
  "Loading..." on Next.
- Not compared: VoiceOver, Hangul typing, 150% text, Sketchy theme, the
  conflict flow (two devices needed), the iPad split view
  (`App/ApplicationScene.Library.cs:59-76`, not ported),
  Study This leading swipe. YouTube import and `OpenImportedWord`: see
  "Slice 5 leftovers".

## Slice 5 leftovers (YouTube Import, YouTube Channel, conflict alert, OpenImportedWord)

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.11`
(`Next/YouTubeImportComponent.cs`, `Next/YouTubeChannelComponent.cs`,
`Next/NextApplicationController.YouTube.cs`, `Next/ResourceFormComponent.cs`,
`Next/NextApplicationController.Import.cs`). The controller uses the same shared
`YouTubeImportService`, channel and transcript services as
`Features/Import/YouTubeImportView.cs` and `Features/Import/YouTubeChannelView.cs`.
Before images are from the old-bridge reference build (`slice1-reference`,
`001c7f55`) on the same simulator (iPhone, 402x874). Each pair image has the
source on the left and Next on the right.
Test data: the channel `@My_easykorean` and the resource "Me at the zoo", both
deleted at the end. After a relaunch, Resources showed 2 (as before) and My
Channels showed "No channels monitored yet".
Every pair is **progress — not accepted**.

| Pair | Next API used | Observed differences | Status |
|---|---|---|---|
| [library-quickadd-seoulpop-dark](library-quickadd-seoulpop-dark-pair.png) | Quick add `VGrid` with 5 tiles | The "Quick add" header is gray on Next; the source is white and bold. Next has 3 tabs; the source has 4 (쌤). | progress — not accepted |
| [youtube-import-seoulpop-dark](youtube-import-seoulpop-dark-pair.png) | `Page`, segmented `Picker`, empty state | The empty text is a few points lower on Next. Tab bar: 3 tabs vs 4. | progress — not accepted |
| [youtube-channels-list-seoulpop-dark](youtube-channels-list-seoulpop-dark-pair.png) | `List` rows, toolbar Add | The YouTube symbol is pure red (#FF0000) on Next; the source is a muted pink-red. | progress — not accepted |
| [youtube-channels-list-seoulpop-light](youtube-channels-list-seoulpop-light-pair.png) | as above | As dark. | progress — not accepted |
| [youtube-channel-add-seoulpop-dark](youtube-channel-add-seoulpop-dark-pair.png) | `Form`, `TextField`, `Picker`, `Toggle`, toolbar Save | Save Channel is dimmed and disabled on Next while the URL is empty; the source draws it enabled. The source URL field has a leading indent; Next has none. The placeholder color differs (source gray, Next bluish Tertiary role). | progress — not accepted |
| [youtube-channel-edit-seoulpop-dark](youtube-channel-edit-seoulpop-dark-pair.png) | as above, trash toolbar button | URL indent as above. | progress — not accepted |
| [youtube-channel-edit-seoulpop-light](youtube-channel-edit-seoulpop-light-pair.png) | as above | As dark. | progress — not accepted |
| [youtube-channel-videos-seoulpop-dark](youtube-channel-videos-seoulpop-dark-pair.png) | Discover Videos section, `Toggle` rows, bordered Select None | Video rows: the source has the switch on the left and a one-line title; Next has the switch on the right and a multiline title (runtime gaps `StyledText.LineLimit`, `Toggle.LabelsHidden`). Select None is mid-row in the source and trailing on Next. | progress — not accepted |
| [youtube-single-seoulpop-dark](youtube-single-seoulpop-dark-pair.png) | `TextField` with `Submitted`, Fetch button | Placeholder color as above. | progress — not accepted |
| [youtube-fetch-error-seoulpop-dark](youtube-fetch-error-seoulpop-dark-pair.png) | inline error message (`NextStyle.InlineMessage`) | The same service message. The error text size differs a little. | progress — not accepted |
| [youtube-history-seoulpop-dark](youtube-history-seoulpop-dark-pair.png) | History segment, empty card | The source empty state has a larger icon and text and a taller card. | progress — not accepted |
| youtube-fetch-error light (`youtube-fetch-error-seoulpop-light-after.png`, after only) | as dark | No before image: in the old build, after the switch to Light, the URL field did not take focus and the typed text was lost (old-build behavior). | progress — not accepted |
| youtube-transcript (`youtube-transcript-seoulpop-dark-after.png`, after only) | transcript preview | No before image. | progress — not accepted |
| youtube-saved (`youtube-saved-seoulpop-dark-after.png`, after only) | saved resource result | No before image. | progress — not accepted |
| youtube-channel-checking (`youtube-channel-checking-seoulpop-dark-after.png`, after only) | `Progress` while the service checks the channel | No before image. | progress — not accepted |

Behavior differences seen during the leftover journeys:

- Transitions: push and pop use the system transition on both builds. The tab
  bar stays visible during a push on Next.
- Tab bar: Next has 3 tabs (Study, Library, Settings); the source has 4 (쌤).
- Sheets and dialogs: the YouTube pages have no sheet or dialog in the source
  or on Next (no channel delete in `Features/Import/YouTubeChannelView.cs`; the
  test channel was deleted through the API). Errors and warnings are inline
  surfaces with Dismiss on both builds. The resource conflict uses an `Alert` (Keep Editing)
  that shows once each time the phase becomes Conflict, as in
  `App/ApplicationScene.cs:776-787`; the inline notice and Reload stay.
- Navigation: after Save Channel, the import page shows the last selected
  segment, not My Channels.
- Swipe: a swipe on a resource row in the test opened the edit page and did not
  show the trailing swipe actions (the simulator swipe gesture; not compared on
  the source).
- Keyboard: the first typed character after a tap on the URL field can be lost
  (simulator input on both builds). Return on the single-video URL field starts
  the fetch (`TextField.Submitted`).
- Scroll: the Discover Videos list scrolls in the form on both builds; with
  multiline titles on Next, fewer rows show.
- Empty: My Channels and History empty states are captured.
- Loading: the channel check shows a `Progress` row (after only).
- Error: the fetch error shows inline under the field on both builds. The
  isolated API reached YouTube for the shots above; offline behavior is not
  checked.

Not verified:

- `OpenImportedWord` on the simulator (an import that creates words, then a tap
  on a created word). The code path is in `NextApplicationController.Import.cs`
  (`OpenImportedWord`).
- The resource conflict `Alert` on the simulator (it needs a concurrent change
  of the same resource).
- The iPad split view (`App/ApplicationScene.Library.cs:42-76`). Next `.11` has
  a `SplitView` element, but the Library on Next is a `NavigationStack`; the
  split view is not ported. No iPad simulator was created.
- VoiceOver, Hangul typing, 150% text and the other themes on the YouTube pages.
- The Study This leading swipe (not ported; Choose My Own is on Next since
  slice 8B part 2).

## Restyled toward the released app (progress)

On the captured screens, these are restyled toward the released app. This is
progress, not accepted parity:

- Page background, grouped row surface, separators and tint from the theme
  palette (R1-R4 closed by the `.6` Theme palette, rows and box groups).
- Theme fonts in rows, captions, badges, buttons and section text (Lato, Cabin
  Sketch, Neucha), and the font scale (85%-150%).
- Bootstrap buttons (primary, secondary, outline, danger, login), with their
  fill, border, radius and padding.
- Section header color (theme text color, system font as in the source).
- Cards (Study plan cards, Today's Progress, Reading and Shadowing cards,
  Appearance theme tiles with swatch circles), from `Surface` and `Circle`.
- Symbol colors and sizes; multiline text fields (Skills description, mnemonic
  story).
- The tab bar is hidden on pushed pages (quiz, Reading, Shadowing, Vocabulary
  word, skill edit, Minimal Pairs create and session), from the page group
  `TabBarHidden`, as the source does with `WithTabBarHidden`
  (`App/ApplicationScene.Activities.cs:74,84,213`, `App/ApplicationScene.cs:554`,
  `App/ApplicationScene.Vocabulary.cs:231`, `App/ApplicationScene.Library.cs:430`).
- A theme, mode or text-size change restyles the whole running app, and the
  choice is kept after a relaunch.

## Slice 7 pairs (Sam)

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.12`
(`Next/SamComponent.cs`, `Next/SamSettingsComponent.cs`,
`Next/NextApplicationController.Sam.cs`, the 4th `Tab` and the Sam `Sheet` in
`Next/NextAppComponent.cs`). The controller drives the same shared
`NativeSamPresenter` and AI pipeline as `Features/Sam/SamView.cs` and
`App/ApplicationScene.Sam.cs`; no reply is fake. Before images are from the
old-bridge reference build (`slice1-reference`, `001c7f55`) on the same
simulator (iPhone, 402x874). Each pair image has the source on the left and
Next on the right. Account: the Squad test account (Jayne), in the Coach
cohort, against a local API with an AI key. The AI reply text is different on
each send (live model).
Every pair is **progress — not accepted**.

| Pair | Next API used | Observed differences | Status |
|---|---|---|---|
| ~~[tabbar-seoulpop-dark](sam-tabbar-seoulpop-dark-pair.png)~~ | `Tabs` 4th `Tab` (`Role = "search"`, `Hidden`, `MinimizeBehavior`) | **INVALID:** the two images show different screens and states (Before: Study with the compact Sam panel; After: Settings, no panel). Replaced by [p14-sam-tabbar-seoulpop-dark](p14-sam-tabbar-seoulpop-dark-pair.png) in "Package `.14` pairs". | invalid |
| [tabbar-seoulpop-light](sam-tabbar-seoulpop-light-pair.png) | same | Before: the Study dashboard has the plan switch and insight card (not ported, see "Not ported"). Tab bar: same order, icon and label. | progress — not accepted |
| [settingsrow-seoulpop-dark](sam-settingsrow-seoulpop-dark-pair.png) | `Form` row (NavRow) | The icon-to-text gap and the row height are a little smaller on Next. The coach row is on one line in both. | progress — not accepted |
| [coachsettings-seoulpop-dark](sam-coachsettings-seoulpop-dark-pair.png) | `Form`, segmented `Picker`, Danger row | Text and order are the same. Next line spacing is a little larger. Delete coach history uses the Danger tint in both. | progress — not accepted |
| [coachsettings-seoulpop-light](sam-coachsettings-seoulpop-light-pair.png) | same | Before is caught at the end of the push animation (the Settings root shows at the left edge). | progress — not accepted |
| [keyboard-seoulpop-light](sam-keyboard-seoulpop-light-pair.png) | `Sheet` (`fraction:0.6`/`large`), `BottomInset`, `TextField`, `Flow` | Before: the composer is behind the keyboard. After: the composer stays above the keyboard. Next has the notices bell missing from the toolbar. The source send is a filled circle when the field is empty; Next draws a muted circle. | progress — not accepted |
| [typing-seoulpop-dark](sam-typing-seoulpop-dark-pair.png) | `TextField`, character count | Same text and count. Send: source white filled circle, Next accent fill. | progress — not accepted |
| [loading-seoulpop-dark](sam-loading-seoulpop-dark-pair.png) | `ProgressView` + one status text | Same spinner and "Reading your recent practice...". Send: source white, Next muted while busy. | progress — not accepted |
| [reply-seoulpop-dark](sam-reply-seoulpop-dark-pair.png) | `Scroll` (`ScrollTarget`/anchor bottom), bubble `Surface` | Real AI replies (text differs). Source "Copy message" / "Report this response" are underlined and gray with more bottom padding; Next links are accent and not underlined. | progress — not accepted |
| [reply-seoulpop-light](sam-reply-seoulpop-light-pair.png) | same | Same as dark. After: the sheet is at the large detent. | progress — not accepted |
| [main-sketchy-dark](sam-main-sketchy-dark-pair.png) | `Flow` suggestion chips | Both use a flow. Next chip padding is a little larger. Send: source white, Next muted. | progress — not accepted |
| [conversations-seoulpop-dark](sam-conversations-seoulpop-dark-pair.png) | pushed page in the sheet, row `Menu` | Same rows and New conversation button. Row count differs (throwaway data). | progress — not accepted |
| [menu-seoulpop-dark](sam-menu-seoulpop-dark-pair.png) | `Menu` | Rename, Close conversation, Delete conversation in the default color in both. | progress — not accepted |
| [deleteconfirm-seoulpop-dark](sam-deleteconfirm-seoulpop-dark-pair.png) | inline confirm card, Danger button (`DangerButtonFill`) | Same text, Cancel and Delete. Cancel was tapped; nothing was deleted. | progress — not accepted |

Behavior differences:

- Keyboard: in the source, the composer goes behind the keyboard after
  compose; on Next it stays above the keyboard. Next sets the scroll and tap
  keyboard dismissal as the source does; this is not compared on the device.
- The tab title showed "Sam" instead of "쌤" at a fresh launch until Next also
  refreshed the Sam slot after the dashboard loads (source
  `App/ApplicationController.cs:332`); fixed, progress — not accepted.
- The "Conversation deleted" notice stays after navigation in both (shared
  presenter).
- Transitions (sheet open, detent change, conversations push): not compared
  frame by frame.

Runtime gaps (code markers `// Waits for Next runtime`):

- Closed by `.14`: `Tab.BadgeCount` and the blocking overlay with Cancel
  (see "Package `.14` pairs"; the markers are removed).
- The search tab role does not draw a separate trailing slot
  (`App/ApplicationScene.cs:305`); it does not in the source build either.

Not ported (scope): the notices bell and Notices view
(`App/ApplicationScene.Sam.cs:33,346`), and the iPad inspector column
(`App/ApplicationScene.Sam.cs:196-223`).

Not compared or not verified: the AI error state (the API had a key, so no
error was seen), iPad, VoiceOver, Hangul typing, 150% text, a write
confirmation from Sam, memory candidates, and rename/close of a conversation.

## Slice 8B part 1 pairs (Matching, Cloze, Translation, Number Drill, Writing)

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.13`
(`Next/VocabularyMatchingComponent.cs`, `Next/ClozeComponent.cs`,
`Next/TranslationComponent.cs`, `Next/NumberDrillComponent.cs`,
`Next/WritingComponent.cs`, `Next/NextActivityParts.cs`). Each screen uses
the same shared presenter as the old head (`NativeMatchingPresenter`,
`NativeClozePresenter`, `NativeTranslationPresenter`,
`NativeNumberDrillPresenter`, `NativeWritingPresenter`). No data is fake.
Before images are from the old-bridge reference build (`slice1-reference`,
`001c7f55`), installed over the same app on the same simulator (iPhone,
402x874, iOS 26). Each pair image has the source on the left and Next on the
right. Account: the Squad test account, local isolated API. Both builds open
each activity from the same Study plan item.

Same data: the vocabulary, the plan and the account are the same. The AI
sentences (Cloze, Translation), the AI grade text (Translation, Writing), the
Number Drill items and the Matching tile shuffle change on each run, so the
item text in a pair is different. The flow and the state are the same.
Every pair is **progress — not accepted**.

| Pair | State | Observed differences | Status |
|---|---|---|---|
| [matching-hidden-seoulpop-dark](8b-matching-hidden-seoulpop-dark-pair.png) | first board, native tiles hidden (default) | Source tiles are tall and fill the page height. Next tiles are about 43 pt high (gap: `Surface.FlexibleHeight`). Both keep empty slots for hidden tiles. | progress — not accepted |
| [matching-menu-seoulpop-dark](8b-matching-menu-seoulpop-dark-pair.png) | toolbar menu open | Same item (Show All) and position. | progress — not accepted |
| [matching-first-seoulpop-dark](8b-matching-first-seoulpop-dark-pair.png) | Show All | Tile height (see above). | progress — not accepted |
| [matching-selected-seoulpop-dark](8b-matching-selected-seoulpop-dark-pair.png) | one tile selected | Same selected fill. Tile height. | progress — not accepted |
| [matching-wrong-seoulpop-dark](8b-matching-wrong-seoulpop-dark-pair.png) | after a mismatch (misses 1) | Neither build shows a wrong-match flash. The miss count is 1 in both. | progress — not accepted |
| [matching-correct-seoulpop-dark](8b-matching-correct-seoulpop-dark-pair.png) | first pair matched | Matched tiles fade in both. | progress — not accepted |
| [matching-correct2-seoulpop-dark](8b-matching-correct2-seoulpop-dark-pair.png) | second pair matched | Same. | progress — not accepted |
| [matching-complete-seoulpop-dark](8b-matching-complete-seoulpop-dark-pair.png) | completion view | Source stats card is 320 wide. The Next card takes its content width (gap: maximum width). | progress — not accepted |
| [matching-menu-seoulpop-light](8b-matching-menu-seoulpop-light-pair.png) | menu, light | Same as dark. | progress — not accepted |
| [matching-first-seoulpop-light](8b-matching-first-seoulpop-light-pair.png) | Show All, light | Tile height. | progress — not accepted |
| [matching-hidden-sketchy-dark](8b-matching-hidden-sketchy-dark-pair.png) | first board, Sketchy dark | Tile height. The source navigation title and tab label use the Sketchy font; Next uses the system font. | progress — not accepted |
| [matching-first-sketchy-dark](8b-matching-first-sketchy-dark-pair.png) | Show All, Sketchy dark | Same as above. | progress — not accepted |
| [cloze-loading-seoulpop-light](8b-cloze-loading-seoulpop-light-pair.png) | loading sentences | Same spinner and text. | progress — not accepted |
| [cloze-first-seoulpop-dark](8b-cloze-first-seoulpop-dark-pair.png) | first item, Type mode | Source previous/next arrows are tall capsules. Next arrows are small circles. | progress — not accepted |
| [cloze-first-seoulpop-light](8b-cloze-first-seoulpop-light-pair.png) | first item, light | Arrows (see above). The Next arrows are faint in light. | progress — not accepted |
| [cloze-choices-seoulpop-dark](8b-cloze-choices-seoulpop-dark-pair.png) | Choices mode | Same choice grid and Type/GO row. Arrows. | progress — not accepted |
| [cloze-wrong-seoulpop-dark](8b-cloze-wrong-seoulpop-dark-pair.png) | wrong choice | Graded choices dim to half opacity in both (Next `DisabledOpacity = 0.5`). | progress — not accepted |
| [cloze-correct-seoulpop-dark](8b-cloze-correct-seoulpop-dark-pair.png) | correct choice, item 2 | Same. Arrows. | progress — not accepted |
| [cloze-summary-seoulpop-dark](8b-cloze-summary-seoulpop-dark-pair.png) | summary (5 correct, 3 incorrect, 62%) | Source card is 340 wide. The Next card takes its content width (gap). | progress — not accepted |
| [translation-loading-seoulpop-dark](8b-translation-loading-seoulpop-dark-pair.png) | loading | Same. | progress — not accepted |
| [translation-intro-seoulpop-dark](8b-translation-intro-seoulpop-dark-pair.png) | intro card | Next row spacing is a little smaller. | progress — not accepted |
| [translation-intro-seoulpop-light](8b-translation-intro-seoulpop-light-pair.png) | intro, light | Same as dark. | progress — not accepted |
| [translation-first-seoulpop-dark](8b-translation-first-seoulpop-dark-pair.png) | first item, Type mode | The prompt wraps differently (different AI sentence). | progress — not accepted |
| [translation-first-seoulpop-light](8b-translation-first-seoulpop-light-pair.png) | first item, light | Same. | progress — not accepted |
| [translation-keyboard-seoulpop-dark](8b-translation-keyboard-seoulpop-dark-pair.png) | field focused, keyboard open | The input bar moves above the keyboard in both. | progress — not accepted |
| [translation-typed-seoulpop-dark](8b-translation-typed-seoulpop-dark-pair.png) | "Abc" typed | Same. | progress — not accepted |
| [translation-grading-seoulpop-dark](8b-translation-grading-seoulpop-dark-pair.png) | grading after Return | The keyboard closes on Return in both. | progress — not accepted |
| [translation-wrong-seoulpop-dark](8b-translation-wrong-seoulpop-dark-pair.png) | graded wrong ("Abc") | Next shows the "Graded! Accuracy: 0%" toast; the source toast was closed at capture time. | progress — not accepted |
| [translation-blocks-seoulpop-dark](8b-translation-blocks-seoulpop-dark-pair.png) | item 2, Blocks mode | Same block chips. | progress — not accepted |
| [translation-blocksfilled-seoulpop-dark](8b-translation-blocksfilled-seoulpop-dark-pair.png) | all blocks tapped | Same. | progress — not accepted |
| [translation-correct-seoulpop-dark](8b-translation-correct-seoulpop-dark-pair.png) | graded correct | The source shows the "Graded!" toast; the Next toast was closed at capture time. | progress — not accepted |
| [translation-summary-seoulpop-dark](8b-translation-summary-seoulpop-dark-pair.png) | summary (Graded 2, 50%) | Card width (gap). | progress — not accepted |
| [numberdrill-setup-seoulpop-dark](8b-numberdrill-setup-seoulpop-dark-pair.png) | setup, Items 10 | Same. | progress — not accepted |
| [numberdrill-setup-seoulpop-light](8b-numberdrill-setup-seoulpop-light-pair.png) | setup, light | Same. | progress — not accepted |
| [numberdrill-first-seoulpop-dark](8b-numberdrill-first-seoulpop-dark-pair.png) | first item | Next shows the keyboard (the field takes focus, as the source `FocusRequested`, `NumberDrillScreen.cs:334-337`). The source keyboard was not open at capture time. | progress — not accepted |
| [numberdrill-hint-seoulpop-dark](8b-numberdrill-hint-seoulpop-dark-pair.png) | hint open | Same hint text position. | progress — not accepted |
| [numberdrill-keyboard-seoulpop-dark](8b-numberdrill-keyboard-seoulpop-dark-pair.png) | field focused | Source: the bottom bar is above the keyboard. Next: the bar was under the keyboard at capture time (transition). | progress — not accepted |
| [numberdrill-wrong-seoulpop-dark](8b-numberdrill-wrong-seoulpop-dark-pair.png) | "Abc" + Return, WrongFormat | Same card. The "I was correct" button is wider in Next. | progress — not accepted |
| [numberdrill-second-seoulpop-dark](8b-numberdrill-second-seoulpop-dark-pair.png) | item 2 after "I was correct" | "I was correct" moves to the next item in both. | progress — not accepted |
| [numberdrill-summary-seoulpop-dark](8b-numberdrill-summary-seoulpop-dark-pair.png) | summary (1/5, WrongFormat) | Card spacing and width are different. | progress — not accepted |
| [writing-first-seoulpop-dark](8b-writing-first-seoulpop-dark-pair.png) | first, vocabulary chips | Source chips size to their content. Next chips have equal width. | progress — not accepted |
| [writing-first-seoulpop-light](8b-writing-first-seoulpop-light-pair.png) | first, light | Same as dark. | progress — not accepted |
| [writing-keyboard-seoulpop-dark](8b-writing-keyboard-seoulpop-dark-pair.png) | "Abc" typed, keyboard open | Same. | progress — not accepted |
| [writing-grading-seoulpop-dark](8b-writing-grading-seoulpop-dark-pair.png) | grading after Return | The keyboard closes on Return in both. | progress — not accepted |
| [writing-graded-seoulpop-dark](8b-writing-graded-seoulpop-dark-pair.png) | graded ("Abc") | Next shows the "Graded!" toast; the source had none at capture time. The AI suggestion text is different. The chips reshuffle in both. | progress — not accepted |
| [writing-details-seoulpop-dark](8b-writing-details-seoulpop-dark-pair.png) | details open | Same sections. | progress — not accepted |
| [writing-three-seoulpop-dark](8b-writing-three-seoulpop-dark-pair.png) | three sentences | Same list. | progress — not accepted |
| [writing-summary-seoulpop-dark](8b-writing-summary-seoulpop-dark-pair.png) | summary (Graded 3, 0%) | Card width (gap). | progress — not accepted |

Behavior:

- Item transitions: the five activities change items with no animation in
  both builds. Cloze moves to the next item 1.2 s after a correct choice in
  both. Matching fades a matched pair in both.
- Keyboard: Return submits in Translation, Number Drill and Writing
  (`TextField.Submitted`). Translation and Writing close the keyboard after
  Return. Number Drill gives the field focus on each new item.
- Toasts: the "Graded!" toast shows in both builds; the timing in the
  captures is different.
- Routes: `NextActivities.SupportsRoute` now includes the five routes, so the
  Study plan items open them on Next. The Study "Choose My Own" picker and
  the Insight card are on Next since slice 8B part 2.

Not verified: the empty and error states on the simulator (no capture),
Number Drill audio, iPad width limits, VoiceOver, Hangul typing, 150% text,
and a true correct Number Drill answer. AI grading worked on the isolated API
in this run, but the text is from a live model and changes on each run.

## Slice 8B part 2 pairs (How Do You Say, Word Association, Conversation, Diary, Flashcards)

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.14`
(`Next/HowDoYouSayComponent.cs`, `Next/WordAssociationComponent.cs`,
`Next/ConversationComponent.cs`, `Next/DiaryComponent.cs`,
`Next/FlashcardComponent.cs`, `Next/DashboardChooseOwn.cs`,
`Next/NextApplicationController.ChooseOwn.cs`). Each screen uses the same
shared presenter as the old head. No data is fake. Before images are from the
old-bridge reference build (`slice1-reference`, `001c7f55`), installed over
the same app on the same simulator (iPhone, 402x874, iOS 26). Each pair image
has the source on the left and Next on the right. Account: the Squad test
account, local isolated API. Both builds open each activity from the Study
"Choose My Own" activity tiles.

Same data: the account, the vocabulary and the resource are the same. The
Word Association word order, the Conversation AI text, and the Diary prompt
change on each run, so some item text in a pair is different. The flow and
the state are the same. Every pair is **progress — not accepted**.

| Pair | State | Observed differences | Status |
|---|---|---|---|
| [dashboard-chooseown-seoulpop-dark](8b2-dashboard-chooseown-seoulpop-dark-pair.png) | Study, Choose My Own, top | Source: inline "Study" title with the calendar / wand / refresh toolbar. Next: no toolbar, "Welcome, Jayne Test!" heading. The source switch is one joined button group; Next draws two separate buttons (gap). The selected segment text color is different. | progress — not accepted |
| [dashboard-chooseown-seoulpop-light](8b2-dashboard-chooseown-seoulpop-light-pair.png) | Choose My Own, light | Source list was expanded ("Show Less") at capture time; Next was collapsed ("See All"). Same tile order. Tile heights are not uniform in Next. | progress — not accepted |
| [dashboard-insight-seoulpop-dark](8b2-dashboard-insight-seoulpop-dark-pair.png) | Today's Plan, Insight card open | Same sections. The Next insight title wraps on two lines. The resource links are disabled in both builds (source `App/ApplicationController.cs:1044` link is not ported on Next). | progress — not accepted |
| [howdoyousay-first-seoulpop-dark](8b2-howdoyousay-first-seoulpop-dark-pair.png) | "Good morning" typed, keyboard open | Same layout. The Next field text is a little larger. | progress — not accepted |
| [howdoyousay-first-seoulpop-light](8b2-howdoyousay-first-seoulpop-light-pair.png) | first, light, empty field | Same. | progress — not accepted |
| [howdoyousay-error-seoulpop-dark](8b2-howdoyousay-error-seoulpop-dark-pair.png) | Return submits Speak; speech fails on the isolated API | Both show "Audio could not be generated. Please try again." with the error icon. | progress — not accepted |
| [wordassociation-first-seoulpop-dark](8b2-wordassociation-first-seoulpop-dark-pair.png) | word 1 of 5 | Different random word. The disabled Previous button: source is a tall capsule, Next a small circle. | progress — not accepted |
| [wordassociation-first-seoulpop-light](8b2-wordassociation-first-seoulpop-light-pair.png) | word 1, light | Same as dark. | progress — not accepted |
| [wordassociation-first-sketchy-dark](8b2-wordassociation-first-sketchy-dark-pair.png) | word 1, Sketchy dark | Same as dark. Next title and body use the theme font in the same places as the source. | progress — not accepted |
| [wordassociation-keyboard-seoulpop-dark](8b2-wordassociation-keyboard-seoulpop-dark-pair.png) | clue field focused | The input bar moves above the keyboard in both. The input row position is a little different. | progress — not accepted |
| [wordassociation-feedback-seoulpop-dark](8b2-wordassociation-feedback-seoulpop-dark-pair.png) | one clue graded (AI) | Same graded row, explanation and "Word score: 1 of 1 possible points". The AI text is different. | progress — not accepted |
| [wordassociation-summary-seoulpop-dark](8b2-wordassociation-summary-seoulpop-dark-pair.png) | Round Complete! (0 / 0 / 0) | Source stats card is about 340 pt wide; the Next card takes its content width (about 258 pt) and is shorter (gap). | progress — not accepted |
| [conversation-first-seoulpop-dark](8b2-conversation-first-seoulpop-dark-pair.png) | first AI turn | Same bubble and composer. The Next first bubble sits about 8 pt higher. The Listen icon is smaller. The AI text is different. | progress — not accepted |
| [conversation-first-seoulpop-light](8b2-conversation-first-seoulpop-light-pair.png) | first AI turn, light | Same as dark. | progress — not accepted |
| [conversation-turn-seoulpop-dark](8b2-conversation-turn-seoulpop-dark-pair.png) | user turn with correction, AI reply; the list scrolls to the newest message | Same correction layout (struck-through text, arrow, correction, comprehension). The Next correction line spacing is larger. | progress — not accepted |
| [diary-list-seoulpop-light](8b2-diary-list-seoulpop-light-pair.png) | Diary list, today's entry exists | Same "Continue today's entry" row. | progress — not accepted |
| [diary-editor-entry-seoulpop-dark](8b2-diary-editor-entry-seoulpop-dark-pair.png) | today's entry open | Same prompt card, text, stars, word count, size buttons and save button. | progress — not accepted |
| [diary-editor-entry-seoulpop-light](8b2-diary-editor-entry-seoulpop-light-pair.png) | entry, light | Same. | progress — not accepted |
| [diary-editor-seoulpop-dark](8b2-diary-editor-seoulpop-dark-after-only.png) | blank editor (Next only) | No before: the test account already has today's entry, and the app has no delete action. | progress — not accepted |
| [diary-empty-seoulpop-dark](8b2-diary-empty-seoulpop-dark-after-only.png) | empty list (Next only) | No before (same reason). | progress — not accepted |
| [diary-typing-seoulpop-dark](8b2-diary-typing-seoulpop-dark-after-only.png) | typing, autosave "Saved" (Next only) | No before. | progress — not accepted |
| [flashcard-first-seoulpop-dark](8b2-flashcard-first-seoulpop-dark-pair.png) | card 1 of 15, front | The answer-button label colors are different (source neutral; Next red / green). | progress — not accepted |
| [flashcard-first-seoulpop-light](8b2-flashcard-first-seoulpop-light-pair.png) | card 1, light | Same as dark. | progress — not accepted |
| [flashcard-flipped-seoulpop-dark](8b2-flashcard-flipped-seoulpop-dark-pair.png) | card flipped (tap) | Same back face. Label colors (see above). | progress — not accepted |
| [flashcard-summary-seoulpop-dark](8b2-flashcard-summary-seoulpop-dark-pair.png) | summary, 15 correct | Same list. The Done button size is different. No 560 maximum width (gap; not visible on iPhone). | progress — not accepted |

Not captured: the before images for diary-list dark and the dashboard insight
light state (the reference capture showed a different screen, so the pair was
removed).

Behavior:

- Routes: `NextActivities.SupportsRoute` now includes How Do You Say, Word
  Association, Conversation, Diary and Flashcards. Study plan items and the
  Choose My Own tiles open them. Choose My Own tiles for routes that Next does
  not draw (Minimal Pairs) are disabled.
- Keyboard: Return submits Speak (How Do You Say) and adds a clue (Word
  Association) and sends (Conversation). Observed on How Do You Say.
- Conversation: the list scrolls to the newest message (`ScrollTarget`).
- Flashcards: a tap flips the card; Incorrect / Correct answer it. A swipe
  cannot answer (gap). The card is dimmed during the 160 ms answer delay.
- Diary: autosave shows "Saved". Fixed in this slice: the editor child page
  now renders on the first open. Banners now use `InlineMessage` (icon +
  Body2), as the source error notice.

Runtime gaps (each marker is `// Waits for Next runtime:` in the code):

| Needed API | Source | Next |
|---|---|---|
| Spinner inside a button label | `Features/Activities/HowDoYouSayScreen.cs:141-152`, `DiaryScreen.cs:358-359`, `DiaryScreen.cs:567-568` | `Next/HowDoYouSayComponent.cs:181`, `Next/DiaryComponent.cs:443`, `:647` |
| Horizontal drag with live offset, rotation and throw | `Features/Activities/FlashcardScreen.cs:101-143, 236-241` | `Next/FlashcardComponent.cs:144` |
| Maximum width (560) on the page column and results card | `FlashcardScreen.cs:183`, `:322` | `Next/FlashcardComponent.cs:91`, `:311` |
| Maximum width (340) on the stats card | `Features/Activities/WordAssociationScreen.cs:407` | `Next/WordAssociationComponent.cs:381` |
| `TextEditor` font size and line height | `Features/Activities/DiaryScreen.cs:320-321` | `Next/DiaryComponent.cs:369` |
| `Menu` label symbol size, color and padding | `Features/Activities/ConversationScreen.cs:325-329` | `Next/ConversationComponent.cs:664` |
| Joined button group | `Features/Dashboard/DashboardView.cs:43-57` | `Next/DashboardChooseOwn.cs:31` |

Other differences (not runtime gaps):

- Word Association: Grade Clues is full width in Next; the source button takes
  its content width (`WordAssociationScreen.cs:285-296`,
  `Next/WordAssociationComponent.cs:315`).
- How Do You Say: Next shows "Loading…" first.
- Diary: the loading spinner is at the leading edge.
- Conversation: the notices are inside the scroll; the composer uses the
  default font and a larger placeholder inset; the source has no send button.

Not verified: speech playback (TTS fails on the isolated API) and the How Do
You Say history; Diary AI feedback; the Conversation pace Toggle tap; the
Flashcard swipe (gap); iPad widths; VoiceOver; Hangul typing; 150% text. The AI
text is from a live model and changes on each run. The test Diary entry stays
(no delete action in the app).

## Slice 8B part 3 pairs (Choose My Own routing, Activity Log, Study This, Recent lookups)

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.15`
(`Next/ActivityLogComponent.cs`, `Next/NextApplicationController.ActivityLog.cs`,
`Next/RecentLookupsComponent.cs`, `Next/NextApplicationController.Lookups.cs`,
`Next/NextApplicationController.Activities.cs`, `Next/VocabularyListComponent.cs`,
`Next/ResourcesListComponent.cs`). Each screen uses the same shared
coordinator or presenter as the old head. No data is fake. Before images are
from the old-bridge reference build (`slice1-reference`, `001c7f55`),
installed over the same app on the same simulator (iPhone, 402x874, iOS 26),
Seoul Pop, Dark. Account: the Squad test account, local isolated API. Each
pair image has the source on the left and Next on the right. Every pair is
**progress — not accepted**.

| Pair | State | Observed differences | Status |
|---|---|---|---|
| [choose-own](8b3-choose-own-pair.png) | Study, Choose My Own, top | Same calendar + refresh toolbar and the same tiles. Next shows a "Welcome, Jayne Test!" heading above the switch; the source has no heading, so its content starts higher and its "Vocabulary" section heading is in view after the tiles. | progress — not accepted |
| [activity-log](8b3-activity-log-pair.png) | Study > History, Practice Log, Fri Dec 4 selected | Same title, refresh + "More" toolbar, legend and data. Next centers the weekday letters; the source aligns them to the leading edge. Next rows are closer together, and the check circles and dots are smaller, so the day detail is shorter. The Next "More" ellipsis is in the tint (gap). | progress — not accepted |
| [vocab-study-swipe](8b3-vocab-study-swipe-pair.png) | Library > Vocabulary, first row swiped right | Both show the round blue "Study" action with the graduation cap and the label below it. The Next rows are on the navy card colour; the source rows are on the page background. | progress — not accepted |
| [recent-lookups](8b3-recent-lookups-pair.png) | Library > Vocabulary > Recent lookups, two lookups | Same title, cards and text. The source has more space between the meta line and "Add to vocabulary", so its cards are taller. | progress — not accepted |

Behavior:

- Routes: `NextActivities.SupportsRoute` now includes Minimal Pairs. All 14
  Choose My Own tiles open their real activity on the simulator; no tile is
  disabled. Minimal Pairs opens the Study pair list, as in the source.
- Activity Log: History on the Study toolbar pushes the log; Back closes it.
  The filter menu (All / Input / Output) and Refresh are ported (Refresh
  is not verified). A filter change clears the selected day. While the log is open, Sam cannot start a review
  or an activity (source `IsSamReviewBlockedByScreen`).
- Recent lookups: the Vocabulary toolbar clock button pushes the page; Back
  goes to Vocabulary, and the page opens again. The add notice is an overlay
  toast.
- Study This: a right swipe on a Vocabulary row shows Study, which opens
  Choose My Own with that word's resource. The Resources row has the same
  action (code and contract test only).

The iPad Library split view and the wide Browse layout are now ported; see
"iPad regular width". No other screen under `Features/` is without a Next port.

Not verified: the Resources Study This swipe (a synthetic right swipe starts
the iOS 26 back gesture in both builds); Add to vocabulary from a lookup;
Activity Log Refresh results; Korean UI on these screens; iPad;
VoiceOver; light mode and other themes.

## Sam Notices pairs

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.17`
(`Next/NoticesComponent.cs`, `Next/NextNoticeRules.cs`,
`Next/NextApplicationController.Notices.cs`, the toast and the
Notifications sheet in `Next/NextAppComponent.cs`, the bell in
`Next/SamComponent.cs`). Source: `App/ApplicationController.Notices.cs`,
`App/ApplicationScene.Sam.cs` (tab badge 141, bell 524, `UpdateNoticesAlone`
441-484, `UpdateNoticeToast` 491-511), `Features/Sam/NoticesView.cs` (1-138).
Before images are from the old-bridge reference build (`slice1-reference`,
`001c7f55`) on the same iPhone simulator (402x874). Account: Jayne. Theme:
Seoul Pop Dark, English. Each pair image has the source on the left and Next
on the right.

How the notice was made (normal app flow only, no seeding): stop the Aspire
`api` resource, then regenerate the plan with the Study wand. After about
60 s of failed sync attempts the shared `NativeSyncNotices` raises
"Changes waiting to sync". Start the API again and the notice resolves to
"Synced" (Earlier). Notices are device-local (`NativeNoticeCenter`,
preference `native_notices_v1_<owner>`); the API cannot create them.

Every pair is **progress — not accepted**.

| Pair | Next API used | Observed differences | Status |
|---|---|---|---|
| [notices-toast](notices-toast-seoulpop-dark-pair.png) | `Toast` (`NextStyle.MessageToast`) | Same text, info icon and close X. Both cover the toolbar. The single tap that opens the notices is not on Next (runtime gap). The source Study page has the Vocabulary stats section and no "Welcome" line (known, out of scope). | progress — not accepted |
| [notices-tabbadge](notices-tabbadge-seoulpop-dark-pair.png) | `Tab.BadgeCount` | Badge "1" on the Sam tab in both. | progress — not accepted |
| [notices-tabread](notices-tabread-seoulpop-dark-pair.png) | `Tab.BadgeCount` = 0 | No badge in both after the notices are read. | progress — not accepted |
| [sam-checking](sam-checking-seoulpop-dark-pair.png) | `BlockingOverlay` | "Checking whether 쌤 is available..." with Cancel in both. | progress — not accepted |
| [notices-alone-attention](notices-alone-attention-seoulpop-dark-pair.png) | `Sheet` + `NoticesAloneComponent` | Same reason alert (Body2), "Needs attention" header, row and Sync now. Row line height is a little larger on Next. | progress — not accepted |
| [notices-alone-syncfailed](notices-alone-syncfailed-seoulpop-dark-pair.png) | same, sync result alert | Same "Could not sync: the server is not answering." alert above Sync now. | progress — not accepted |
| [notices-alone-earlier](notices-alone-earlier-seoulpop-dark-pair.png) | same, Earlier section | Same "Synced" row under Earlier. Times differ (different runs). | progress — not accepted |

Not captured, with the reason:

- The bell in Sam's header, the pushed Notices page, its empty state and the
  bell label. The isolated API returns Sam availability `NotOffered`
  (`src/SentenceStudio.Api/Coach/Runtime/CoachAvailabilityPolicy.cs:48-80`:
  Coach disabled or the account outside the cohort). This is server
  configuration, not an app flow, so Sam's conversation and its header bell
  cannot open. A tap on the Sam tab opens the Notifications sheet alone
  (source `TryOpenNoticesAlone`), which the pairs above show.
- A tap on the toast: Next cannot do it (runtime gap, see README "Runtime
  gaps").
- The toast on iPad (the source offset is 72 pt; Next has no offset).

Open differences: the bell has no drawn badge on Next (runtime gap); the toast
has no tap action and no per-device offset (runtime gaps); the Study page
Vocabulary stats section and the "Welcome" line (known, out of scope).

## Flashcard Preview pairs

Route: Study, Today's Plan, expand Study Insight (`native.plan.insight.toggle`),
then "Preview plan vocabulary" (`native.plan.insight.preview`,
`Next/DashboardChooseOwn.cs:346`, `Next/NextApplicationController.ChooseOwn.cs:214`).
Source: `App/ApplicationController.cs:588`,
`App/ApplicationController.Activities.cs:169-171`. Next already had the route
(`Next/NextApplicationController.Activities.cs:44-70`); no wiring change.

| Pair | Next API used | Observed differences | Status |
|---|---|---|---|
| [flashcard-back](flashcard-back-seoulpop-dark-pair.png) | `Button` card, outline answer buttons | Same card, counter and tallies. The Incorrect/Correct labels are red and green on Next; the released build draws them in the neutral text color, although the source sets Danger/Success (`Features/Activities/FlashcardScreen.cs:252-264`). | progress — not accepted |

The front-side before image was not usable (it showed the flipped card), so no
front pair is kept.

## iPad regular width

After images on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.16`
(`Next/NextAppComponent.cs` LibrarySplit and SettingsSplit,
`Next/NextSplitLayout.cs`, `Next/ResourcesListComponent.cs`). Before images
are from the old-bridge reference build (`slice1-reference`, `001c7f55`),
installed over the same app on the same simulator. Simulator: a dedicated
iPad Pro 11-inch (M4), iOS 27.0, UDID `1BC8CDDA-73E9-4939-8E7D-FFF809956DD1`
(834x1194 pt portrait, 1210x834 pt landscape). Seoul Pop, Dark. Account: the
Squad test account, local isolated API. Each state has two separate images
(reference and next), not a joined pair image. Every pair is
**progress — not accepted**.

Source layouts found (grep for size class, regular, IsPad, SplitView,
sidebar and ViewportWidth in `Features/` and `App/`):

| Source layout | Source | Next status |
|---|---|---|
| Library split view: sidebar, content (place page), detail (item); empty detail text; collapse to one stack on compact width | `App/ApplicationScene.Library.cs`, `App/SceneNavigation.cs:79,89,178-195,295-297` | Ported with `SplitView` (three columns, sidebar widths 280/320/400, column visibility, preferred compact column, empty-column texts, selected row). Content column widths: ported on `.19` (`ContentMin/Ideal/MaxWidth`). Full Screen button: ported on `.19` (`HiddenInCompactWidth`). See "Package `.19` pairs". |
| Library sidebar pin: with nothing open, the sidebar comes back once when the system hides it | `App/SceneNavigation.cs:178-195` | Ported (`VisibilityChanged`). |
| Wide Browse (Resources grid) uses the page width, not the window width | `Features/LearningResources/*` `BrowserPage.EffectiveWidth` | Ported with a width rule (`NextSplitLayout.PlacePageWidth`): beside the sidebar the content column is at most 560, so the grid has one column. A width report from the view: runtime gap. |
| Settings split view: list and detail; on regular width it opens on Profile | `App/ApplicationScene.cs`, `Features/Settings/*` | Ported with `SplitView` (two columns, selected row and Profile checkmark). The "opens on Profile" rule uses the tab change and, on `.19`, the reported size class; an appear event: runtime gap. |
| Sam inspector column on regular width | `App/ApplicationScene.Sam.cs:33,196-223` | Not ported: runtime gap (`.inspector`). Sam opens as on the phone. |
| Width branches inside pages: QuizSummaryView 568, YouTubeImportView >=768 and its padding 482/490, Reading font slider >=768, DashboardLearningProgress grids, LearningResourceRowView metadata >=768, LearningResourceFieldsView:72, MinimalPairs/Skills single column, Recent lookups gutter | `Features/*` | Not ported in this change. They need a per-view width report (runtime gap 3). |

| Pair (reference / next) | State | Observed differences | Status |
|---|---|---|---|
| [ref](ipad-library-empty-reference-portrait.png) / [next](ipad-library-empty-next-portrait.png) | Library, nothing selected, portrait | Same three columns and the same empty texts. The Next sidebar is narrower (row titles truncate: "Resourc…", "Voca…", "Minimal…"; quick-add labels wrap inside words, "Resour ce"). Next draws a black band at the top of the content and detail columns. The Next "Quick add" header is gray; the source header is bold white. On the first Library visit the Next sidebar slides in (the pin restore); the source shows it at once. | progress — not accepted |
| [ref](ipad-library-empty-reference-landscape.png) / [next](ipad-library-empty-next-landscape.png) | Library, nothing selected, landscape | Same as portrait. The content column width differs (runtime gap 1). | progress — not accepted |
| [ref](ipad-library-resources-reference-portrait.png) / [next](ipad-library-resources-next-portrait.png) | Library > Resources (list mode), no item | Same toolbar, search and rows. Next shows the sidebar toggle in the content column; the source landscape hides it. The Next content column is narrower (about 280 pt; source about 315 pt), so the title truncates ("Learning R…") and row titles truncate more. Next rows are a plain list with a full-width background; the source rows are rounded cards. Black band at the top of the detail column. | progress — not accepted |
| [ref](ipad-library-resources-reference-landscape.png) / [next](ipad-library-resources-next-landscape.png) | Library > Resources, landscape | Same as portrait. The reference has a black lower region (a reference glitch). | progress — not accepted |
| [ref](ipad-library-selected-reference-portrait.png) / [next](ipad-library-selected-next-portrait.png) | Library > Resources > Slice 3 Test Passage in the detail column | Same resource form in the detail column. Next hides the tab bar while the form is open; the source keeps it (Next `ResourceFormComponent.cs:136` `TabBarHidden = true`; source tab bar rule: `App/ApplicationScene.cs:731-750`). No Full Screen button in Next (runtime gap 2). | progress — not accepted |
| [ref](ipad-library-selected-reference-landscape.png) / [next](ipad-library-selected-next-landscape.png) | Same, landscape | Same as portrait. | progress — not accepted |
| [next](ipad-library-selected-rotated-next-portrait.png) | Same, after landscape → portrait | The selection and the open form stay after rotation. After rotation the reference shows a two-column grid (a stale-width bug, `App/ApplicationScene.cs:893-896`); Next does not. | progress — not accepted |
| [ref](ipad-settings-default-reference-portrait.png) / [next](ipad-settings-default-next-portrait.png) | Settings tab, first visit | Both open on Profile with the profile row selected. Same sections. | progress — not accepted |
| [ref](ipad-settings-default-reference-landscape.png) / [next](ipad-settings-default-next-landscape.png) | Same, landscape | Same as portrait. | progress — not accepted |
| [ref](ipad-settings-appearance-reference-portrait.png) / [next](ipad-settings-appearance-next-portrait.png) | Settings > Appearance selected | Same theme grid, mode switch and text size slider; Appearance row selected with a checkmark. The source sidebar truncates "Sam, your learning coa…"; Next does not. The source draws a lighter lower band under the sidebar (a reference glitch). | progress — not accepted |
| [ref](ipad-settings-appearance-reference-landscape.png) / [next](ipad-settings-appearance-next-landscape.png) | Same, landscape | Same as portrait. | progress — not accepted |
| [next](ipad-phone-compact-next.png) | iPhone (B6FA1D06), Library > Resources after Back from a resource | The compact path is one stack: Library → Resources → resource → Back → Resources → Back → Library, and Import Content → Back, Settings → Appearance → Back. Tab bar on the place pages, hidden on the form. No reference image (phone pairs are in earlier sections). | progress — not accepted |

Behavior checked on the iPad: choosing a place, choosing an item, the empty
detail text, the sidebar pin in portrait and landscape, rotation with a
selection, Settings selection. Logs: no `Exception` and no
`NEXT_RENDER_ERROR` on the iPad or the phone.

Fixed during this work: in Next, the Library sidebar stayed hidden with no
toggle. The reconciler sends a property only when the element value changes,
and SwiftUI changes the column visibility without a change to the element. The
handler now first renders the value that SwiftUI reports, then the target
value. The compact column uses the same method, so a refused Back (or a Back
that keeps a page open) brings the phone back to the open page.

Not verified: the Resources grid mode on the iPad (the pairs show list mode);
Split View and Slide Over window sizes; Stage Manager; iPad mini; a refused
Back on the phone (an import in flight); Korean UI; VoiceOver; light mode and
other themes; YouTube Import, Vocabulary, Skills and Minimal Pairs in the
detail column.

## Size-class tab bar

Status: **progress — not accepted**. Package
`Microsoft.SwiftUI.Next 0.2.0-next.20261204.19` (`TabBarHiddenOnlyInCompactWidth`),
following `cdb0fcc7`. Before images are from the old-bridge reference build
(`slice1-reference`, `001c7f55`), installed over the same app with
`xcrun simctl install`; Next was installed again after. Simulators: iPad
`SS-Next-iPad-27` (`1BC8CDDA-73E9-4939-8E7D-FFF809956DD1`, regular width,
portrait) and phone `B6FA1D06-2D62-4B69-ACA7-56C4DE01145D` (compact). Text
size Large, Seoul Pop, Dark, English, account Jayne. Pages were opened only;
nothing was edited or saved.

The source rule: old shim `SwiftUINode.swift:2320-2327` (`tabBarVisibility`)
hides the tab bar on a hidden-tab-bar page in every width, except a page in a
split column (`inSplitColumn`) or a page with
`hidesTabBarOnlyInCompactWidth`: that page hides it only in a compact width.
The Library split (`App/SceneNavigation.cs`) holds Resources, Vocabulary,
Skills and Minimal Pairs. Correction (package `.20` review): Import Content and
YouTube Import are not separate stacks. They use the Library detail stack
(`_libraryStack`, `ApplicationScene.Import.cs:32`, `ApplicationScene.YouTube.cs:32`).
Their root pages are in the split column and show the tab bar; a page pushed on
the detail stack is not in a split column, so it hides the tab bar in every
width (old shim `SplitView.swift:91-108`, `SwiftUINode.swift:2611-2623`).

| Page | Source rule | Change |
| --- | --- | --- |
| Vocabulary word (Library) | In the Library split: `ApplicationScene.Vocabulary.cs:231` | Compact only (`Next/VocabularyWordComponent.cs`) |
| Vocabulary word (from Import) | Pushed on the full-width Import stack: `ApplicationScene.Import.cs:106` | Every width (on `.19`, a per-page helper; on `.20`, the word page sets only `TabBarHidden`, see "Package `.20` pairs") |
| Skill add and edit | In the Library split: `ApplicationScene.cs:437` | Compact only (`Next/SkillsComponents.cs`) |
| Import Content | Tab bar shown: `ApplicationScene.Import.cs:62-63` (`WithTabBarHidden(false)`) | `TabBarHidden` removed (`Next/ImportContentComponent.cs`) |
| YouTube Channel | Pushed on the full-width YouTube stack: `ApplicationScene.YouTube.cs:61` and `:102` | Unchanged: every width (`Next/YouTubeChannelComponent.cs`) |
| Minimal pair create and session | Library pairs are in the split: `ApplicationController.Library.cs:430` | Compact only when `IsLibraryPairsOpen` (`Next/MinimalPairsComponents.cs`) |
| Resource form | `ApplicationScene.cs:745-753`: an editor hides; a read smart resource keeps it | `NextSplitLayout.ResourceFormHidesTabBar` (`Next/ResourceFormComponent.cs`) |
| Activities, Diary, Quiz, Scene, Reading, Conversation, Shadowing, Video, Matching | Study pushes, not a split column | Unchanged: every width |

Results (the tab bar state matches in every pair):

| State | iPad (regular) | Phone (compact) |
| --- | --- | --- |
| Vocabulary word 남자 | shown, both | hidden, both |
| Skill Korean Basics | shown, both | hidden, both |
| Create Minimal Pair | shown, both | hidden, both |
| Resource Slice 3 Test Passage | shown, both | hidden, both |
| Import Content | shown, both | shown, both |
| YouTube Import | shown, both | shown, both |
| Add Channel | hidden, both | hidden, both |

![iPad vocabulary word](s19tb-ipad-vocabword-seoulpop-dark-pair.png)
![iPad skill](s19tb-ipad-skill-seoulpop-dark-pair.png)
![iPad create pair](s19tb-ipad-pair-seoulpop-dark-pair.png)
![iPad resource](s19tb-ipad-resource-seoulpop-dark-pair.png)
![iPad import](s19tb-ipad-import-seoulpop-dark-pair.png)
![iPad YouTube](s19tb-ipad-youtube-seoulpop-dark-pair.png)
![iPad add channel](s19tb-ipad-ytchannel-seoulpop-dark-pair.png)
![Phone vocabulary word](s19tb-phone-vocabword-seoulpop-dark-pair.png)
![Phone skill](s19tb-phone-skill-seoulpop-dark-pair.png)
![Phone create pair](s19tb-phone-pair-seoulpop-dark-pair.png)
![Phone resource](s19tb-phone-resource-seoulpop-dark-pair.png)
![Phone import](s19tb-phone-import-seoulpop-dark-pair.png)
![Phone YouTube](s19tb-phone-youtube-seoulpop-dark-pair.png)
![Phone add channel](s19tb-phone-ytchannel-seoulpop-dark-pair.png)

Other differences seen in the pairs (not tab bar):

- On the iPad, the old content and detail header rows are lower (about 60 pt, estimated from the pairs)
  than in Next (resource, skill, pair, word).
- Next disables Save Channel, Create and Preview while the fields are empty;
  the old build shows them enabled.
- The Add Channel URL placeholder is brighter in Next and is leading-aligned
  (the old build trails it).
- The phone vocabulary word: Next shows "Play audio" with a label; the old
  build shows only the speaker icon beside the word.

Not verified:

- A smart resource: Jayne has no smart resource (both resources are normal),
  so the read-only rule is checked only by unit tests.
- The import word page: it needs an import preview; checked by unit tests
  only.
- The source "opened from Study" case of the resource form with a smart
  resource: Jayne has no smart resource, so this case is checked only by unit
  tests. The normal resource case is in "Study Insight resource pairs".
- Landscape, Split View and Slide Over widths, VoiceOver, Korean UI, light
  mode and other themes.

## Study statistics pairs

Status: progress — not accepted.

Package `0.2.0-next.20261204.18`. Next code: `Next/DashboardStatistics.cs`
(new) and `Next/DashboardSections.cs`. Before images are from the old-bridge
reference build (`slice1-reference`, `001c7f55`), installed over the same app
on the same simulator. Account Jayne Test, Seoul Pop, Dark, English. Phone
`B6FA1D06-2D62-4B69-ACA7-56C4DE01145D`; iPad
`1BC8CDDA-73E9-4939-8E7D-FFF809956DD1` (portrait, regular width).

Ported from `Features/Dashboard/DashboardLearningProgressView.cs` (no taps and
no navigation in the source):

- "Vocabulary" heading (`:27-29`); loading (`:33-40`), summary (`:41-42`),
  error (`:43-46`) and empty (`:47-52`) states.
- Four count tiles New / Learning / Review / Known, 2 columns below 768 pt and
  4 columns at 768 pt and wider (`:128-142`, tile `:161-177`, card style
  `Styling/SourceUiStyle.cs:115`, number `Styling/SourceUiTypography.cs:49`).
- Totals card "Total words" and "7-day accuracy" (`:144-158`).
- "Numbers — Mastery": Korean only (`:55-58`), title with glyph (`:59-63`),
  loading (`:64-70`), error (`:71-76`), empty (`:80-91`), and one card per
  number context with a bar and "n/m correct", 2 columns below 768 pt and 3 at
  768 pt and wider (`:92-125`).
- Order (`Features/Dashboard/DashboardView.cs:60-76`): the plan or Choose My
  Own content, then the statistics, then the busy indicator. The data comes
  from the shared `NativeDashboardPresenter` state (owner-scoped; no new
  queries).

Welcome line: the source shows `Dashboard_WelcomeGreeting` only when the
width is 768 pt or more and a name is known, as a Title1 heading
(`Features/Dashboard/DashboardView.cs:33-40`;
`App/ApplicationController.cs:589` `isTablet = ViewportWidth >= 768`). The
reference phone shows no Welcome line; the reference iPad shows "Welcome,
Jayne Test!". Before this change Next showed it at all widths as Title3. Next
now uses the source condition and Title1. For the first render, Next uses the
owner's profile name (`ProfileSummary`) when the dashboard state has no name
yet, as the source uses the sign-in name (`App/ApplicationController.cs:303,557`).

The package `.15` `MaxWidth = 340` applies to the activity stats cards (Word
Association, Translation), not to the dashboard. The dashboard statistics have
no width cap in the source, so Next sets none.

Capture method (recaptured; the first set was not same-state): the content
size was read with `xcrun simctl ui <UDID> content_size` before each capture
and is the same for both builds. Each build was launched fresh after each
content-size change. "Top" is no scroll after a fresh launch. "End" is scrolled
until the page stops; the last element is the Ordinal number card
"0/4 correct" in both builds, and its y position (from a UI dump or the screenshot) is given below. Both images in each pair were
viewed to check the screen, the content size and the scroll anchor. This does
not show parity.

| Pair | State | Content size | Scroll anchor | Observed differences | Status |
|---|---|---|---|---|---|
| [study-stats-plan-top-phone](study-stats-plan-top-phone-seoulpop-dark-pair.png) | Phone, Today's Plan, page top | `large` | Top, no scroll after a fresh launch. Mode switch, streak, Today's Progress, Insight, two plan cards, start of Vocabulary in both. | No Welcome line in both. The Next "Today's Study Insight" title wraps to two lines (not in this change). The Next progress track is lighter. | progress — not accepted |
| [study-stats-plan-end-phone](study-stats-plan-end-phone-seoulpop-dark-pair.png) | Phone, Today's Plan, page end | `large` | End. Ordinal "0/4 correct" at y 741.3 pt (old) and 745.3 pt (Next). | Same sections, order, counts (46/54/0/0, 100 words, 74%) and four number cards in 2 columns. The old tiles are a little taller, so the content above the statistics is at a different y. The Next bars are thinner with a lighter track (runtime gap 4). | progress — not accepted |
| [study-stats-plan-end-xxxl-phone](study-stats-plan-end-xxxl-phone-seoulpop-dark-pair.png) | Phone, Today's Plan, page end | `extra-extra-extra-large` | End. Ordinal "0/4 correct" at y ≈748 pt (old) and 740.0 pt (Next). | The totals stack in both. Text sizes are the same; the glyph size is near (fixed, runtime gap 6). The "Vocabulary" heading is under the bar on the old build because its tiles are taller. Bars as above. Capture difference: the tab bar is expanded on the old build and minimized on Next (the iOS 26 bar minimizes after a scroll down; the last scroll gesture was not the same). | progress — not accepted |
| [study-stats-choose-phone](study-stats-choose-phone-seoulpop-dark-pair.png) | Phone, Choose My Own, page end | `large` | End. Ordinal "0/4 correct" at y ≈750 pt (old, from the screenshot) and 745.3 pt (Next). | Same sections and data. The Next activity tiles are shorter, so the Next capture also shows the Translate/Cloze row edge. Tile height and bars as above. Capture difference: the tab bar is minimized on the old build and expanded on Next (same cause as the XXXL pair). | progress — not accepted |
| [study-stats-choose-top-ipad](study-stats-choose-top-ipad-seoulpop-dark-pair.png) | iPad, Choose My Own, page top | `large` | Top, no scroll after a fresh launch. "Welcome, Jayne Test!" is the first line below the bar in both. | "Welcome, Jayne Test!" in Title1 in both. Learning Resources (0) in both on this capture. The Next activity tiles are shorter, so more of the statistics show on Next. | progress — not accepted |
| [study-stats-choose-end-ipad](study-stats-choose-end-ipad-seoulpop-dark-pair.png) | iPad, Choose My Own, page end | `large` | End. Ordinal "0/4 correct" is the last card, at the page bottom in both (visual check; the UI dump finds no elements on the iPad). | Tiles in 4 columns and number cards in 3 columns in both. The Next activity tiles are shorter, so the Next capture also shows "Learning Resources (0)". Bars as above. | progress — not accepted |

Known data and capture differences (not styling):

- Learning resources count: each install keeps its own local data. The first
  capture showed (1) on the old iPad build and (0) on Next; this capture shows
  (0) in both. The phone shows (1) "Sentence Studio Starter Vocabulary".
- Tab bar: iOS minimizes the tab bar after a downward scroll. The tab bar is
  minimized in the old choose-phone image and in the Next XXXL image, and full
  in the other image of each of these pairs. This is the scroll state at the
  capture time, not a content difference.
- Clock times differ (capture time).

Remaining differences: tile height (the source number line box is taller),
the bar height and track color (runtime gap 4), the totals threshold (an
approximation, runtime gap 5) and the glyph size (fixed, runtime gap 6). The
first-render name fallback was not captured. The loading, error and empty
states were read in the source and ported, but not captured.

## Study Insight resource pairs

Status: progress — not accepted.

Package `0.2.0-next.20261204.20`. Next code: `Next/DashboardChooseOwn.cs`
(`InsightDetails`), `Next/NextApplicationController.Resources.cs`
(`OpenResourceFromStudy`, `IsResourceFormFromStudy`,
`ReturnToStudyAfterResourceForm`, `CloseResourceOpenedFromStudy`),
`Next/NextAppComponent.cs` (`LibrarySplit`), `Next/NextSplitLayout.cs`
(`ResourceFormHidesTabBar`), `Next/ResourceFormComponent.cs` and
`Next/NextApplicationController.Sam.cs`. Before images are from the old-bridge
reference build (`slice1-reference`, `001c7f55`, built with
`-p:NativeApiBaseUrl=http://localhost:50689`), installed over the same app on
the same simulator. Account Jayne Test, Seoul Pop, Dark, English. Phone
`B6FA1D06-2D62-4B69-ACA7-56C4DE01145D`; iPad
`1BC8CDDA-73E9-4939-8E7D-FFF809956DD1` (portrait, regular width).

Ported from the source:

- The resource title in the expanded Insight is an enabled plain button
  (`Features/Dashboard/PlanInsightView.cs:52-84`). Next AX id:
  `native.plan.insight.resource.<id>`.
- `OpenResourceFromDashboard` (`App/ApplicationController.cs:1044-1073`): the
  same guards (Study tab, navigation not blocked, id not blank, no quiz or
  activity open, dashboard Ready, id in the plan's Insight resources). An open
  Library editor is shown instead of the resource. Else the resource form
  opens in the Library tab. If the form does not open, Study stays selected.
- `ReturnToDashboardAfterResourceForm` (`App/ApplicationController.cs:1035-1083`):
  when the form closes (Back, Delete), the Study tab shows again.
- `IsResourceFormFromStudy` hides the tab bar (`App/ApplicationScene.cs:748`).
  On Next the Library split applies the hide only in compact width
  (`SplitView.TabBarHiddenOnlyInCompactWidth`). The released iPad also shows
  the top tab bar in regular width.
- Sam routes to Study close a smart resource that Study opened
  (`App/ApplicationController.Sam.cs:389,421,436,485-492`).
- A tab change does not reset the flag in the source or on Next: on iPad, the
  form stays open in the Library after a tap on Study (seen on both builds).

Test data (made through the app UI on the isolated API, no direct database
write): Jayne had no Insight resource. The resource "Insight Link Test Passage"
(Article, Korean) was added in the Next Library, and the plan was regenerated
on the phone with the wand (Vocabulary Review plus Reading on the new
resource). The iPad got the same plan by sync. One Save with no change on "Sentence
Studio Starter Vocabulary" also changed its Updated time.

Capture method: the content size is `large` on both simulators (read with
`xcrun simctl ui <UDID> content_size`; not changed). The scroll anchor is the
top of Study (no scroll) with "Today's Study Insight" expanded. The detail is
the top of the resource form. Both images in each pair were viewed to check the
screen, the content size and the scroll anchor. This does not show parity.

| Pair | State | Content size | Scroll anchor | Observed | Status |
|---|---|---|---|---|---|
| [insight-resource-phone-study](insight-resource-phone-study-pair.png) | Phone, Today's Plan, Insight expanded | `large` | Top, no scroll; Insight expanded | Same text and link in both. The Next "Today's Study Insight" title wraps to two lines (found before this change). The Next Insight rows are closer together, so Vocabulary Review shows below the Insight on Next. | progress — not accepted |
| [insight-resource-phone-detail](insight-resource-phone-detail-pair.png) | Phone, after a tap on the link | `large` | Top of the resource form | Both: the Library form with Back, Trash and Save; the tab bar is hidden. Save is white on the old build and accent color on Next (found before this change). | progress — not accepted |
| [insight-resource-phone-back](insight-resource-phone-back-pair.png) | Phone, after Back | `large` | Top, no scroll; Insight expanded | Both: the Study tab is selected and the tab bar shows. The Insight stays expanded. | progress — not accepted |
| [insight-resource-ipad-study](insight-resource-ipad-study-pair.png) | iPad, Today's Plan, Insight expanded | `large` | Top, no scroll; Insight expanded | Same text and link. The old build puts "Today's Progress" and its counts on one line; Next puts them on two lines. The old segmented control halves are not equal; the Next halves are equal (both found before this change). | progress — not accepted |
| [insight-resource-ipad-detail](insight-resource-ipad-detail-pair.png) | iPad, after a tap on the link | `large` | Top of the resource form | Both: Library is selected and the top tab bar shows. The form is in the detail column with the sidebar button and no Back button. Save color as on the phone. | progress — not accepted |
| [insight-resource-ipad-studytab](insight-resource-ipad-studytab-pair.png) | iPad, after a tap on the Study tab | `large` | Top, no scroll; Insight expanded | Both: Study shows. The form stays open in the Library (checked again on the old build with a tap on Library). | progress — not accepted |

Known data and capture differences (not styling):

- Library after Back on the phone: Next showed the Resources list with
  "Resource saved." because that list was open before the journey; the old
  build showed the Library home because no list was open. This is the start
  state, not a behavior difference.
- Clock times differ (capture time).
- Wand: on Next, after a return from the Library, a tap on the wand had no
  effect until Refresh was tapped. The cause is not known; not checked on the
  old build.

Not checked: a smart resource opened from Study (no smart resource on the
account; unit tests only), Delete from a resource opened from Study, a Sam
route while the form is open, landscape and Split View widths, VoiceOver,
Korean UI, light mode and other themes.

## What still differs

Runtime gaps (each needs a Next API; no UIKit work-around is used):

| Difference | Screens | Source | Next | Needed API |
|---|---|---|---|---|
| Large navigation title; source uses an inline title | all pushed pages | `App/ApplicationScene.Activities.cs:73,212` (`WithInlineNavigationTitle`) | all `Page`/`Form`/`Scroll` titles | API adopted in `.9` (`TitleDisplayMode = "inline"`); pairs appearance-*, settings-*, voice-quiz-*, profile-seoulpop-dark show the change (progress — not accepted). `ThemedTitle` is not used: the released titles use the system font (appearance-sketchy-dark). |
| Picker/Toggle row labels and the segmented Picker in the theme font; released uses the system font | Voice & Quiz, Profile, Appearance, Vocabulary filters, Skills, Minimal Pairs | old bridge `Views.Picker`/`Toggle` labels | `SystemFont = true` on each Picker and Toggle | API adopted in `.9`; pairs voice-quiz-sketchy-dark and appearance-sketchy-dark show the change (progress — not accepted). |
| Icon-only button with an accessibility label | Shadowing Play | `Features/Activities/ShadowingScreen.cs:335` | `ShadowingComponent.cs` (Symbol, no Title, `AccessibilityText`) | API adopted in `.9`; pair shadowing-seoulpop-dark shows the change (progress — not accepted). VoiceOver not checked. |
| Profile delete alert: Delete is disabled in the source | Profile | `Features/Settings/*` profile delete alert | `SettingsPagesComponents.cs:41` | API adopted in `.9` (`DialogAction.IsEnabled = false`); pair profile-delete-dialog-seoulpop-dark shows the alert (progress — not accepted). Neither build draws Delete dimmed. |
| Section spacing, row insets and plain list style (released: plain list; Next: inset card) | Settings, Appearance, Vocabulary, Skills, Minimal Pairs, Library Resources, Import Content | `App/ApplicationScene.Library.cs`, `Features/Settings/SettingsView.cs`, `Features/LearningResources/LearningResourcesView.cs` | `Form`, `List` | API adopted in `.10` (`ListStyle = "plain"` on Vocabulary, Resources, Skills, Minimal Pairs; Settings and the Library home are grouped in the source and stay grouped); pairs p10-resources-list-seoulpop-dark, p10-vocab-scrolled-seoulpop-dark, p10-skills-list-seoulpop-dark and p10-minimal-pairs-swipe-seoulpop-dark show the change (progress — not accepted). Row surface color and the card look of the released Resources rows still differ. |
| `TextField` text alignment (released: values trailing) | Profile, Register, Resource detail | `Features/Settings/*` profile fields, `Features/LearningResources/LearningResourceFieldsView.cs` | `SettingsPagesComponents.cs` | API adopted in `.10`; pairs p10-profile-seoulpop-dark and p10-resource-detail-seoulpop-dark show the change (progress — not accepted). Register: not captured. |
| Underline on `StyledText`, scroll-to anchor, double-tap accessibility action | Reading | `Features/Activities/ReadingScreen.cs` | `ReadingComponent.cs:9-16` | API adopted in `.10`; pair p10-reading-seoulpop-dark shows the footer divider only (progress — not accepted). Underline, double-tap and scroll-to are not verified (no vocabulary words and no audio in the test passage). The viewport-width slider stays open. |
| Divider view | Appearance, Minimal Pairs create | source `Divider` rows | separator rows | API adopted in `.10` (`Divider` with `ColorLight`/`ColorDark` in Reading and Scene); pair p10-reading-seoulpop-dark shows the change (progress — not accepted). |
| System search field and navigation subtitle | Vocabulary list, Skills, Minimal Pairs | `App/ApplicationScene.Library.cs`, `Features/Vocabulary/*` | `VocabularyListComponent.cs`, `SkillsComponents.cs`, `MinimalPairsComponents.cs` | API adopted in `.8`. The search placement and behavior still differ; see "Package `.8` pairs". |
| Completed plan card: title struck through at 0.75 opacity | Study dashboard | `Features/Dashboard/PlanCardView.cs:36` | `DashboardSections.cs:257` | API adopted in `.9` (`Strikethrough`, `Opacity`); pairs dashboard-seoulpop-dark, -light, -dark-150 and dashboard-sketchy-dark show the change (progress — not accepted). |
| Pinned footer, waveform, flow layout | Reading, Shadowing | `Features/Activities/ShadowingScreen.cs`, `Features/Activities/ReadingScreen.cs` | `ReadingComponent.cs`, `ShadowingComponent.cs` | API adopted in `.9` (`BottomInset`, `Waveform`, `Flow`); pairs reading-seoulpop-dark and shadowing-seoulpop-dark show the footer and flow (progress — not accepted). The waveform shows only when audio loads; the isolated API speech endpoint fails, so the waveform is not verified. |
| Sideways badge row | Vocabulary word | source `HorizontalGrid` | `VocabularyWordComponent.cs:655` (`HScroll`) | API adopted in `.8`; no new pair captured. |
| File importer (document picker) for a vocabulary file | Resource add/edit, Import Content | `Features/LearningResources/LearningResourcesCoordinator.cs:285-302` (`ChooseFile`), `:497-525` (`OnSheetDismissed`), `:615-637` (`OnFileImporter*`), `:1506-1533` (`ImportVocabularyFileAsync`); `App/ApplicationScene.cs:700-703,766-767` (`Views.FileImporter`) | `ResourceFormComponent.cs`, `NextResourcesBrowser.cs` | API adopted in `.11`; pairs p11-file-import-picker and p11-file-import-txt-result show the change (progress — not accepted). The source opens the chooser in the bulk sheet `onDismiss`; Next `Sheet.Dismissed` fires only for a user dismiss, so Next closes the sheet and presents the chooser in one update. |
| `TextField` submit callback | Resource quick-add words | `Features/LearningResources/LearningResourcesCoordinator.cs:381,399` | `ResourceFormComponent.cs` | API adopted in `.10` (`TextField.Submitted`) for Scene, Quiz and Register; pairs p10-scene-return-* show the change (progress — not accepted). The quick-add words field is a page search; it still needs a search submit callback (not in `.10`). |
| Scroll closes the keyboard | Resource form | `Features/LearningResources/LearningResourceView.cs:228` | `ResourceFormComponent.cs` | API adopted in `.11`; pairs p11-resource-scroll-dismiss-keyboard and p11-resource-scroll-dismiss-dragged show the change (progress — not accepted). |
| One-line text (`StyledText.LineLimit`) | YouTube Import titles, YouTube Channel video rows | `Features/Import/YouTubeImportView.cs:137,392`, `Features/Import/YouTubeChannelView.cs:262` | `YouTubeImportComponent.cs`, `YouTubeChannelComponent.cs` | API adopted in `.13`; pairs youtube-history-rows-n13-seoulpop-dark/-light and youtube-channel-videos-n13-seoulpop-dark show the change (progress — not accepted). |
| Switch without a visible label (`Toggle.LabelsHidden`) | YouTube Import video rows, YouTube Channel video rows | `Features/Import/YouTubeImportView.cs:155`, `Features/Import/YouTubeChannelView.cs:255` | `YouTubeImportComponent.cs`, `YouTubeChannelComponent.cs` | API adopted in `.13`; pair youtube-channel-videos-n13-seoulpop-dark shows the change (progress — not accepted). VoiceOver not checked. |
| Fixed maximum width, centred (`WithFlexibleWidth(max, Center)`) | Matching, Cloze, Translation, Number Drill, Writing, Flashcards, Word Association, Quiz, Minimal Pairs | `Features/Activities/*Screen.cs` | `MaxWidth` + `FlexibleWidth` + `FrameAlignment = "center"` | API adopted in `.15`; pair p15-wordassoc-summary-seoulpop-dark shows the change (progress — not accepted). The wide caps have no visible effect on the phone; iPad not verified. On `.16` the Matching tiles fill the height (`Surface.Title`; see "Package `.16` pairs"). |
| Merge all / Resolve centered | Vocabulary duplicates | `Features/Vocabulary/VocabularyDuplicatesView.cs:91` | `VocabularyDuplicatesComponent.cs` | marker removed in the `.8` adoption; no new pair captured. |

Not ported on Next yet (product scope, not a runtime gap):

- Study toolbar calendar, wand and refresh (`Features/Dashboard/DashboardView.cs:107,117`).
  The "Welcome" line now shows only at 768 pt and wider (see "Study statistics
  pairs"). The Today's Plan / Choose My Own switch and the
  Study Insight card are on Next since slice 8B part 2 (progress — not accepted).
- Library split view on iPad (`App/ApplicationScene.Library.cs:42-76`; Next
  `.11` has `SplitView`), the Library error row
  (`App/ApplicationScene.Library.cs:145`), and the Resources Study This leading
  swipe (`Features/LearningResources/LearningResourcesView.cs:388`). YouTube Import, YouTube Channel, the Create Pair and
  YouTube Quick add tiles and `OpenImportedWord` are on Next since the slice 5
  leftovers (progress — not accepted).
- Sam: the iPad inspector column (see "Slice 7 pairs (Sam)"). The notices bell,
  Notifications sheet and toast are on Next (see "Sam Notices pairs"; progress —
  not accepted).
- Vocabulary Recent lookups toolbar item (`VocabularyListComponent.cs:128`).

Data and timing differences (not styling):

- Reading and Shadowing: the isolated API speech endpoint fails
  (`HttpRequestException`), so both builds show the audio failure notice.
- Voice & Quiz light: the voice list can show "Loading..." for a short time.
- Old bridge: after a theme change it can stop with "Index out of range". The
  preference is still saved. Next does not show this.
- Theme `flatly` dark draws picker values in a low-contrast tint in both builds
  (source palette).
