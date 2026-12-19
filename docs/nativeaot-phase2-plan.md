# NativeAOT data plan: phase 2 plan

Phase 2 of `docs/nativeaot-data-plan-2026-12.md` ends with **every query a native app needs, tested
on real SQLite, and the simulation test green**. This document is its first step: what still
reaches EF Core when the iOS app is built with `-p:NativeDataLayer=Device`, where each piece
moves, how the work splits, and what the simulation test is. Written 2026-12-19 on branch
`nativeaot-data-phase0` at 67ddbc2d.

## How the device build is put together today

- `src/SentenceStudio.Native.iOS/NativeServices.cs:67-76` skips `AddNativeOwnerSqlite` under
  `DEVICE_DATA`, so **no `ApplicationDbContext` is registered**. Anything that resolves it, or an
  EF repository that opens one, throws at the moment it is used, not at startup.
- The EF repositories are still registered (`NativeServices.cs:87-97`: `UserProfileRepository`,
  `LearningResourceRepository`, `SkillProfileRepository`, `UserActivityRepository`,
  `StreamHistoryRepository`, `VocabularyProgressRepository`, `VocabularyLearningContextRepository`,
  `VocabularyProgressService`) and so are the slice's (`NativeSliceRegistration.cs:58-60, 80-81,
  105, 109, 127, 130`). Presenters that take them in a constructor resolve fine and fail on first
  query.
- Already replaced by device code (`src/SentenceStudio.Native/Device/*Registration.cs`): the five
  store interfaces, Study queries, activity sessions, plan build queries and the plan service,
  quiz queries, quiz attempts, quiz learner writes (Mark Known etc.), `IProgressService`, sync,
  and the post-login router.
- **Android has no device build yet.** `DEVICE_DATA` is defined only by the iOS head's project;
  `src/SentenceStudio.Native.Android/AndroidServiceHost.cs:92` registers EF, and `:207`, `:214`
  open the context. Because the features live in the shared `SentenceStudio.Native` project, the
  work below serves Android too; phase 4 adds the switch to the Android head.
- **The device schema has 17 of the 33 synced tables** (`DeviceData/Schema/001_initial.sql`).
  Missing: `UserActivity`, `NumberAttempt`, `WordAssociationScore`, `MinimalPair`,
  `MinimalPairSession`, `MinimalPairAttempt`, `DiaryEntry`, `VocabularyLookup`, `SceneImage`,
  `Conversation`, `ConversationChunk`, `ConversationMemoryState`, `ConversationScenario`,
  `MonitoredChannel`, `VideoImport`, `VocabularyDuplicateDecision`.

## What still reaches EF, by feature

Counted as places that resolve, inject or open EF (a constructor parameter of an EF repository
type, a `GetRequiredService` of one, or an `ApplicationDbContext`). Uses of the constant
`UserProfileRepository.ActiveProfileIdKey` are not counted; they need only that constant to move.
Paths are under `src/SentenceStudio.Native/` unless they start with `Native.iOS/`.

| Feature (`docs/feature-map.md`) | Reaches | Device store it moves behind | Change kinds it writes |
|---|---:|---|---|
| Sign-in, onboarding, profile, settings, skills | 13 | `IUserProfileStore`, `ISkillProfileStore`, `IVocabularyProgressStore` | `profile.update`, `row.upsert` (SkillProfile, LearnerSetting) |
| Study, dashboard, activity log, library counts | 5 | `INativeStudyQueries` (extend) | none (reads) |
| Quiz: sentence mode | 3 | `INativeQuizSentenceCommitter`, `ILearningResourceStore` | `vocabulary.attempt` |
| Library: resources and vocabulary | 29 | new `DeviceResourceStore : INativeResourceStore` | `resource.*`, `vocabulary.*`, `phrase.setParts`, `row.upsert` (ExampleSentence) |
| Lookups | 2 | new `IVocabularyLookupStore` | `row.upsert` (VocabularyLookup) |
| Import (text, YouTube) | 4 | `DeviceResourceStore` | `resource.create`, `vocabulary.create`, `resource.link` |
| Activities (14) | 74 | shared device answer path (below) plus per-activity stores | `vocabulary.attempt`, `history.add`, `row.upsert` |
| Debug preview fixture | 2 | a device-SQL seeder | none |
| **Total** | **132** | | |

### Sign-in, onboarding, profile, settings, skills (13)

| Place | Reach | Moves to |
|---|---|---|
| `NativeAuthPresenter.cs:22` | `SkillProfileRepository` (constructor) | `ISkillProfileStore` |
| `NativeAuthPresenter.cs:29` | `UserProfileRepository? profileWrites` | `IUserProfileStore` writes |
| `Native.iOS/Platform/NativeProfileAuthService.cs:124` | `ApplicationDbContext` (profile exists?) | `IUserProfileStore`; the device build already has `DeviceProfileBootstrap` |
| `Native.iOS/App/AppController.Onboarding.cs:47` | `UserProfileRepository` | `IUserProfileStore` |
| `Native.iOS/App/AppController.Profile.cs:62, 304, 305` | `UserProfileRepository`, `VocabularyProgressRepository` | `IUserProfileStore`, `IVocabularyProgressStore` |
| `Native.iOS/App/AppController.LanguageSettings.cs:40` | `UserProfileRepository` | `IUserProfileStore` |
| `Features/Profile/ProfileCoordinator.cs:70` | `UserProfileRepository` | `IUserProfileStore` |
| `Features/Settings/LanguageSettingsCoordinator.cs:115` | `UserProfileRepository` | `IUserProfileStore` |
| `Features/Settings/LearningModeSetting.cs:18, 19` | `VocabularyProgressRepository`, `UserProfileRepository` | `IVocabularyProgressStore`, `IUserProfileStore` |
| `Features/Skills/SkillsCoordinator.cs:72` | `SkillProfileRepository` | `ISkillProfileStore` |

### Study, dashboard, activity log, library counts (5)

| Place | Reach | Moves to |
|---|---|---|
| `Native.iOS/App/AppController.Study.cs:95` | `UserProfileRepository` | `IUserProfileStore` |
| `Native.iOS/App/AppController.StudyBoard.cs:281` | `UserProfileRepository` | `IUserProfileStore` |
| `Features/ActivityLog/ActivityLogReader.cs:35` | `ApplicationDbContext` | `INativeStudyQueries` (activity log read; needs `UserActivity` on the device) |
| `Features/NativeLibraryCounts.cs:26, 30` | `ApplicationDbContext`, `SkillProfileRepository` | `INativeStudyQueries` |

`EfNativeStudyQueries.cs` and the EF branch of `NativePlanLeaseFactory.cs:39` and
`Adapters/NativePlanCreationAdapter.cs:38` are already bypassed on the device build; they go in
phase 6.

### Quiz: sentence mode (3)

On the device build the sentence grader and committer are the `Unavailable*` stand-ins
(`Device/DeviceQuizRegistration.cs:27-30`), so sentence questions are off.

| Place | Reach | Moves to |
|---|---|---|
| `Adapters/NativeQuizSentenceGrader.cs:28` | `LearningResourceRepository` | `ILearningResourceStore` |
| `Adapters/NativeQuizSentenceAttemptCommitter.cs:31, 56` | `ApplicationDbContext` | a device committer beside `Device/Quiz/DeviceQuizAttemptCommitter.cs` |

### Library: resources and vocabulary (29)

`INativeResourceStore` is implemented once, by `Adapters/NativeResourceStore*.cs` on EF. It is
the largest single piece.

| Place | Reach |
|---|---|
| `Adapters/NativeResourceStore.cs:37, 50, 89` | list, detail, save |
| `Adapters/NativeResourceStore.Generation.cs:37, 51, 115` | AI-generated vocabulary saved into a resource |
| `Adapters/NativeResourceStore.SmartLists.cs:62` | **refreshes smart lists on the device**; on the device build it must only read them (the server owns smart lists, Captain 2026-12-19) |
| `Adapters/NativeResourceStore.TranslationCheck.cs:27` | translation check |
| `Adapters/NativeResourceStore.Vocabulary.cs:86, 96` | add, remove words |
| `Adapters/NativeResourceStore.VocabularyBrowser.cs:27, 29, 34, 88, 194, 238, 267, 293, 383, 410` | Vocabulary browser: list, filters, word detail, edit, delete, merge, mark |
| `Adapters/NativeResourceStore.VocabularyCleanup.cs:34, 42, 123, 187, 192` | duplicate cleanup and merge |
| `Adapters/NativeResourceStore.VocabularyExamples.cs:160, 199` | example sentences |
| `Native.iOS/App/AppController.Library.cs:80` | `SkillProfileRepository` |
| `NativeResourceStudyHistory.cs:35` | `ResourceStudySummaryService` (EF) |

Moves to a new `Device/Library/DeviceResourceStore.cs` implementing `INativeResourceStore`. Its
writes go out as `resource.create|delete|link|unlink`, `vocabulary.create|delete|merge|mark`,
`phrase.setParts` and `row.upsert` of `ExampleSentence`. A refused change brings back the
server's rows, as the sync client already handles.

### Lookups (2)

`Features/Lookups/RecentLookupsCoordinator.cs:66` and `Native.iOS/App/AppController.Lookups.cs:34`
take `VocabularyLookupRepository`. They move to a new `IVocabularyLookupStore` with a device
implementation (`row.upsert` of `VocabularyLookup`; the server's rule keeps the earlier
`FirstLookedUpAt`).

### Import (4)

`Adapters/NativeContentImport.cs:89, 105` and `Adapters/NativeYouTubeImport.cs:49, 126`. Import
creates a resource and its words in one step, so it should go out as one `resource.create` plus
`vocabulary.create` with links, through `DeviceResourceStore`. Channels and the import history
already go through the API.

### Activities (74)

Most activities repeat two writes after an answer:

- **The answer row.** `UserActivityRepository` resolved per answer (Cloze `Activities/Cloze/NativeClozePresenter.cs:27`, Translation `…/Translation/NativeTranslationPresenter.cs:341`, Writing `…/Writing/NativeWritingPresenter.cs:499`, Scene `…/Scene/NativeScenePresenter.cs:570`, Word Association `…/WordAssociation/NativeWordAssociationPresenter.cs:386`, Reading `…/Reading/NativeReadingPresenter.cs:32`, `Activities/NativeActivityRecords.cs`) → `history.add` of `UserActivity`.
- **The word's progress.** `IVocabularyProgressService` resolved per answer (the EF `VocabularyProgressService`) in Cloze, Matching, Translation, Writing, Scene, Word Association, Conversation, Shadowing → `vocabulary.attempt`.

So the first piece of work is one shared device answer path: a device
`IVocabularyProgressService` built on the quiz's existing committer
(`Device/Quiz/DeviceQuizAttemptCommitter.cs`, which already scores with
`VocabularyProgressService`'s static rules) plus a device `UserActivity` writer. With those two,
most activity reaches become a registration change.

| Activity | Reaches (file:line) | Other tables it needs |
|---|---|---|
| Cloze | `NativeClozePresenter.cs:27, 385`; `NativeClozeSentenceSource.cs:27, 28, 29, 146, 157` | none |
| Matching | `NativeMatchingPresenter.cs:24, 280, 375` | none |
| Translation | `NativeTranslationPresenter.cs:28, 29, 30, 341, 350, 579` | none |
| Writing | `NativeWritingPresenter.cs:25, 390, 499, 520, 553, 595` | `VocabularyLookup` (`:390`) |
| Reading | `NativeReadingPresenter.cs:31, 32, 39, 40, 41` | `VocabularyLookup`; `NativeReadingPresenter.Panel.cs:360` calls the static `ApplicationDbContext.StageOf` (move it to Shared, as `Device/Quiz/DeviceQuizRows.cs:178` notes) |
| Scene | `NativeScenePresenter.cs:28, 570, 591, 870`; `NativeSceneImageStore.cs:67, 124, 191` | `SceneImage` (photo upload is later work) |
| Word Association | `NativeWordAssociationPresenter.cs:28, 362, 386, 425, 459`; `NativeWordAssociationScores.cs:26, 46` | `WordAssociationScore` (`history.add`) |
| Conversation | `NativeConversationPresenter.cs:33, 583, 611`; `NativeConversationAi.cs:136` (`ScenarioRepository`) | `ConversationScenario` (read), `Conversation*` (not synced by v2 yet) |
| Shadowing | `NativeShadowingContent.cs:29, 30, 94`; `NativeShadowingAudio.cs:84` | `StreamHistory` (`IStreamHistoryStore` exists) |
| How Do You Say | `NativeHowDoYouSayPresenter.cs:26, 27` | `StreamHistory` |
| Minimal Pairs | `NativeMinimalPairsPresenter.cs:26`; `NativeMinimalPairStore.cs:35, 51, 70, 96, 144, 164, 190, 223` | `MinimalPair`, `MinimalPairSession` (`row.upsert`), `MinimalPairAttempt` (`history.add`) |
| Diary | `NativeDiaryStore.cs:25, 40, 52, 66, 100`; `NativeDiaryPresenter.cs:642` | `DiaryEntry` (`row.upsert`, per-day ID `de:`) |
| Number Drill | `NativeNumberDrillPresenter.cs:165, 590, 608, 619` (`NumberSessionService`, `NumberContentSeeder`, context) | `NumberAttempt` (`history.add`; the server folds mastery), `NumberMasteryProgress` (read, provisional) |
| Video Watching | `NativeVideoChooser.cs:25, 26`; `NativeVideoWatchingPresenter.cs:20, 21` (`VideoWatchingService`) | none beyond resources |

### Debug preview fixture (2)

`Native.iOS/Platform/NativePreviewFixture.cs:43, 116` seeds the Debug preview database through
EF. It needs a device-SQL seeder, or the preview surfaces stay EF-only and are excluded from the
device build.

### Out of scope for phase 2

`Adapters/NativeOwnerStores.cs` and `Adapters/NativeProgressIdentityReconciler.cs` are the
CoreSync build's owner databases and identity repair; they are removed in phase 6, not moved.

## Batches

**Batch 0 runs first, alone** (one Opus agent, because the others build on it):

- `DeviceData/Schema/002_*.sql`: the 16 missing tables, with the change-log and outbox columns
  the existing tables have. Today the pull skips rows of a table the device lacks
  (`DeviceData/Sync/DeviceSyncClient.cs:169-171`) and still moves its position past them, so the
  migration that adds tables must also make the next pull start again from the beginning for them.
- `Device/Progress/DeviceVocabularyProgressService.cs`: `IVocabularyProgressService` on device
  SQL, sharing scoring with `DeviceQuizAttemptCommitter`.
- `Device/History/DeviceHistoryWriter.cs`: `history.add` for `UserActivity`, `NumberAttempt`,
  `WordAssociationScore`, `MinimalPairAttempt`.
- Move `ActiveProfileIdKey` and `StageOf` out of the EF types into Shared, so code that needs only
  them stops naming an EF type.
- A test helper that opens a real device database and records the outbox, for the batches below.

**Then four batches in parallel** (Sonnet agents, each owning its files; registrations go in a
file of each batch's own under `Device/`, so no two batches edit the same registration file):

| Batch | Owns | Registration file |
|---|---|---|
| A. Profile and settings | `NativeAuthPresenter*.cs`, `Native.iOS/Platform/NativeProfileAuthService.cs`, `Native.iOS/App/AppController.{Onboarding,Profile,LanguageSettings,Study,StudyBoard}.cs`, `Features/{Profile,Settings,Skills}/*`, `Features/ActivityLog/*`, `Features/NativeLibraryCounts.cs`, `Device/Stores/*` | `Device/DeviceProfileRegistration.cs` |
| B. Library, lookups, import | `Adapters/NativeResourceStore*.cs` (read only; the new store replaces it), new `Device/Library/*`, `Features/Lookups/*`, `Native.iOS/App/AppController.{Library,Lookups}.cs`, `NativeResourceStudyHistory.cs`, `Adapters/NativeContentImport.cs`, `Adapters/NativeYouTubeImport.cs` | `Device/DeviceLibraryRegistration.cs` |
| C. Vocabulary-driven activities | `Activities/{Cloze,Matching,Translation,Writing,Reading,WordAssociation,Scene,Conversation,VideoWatching}/*`, `Activities/NativeActivityRecords.cs` | `Device/DeviceActivityRegistration.cs` |
| D. Activities with their own tables, quiz sentences, preview | `Activities/{MinimalPairs,Diary,NumberDrill,Shadowing,HowDoYouSay}/*`, `Adapters/NativeQuizSentence*.cs`, `Native.iOS/Platform/NativePreviewFixture.cs` | `Device/DeviceActivityTablesRegistration.cs` |

### Batch 0: done (2026-12-19)

What landed, and what the parallel batches build on:

- `DeviceData/Schema/002_history_and_activity_tables.sql`: the 16 tables (`UserActivity`,
  `NumberAttempt`, `WordAssociationScore`, `MinimalPair`, `MinimalPairSession`,
  `MinimalPairAttempt`, `DiaryEntry`, `VocabularyLookup`, `SceneImage`, `Conversation`,
  `ConversationChunk`, `ConversationMemoryState`, `ConversationScenario`, `MonitoredChannel`,
  `VideoImport`, `VocabularyDuplicateDecision`) and `_sync_catchup`. A device that pulled before
  copies only those tables once (`SyncPullRequest.Tables`), keeping its position for the rest and
  every queued change; the rule is in `docs/sync-contract.md` under the pull.
- `Device/Progress/DeviceVocabularyProgressService.cs` (`IVocabularyProgressService`),
  `DeviceAnswerScoring.cs` (one scoring path, also used by `DeviceQuizAttemptCommitter`) and
  `DeviceLearnerMarks.cs` (Mark Known, Practice again, Start over).
- `Device/History/DeviceHistoryWriter.cs`: `AddUserActivityAsync`, `AddNumberAttemptAsync`
  (folds provisional mastery as the server does), `AddWordAssociationScoreAsync`,
  `AddMinimalPairAttemptAsync`; each writes once, queues `history.add` and refuses another owner.
- `ActiveProfile.PreferenceKey` (Shared `Services/ActiveProfile.cs`) and
  `VocabularyKnownRule.StageOf` replace `UserProfileRepository.ActiveProfileIdKey` and
  `ApplicationDbContext.StageOf` in device code. Batches use the new names; the old ones forward.
- `tests/SentenceStudio.Native.Tests/Device/DeviceTestDatabase.cs`: a real device database in a
  temp folder, a switchable signed-in learner, `SeedLearnerAsync`, `OutboxAsync`,
  `ProvisionalAsync`.
- `tests/SentenceStudio.Sync.Simulation.Tests`: the simulation below, first version; CI runs it in
  the Api.Tests job.

**File ownership for the parallel batches.** `Native.iOS/NativeServices.cs` already calls
`AddDeviceAnswerStores()` and all four batch methods under `DEVICE_DATA`; no batch edits it.
Each batch registers only in its own file, which today is an empty stub:

| Batch | Registration method | File (only this batch edits it) |
|---|---|---|
| A | `AddDeviceProfileStores()` | `Native/Device/DeviceProfileRegistration.cs` |
| B | `AddDeviceLibraryStores()` | `Native/Device/DeviceLibraryRegistration.cs` |
| C | `AddDeviceActivityStores()` | `Native/Device/DeviceActivityRegistration.cs` |
| D | `AddDeviceActivityTableStores()` | `Native/Device/DeviceActivityTablesRegistration.cs` |

Batch 0's files are shared and read-only for the batches: `Device/DeviceAnswerRegistration.cs`,
`Device/Progress/*`, `Device/History/*`, `DeviceData/Schema/*`, `DeviceData/Sync/*`,
`Contracts/Sync/*`, `Api/Sync/V2/*` and `DeviceTestDatabase.cs`. A batch that needs a change
there (a history table the writer lacks, a new column) records it in its report rather than
editing it, so two batches never touch one file. New device code goes in a folder the batch owns:
A `Device/Profile/`, B `Device/Library/`, C `Device/Activities/`, D `Device/ActivityTables/`, with
tests under the same names in `tests/SentenceStudio.Native.Tests/Device/`. Batch A also owns
`Device/Stores/*` as the table above says. Each batch adds its simulation steps in a file of its
own in `tests/SentenceStudio.Sync.Simulation.Tests/` (`Steps.Profile.cs`, `Steps.Library.cs`,
`Steps.Activities.cs`, `Steps.ActivityTables.cs`); the shared `SyncSimulationTests.cs` gains them
when the batches are merged. `NativeReadingPresenter.Panel.cs` still calls
`ApplicationDbContext.StageOf`; batch C switches it.

A presenter that takes a concrete EF repository in its constructor changes to the store interface
(as phase 0 did for the plan builder), so the EF build keeps working through `AddEfStores`.

**Order.** Every batch is code shared by iOS and Android, so the order follows what the iOS app
shows first: A (sign-in and settings are on every launch), then B (Library is a tab), then C and
D. In parallel they can all run at once after batch 0. The simulation test (below) is written
during batch 0 and grows a step type with each batch.

**Done for each batch:** its reaches are gone from the device build. The check is a build test
that the device build resolves every presenter and calls one method of each without an
`ApplicationDbContext` registered. Every new query has a test on a real SQLite file. The EF build's
tests stay green, and Native, iOS and Android suites pass.

### Batches A-D: merged (2026-12-19)

Batches A-D merged into `nativeaot-data-phase0` with no conflicts, then:

- One word-add path (`DeviceActivityVocabulary` delegates to `DeviceResourceStore`) and one lookup
  writer (`DeviceVocabularyLookupRepository`); Choose My Own starts and discards its timer row on
  the device (`DeviceProgressService.StartAdHocSessionAsync`, `DiscardAdHocSessionAsync`).
- Server: `history.correct` for a Number Drill override after the answer was sent; answers to a
  merged-away word count for the keeper (`SyncWordMerge`, migration `20261220000000`, **needs the
  Captain's approval before production**); a minimal pair made again after its delete comes back;
  an older lookup keeps its earlier first time; a refused delete or merge sends back what the
  device's delete or merge changed.
- Device: owner checks. `DeviceStoreAccess`, `DeviceProgressService` and `DeviceProfileReads` serve
  only the signed-in learner. The EF build's `ExampleSentenceRepository`, `NumberContentSeeder`,
  `NumberSessionService` and `VideoWatchingService` are no longer registered on the device build;
  `DeviceActivityPresenterTests.Every_registered_service_resolves_without_an_application_db_context`
  resolves every registration with the EF repositories set to throw.
- The simulation found three more cases, fixed with tests (`DeviceRefusalTests`): a refused Mark
  Known left a progress row only on the device; a refused merge into a word deleted elsewhere lost
  the copy's link on the merging device; an offline answer to a word merged away elsewhere left
  device-only progress and stage changes.

Left: the Android skills screen still takes the concrete EF repository (Android registers EF
stores as scoped, phase 4); conversations still have no write rule (below).

## The simulation test

A new test project, `tests/SentenceStudio.Sync.Simulation.Tests`, run in CI with the existing
PostgreSQL service and locally against scratch PostgreSQL (`APP_OPERATION_PG_TEST_CONNECTION`).

**Setup.**
- The real API's sync endpoints in process (`WebApplicationFactory`) on a fresh scratch database,
  migrated.
- Two learners. Learner 1 has three devices; learner 2 has one, as the isolation check.
- Each device is a real `DeviceDatabase` file in its own temp folder, the real `DeviceOutbox`,
  `DeviceSyncClient` and device stores, over an `HttpClient` to the test server. Each device has
  its own clock, skewed by up to ±2 minutes.
- Seed: about 300 words, 3 resources, a skill and a profile on the server, pulled by every device.

**The run.** A seeded random generator takes 500 steps. Each step picks a device and one of:
- go offline or come online;
- sync (push then pull) when online;
- restart the device (close and reopen its database);
- lose a push response (the server applied it, the device didn't hear), so the next push resends;
- a learner action from the catalogue: answer a quiz word, mark Known, create, edit, delete or
  merge a word, link or unlink a word, create a resource, write or edit today's diary entry, make
  today's plan, add plan minutes, edit a profile field, look a word up, record an activity answer
  (one per `history.add` table).

The catalogue grows as each batch lands. A plain C# model of the learner's data, kept by the test,
applies each action as the rules in `docs/sync-contract.md` say it should end up: later edit wins
per field, deletes hide words and keep history, the first plan for a day stands, minutes add up
to 240.

**At the end**, every device comes online and syncs until a round moves nothing. Then:

1. Every device's synced rows equal the server's for that learner, column by column, apart from
   device-only columns.
2. Every answer made on any device exists exactly once on the server (`ContextId`,
   `history.add` IDs).
3. Calculated rows (progress, stage changes, number mastery) equal what the server derives from
   the history.
4. Editable rows equal the model's expected values.
5. A deleted word is hidden on the server and every device, and its answers are all still there.
6. One plan per learner, day and language; each item's minutes equal the model's sum.
7. Every outbox is empty, and nothing is left provisional.
8. Learner 2's device and rows are untouched by anything learner 1 did, and never received
   learner 1's rows.

**First version (batch 0).** Two learners, 3 + 1 devices, 300 words in 3 resources, 500 steps
of offline/online, sync, restart, a lost push answer, answering a word, Mark Known or Practice
again, an activity answer, a Number Drill answer, a Word Association round and a quiz setting
edit. It calls `DeviceSyncEndpoints` in process (through JSON, over each device's `HttpClient`)
rather than through `WebApplicationFactory`: the endpoints are what is under test, and the
sign-in in front of them is covered by the API tests. End checks 1, 2, 3 (progress attempts and
number mastery), 4 (the setting), 7 and 8 run. Still to come: device clocks skewed by ±2
minutes, word edits, deletes and merges with check 5 (batch B), and plans with check 6. The 20
seeds take about 40 seconds. Removing the device's write of pulled `NumberMasteryProgress` rows
makes seed 3 fail with "learner1-device1 NumberMasteryProgress differs from the server", so the
comparison catches a lost row.

**Since the merge of batches A-D**, one run takes every batch's steps (`Steps.*.cs`): profile and
skills, remembered words and lookups, diary and minimal pairs, and the library's creates, edits,
deletes and merges, including edits and answers on words deleted or merged on another device. End
checks 1-5, 7 and 8 run, with each batch's own checks (the lookup's earliest first time exactly).
Still to come: skewed clocks, and plans with check 6.

**Seeds.** CI runs 20 fixed seeds; a failure prints its seed and the step list, and a test
parameter replays one seed. A nightly run tries 200 new seeds. Target: 20 seeds in under 3
minutes.

## For the Captain

Nothing here needs a decision before work starts. Two things will, later:

- **Conversations.** `Conversation`, `ConversationChunk` and `ConversationMemoryState` are in the
  table registry but v2 has no write rule for them, and `ConversationMemoryState` has no writer at
  all (`docs/sync-table-inventory.md`). Batch C will keep conversations working on the device and
  list exactly what syncing them needs; whether a conversation's history follows you between
  devices is a product question for then.
- **Scene photos.** Uploading device photos to storage (his decision 5) needs a storage container
  in production, which waits for his go at deploy time.
