# Parity with the iOS head: plan (December 2026)

What the Android head and the web/MAUI Razor UI need to match the native iOS head, from two
read-only audits of `main` at `3fb95e5a` (2026-12-17). Sizes: S under a day, M 1-3 days, L more.
Nothing here was run; each item names where to start. Decisions are in Squad state
("Parity decisions", 2026-12-17).

## Status (2026-12-18, 3:00 AM CST)

Every item below is done on the integration branch `parity-2026-12` (not pushed), except
web/MAUI Conversation voice, which is held (see below). Both code reviews of the combined change
(web/shared, native) found no high-severity bugs; their findings are fixed (`parity-fix-web`,
`parity-fix-native`). Full run on the merged branch: Native 2215, iOS 500, Android 579, UI 3045,
Unit 2731, WebApp 134, AppLib 237, all exit 0; Release WebApp and AppLib within the warning
baseline; code rules and feature map current; iOS simulator and Android Debug builds pass.

Held for the Captain:
- `parity-web-6`: web/MAUI Conversation voice mode, built and run with real speech, not merged:
  on 2026-11-06 the Captain kept voice native-only (`9a9c347f`). Merge or drop.
- `parity-api-1`: account deletion removes every owned row in one transaction
  (`docs/account-deletion.md`). Not merged: it changes production deletion. Decide: it also
  deletes other learners' rows that point at the deleted learner's words; access tokens stay
  valid up to 24 hours after deletion; production already holds orphaned rows from earlier
  deletions.

Not run anywhere: the MAUI apps (the MAUI Mac Catalyst head only builds with
`-p:ValidateSceneManifest=false`, MT7199, which predates this work), a real Android tablet,
TalkBack and VoiceOver speech, Reading audio (session stacks have no speech).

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
   **Web/MAUI done** (branches `parity-web-1`, `parity-web-5`): Skills (search, archive,
   Archive/Restore, Delete), Resources Delete, then Study on Resources and Vocabulary rows and
   Delete on Vocabulary rows. Study opens Study at `/?study=<ids>` (`StudyThisLink`); the page
   reads it once in the live circuit, chooses those of the resources Self study offers (the skill
   stays; none offered clears the resources, as iOS does), puts Self study in use and takes the
   query off the address. Checked: `LibraryRowStudyAndDeleteTests` (two owners), three
   `StudyBoardTests`, Chromium on a session stack in English and Korean at 1280 and 390 px.
   **Android done (branch `parity-android-2`):** a row menu on Resources and Vocabulary rows
   (Study, Delete that asks first naming the item; no Delete on smart resources) and on Skills
   cards (Archive or Restore, Delete); Skills search, an Active/Archived switch and Archive/Restore
   in the editor's menu. Run on an API 36 emulator in English and Korean, light and dark.
4. **Reading redesign.** Android M (presenter state is shared; drawing only). **Web/MAUI done**
   on branch `parity-web-4`: the parser, timing, playback cursor and word rules moved to
   `src/SentenceStudio.Shared/Reading/` (the native presenter uses them), and `Reading.razor`
   draws scenes, speakers and paragraphs with the followed line, the player, translations and
   the word panel (`docs/native-port-backports.md`, "Reading redesign"). Not run in the MAUI
   apps.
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
     mastery, the greeting and the `DashboardMode` preference. Refresh is removed on the web;
     the MAUI apps lost it too once Settings had Sync now (`parity-web-5`).
   - History is on Study's toolbar, as on iOS (`parity-web-5`): it opens `/activity-log`.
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
   **Done (branch `parity-android-2`):** `AndroidSliceShell.ProfileAccount.cs` through the shared
   `NativeAuthPresenter.ChangePasswordAsync` / `DeleteAccountAsync`, the iOS texts and checks.
   Run on a session stack with an account registered for the check: the new password signs in,
   the old one gets 401; after deletion the account, its profile and refresh tokens are gone and
   the other accounts' rows are unchanged. **Open (server, every client):** `DELETE
   /api/auth/account` (`AuthEndpoints.DeleteAccount`) removes coach and feedback data, the profile
   and the identity, but leaves the account's `LearningResource`, `SkillProfile`,
   `VocabularyWord`, `DailyPlan`, `DailyPlanCompletion` and `LearnerSetting` rows behind with an
   owner that no longer exists (seen on the session stack after the Android deletion).
7. **Android tablet and foldable layouts (L).** Library split view, Study in two halves, Reading
   side panel; check the Compose binding's WindowManager support first.
   **Done (branch `parity-android-5`), with the leftover Vocabulary on wide screens:**
   - Window and fold: the binding already carries `Xamarin.AndroidX.Window` 1.5.1.3 and
     `composer.CollectWindowLayoutInfo(activity)`; no new dependency. `AndroidSliceShell.Window.cs`
     reads the first fold through `JavaCast<IFoldingFeature>()` (the binding hands features over
     as `IDisplayFeature`, so a C# type test never matched) into the head-neutral
     `NativeWindowPosture` (`src/SentenceStudio.Native/NativeWindowPosture.cs`: width class,
     flat or half-open, hinge orientation and bounds in dp). Layout rules are in
     `NativeAdaptiveLayout` (`LibrarySplit`, `LibraryContentWidth`, `HalfSplit`, `StudyInHalves`,
     `ReadingSplitsAtHinge`, `VocabularyWide`, `VocabularyFilterColumnWidth`,
     `VocabularyCardColumns`).
   - Library split (`AndroidSliceShell.LibrarySplit.Compose.cs`): not on a phone, from 678 dp the
     Library list (320 dp) sits beside "Choose a place"; Resources, Vocabulary or Skills then take
     the list column (380 dp, down to 300; at the hinge on a book-held foldable) beside the open
     resource, word or skill or "Choose an item". Another row replaces the open one; a resource
     form holding edits refuses with `ResourceEdit_SaveBeforeOpeningAnother`. The tab bar stays;
     Back closes the editor, then the page. Two panes, not iOS's three columns; no selected-row
     highlight or Full screen button.
   - Study in two halves when half-open and not a new learner: the app bar and focus in the
     first half, Activities in the second, each scrolling, split at the hinge (book: side by
     side; tabletop: above and below). Flat wide windows keep the existing wide board.
   - Reading when half-open: the bar and text on the first side of the hinge, the word panel on
     the other (split at the hinge, not iOS's 60%, which is for a flat window).
   - Vocabulary: Filters is an icon at every width (phone sheet, or show/hide the filter column on
     a page from 768 dp, remembered); the column and the sheet start with Sort; one grid/list
     toggle; Recent lookups is an icon, so the title fits. The wide layout shows on a full-width
     page from 768 dp (phone landscape); in the split the list column is 380 dp and stays narrow.
   - Checked: `NativeWindowPostureTests`, `AndroidAdaptiveLayoutContractTests`, a coordinator
     test for replacing the open form; emulator `pixel_9_pro_fold` (API 36) on a session stack:
     flat, half-open book and tabletop, Release/R8 fold read, 2560x1600 at density 320, phone
     1080x2400 portrait and landscape, English and Korean. Not checked: light theme on the fold
     (the app's own theme setting was dark), a real tablet (the Captain's).
8. **Later:** Sam's sync notices on Android (M; `NativeNoticeCenter`, **done** on
   `parity-android-6`), MAUI Sync now and pending notice (M, **done** on `parity-web-5`, see
   below), Android error look and on-phone app log (M, **done** on `parity-android-6`), old
   automation IDs and the TalkBack disabled state (S each, **done** on `parity-android-6` but
   the Vocabulary IDs, which changed with the Vocabulary layout on `parity-android-5`, and a disabled row is
   read as its choice plus "Unavailable", not as a disabled control), web/MAUI Conversation voice
   mode (L; built on `parity-web-6` but held: the Captain kept voice native-only on 2026-11-06).

### Android notices, IDs, disabled segments, error look and app log (branch `parity-android-6`)

- Notices as on iOS, in Material form: a badge on Sam's tab and top-bar entry, a bell in Sam's
  header that shows the notices in place of the chat, a bottom sheet with the notices alone when
  Sam is unavailable (`TryOpenNoticesAlone`), and a snackbar (`native.notices.toast`) with View
  for an announced notice, in the signed-in shell only. `NoticeRules` moved from the iOS head to
  `src/SentenceStudio.Native/Notices` and is shared. IDs are the iOS ones
  (`native.sam.notifications`, `native.notices.*`, `native.notice.{key}.*`).
- Sam settings, Import and YouTube automation IDs follow the iOS names (backlog entries closed).
- A segment row that takes no tap is one node for TalkBack: the chosen value and "Unavailable"
  (`NativeCommon_Unavailable`). What the binding needs for the real disabled state is in the
  backlog ("Settings by language on Android").
- `StatusAlert` and the activity banners draw `MessageBlock`, the theme's alert colours; the app
  log is a file under `no_backup/Logs/SentenceStudio` (`docs/native-app-log.md`).
- Run on an API 36 phone emulator against a session stack, the API blocked from the emulator
  only (iptables): the sync notice raised after the fourth failed attempt (badge "1" on Sam's
  tab, snackbar "Changes waiting to sync" / View, card with Sync now and its failure line),
  resolved to "Synced" under Earlier once the API answered; English and Korean, dark and light.
  The log file had one header per process start. Not checked: TalkBack speaking the disabled row
  (injected taps do not move TalkBack's focus; the accessibility tree shows one node with the
  chosen value), the snackbar's View tap, tablets.

### MAUI Sync now and the sync notice (done, branch `parity-web-5`)

- `DeviceSyncStatus` (Shared) is registered only by the MAUI apps (`SentenceStudioAppBuilder`,
  not in the migration-validation mode); `SyncService` records each run in it for the learner
  signed in when it started (offline from `IConnectivityService`). The web registers none, so
  its Settings and layout show nothing.
- Settings has a Sync now card (`DeviceSyncSettings`, `settings-sync-now`): one
  `IRemoteSyncCompletion` run through `DeviceSyncNow` (one at a time, a second caller joins),
  the line under it from `SyncNowText` (Syncing, why it failed, Last synced). After a confirmed
  one `LearnerDeviceSettings.ApplyAsync` runs and the per-language cards are read again.
- `DeviceSyncNotice` under the header: "Changes waiting to sync" with the offline or server
  reason, Sync now and Close, until a sync confirms. The MAUI apps have no background retry, so
  the first failure is said (the native heads wait for the fourth). It cannot tell whether
  anything is actually waiting: MAUI keeps no pending-writes flag.
- The words are shared (`SyncNowText`, `SyncNoticeText`); `NativeSyncNowText` and
  `NativeSyncNotices` forward to them.
- Checked: `DeviceSyncNowTests` (UI, a fake MAUI sync), `DeviceSyncStatusTests` (Unit, with the
  real `SyncService`). The MacCatalyst head compiles only with `-p:ValidateSceneManifest=false`:
  under the 27.x SDK it stops at MT7199 (no `UIApplicationSceneManifest`), which is older than
  this work. No MAUI app was run.

## After main's device data layer, 2026-12-20

`origin/main` at `96b54a1c` (MAUI and native apps on plain-SQL device stores, sync v2) merged into
this branch (merge commit, no rebase). What changed so this branch's work runs on the new layer:

- **Study page (web and MAUI).** `Index.razor` no longer opens `ApplicationDbContext`. Its own
  reads and the Recent write go through a new `IStudyDayStore` (`Shared/Data/Stores/IStudyDayStore.cs`):
  `EfStudyDayStore` on the web (over `StudyDayData` and `StudyLanguageChoices`, registered by
  `AddEfStores`), `DeviceStudyDayStore` on a device (`Native/Device/Study`, registered by
  `AddSharedUiDeviceData`). The device SQL moved out of `DeviceNativeStudyQueries` into
  `DeviceStudyDayQueries`, which both use, so the shared page reaches no plan lease (the EF gate
  traced one). The Recent write queues a `row.upsert` of `SelfStudyRecent` (device-writable in
  `DeviceSyncTables`, row 15 of `docs/sync-table-inventory.md`). Starter words for "Add a
  language" come from `ILearningResourceAppStore.GenerateStarterVocabularyAsync` (new; shared
  `StarterVocabulary`, Scriban through `PromptModel`). The Video Watching picker (`StudyVideos`)
  reads `ILearningResourceStore` and the static video ID check.
- **Native Study screen.** `NativeDashboardPresenter` takes main's `INativeStudyQueries` for today's
  counts, Recent and the start view; the branch's shared rules (`StudyDayData.Today`,
  `StudyBoardRules.RecentShown`) stay.
- **MAUI Sync now.** The CoreSync `SyncService` is back to main's. `DeviceSyncStatus` is registered
  by `AddSharedUiDeviceData`; `ActiveProfileDeviceSync` (sync v2) records each run for the
  signed-in learner (offline from `IConnectivityService`; a run stopped by a sign-out or account
  switch records no outcome) and implements `IRemoteSyncCompletion`, which `DeviceSyncNow` runs.
  Tests moved from `DeviceSyncStatusTests` (Unit, CoreSync) to `ActiveProfileDeviceSyncFirstSyncTests`
  (Native).
- **Pages on store interfaces.** Profile, Reading (`IUserProfileAppStore`, `IVocabularyProgressStore`
  with `VocabularyKnownRule.StageOf`, the word clip cache on `IStreamHistoryPageStore`),
  Translation and VocabularyWordEdit take main's interfaces plus the branch's extra ones as
  interfaces. Library, Vocabulary and Skills delete and archive already called interface
  methods; on a device those queue `row.delete` (skills, resources) and `vocabulary.delete`
  (words, hidden, history kept), and archive a `row.upsert`, in main's stores.
- **Android.** Main's device data and sync monitor sit beside the branch's notices and shell log.
- Not changed: account deletion and password change on Android go to the API, as before.

Checked on the merged branch, all exit 0: Native 2434, iOS 500, Android 582, UI 3048, Unit 2733
(1 skipped), WebApp 134, AppLib 237, ReflectionFreeJson 6, Sync simulation 51 (on a scratch
PostgreSQL). The first full run had one Unit failure, the CoreSync status test this merge
retired; Native and Unit were run again after the move. WebApp and
AppLib Release within the warning baseline; code rules and feature map current. Builds: Android
head Debug, `scripts/ios-build.sh sim`, the iOS head with `-p:NativeDataLayer=Device`, MAUI iOS
Release `ios-arm64`.

Run: the web Study page on a session stack (`scripts/session-stack.sh`, seed `languages`) in
headless Chromium as e2e@test.local: the page loads with today's counts, the language switch goes
to Spanish and back, Study this (`/?study=`) chooses a resource, Vocabulary Quiz starts from Self
study, the `SelfStudyRecent` row is in PostgreSQL, and Recent lists it once another resource is
chosen; no console errors. Not run: the MAUI apps (Sync now on the MAUI path has only the tests
above), the native heads on a simulator or device after the merge.

## The sync notice says what is waiting (Captain, 2026-12-20)

"Make the notice more specific." Since main syncs about 3 seconds after each write, an offline
MAUI app fails a sync after every change, so the notice now says whether anything of the
learner's is actually waiting to reach the server.

- The count is the signed-in learner's rows in their own device database's `_sync_outbox`
  (`DeviceOutbox.PendingCountAsync`, through `Native/Device/Sync/DeviceWaitingChanges`), taken
  after each failed sync: by `ActiveProfileDeviceSync` into `DeviceSyncState.WaitingChanges` on
  the MAUI apps, and by `NativeSyncMonitor` into `NativeSyncStatus.WaitingChanges` on iOS and
  Android. A count that cannot be read is null (unknown), never a guessed zero.
- The rule is shared (`SyncNoticeText.BodyKey` / `Body` / `Shows`, `SyncNowText.Failure`):
  "Couldn't sync: you're offline." or "...the server isn't answering.", then "Nothing is waiting
  to sync.", "1 change is waiting..." or "{0} changes are waiting and will sync when you're back
  online / when the server answers." Korean counts with 건. Without a count the earlier wording
  stays.
- The notice shows only while something is waiting (or the count is unknown). With nothing
  waiting no work is at risk, and the MAUI apps would otherwise warn an offline learner after
  every sync attempt. On the native heads a notice already up is resolved ("Your changes
  reached the server", see the review fixes below) when a failed attempt finds nothing waiting. Settings' Sync now
  line says the same sentence, "Nothing is waiting to sync" included, on MAUI, iOS and Android.
  Sync now stays on the notice.
- Not changed: the line a native notice card shows after its own Sync now fails
  (`NoticeRules.SyncResultKey`) keeps the short reason; the card's body above it has the count.
- Tests: `DeviceSyncStatusTests` (Unit: 0, 1 and several, offline and server, English and Korean
  from the real resources), `ActiveProfileDeviceSyncFirstSyncTests` (Native: the count is the
  signed-in learner's only, with another learner's rows in both files), `NativeSyncNoticesTests`
  and `NativeSyncNowTextTests` (Native), `DeviceSyncNowTests` (UI: notice and Settings line,
  English and Korean, no notice with nothing waiting).

### Review fixes (2026-12-20)

- What waits is more than the outbox: the count adds the learner's Scene photos not uploaded
  yet (`SceneImage.Url LIKE 'native-scene-image:%'`, their own rows). While schema script 003's
  `_sync_backfill` still lists conversations to queue (queued only after the next good pull, and
  listed by table, not by row) the count is unknown (null), so the notice shows with the
  wording without a count.
- Failures that go on: after `SyncNoticeText.PersistentFailureAttempts` (10) failed attempts in
  a row the notice shows whatever the count, on MAUI, iOS and Android, saying "Couldn't get the
  latest changes from the server. Changes from your other devices may not be showing here yet."
  (offline: "Couldn't get the latest changes: you're offline. ..."). Ten is the reviewer's
  number, for the Captain to confirm.
- Push or pull: `DeviceSyncClient` marks a pull that fails after the server answered this sync's
  upload (`DeviceSyncFailure`, on the exception's `Data`, so catches by type keep working). The
  MAUI sync records `DeviceSyncOutcome.DownloadFailed`, the native readiness returns
  `NativeSyncOutcome.DownloadFailed`, and Settings, the notice and the notice card say the
  download wording instead of "the server isn't answering". A pull that fails with nothing
  pushed in that sync stays "the server isn't answering" (it may not be answering at all).
- A native notice ended by "nothing waits" while syncing still fails resolves as "Changes sent:
  Your changes reached the server. The app keeps trying to finish syncing.", not "Synced".
- The count stays current: a screen's confirmed sync and every new write clear it (unknown until
  the next attempt counts), `NativeSyncMonitor.SyncNowAsync` returns the count with the outcome
  (`NativeSyncAttempt`), and a write during a run of failures is tried after the settle wait
  (4 s) instead of the rest of a retry wait of up to a minute.
- Wording: one style ("Couldn't sync: you're offline.", "The server isn't answering."); Korean
  says "이 기기가 오프라인 상태입니다" and "다시 연결되면".
- Second review: a new write keeps the last attempt's count (the notice follows attempts, so it
  does not come back with every write while only the upload works); a write shortens a retry
  wait once per run of failures and never while offline, and a write before an attempt starts
  goes with that attempt; only photos the next sync would upload are counted (file present and
  an image, GUID ID, not refused this run; the rest are logged as a number); a pull that times
  out after the upload is a failed download (only the caller's own cancellation is not); a
  failed download with no connection left is offline on the native heads, as on MAUI.

## Open checks

- Android fixes never run on a device: Shadowing seek (dfecc9c9), quiz term with surrounding
  spaces (c3b189e9), quiz round with no words left (1563ef97), quiz Cancel after an ungradable
  sentence (b5e93622). Run them in the first Android session.
- MAUI apps not run on a device since settings by language step 3.
- MAUI device preferences not per learner: Reading speed and size, dashboard mode, resources
  view, Diary font size.
- Where the web is ahead of iOS (Feedback page, Harvest in Settings, Resources grid view):
  iOS may want them; not decided.
