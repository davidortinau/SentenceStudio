# iOS theme parity: old bridge (before) and Next `.6`/`.7` (after)

## Method

- BEFORE: the released old-bridge iOS head, reference commit `001c7f55`, Debug,
  `iossimulator-arm64`.
- AFTER: this branch on `Microsoft.SwiftUI.Next 0.2.0-next.20261204.6` (theme
  pairs) and `.7` (dialog, menu and secure-field pairs), Debug,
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

| Screen | seoulpop dark | seoulpop light | sketchy dark | flatly dark | seoulpop dark 150% |
|---|---|---|---|---|---|
| Study dashboard | [pair](dashboard-seoulpop-dark-pair.png) | [pair](dashboard-seoulpop-light-pair.png) | [pair](dashboard-sketchy-dark-pair.png) | [pair](dashboard-flatly-dark-pair.png) | [pair](dashboard-seoulpop-dark-150-pair.png) |
| Library (tab bar) | [pair](library-seoulpop-dark-pair.png) | [pair](library-seoulpop-light-pair.png) | [pair](library-sketchy-dark-pair.png) | [pair](library-flatly-dark-pair.png) | [pair](library-seoulpop-dark-150-pair.png) |
| Voice & Quiz | [pair](voice-quiz-seoulpop-dark-pair.png) | [pair](voice-quiz-seoulpop-light-pair.png) | [pair](voice-quiz-sketchy-dark-pair.png) | [pair](voice-quiz-flatly-dark-pair.png) | [pair](voice-quiz-seoulpop-dark-150-pair.png) |
| Vocabulary list | [pair](vocab-list-seoulpop-dark-pair.png) | [pair](vocab-list-seoulpop-light-pair.png) | [pair](vocab-list-sketchy-dark-pair.png) | [pair](vocab-list-flatly-dark-pair.png) | [pair](vocab-list-seoulpop-dark-150-pair.png) |
| Appearance | [pair](appearance-seoulpop-dark-pair.png) | [pair](appearance-seoulpop-light-pair.png) | [pair](appearance-sketchy-dark-pair.png) | [pair](appearance-flatly-dark-pair.png) | [pair](appearance-seoulpop-dark-150-pair.png) |
| Vocabulary quiz | [pair](quiz-seoulpop-dark-pair.png) | [pair](quiz-seoulpop-light-pair.png) | | | |
| Reading | [pair](reading-seoulpop-dark-pair.png) | [pair](reading-seoulpop-light-pair.png) | | | |
| Shadowing | [pair](shadowing-seoulpop-dark-pair.png) | [pair](shadowing-seoulpop-light-pair.png) | | | |
| Settings | [pair](settings-seoulpop-dark-pair.png) | [pair](settings-seoulpop-light-pair.png) | | | |
| Profile | [pair](profile-seoulpop-dark-pair.png) | [pair](profile-seoulpop-light-pair.png) | | | |
| Skills | [pair](skills-seoulpop-dark-pair.png) | [pair](skills-seoulpop-light-pair.png) | | | |
| Skill edit | [pair](skill-edit-seoulpop-dark-pair.png) | [pair](skill-edit-seoulpop-light-pair.png) | | | |
| Vocabulary word | [pair](vocab-word-seoulpop-dark-pair.png) | [pair](vocab-word-seoulpop-light-pair.png) | | | |
| Vocabulary duplicates | [pair](vocab-duplicates-seoulpop-dark-pair.png) | [pair](vocab-duplicates-seoulpop-light-pair.png) | | | |
| Minimal Pairs | [pair](minimal-pairs-seoulpop-dark-pair.png) | [pair](minimal-pairs-seoulpop-light-pair.png) | | | |

Other AFTER evidence (no BEFORE pair):

- `dashboard-seoulpop-dark-150-after-relaunch.png`: 150% is kept after the app
  is installed again and started again.
- `quiz-graded-seoulpop-dark-after.png`: graded quiz tiles keep the Success and
  Danger fill (R12 closed).
- `appearance-sketchy-light-150-after-relaunch.png`,
  `appearance-seoulpop-light-150-after.png`: the `.5` Appearance journey.

Not captured: readiness, register, forgot password and onboarding. They need a
signed-out app or a new account.

## Dialogs, menus and secure fields (`.7`)

All in Seoul Pop, Dark, 100%. Each pair is before (old bridge) on the left and
after (Next `.7`) on the right.

| State | Pair | Result |
|---|---|---|
| Vocabulary filter menu open | [pair](vocab-filter-menu-seoulpop-dark-pair.png) | Same items: Sort, one submenu per filter, Clear All. |
| Vocabulary filter Status > Known applied | [pair](vocab-filter-applied-seoulpop-dark-pair.png) | Both show "no words match"; Clear All restores 100 words. |
| Vocabulary select mode, ellipsis menu | [pair](vocab-select-menu-seoulpop-dark-pair.png) | Same Set Status, Set Language, Add Tags and Delete. |
| Vocabulary bulk delete dialog | [pair](vocab-bulk-delete-dialog-seoulpop-dark-pair.png) | Same popover; a tap outside cancels and keeps the word. |
| Vocabulary word delete dialog | [pair](vocab-delete-dialog-seoulpop-dark-pair.png) | Same popover; a tap outside cancels and keeps the word. |
| Skill edit delete dialog | [pair](skills-delete-dialog-seoulpop-dark-pair.png) | Same dialog; Cancel keeps the skill; Delete removed a throwaway skill. |
| Profile delete alert | [pair](profile-delete-dialog-seoulpop-dark-pair.png) | Same alert; Cancel closes it. Delete was not confirmed. |
| Sign-in password revealed | [pair](signin-reveal-seoulpop-dark-pair.png) | The old build shows "Save Password?" on Show; Next keeps one field and shows no prompt. Sample text only. |

Each state was opened on both builds. iOS 26 shows a confirmation dialog as a
popover, in both builds.

## What matches

On every captured screen, these now match the released app:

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
| Picker/Toggle row labels use the theme font; the source shows them in the system font (visible in Sketchy) | Voice & Quiz, Profile, Vocabulary filters | old bridge `Views.Picker`/`Toggle` labels | Theme `FontName` applies to every label | a per-control font opt-out, or keep as an accepted improvement (Captain to decide) |
| Icon-only button with an accessibility label | Shadowing Play, Quiz prompt info | `Features/Activities/ShadowingScreen.cs:335`, `Styling/SourceUiStyle.cs:217` | `ShadowingComponent.cs:168` ("Play" title), `QuizComponent.cs` ("Learning Details") | Button accessibility label |
| Profile delete alert: Delete is disabled in the source; it looks enabled and only closes the alert (the old build also draws it enabled) | Profile | `Features/Settings/*` profile delete alert | `SettingsPagesComponents.cs:32` | `IsEnabled` on `DialogAction` |
| System search field and navigation subtitle ("100 word(s)", "4 skill profile(s)") | Vocabulary list, Skills, Minimal Pairs | `App/ApplicationScene.Library.cs`, `Features/Vocabulary/*` | `VocabularyListComponent.cs:51,59`, `SkillsComponents.cs:28`, `MinimalPairsComponents.cs:120,128` | `Searchable`, navigation subtitle |
| Completed plan card: title struck through at 0.75 opacity | Study dashboard | `Features/Dashboard/PlanCardView.cs:36` | `DashboardSections.cs:220` | `StyledText` strikethrough, view opacity |
| Pinned footer, waveform, stacked buttons, flow layout | Reading, Shadowing | `Features/Activities/ShadowingScreen.cs`, `Features/Activities/ReadingScreen.cs` | `ReadingComponent.cs:9-18`, `ShadowingComponent.cs:9-15` | `BottomInset`, waveform, `StackingWhenTooWide`, flow layout |
| Sideways badge row | Vocabulary word | source `HorizontalGrid` | `VocabularyWordComponent.cs:650` | `HorizontalGrid` |
| Merge all / Resolve centered | Vocabulary duplicates | `Features/Vocabulary/VocabularyDuplicatesView.cs:91` | `VocabularyDuplicatesComponent.cs:14` | centered row (CenteredRow) |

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
