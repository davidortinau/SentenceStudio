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
   - **Android done (branch `parity-android-3`).** `AndroidSliceShell.Reading.Compose.cs` and
     its `.Passage`, `.Player` and `.WordPanel` parts draw the shared presenter state: scenes,
     speakers and paragraphs in a lazy list, the current line followed by the audio, tap a
     speaker or a paragraph mark to play from it, line by line, a translation under a line on
     request (the target text stays), the word panel ("In this text", "Hear it", the stage) beside
     the text at the iOS rule (700 dp wide, and on a phone 500 dp high; a phone is smallest width
     under 600 dp) and a bottom sheet otherwise, a player that folds to play/pause while the
     learner scrolls on, text size, speed and Sam in the top bar. The platform-free decisions are
     `AndroidReadingLayout.cs` (tests in `AndroidReadingLayoutTests.cs`,
     `AndroidReadingContractTests.cs`). The Android player now applies the speed
     (`AndroidAudioPlayerFactory`: `PlaybackParams`, kept while paused because setting it starts
     the player). Differences from iOS: the sheet is drawn, with no scrim or drag to close
     (close button or Back); a double tap on a word plays its sentence, with no TalkBack action for it yet.
5. **Study page redesign on both (L each).** iOS `StudyBoardComponent.cs` and
   `NativeStudyBoard` (tiles, marks, filters, `FocusOnOpen`). Recent Self study combinations are
   written only by `NativeDashboardPresenter.StudyDay.cs:102`: the web must write them too.
   Video Watching joins the activity list (`NativeDashboardPresenter.ChooseOwn.cs:11-24`).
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
