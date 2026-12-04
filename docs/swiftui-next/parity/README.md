# iOS parity progress: old bridge (before) and Next `.6`-`.8` (after)

Status: every pair in this file is **progress — not accepted**. Visual and
behavioral parity with the released app is not achieved. Only Captain accepts
parity. Each section lists the differences that were found, from the pairs and
from the old source.

## Method

- BEFORE: the released old-bridge iOS head, reference commit `001c7f55`, Debug,
  `iossimulator-arm64`.
- AFTER: this branch on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.6` (theme
  pairs), `.7` (dialog, menu and secure-field pairs) and `.8` (swipe, search,
  toast, text editor and signed-out pairs), Debug,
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
- Shadowing Play keeps a title; the source Play is icon-only.
- VoiceOver: the `ko-KR` speech voice (`SpeechLanguage`) and the swipe and
  toast announcements were not checked with VoiceOver on.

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
| Large navigation title; source uses an inline title | all pushed pages | `App/ApplicationScene.Activities.cs:73,212` (`WithInlineNavigationTitle`, 27 uses in `App/`) | all `Form`/`Scroll` titles | navigation title display mode (inline) |
| Large title and segmented Picker use the system font (Sketchy shows it most) | all titles; Appearance, Voice & Quiz, Skills, Minimal Pairs, Profile | `Styling/SourceUiTypography.cs` | `AppearanceComponent.cs:62`, `QuizSettingsComponent.cs:81`, `SkillsComponents.cs:61`, `MinimalPairsComponents.cs:258`, `SettingsPagesComponents.cs:328` | font for segmented Picker and the large title (known `.6` gap) |
| Picker/Toggle row labels use the theme font; the released app shows them in the system font (visible in Sketchy) | Voice & Quiz, Profile, Vocabulary filters, Skills, Minimal Pairs | old bridge `Views.Picker`/`Toggle` labels | Theme `FontName` applies to every label | Coordinator decision: system font, as in the released app. The runtime adds a per-control font opt-out in `.9`; until then the labels keep the theme font. |
| Icon-only button with an accessibility label | Shadowing Play, Quiz prompt info | `Features/Activities/ShadowingScreen.cs:335`, `Styling/SourceUiStyle.cs:217` | `ShadowingComponent.cs:168` ("Play" title), `QuizComponent.cs` ("Learning Details") | Button accessibility label |
| Profile delete alert: Delete is disabled in the source; it looks enabled and only closes the alert (the old build also draws it enabled) | Profile | `Features/Settings/*` profile delete alert | `SettingsPagesComponents.cs:32` | `IsEnabled` on `DialogAction` |
| System search field and navigation subtitle | Vocabulary list, Skills, Minimal Pairs | `App/ApplicationScene.Library.cs`, `Features/Vocabulary/*` | `VocabularyListComponent.cs`, `SkillsComponents.cs`, `MinimalPairsComponents.cs` | API adopted in `.8`. The search placement and behavior still differ; see "Package `.8` pairs". |
| Completed plan card: title struck through at 0.75 opacity | Study dashboard | `Features/Dashboard/PlanCardView.cs:36` | `DashboardSections.cs:220` | `StyledText` strikethrough, view opacity |
| Pinned footer, waveform, stacked buttons, flow layout | Reading, Shadowing | `Features/Activities/ShadowingScreen.cs`, `Features/Activities/ReadingScreen.cs` | `ReadingComponent.cs:9-18`, `ShadowingComponent.cs:9-15` | `BottomInset`, waveform, `StackingWhenTooWide`, flow layout |
| Sideways badge row | Vocabulary word | source `HorizontalGrid` | `VocabularyWordComponent.cs:655` (`HScroll`) | API adopted in `.8`; no new pair captured. |
| Merge all / Resolve centered | Vocabulary duplicates | `Features/Vocabulary/VocabularyDuplicatesView.cs:91` | `VocabularyDuplicatesComponent.cs` | marker removed in the `.8` adoption; no new pair captured. |

Not ported on Next yet (product scope, not a runtime gap):

- Study toolbar calendar, wand and refresh (`Features/Dashboard/DashboardView.cs:107,117`),
  the Today's Plan / Choose My Own switch (`:49`) and the Study Insight card
  (`Features/Dashboard/PlanInsightView.cs`). Next shows a "Welcome" line.
- Library Resources row and Quick add grid (`App/ApplicationScene.Library.cs:64,118,121`).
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
