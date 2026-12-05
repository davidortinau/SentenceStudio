# iOS parity progress: old bridge (before) and Next `.6`-`.9` (after)

Status: every pair in this file is **progress — not accepted**. Visual and
behavioral parity with the released app is not achieved. Only Captain accepts
parity. Each section lists the differences that were found, from the pairs and
from the old source.

## Method

- BEFORE: the released old-bridge iOS head, reference commit `001c7f55`, Debug,
  `iossimulator-arm64`.
- AFTER: this branch on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.6` (theme
  pairs), `.7` (dialog, menu and secure-field pairs) and `.8` (swipe, search,
  toast, text editor and signed-out pairs) and `.9` (the pairs listed in
  "Package `.9` pairs"; they replace the earlier after images of the same
  name), Debug,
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
| Vocabulary search, typed query | [pair](vocab-search-seoulpop-dark-pair.png) | Old: the search field stays at the bottom, the navigation bar stays, filter icon is filled. Next (iOS 26 searchable): the field moves to the top and the navigation bar hides. | progress — not accepted |
| Vocabulary search, filter token | [pair](vocab-search-token-seoulpop-dark-pair.png) | Old: the filter is a query text (`status:learning`). Next: a token; selecting it dismisses the keyboard and clears the typed text. | progress — not accepted |
| Vocabulary word, mnemonic editor | [pair](vocab-word-mnemonic-seoulpop-dark-pair.png) | Old: the page scrolls so the editor and its text stay above the keyboard; the editor has no placeholder. Next: the keyboard covers most of the editor; the editor background and inset differ. Before has typed text; after is an empty editor on an existing word (no change saved). | progress — not accepted |
| Vocabulary delete dialog | [pair](vocab-delete-dialog-seoulpop-dark-pair.png) | Both show a popover with Cancel hidden. Old: the first delete threw `ObjectDisposedException` (old-build bug). | progress — not accepted |
| Minimal Pairs create | [pair](minimal-pairs-create-seoulpop-dark-pair.png) | Old: inline title, Create button enabled look differs, divider rows. Next: large title, fields in cards, Create disabled until two words. Old dismisses the keyboard after a word is selected; Next keeps it up. | progress — not accepted |
| Minimal Pairs created | [pair](minimal-pairs-created-toast-seoulpop-dark-pair.png) | Old: no toast shows, although the source has a toast layer (`App/ApplicationScene.Library.cs:489-511`). Next: green capsule toast over the Focus/Mixed picker, no "{Kind}:" prefix, no close button. Next list: inset card and row card; old: plain list. | progress — not accepted |
| Minimal Pairs list | [pair](minimal-pairs-list-seoulpop-dark-pair.png) | As above, without the toast. | progress — not accepted |
| Minimal Pairs row swipe | [pair](minimal-pairs-swipe-seoulpop-dark-pair.png) | Old: red circle with a trash icon and a "Delete" caption below. Next: red capsule with icon and "Delete" title; the row content is clipped at the leading edge. Next swipe button has no accessibility label (source "Delete {label}") and id `<key>.swipe.delete` (source `{id}.delete`). | progress — not accepted |
| Minimal Pairs delete dialog | [pair](minimal-pairs-delete-dialog-seoulpop-dark-pair.png) | Old: no title, centered message. Next: title "Confirm Delete", left-aligned message, Delete drawn in the accent color. | progress — not accepted |
| Minimal Pairs deleted | [pair](minimal-pairs-deleted-seoulpop-dark-pair.png) | Old: no toast. Next: "Pair deleted." toast over the empty-state text; the empty page shows an inline title after delete, a large title on first open. | progress — not accepted |
| Skills list | [pair](skills-seoulpop-dark-pair.png) | Both: inline title "Skill Profiles" with "4 skill profile(s)", filter and + toolbar. Old: plain list with bold titles. Next: inset card, regular-weight titles. Swipe tint: Next `DangerButtonFill`, source `Danger`. | progress — not accepted |
| Sign In | [pair](signin-seoulpop-dark-pair.png) | Old: centered large logo, bold "SentenceStudio", large centered heading, no card; Sign In is a small left capsule. Next: header card row with a small gray logo, regular text and a divider; Sign In is a full-width row with an arrow. Old secure-field dots are black on the dark card; Next dots are white. | progress — not accepted |
| Register (validation) | [pair](register-seoulpop-dark-pair.png) | Old: values aligned to the right of labels, eye icon in the accent color, taller rule card; the eye toggle clears the Password field; the page does not scroll the rules above the keyboard. Next: values follow labels, gray eye icon, different rule inset. After shows Password "a" and Confirm "aa", so it has an extra "Passwords do not match." row. Return: old dismisses; Next moves focus first, a second Return dismisses. A tap outside does not dismiss the keyboard in either build. | progress — not accepted |
| Forgot password | [pair](forgot-password-seoulpop-dark-pair.png) | Old: centered header, no card; Send Reset Link is a small left capsule with dark text. Next: header card, full-width button in a card with white text. | progress — not accepted |
| Onboarding, welcome | [pair](onboarding-welcome-seoulpop-dark-pair.png) | Old: centered "Welcome" title with no card, secondary subtitle color, Get Started without a card and with dark text. Next: title in a card, aligned left, primary subtitle color, Get Started in a card with white text; step dots spaced wider (8 vs source 4). | progress — not accepted |
| Onboarding, native language | [pair](onboarding-language-seoulpop-dark-pair.png) | Old: Next button near the center, apart from Back; title without a card. Next: Next beside Back; title in a card. | progress — not accepted |

Other behavioral differences found during the `.8` journeys:

- Logout: the old build stays on the Profile page until a relaunch; Next goes
  to Sign In at once.
- Navigation push and pop: both builds use the system push; on Next, Library
  tab re-selection keeps the pushed page (old build not checked).
- Vocabulary row swipe: the leading Study swipe of the source is not on Next
  (Choose My Own is not ported).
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
| [profile-seoulpop-dark](profile-seoulpop-dark-pair.png) | inline title, theme page background, Picker `SystemFont` | Text field values: leading on Next, trailing on released (no `TextField` alignment API). The Save toolbar color differs (accent on Next, white on released). | progress — not accepted |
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
| [scene-gallery-seoulpop-dark](scene-gallery-seoulpop-dark-pair.png) | `Sheet`, `PhotosPicker`, gallery grid of `ByteImage` tiles | Next sheet shows a drag indicator; the source does not. Header glyphs (select, close) are smaller and closer together. "Choose Photo" is a system capsule on Next; the source is the FilledSecondary button with the theme radius. The URL row is 8 pt higher on Next. | progress — not accepted |
| [scene-grading-seoulpop-dark](scene-grading-seoulpop-dark-pair.png) | Grade replaced by an outlined `Surface` with `Progress`; `TextField.Focused = false` closes the keyboard | The row height is the same, but the spinner is above the center: `Progress` with no title still renders an empty label line (runtime `Views.g.swift:1802`, `ProgressView(model.title)`). The New scene glyph is smaller. | progress — not accepted |
| [scene-result-seoulpop-dark](scene-result-seoulpop-dark-pair.png) | result card, `More` toggle | **Different states.** Before: the reference build got HTTP 500 from the local grade endpoint and shows the source error banner ("Could not grade your description. Please try again."). After: Next got a real AI grade (95%) and shows the result card. The two result layouts are not compared. | progress — not accepted |
| scene-typing (`scene-typing-seoulpop-dark-after.png`, after only) | `BottomInset`, keyboard avoidance | No before image. On the reference build the input bar was seen to rise above the keyboard; Next does the same. | progress — not accepted |
| scene-empty (`scene-empty-seoulpop-dark-after.png`, after only) | empty gallery and empty image state | No before image. | progress — not accepted |
| [video-loaded-seoulpop-dark](video-loaded-seoulpop-dark-pair.png) | `WebView` (`Html` + `BaseUrl`, `Referer`, `AllowedHosts`, `InlineMedia`, `Height`), Open in YouTube | The source embed was still black at capture time (no thumbnail yet); Next shows the YouTube thumbnail and controls. Embed height and the title row are the same within 1-2 pt. | progress — not accepted |
| [video-transcript-seoulpop-dark](video-transcript-seoulpop-dark-pair.png) | transcript card, Show/Hide toggle with `MinHeight` 44 | Transcript text wraps at about 75% of the card width on both builds. Next header was 44 pt after the fix; small differences remain in the Hide glyph size. | progress — not accepted |

Behavior seen during the slice 4 journeys:

- Push and pop use the system transition on both builds.
- The gallery opens as a system sheet on both builds; Next adds the drag indicator.
- PhotosPicker: the iOS 26 grid runs out of process. A pick added the photo to
  the gallery through the real `SceneImageService`. Cancel was not checked.
- Grade: the keyboard closes on Next when Grade is tapped. A tap outside the
  field and a scroll do not close the keyboard on Next (not compared on the source).
- Return in the field grades on the source (`OnSubmit`); on Next Return does
  nothing, because `TextField` has no submit callback (runtime gap).
- The field clears after a grade on both builds (presenter behavior).
- Results are in memory only on both builds.
- Video: the source has no transcript seek, so `Script`/`ScriptRequest` is not
  used. Inline play started on the simulator and the frame advanced once;
  sustained playback is not verified (simulator limit, device check needed).
- After Back from Scene or Video, the Next tab bar is hidden (pre-existing; also
  after Reading). Relaunch restores it.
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
| [library-home-seoulpop-dark](library-home-seoulpop-dark-pair.png) | grouped rows with count values, Quick add `VGrid` | Next Quick add has 3 tiles; the source has 5 (Create Pair and YouTube Import are missing, `App/ApplicationController.Library.cs:183-195`). Row heights and tile padding differ by a few points. | progress — not accepted |
| [resources-list-seoulpop-dark](resources-list-seoulpop-dark-pair.png) | `Page` with `NavigationSubtitle`, `SearchEnabled`, toolbar `Menu` (filter), `SwipeActions` (Delete) | The source is a plain list; Next draws the rows in one grouped inset card (no plain list style on `Form`/`List`). The filter is a toolbar `Menu` on Next; the source opens a filter panel. The title truncates on Next when a filter is active. | progress — not accepted |
| [resources-list-seoulpop-light](resources-list-seoulpop-light-pair.png) | as above | As dark. | progress — not accepted |
| [resources-filter-seoulpop-dark](resources-filter-seoulpop-dark-pair.png) | toolbar `Menu` with Picker sections | Source: filter panel/sheet with type and language selectors. Next: a system menu. The selected values and the filter behavior (presenter) are the same. | progress — not accepted |
| [resource-detail-seoulpop-dark](resource-detail-seoulpop-dark-pair.png) | `Form`, `TextField`, `TextEditor`, `Picker` with `SystemFont`, inline title | Field values are leading on Next; the source draws them trailing (no `TextField` alignment). Grouped section spacing differs. The Save tint is the system tint. | progress — not accepted |
| [resource-detail-seoulpop-light](resource-detail-seoulpop-light-pair.png) | as above | As dark. | progress — not accepted |
| [resource-add-seoulpop-dark](resource-add-seoulpop-dark-pair.png) | new-resource form | The file row (`native.resources.form.vocabulary.file`) is not on Next: there is no file importer node. | progress — not accepted |
| [resource-add-error-seoulpop-dark](resource-add-error-seoulpop-dark-pair.png) | validation notice section | The same presenter message. The notice section is a grouped card on Next. | progress — not accepted |
| [resources-saved-seoulpop-dark](resources-saved-seoulpop-dark-pair.png) | status rows in the list | Next shows "Sync: Pending" and the feedback line as grouped rows above the list; the source shows them in the plain list header. | progress — not accepted |
| [resource-delete-seoulpop-dark](resource-delete-seoulpop-dark-pair.png) | `ConfirmationDialog` (Delete tinted with `DangerButtonFill`) | On iPhone both builds show a popover from the trash button. After Delete, Next shows the change 4-6 s later (the presenter delete and sync); during that time the form stays visible. | progress — not accepted |
| [import-content-seoulpop-dark](import-content-seoulpop-dark-pair.png) | `Form`, `TextEditor`, `Picker`, `Progress` | Step layout is close; grouped spacing differs. No file importer (Choose File is not on Next). | progress — not accepted |
| resources-empty (`resources-empty-seoulpop-dark-after.png`, after only) | empty state with a filter that matches nothing | No before image. | progress — not accepted |
| resources-search (`resources-search-seoulpop-dark-after.png`, after only) | `SearchText`, `SearchChanged` | No before image. The search field moves to the top after a pull-down on Next. | progress — not accepted |
| resource-edit (`resource-edit-seoulpop-dark-after.png`, after only) | edit form with typed changes | No before image. | progress — not accepted |
| import-preview (`import-preview-seoulpop-dark-after.png`, after only) | preview rows | No before image. After Preview, the Content Type and Delimiter pickers show as disabled on Next. | progress — not accepted |
| import-result (`import-result-seoulpop-dark-after.png`, after only) | Import Complete section | No before image. | progress — not accepted |
| resources-deleted (`resources-deleted-seoulpop-dark-after.png`, after only) | list after a delete | No before image. | progress — not accepted |
| youtube-import (`youtube-import-seoulpop-dark-before.png`, before only) | not ported | YouTube Import and YouTube Channel (`Features/Import/YouTubeImportView.cs`, `Features/Import/YouTubeChannelView.cs`) are not on Next. | progress — not accepted |

Behavior seen during the slice 5 journeys:

- Push and pop use the system transition. During a push on Next both pages show
  side by side for a short time.
- After Back to the Library home, the Next tab bar can stay hidden
  (pre-existing). A relaunch restores it.
- Search: the field shows at the top after a pull-down on Next.
- Keyboard: Return in the quick-add words field does nothing on Next; the
  source adds the words (`Features/LearningResources/LearningResourcesCoordinator.cs:381,399`,
  `OnSubmit(SubmitAddWords)`). Scroll does not close the keyboard on Next (the
  source uses `ScrollDismissesKeyboard.Interactively`,
  `Features/LearningResources/LearningResourceView.cs:228`).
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
  (`App/ApplicationScene.Library.cs:59-76`, not ported), the file importer,
  YouTube import, Study This leading swipe, `OpenImportedWord`.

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

## What still differs

Runtime gaps (each needs a Next API; no UIKit work-around is used):

| Difference | Screens | Source | Next | Needed API |
|---|---|---|---|---|
| Large navigation title; source uses an inline title | all pushed pages | `App/ApplicationScene.Activities.cs:73,212` (`WithInlineNavigationTitle`) | all `Page`/`Form`/`Scroll` titles | API adopted in `.9` (`TitleDisplayMode = "inline"`); pairs appearance-*, settings-*, voice-quiz-*, profile-seoulpop-dark show the change (progress — not accepted). `ThemedTitle` is not used: the released titles use the system font (appearance-sketchy-dark). |
| Picker/Toggle row labels and the segmented Picker in the theme font; released uses the system font | Voice & Quiz, Profile, Appearance, Vocabulary filters, Skills, Minimal Pairs | old bridge `Views.Picker`/`Toggle` labels | `SystemFont = true` on each Picker and Toggle | API adopted in `.9`; pairs voice-quiz-sketchy-dark and appearance-sketchy-dark show the change (progress — not accepted). |
| Icon-only button with an accessibility label | Shadowing Play | `Features/Activities/ShadowingScreen.cs:335` | `ShadowingComponent.cs` (Symbol, no Title, `AccessibilityText`) | API adopted in `.9`; pair shadowing-seoulpop-dark shows the change (progress — not accepted). VoiceOver not checked. |
| Profile delete alert: Delete is disabled in the source | Profile | `Features/Settings/*` profile delete alert | `SettingsPagesComponents.cs:41` | API adopted in `.9` (`DialogAction.IsEnabled = false`); pair profile-delete-dialog-seoulpop-dark shows the alert (progress — not accepted). Neither build draws Delete dimmed. |
| Section spacing, row insets and plain list style (released: plain list; Next: inset card) | Settings, Appearance, Vocabulary, Skills, Minimal Pairs, Library Resources, Import Content | `App/ApplicationScene.Library.cs`, `Features/Settings/SettingsView.cs`, `Features/LearningResources/LearningResourcesView.cs` | `Form`, `List` | Runtime request: a list style (`plain`), section spacing and row insets on `Form`/`List`. Not in `.9`; the runtime worktree has uncommitted `Form.ListStyle` work. |
| `TextField` text alignment (released: values trailing) | Profile, Register, Resource detail | `Features/Settings/*` profile fields, `Features/LearningResources/LearningResourceFieldsView.cs` | `SettingsPagesComponents.cs` | Runtime request: `TextField` alignment. |
| Underline on `StyledText`, scroll-to anchor, double-tap accessibility action | Reading | `Features/Activities/ReadingScreen.cs` | `ReadingComponent.cs:9-16` | Runtime requests (not in `.9`). |
| Divider view | Appearance, Minimal Pairs create | source `Divider` rows | separator rows | Runtime request: `Divider`. |
| System search field and navigation subtitle | Vocabulary list, Skills, Minimal Pairs | `App/ApplicationScene.Library.cs`, `Features/Vocabulary/*` | `VocabularyListComponent.cs`, `SkillsComponents.cs`, `MinimalPairsComponents.cs` | API adopted in `.8`. The search placement and behavior still differ; see "Package `.8` pairs". |
| Completed plan card: title struck through at 0.75 opacity | Study dashboard | `Features/Dashboard/PlanCardView.cs:36` | `DashboardSections.cs:257` | API adopted in `.9` (`Strikethrough`, `Opacity`); pairs dashboard-seoulpop-dark, -light, -dark-150 and dashboard-sketchy-dark show the change (progress — not accepted). |
| Pinned footer, waveform, flow layout | Reading, Shadowing | `Features/Activities/ShadowingScreen.cs`, `Features/Activities/ReadingScreen.cs` | `ReadingComponent.cs`, `ShadowingComponent.cs` | API adopted in `.9` (`BottomInset`, `Waveform`, `Flow`); pairs reading-seoulpop-dark and shadowing-seoulpop-dark show the footer and flow (progress — not accepted). The waveform shows only when audio loads; the isolated API speech endpoint fails, so the waveform is not verified. |
| Sideways badge row | Vocabulary word | source `HorizontalGrid` | `VocabularyWordComponent.cs:655` (`HScroll`) | API adopted in `.8`; no new pair captured. |
| File importer (document picker) for a vocabulary file | Resource add/edit, Import Content | `Features/LearningResources/LearningResourcesCoordinator.cs:285-302` (`ChooseFile`), `:497-525` (`OnSheetDismissed`), `:615-637` (`OnFileImporter*`), `:1506-1533` (`ImportVocabularyFileAsync`); `App/ApplicationScene.cs:700-703,766-767` (`Views.FileImporter`) | `ResourceFormComponent.cs`, `ImportContentComponent.cs` (no file row) | Runtime request: a `FileImporter` node (`IsPresented`, allowed content types, `Selected(byte[], fileName)`, `Dismissed`). No UIKit work-around and no placeholder row is used. |
| `TextField` submit callback | Resource quick-add words | `Features/LearningResources/LearningResourcesCoordinator.cs:381,399` | `ResourceFormComponent.cs` | Runtime request: `TextField.Submitted`. |
| Scroll closes the keyboard | Resource form | `Features/LearningResources/LearningResourceView.cs:228` | `ResourceFormComponent.cs` | Runtime request: `ScrollDismissesKeyboard` on `Form`/`Scroll`. |
| Merge all / Resolve centered | Vocabulary duplicates | `Features/Vocabulary/VocabularyDuplicatesView.cs:91` | `VocabularyDuplicatesComponent.cs` | marker removed in the `.8` adoption; no new pair captured. |

Not ported on Next yet (product scope, not a runtime gap):

- Study toolbar calendar, wand and refresh (`Features/Dashboard/DashboardView.cs:107,117`),
  the Today's Plan / Choose My Own switch (`:49`) and the Study Insight card
  (`Features/Dashboard/PlanInsightView.cs`). Next shows a "Welcome" line.
- Library Quick add: Create Pair and YouTube Import tiles
  (`App/ApplicationController.Library.cs:183-195`); YouTube Import and YouTube
  Channel (`Features/Import/YouTubeImportView.cs`, `Features/Import/YouTubeChannelView.cs`).
  The Resources row and the other Quick add tiles are on Next since slice 5.
- Library split view on iPad (`App/ApplicationScene.Library.cs:59-76`), the
  Library error row (`App/ApplicationScene.Library.cs:145`), the Resources
  Study This leading swipe, and opening an imported word (`OpenImportedWord`).
- Settings Sam coach row (`Features/Settings/SettingsView.cs:282`) and the Sam tab.
- Vocabulary Recent lookups toolbar item (`VocabularyListComponent.cs:128`).

Data and timing differences (not styling):

- Reading and Shadowing: the isolated API speech endpoint fails
  (`HttpRequestException`), so both builds show the audio failure notice.
- Voice & Quiz light: the voice list can show "Loading..." for a short time.
- Old bridge: after a theme change it can stop with "Index out of range". The
  preference is still saved. Next does not show this.
- Theme `flatly` dark draws picker values in a low-contrast tint in both builds
  (source palette).
