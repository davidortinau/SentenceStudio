# Parity with the iOS head: plan (December 2026)

What the Android head and the web/MAUI Razor UI need to match the native iOS head, from two
read-only audits of `main` at `3fb95e5a` (2026-12-17). Sizes: S under a day, M 1-3 days, L more.
Nothing here was run; each item names where to start. Decisions are in Squad state
("Parity decisions", 2026-12-17).

## Decisions (Captain, 2026-12-17)

- The web/MAUI Study page follows the iOS redesign, and drops Today's Insight, Struggling with,
  Focus areas and the dashboard vocabulary stats as iOS did.
- Android gets password change and account deletion on Profile, through the same server path
  as iOS. Deletion destroys data: review before it ships.
- Android tablet layouts are tested on a tablet the Captain provides (from 2026-12-18); foldable
  layouts on an emulator. The installed API 36 image and the `pixel_9_pro_fold` /
  `pixel_10_pro_fold` and `pixel_tablet` device profiles in
  `/Users/Shared/sstudio-tools/android-sdk` are enough; no download needed.

## Order

1. **Quick wins (S each).**
   - Hidden quiz choices reveal after the chosen delay: web `VocabQuiz.razor:773-776` (reads
     no `HideChoicesRevealDelayMs`); Android has the switch only
     (`AndroidSliceShell.Settings.Compose.cs`, `AndroidSliceShell.Quiz.cs:200`); iOS
     `ScheduleChoicesReveal`, `QuizSettingsComponent.cs:131-158`.
   - Android Study recovery: refused plan card (`LaunchActivityCardAsync`,
     `OpenActivityCardPageAsync`, `OpenQuizCardAsync`), Regenerate's `PlanNotice`
     (`AndroidSliceShell.cs:325-329`), reload and sync nudge on return to the app (iOS
     `AppController.Shell.cs:61-110`; Android `MainActivity.cs:65`).
   - Web Reading speed is stored but not applied (`Reading.razor:652-659`;
     `TimestampedAudioManager.TrySetPlaybackRate`).
   - MAUI Import hidden below 768 px (`ImportContent.razor:15`, `PageHeader.razor:41`).
   - English-only text: `Onboarding.razor:365`, `ImportContent.razor:182`,
     `MediaImport.razor:660,743`; `MediaImport.razor:137` marks every track selected;
     `Translation.razor:269` fixes Korean.
   - Web word editor Check Translation (`VocabularyTranslationCheck.cs` is already shared).
   - Android quiz on wide screens (640 pt column, 2x2 short options; iOS a045ed7a).
2. **Done: web/MAUI Study language switch, "Add a language" and the per-language start view
   (M).** Built on branch `parity-web-2` (`docs/settings-by-language.md`, "Web and MAUI: the
   Study language switch"); the rules are `StudyLanguageChoices` in Shared. The plan was: the
   rules are in `src/SentenceStudio.Native` (`NativeStudyBoard.Languages/AddableLanguages`,
   `NativeStudyStart`, `NativeDashboardPresenter.Starter.cs`), which the Razor UI cannot
   reference: move the platform-free parts to Shared or AppLib first. The switch must call
   `LearnerDeviceSettings.ApplyAsync`. Then the web Profile can drop Target Language.
3. **Library row actions on both (M each).** Delete and Study This on Resources and Vocabulary
   rows; Skills search, archive view, Archive/Restore (iOS `ResourcesListComponent.cs:320-336`,
   `VocabularyListComponent.cs:420`, `SkillsComponents.cs:28-75`; backport B82).
4. **Reading redesign.** Android M (presenter state is shared; drawing only); web/MAUI L (move
   the parser from `src/SentenceStudio.Native/Activities/Reading/` first).
5. **Study page redesign on both (L each).** iOS `StudyBoardComponent.cs` and
   `NativeStudyBoard` (tiles, marks, filters, `FocusOnOpen`). Recent Self study combinations are
   written only by `NativeDashboardPresenter.StudyDay.cs:102`: the web must write them too.
   Video Watching joins the activity list (`NativeDashboardPresenter.ChooseOwn.cs:11-24`).
   **Web/MAUI part done** (branch `parity-web-3`):
   - Shared rules: the platform-free rules moved to Shared:
     - `StudyBoardRules` (`Services/Progress`): tiles, marks, filters, availability, `FocusOnOpen`;
     - `StudyDayData` (`Data`): today's counts, and the Recent read and write;
     - `StudyVideos` (`Services`): the learner's playable videos.

     `NativeStudyBoard`, `NativeDashboardPresenter.StudyDay.cs` and `NativeVideoChooser` now
     forward to them. Every client writes Recent through `StudyDayData.RecordSelfStudyAsync`.
   - `Index.razor` follows the iOS board:
     - header: the language switch with the one-line summary; today's pill sits beside it and
       wraps under it below 700 px;
     - Guided and Self study focus cards (`StudyGuidedCard`, `StudySelfStudyCard`, with the
       Tom Select pickers inside the card). The day starts on Guided; Self study is kept for
       that day under `StudyFocus:<owner>`;
     - Recent (`StudyRecentList`);
     - one Activities card (`StudyActivitiesCard`): 15 tiles, numbered rings, minutes left,
       the filter, and a picker for the learner's videos (`StudyVideoPicker`);
     - from 700 px wide the focus column sits beside the Activities card.

     Removed: Today's Insight, the plan and progress cards, the vocabulary stats, Numbers
     mastery, the greeting and the `DashboardMode` preference. Refresh is removed on the web
     only; the MAUI apps keep it until item 8's Sync now.
   - The styles are in `SentenceStudio.UI/wwwroot/css/app.css`, because neither host links the
     scoped-CSS bundle.
   - Checked:
     - `StudyBoardTests`: 17 tests, with Recent on SQLite for two owners;
     - two native tests;
     - Chromium on a session stack at 1280 and 390 px, light and dark, English and Korean.

   **Android part done** (branch `parity-android-4`), on the same Shared rules through the
   presenter (`ShowsBothFocuses`):
   - `AndroidSliceShell.StudyBoard.cs` (commands) and `AndroidSliceShell.StudyBoard.Compose.cs`
     (drawing):
     - header: the language switch, the one-line summary, today's pill (with the streak) beside
       it or under it;
     - Guided and Self study focus cards; the Guided card keeps the plan's loading, empty,
       waiting-for-sync and error states and the refused-card notice;
     - Recent, written before every Self study quiz or activity start;
     - one Activities card: 15 tiles with Material icons (drawables in `Resources/drawable/`),
       numbered rings, minutes left, the group filter (a dropdown), and Video Watching's
       picker (a bottom sheet);
     - from 700 dp the 300 dp focus column sits beside the Activities card. The layout rules
       are in `NativeAdaptiveLayout` (`StudyBoardSideBySide`, `StudyHeaderStacked`,
       `StudyTileColumns`), ready for item 7's two halves.
   - Removed: the Today / Choose My Own buttons, Today's Insight, the plan and progress cards
     and the activity catalog toggle. The app bar shows the page title; the language heads
     the board.
   - The stored focus is now the Shared day value: a learner who had "Choose My Own" saved
     opens on Guided once.
   - Checked:
     - `AndroidStudyBoardContractTests` (13) and `NativeAdaptiveLayoutTests`;
     - emulator on a session stack, phone and 2560x1600 at density 320, English and Korean,
       light and dark: Guided's next step opens the quiz; Self study pick, Matching, Recent
       shows it and recalls it after a restart; filter; the video sheet (empty); Spanish
       switch; French start view.
6. **Android Profile: password change and account deletion (M).** iOS
   `AppController.Profile.cs:200,233`; Android `AndroidSliceShell.Profile.Compose.cs:11-12`.
7. **Android tablet and foldable layouts (L).** Library split view, Study in two halves, Reading
   side panel; check the Compose binding's WindowManager support first.
8. **Later:** Sam's sync notices on Android (M; `NativeNoticeCenter`), MAUI Sync now and pending
   notice (M), Android error look and on-phone app log (M), old automation IDs and the TalkBack
   disabled state (S each), web/MAUI Conversation voice mode (L).

## Open checks

- Android fixes never run on a device: Shadowing seek (dfecc9c9), quiz term with surrounding
  spaces (c3b189e9), quiz round with no words left (1563ef97), quiz Cancel after an ungradable
  sentence (b5e93622). Run them in the first Android session.
- MAUI apps not run on a device since settings by language step 3.
- MAUI device preferences not per learner: Reading speed and size, dashboard mode, resources
  view, Diary font size.
- Where the web is ahead of iOS (Feedback page, Harvest in Settings, Resources grid view):
  iOS may want them; not decided.
