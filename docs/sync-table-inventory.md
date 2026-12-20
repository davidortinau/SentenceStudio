# Sync table inventory (phase 1 input)

Written 2026-12-19 on branch `nativeaot-data-phase0`, for phase 1 of
`docs/nativeaot-data-plan-2026-12.md`. Read-only research: nothing was built or run. For every table
in `DeviceSyncTables.All` (`src/SentenceStudio.Api/Sync/V2/DeviceSyncTables.cs:20-61`, 33 tables) it
records who writes rows today and proposes the table's kind and write rule under the v2 protocol
(`docs/sync-contract.md`). Paths are under `src/` unless they start with `docs/` or `tests/`.
"Line" means the line of the write call; the enclosing method follows in parentheses.

## How writes reach PostgreSQL today

| Client | Path to PostgreSQL |
|---|---|
| WebApp | Direct. `SentenceStudio.WebApp/Program.cs:47` registers `ApplicationDbContext` on PostgreSQL and `:377` the shared services, so every shared repository write from a Razor page is a PostgreSQL write, seen by v2 through the change-log triggers |
| API | Direct: REST endpoints (profile, plans, channels, imports, `/api/v1/vocabulary/{wordId}/status` at `SentenceStudio.Api/Program.cs:1298`), Sam (`SentenceStudio.Api/Coach/Operations/Handlers/*`), startup backfills (`SentenceStudio.Api/Program.cs:590-623`), the CoreSync upload (`SentenceStudio.Api/Sync/NativeOwnerSyncProvider.cs:100`) and v2 push |
| Workers | Direct: `SentenceStudio.Workers/Worker.cs` (YouTube monitor), `SentenceStudio.Workers/PartOfSpeechBackfillWorker.cs` (AI part of speech) |
| MAUI and native heads (EF build) | The same shared repositories against the device's SQLite; CoreSync uploads the rows. CoreSync carries 35 tables (`SentenceStudio.Shared/SharedSyncRegistration.cs:18-67`): the 33 here plus `Challenge` and `VocabularyList`, which v2 does not carry. The native heads download `UserProfile` only (`SentenceStudio.Native/Adapters/NativeOwnerStores.cs:516`); some native writes go to the API instead (profile, onboarding, study settings, YouTube) |
| Native heads (device build, phase 0) | SQL in `SentenceStudio.Native/Device/`, queued in `_sync_outbox` (`SentenceStudio.DeviceData/Sync/DeviceOutbox.cs:20,38`) and sent to v2 push |

What v2 push does today (`SentenceStudio.Api/Sync/V2/DeviceSyncEndpoints.cs`):

- `row.upsert` (`:396-461`) is accepted only for the 6 tables marked `DeviceWritable`; anything
  else is refused at `:399-400`. It updates the named fields of a stored row or inserts a new row.
  It does **not compare timestamps**: a late push of an older offline edit overwrites a newer one.
  None of the five `*UploadMerge` rules is applied.
- There is **no delete kind**. A device cannot remove a row of any table through v2.
- `vocabulary.attempt` (`:343-390`) adds one `VocabularyLearningContext` and scores the word's
  `VocabularyProgress` with `VocabularyProgressService.ApplyAttemptScoring`. The `SaveChangesAsync`
  at `:388` also adds a `VocabularyStageChange` through the context's save hook
  (`SentenceStudio.Shared/Data/ApplicationDbContext.StageChanges.cs:86-115`).

## Summary

Kinds: **H** History (append only, a repeat ignored by ID), **E** Editable, **C** Calculated (the
server derives it; a device copy is provisional), **S** server-only (devices read it only).
"New kind" marks a table whose device writes need a change kind of their own, not `row.upsert`.

| # | Table | Owner path | v2 today | Proposed kind | Proposed rule | New kind |
|---|---|---|---|---|---|---|
| 1 | UserProfile | `Id` | read only | E | per field, last writer by change time; no device delete | `profile.update` |
| 2 | LearnerSetting | `UserProfileId` | writable | E | last writer by `UpdatedAt` (port `LearnerSettingUploadMerge`); reset is a value, not a delete | no |
| 3 | SkillProfile | `UserProfileId` | read only | E | per field by `UpdatedAt`; delete is a tombstone | no (`row.upsert` + `row.delete`) |
| 4 | LearningResource | `UserProfileId` | read only | E | per field by `UpdatedAt`; delete is a tombstone | `resource.create`, `resource.delete` |
| 5 | VocabularyWord | `UserProfileId` (server-set) | read only | E | per field by `UpdatedAt`; owner never from a device | `vocabulary.create`, `vocabulary.delete`, `vocabulary.merge` |
| 6 | ResourceVocabularyMapping | via `LearningResource` | read only | E (set membership) | add or remove a pair; deterministic ID per pair; tombstone | `resource.link`, `resource.unlink` |
| 7 | PhraseConstituent | via `VocabularyWord` | read only | E for learner edits, else C | replace the phrase's whole set | `phrase.setParts` |
| 8 | ExampleSentence | `UserProfileId` | read only | E | per field by `UpdatedAt`; tombstone | no |
| 9 | VocabularyProgress | `UserId` | read only (scored by `vocabulary.attempt`) | C | server folds history; learner marks become history | `vocabulary.mark` |
| 10 | VocabularyLearningContext | via `VocabularyProgress` | `vocabulary.attempt` | H | append once by `contextId` | (exists) plus exposures |
| 11 | VocabularyStageChange | `UserProfileId` | read only, device copy provisional | C | server adds on each stage move | no |
| 12 | DailyPlan | `UserProfileId` | writable | E | one per (owner, day, language): deterministic ID; server-generated content | `plan.generate`, `plan.reset` |
| 13 | DailyPlanCompletion | `UserProfileId` | writable | E | per field; `MinutesSpent` adds, never overwrites | `plan.progress` |
| 14 | ActivitySession | `UserId` | writable | E | last writer by `UpdatedAt`, losing run kept as a record (port `ActivitySessionUploadMerge`) | `activity.save` (or a custom `row.upsert` rule) |
| 15 | SelfStudyRecent | `UserProfileId` | writable | E | last writer by `LastStudiedAt` (port `SelfStudyRecentUploadMerge`) | no |
| 16 | NumberMasteryProgress | `UserProfileId` | read only | C | fold of `NumberAttempt` | no |
| 17 | NumberAttempt | `UserProfileId` | read only | H | append once | `number.attempt` (or generic `history.add`) |
| 18 | StreamHistory | `UserProfileId` | writable | E | last writer by `UpdatedAt`; tombstone; audio file is device media | no (`row.delete` needed) |
| 19 | UserActivity | `UserProfileId` | read only | H (in practice) | append once; the update path is a question | `history.add` |
| 20 | WordAssociationScore | `UserProfileId` | read only | H | append once (one row per round) | `history.add` |
| 21 | MinimalPair | `UserId` | read only | E | deterministic ID per word pair; create or tombstone | no |
| 22 | MinimalPairSession | `UserId` | read only | E | insert, then `EndedAt` set once | no |
| 23 | MinimalPairAttempt | `UserId` | read only | H | append once | `history.add` |
| 24 | Conversation | `UserProfileId` | writable (`CreatedAt`) | E | set at the start; edit ordered by `CreatedAt` (no row time); delete cascades to chunks | no (`row.upsert` + `row.delete`) |
| 25 | ConversationChunk | `UserProfileId` | writable (`SentTime`) | E (a message written once, graded after) | `row.upsert`; its conversation must be the learner's | no (`row.upsert`) |
| 26 | ConversationMemoryState | `UserProfileId` | read only | S | no writer found | none |
| 27 | ConversationScenario | `UserProfileId` | read only | E | per field; tombstone; built-ins never sync | no |
| 28 | DiaryEntry | `UserProfileId` | read only | E | one per (owner, date, language): deterministic ID; per field | no |
| 29 | MonitoredChannel | `UserProfileId` | read only | S (native already uses the API) | server only | none |
| 30 | VideoImport | `UserProfileId` | read only | S | server only | none |
| 31 | SceneImage | `UserProfileId` | photos by upload; `sceneImage.delete` | E | per field; tombstone; image file is media (uploaded) | photos and removals only |
| 32 | VocabularyLookup | `UserProfileId` | read only | E (counter-like) | last lookup wins, earliest first lookup kept (port `VocabularyLookupUploadMerge`) | `lookup.record` |
| 33 | VocabularyDuplicateDecision | `UserProfileId` | read only | S (written only inside merge) | written by `vocabulary.merge` / keep-apart / undo on the server | via `vocabulary.merge`, `vocabulary.keepApart`, `vocabulary.undoDecision` |

A generic `row.delete` (a tombstone: the server marks the row deleted and the change log carries
`row: null`) is needed for every Editable table, and does not exist yet.

---

## 1. UserProfile

- **Owner:** the row's `Id` (`SyncRowOwners.cs:23`). No `UpdatedAt` column (`Models/UserProfile.cs:55` has only `CreatedAt`).
- **Create:** registration and first login on the server: `SentenceStudio.Api/Auth/AuthEndpoints.cs:84` (Register), `:215` (Login), `SentenceStudio.WebApp/Auth/ServerAuthService.cs:95`, `SentenceStudio.WebApp/Auth/AccountEndpoints.cs:146`; dev seeding `SentenceStudio.Api/Auth/DevTestAccountSeeder.cs:134`. On devices: `SentenceStudio.Shared/Data/UserProfileRepository.cs:340,391` (SaveAsync, SaveOnboardingProfileForOwnerAsync) and the iOS local profile `SentenceStudio.Native.iOS/Platform/NativeProfileAuthService.cs:150` (EnsureLocalProfileAsync).
- **Update:** web and MAUI `UserProfileRepository.cs:336` (SaveAsync); API `SentenceStudio.Api/ProfileEndpoints.cs:86-90` (`PUT /me`, learning mode, study settings); native goes through the API (`SentenceStudio.Native/Features/Profile/ProfileCoordinator.cs` `_remote.SaveProfileAsync`, `NativeAuthPresenter.Onboarding.cs` `profileRemote.SaveOnboardingAsync`, `Features/Settings/LearningModeSetting.cs` `remote.SaveLearningModeAsync`); Sam `CoachPreferenceHandler.cs` (`_profiles.SaveAsync`, `SavePreferredSessionMinutesAsync`).
- **Delete:** account deletion only: `SentenceStudio.Api/Auth/AuthEndpoints.cs:529` (DeleteAccount), `SentenceStudio.WebApp/Auth/AccountEndpoints.cs:290,304`, device `UserProfileRepository.cs:614,635`.
- **References:** parent of every other table.
- **Merge rule:** none. CoreSync is download-only for native (`NativeOwnerStores.cs:516`); the upload checks a profile row is the owner's (`NativeOwnerSyncProvider.cs:398-399`).
- **Proposal:** Editable, per field, last writer by the change's `at` (no column to compare; the server keeps the time it applied each field, or adds `UpdatedAt`). A device never deletes it. A `profile.update` kind restricted to the learner-editable fields (name, languages, level, session minutes, mode, time zone) rather than generic `row.upsert`, so a device cannot set server fields.
- **Open:** must profile edits work offline, or stay online-only through `ProfileEndpoints`? The native heads are online-only for it today.
- **Done (branch gap-sync), no new column:** `profile.update` merges field by field
  (`DeviceSyncKinds.cs`, `MergeFieldsAsync`); a field applies when its value is still the one the
  device saw, or when the edit is not older than the field's last change. That last change was known
  only for a device's own edits (`SyncFieldTime`), so an offline device's edit always overwrote a
  later change from the web, the API or Sam. The trigger of migration `AddSyncChangeTimeTriggers`
  (PostgreSQL only, no model change) now records the server's time for every changed profile (and
  word) field outside the device sync, which is what the merge compares; an `UpdatedAt` column is not
  needed. Tested in `tests/SentenceStudio.Sync.Simulation.Tests/WebEditOrderTests.cs`.

## 2. LearnerSetting

- **Owner:** `UserProfileId`. ID is deterministic: `SyncIds.LearnerSetting(userId, language, name)` (`SentenceStudio.Shared/Services/SyncIds.cs:212`).
- **Create/update:** `SentenceStudio.Shared/Data/LearnerSettingStore.cs:73` (SetAsync), `:125` (AddWhereAbsentAsync, from `UserProfileRepository.LanguageSettings.cs:126`); native `Features/Settings/LanguageSettingsCoordinator.cs` (`_repository.SetLanguageSettingAsync`, `_studySettings.SetAsync`), Sam `CoachPreferenceHandler.cs` (`_profiles.SetLanguageSettingAsync`); device build `SentenceStudio.Native/Device/Stores/DeviceUserProfileStore.cs:129,190` (queued at `:134,146,195`).
- **Server-only writer:** startup `LearnerLevelBackfill.AddFirstLevelsAsync` (`SentenceStudio.Shared/Data/LearnerLevelBackfill.cs:47`, called at `SentenceStudio.Api/Program.cs:612` and `UserProfileRepository.cs:464`).
- **Delete:** not found. "Reset" (`LanguageSettingsCoordinator.cs:332`) saves with `Reset: true`; it writes a value, not a delete (not traced further).
- **References:** none.
- **Merge rule:** `LearnerSettingUploadMerge`: when an upload meets the stored row, the copy with the later `UpdatedAt` wins.
- **Proposal:** Editable, last writer by `UpdatedAt` (whole row: one value per row). v2 must compare `UpdatedAt` before applying; today it does not.

## 3. SkillProfile

- **Owner:** `UserProfileId`.
- **Create/update:** `SentenceStudio.Shared/Data/SkillProfileRepository.cs:189` (SaveAsync), `:109` (SetArchivedAsync); native `Features/Skills/SkillsCoordinator.cs` (Save, Delete, SetArchived) and `SentenceStudio.Native/EfNativeStudyQueries.cs` (`skills.SaveAsync`); web pages through the same repository; Sam `CoachSkillHandlers.cs` (Save, Delete, SetArchived).
- **Delete:** `SkillProfileRepository.cs:228` (DeleteAsync).
- **References:** referenced by `LearningResource.SkillID`, `DailyPlanCompletion.SkillId`, `SelfStudyRecent.SkillId`. The CoreSync upload refuses a resource or completion whose skill the owner does not own (`NativeOwnerSyncProvider.cs:623-669`).
- **Merge rule:** none (CoreSync last upload wins).
- **Proposal:** Editable, per field, last writer by `UpdatedAt`; delete is a tombstone so references stay explainable. `row.upsert` plus a new `row.delete` suffices, with a reference check that a named skill is the owner's.

## 4. LearningResource

- **Owner:** `UserProfileId`. Smart resources have deterministic IDs: `SyncIds.SmartResource` (`SmartResourceService.cs:330`).
- **Create:** `SentenceStudio.Shared/Data/LearningResourceRepository.cs:585` (SaveResourceAsync), `:666` (CreateOwnedResourceWithVocabularyAsync, which also adds words at `:672` and mappings at `:673` in one save); imports `SentenceStudio.Shared/Services/ContentImportService.cs:1433` (CommitImportAsync); YouTube `SentenceStudio.Shared/Services/VideoImportPipelineService.cs:471` (CreateLearningResourceAsync, with words `:512` and mappings `:519`); Sam `SentenceStudio.Api/Coach/Application/CoachVocabularySetApplicationService.cs:590` (with words `:606` and mappings `:607`), `CoachResourceHandlers.cs`, `CoachYouTubeImportHandler.cs`; native `Adapters/NativeResourceStore.cs` (`CreateOwnedResourceWithVocabularyAsync`), onboarding `resources.CreateStarterAsync`.
- **Update:** `ContentImportService.cs:1883`; `LearningResourceRepository.cs:560` (SetValues in SaveResourceAsync); metadata and content updates by compare-and-set: `UpdateResourceMetadataAsync` (`LearningResourceRepository.cs:376-382`) and `UpdateResourceContentAsync` (`:436-445`) update only when the stored row still matches the original snapshot the editor read.
- **Delete:** `LearningResourceRepository.cs:801` (DeleteResourceAsync), `:1013` (MergeSmartResourceCopiesAsync); Sam `CoachResourceHandlers.cs` (`_resources.DeleteResourceAsync`).
- **References:** `SkillID` → SkillProfile; parent of ResourceVocabularyMapping, `VocabularyLearningContext.LearningResourceId`, `ExampleSentence.LearningResourceId`, `VideoImport.LearningResourceId`, `DailyPlanCompletion.ResourceId`, `VocabularyLookup.ResourceId`.
- **Merge rule:** none in the upload. The compare-and-set update above is the only conflict handling, and it is device-local.
- **Proposal:** Editable, per field, last writer by `UpdatedAt`, or keep the compare-and-set: a `row.upsert` that names the `UpdatedAt` it was based on and is refused (with `current`) when the server's differs. Delete is a tombstone. **New kinds:** `resource.create` (resource, its new words, their mappings and owners, one change) and `resource.delete` (the resource and its mappings; the words stay).
- **Open:** which wins when two devices edit the same resource's transcript offline: later edit, or refuse the second (as the device does today)? Smart resources are created by every client with the same ID; should they become server-created only?

## 5. VocabularyWord

- **Owner:** `UserProfileId`, set only by the server: the CoreSync upload stamps the uploader (`NativeOwnerSyncProvider.cs:124-134`, `:326-333`) and refuses a word naming another learner (`:343-347`); `VocabularyWordOwnership.cs:6-17` is the rule.
- **Create:** `LearningResourceRepository.cs:222` (SaveWordAsync), `:672` (CreateOwnedResourceWithVocabularyAsync), `:1234` (GetStarterVocabulary), `LearningResourceRepository.NativeResources.cs:131` (CreateAndAttachOwnedVocabularyAsync), `:200` (ImportOwnedVocabularyAsync), `LearningResourceRepository.DuplicateDecisions.cs:548` (UndoMergeAsync restores merged copies), `VocabularyEncodingRepository.cs:254`, imports `ContentImportService.cs:1715,1796,1830`, YouTube `VideoImportPipelineService.cs:512`; native `Adapters/NativeResourceStore.VocabularyBrowser.cs:444` (CreateOwnedVocabularyAsync, with its mapping at `:446`), Reading `NativeReadingPresenter.cs` (`CreateAndAttachOwnedVocabularyAsync`); Sam `CoachVocabularySetApplicationService.cs:606`, `CoachVocabularyHandlers.cs` (`SaveWordAsync`).
- **Update:** `LearningResourceRepository.cs:216` (SaveWordAsync), `:1792` (UpdateVocabularyWordAsync), `VocabularyEncodingRepository.cs:258`, `ContentImportService.cs:1766`; native `VocabularyBrowser.cs` (`SaveOwnedVocabularyAsync`), bulk tags and language (`NativeResourceStore.VocabularyBrowser.cs` `BulkAddTagsAsync`, `BulkSetLanguageAsync`); Sam `UpdateVocabularyWordAsync`.
- **Server-only writers:** AI part of speech `SentenceStudio.Shared/Services/Vocabulary/VocabularyPartOfSpeechBackfillService.cs:466-469` (Workers); `LexicalUnitType` backfill (`VocabularyClassificationBackfillService.cs`, `SentenceStudio.Api/Program.cs:590`); owner backfill `VocabularyWordOwnership.BackfillAsync` (`Program.cs:594`, bulk updates at `VocabularyWordOwnership.cs:168-211`). The same classification backfill also runs **on every device** after sync start (`SentenceStudio.Shared/Services/SyncService.cs:300-304`).
- **Delete:** `LearningResourceRepository.cs:1620` (DeleteVocabularyWordAsync; removes its mappings at `:1616`), `:2829` (MergeWithinTransactionAsync); native list delete and duplicates (`Features/Vocabulary/VocabularyBrowser.ListDelete.cs`, `VocabularyDuplicates.cs` → `DeleteOwnedVocabularyAsync`); Sam `DeleteVocabularyWordAsync`.
- **References:** parent of ResourceVocabularyMapping, PhraseConstituent (both columns), ExampleSentence, VocabularyProgress, VocabularyStageChange, MinimalPair (A and B), MinimalPairAttempt (`PromptWordId`, `SelectedWordId`), `WordAssociationScore.WordIds` (text list), `VocabularyDuplicateDecision.CopyIds`/`KeeperId`.
- **Merge rule:** none for words beyond owner placement (CoreSync last upload wins).
- **Proposal:** Editable, **per field**, last writer by `UpdatedAt` per field: the server writes `PartOfSpeech` and `LexicalUnitType` while a device may edit the terms, and a whole-row rule would lose one side. The owner is never a pushed field. Delete is a tombstone. **New kinds:**
  - `vocabulary.create`: the word, its mapping to a resource (or none), optional example and phrase parts, one change; the server sets the owner. Today a device-created word is refused by v2 (`docs/nativeaot-phase0.md`, "Protocol check").
  - `vocabulary.delete`: the word and everything that hangs from it (mappings, progress, contexts? see open questions), one change.
  - `vocabulary.merge`: `MergeWithinTransactionAsync` (`LearningResourceRepository.cs:2726`) re-points mappings, progress (`MergeLearningProgressAsync`, `:3211`, folded by `VocabularyProgressFold`), contexts, minimal pairs, phrase parts and examples (`ReparentDependentVocabularyArtifactsAsync`, `:2847`), deletes the copies and records a `VocabularyDuplicateDecision`. As rows this is dozens of changes that must land together; as a command the server runs the existing code. Undo (`UndoDuplicateDecisionAsync`, `LearningResourceRepository.DuplicateDecisions.cs:169`) and keep-apart (`:339`) are the same kind of command.
- **Open:** when a word is deleted, are its answers (history) deleted too, or kept as orphan history? The plan says history is never lost. Should device-side backfills stop (server only)?

## 6. ResourceVocabularyMapping

- **Owner:** the resource's owner (`DeviceSyncTables.cs:27-29`, `SyncRowOwners.cs:115`). No unique index on (`ResourceId`, `VocabularyWordId`) found in `ApplicationDbContext.cs`; smart-resource links have a deterministic ID (`SyncIds.SmartResourceLink`, used at `LearningResourceRepository.cs:1898`), other links random IDs.
- **Create:** `LearningResourceRepository.cs:673,1903` (BulkAssociateWordsWithResourceAsync), `:1982` (SaveSmartLinksAsync), `:2797` (merge), `LearningResourceRepository.NativeResources.cs:80,135,206` (Attach, CreateAndAttach, Import), `LearningResourceRepository.DuplicateDecisions.cs:572` (undo merge), `ContentImportService.cs:1863`, `VideoImportPipelineService.cs:519`; native `NativeResourceStore.VocabularyBrowser.cs:358,446`; Sam `CoachVocabularySetApplicationService.cs:607`.
- **Delete:** `LearningResourceRepository.cs:1616` (word delete), `:2022` (BulkRemoveWordsFromResourceAsync), `:2805` (merge), `LearningResourceRepository.NativeResources.cs:245` (RemoveOwnedVocabularyAsync), `LearningResourceRepository.DuplicateDecisions.cs:558`; native `NativeResourceStore.VocabularyBrowser.cs:356` (SaveOwnedVocabularyAsync moves a word between resources).
- **Calculated slice:** smart resources' links are computed by `SaveSmartLinksAsync` (`LearningResourceRepository.cs:1939`) on whichever client refreshes them.
- **References:** `ResourceId` → LearningResource, `VocabularyWordId` → VocabularyWord. CoreSync refuses a mapping whose word the owner does not own (`NativeOwnerSyncProvider.cs:572-574`).
- **Merge rule:** none on the server. On the device, `NativeLocalOnlyMappingExportProvider` drops an insert-then-delete pair before upload.
- **Proposal:** Editable as set membership: deterministic ID per (resource, word) pair for every link, so two devices adding the same link make one row; add and remove are idempotent; remove is a tombstone. **New kinds** `resource.link` / `resource.unlink` (or carried inside `vocabulary.create`, `resource.create`, `vocabulary.merge`). Smart links: Calculated on the server.
- **Done (branch gap-sync):** the later of a link and an unlink wins by time. Each pair's last
  change is kept in `SyncFieldTime` (row `ResourceId/VocabularyWordId`, column `Linked`): a device's
  at its time (`DeviceSyncKinds.cs`, `LinkAsync`, `UnlinkAsync`), the web's at the server's (trigger
  of migration `AddSyncChangeTimeTriggers`, smart resources left out). An older change leaves the
  pair as it is and is answered `refused` with the server's rows, so its device takes the later
  state. Reproduced first in `tests/SentenceStudio.Sync.Simulation.Tests/ResourceLinkRaceTests.cs`.
- **Open:** smart resource membership: server-calculated only, or device-local and never synced?

## 7. PhraseConstituent

- **Owner:** the phrase word's owner (`DeviceSyncTables.cs:30-32`). Unique index (`PhraseWordId`, `ConstituentWordId`); random IDs. No `UpdatedAt`.
- **Learner edit:** `LearningResourceRepository.cs:1722-1726` (SetPhraseConstituentsForLearnerAsync, replaces the set), called from the web word editor `SentenceStudio.UI/Pages/VocabularyWordEdit.razor:1038`. No native caller found.
- **Derived:** `VocabularyClassificationBackfillService.cs:331` (BackfillPhraseConstituentsCoreAsync) runs on the server at start (`SentenceStudio.Api/Program.cs:592`) and on every device (`SyncService.cs:304`).
- **Delete:** `LearningResourceRepository.cs:2973` (re-parent on merge), and the set replacement above.
- **References:** both columns → VocabularyWord. CoreSync refuses a part whose words the owner does not own (`NativeOwnerSyncProvider.cs:575-579`).
- **Merge rule:** none.
- **Proposal:** Calculated by the server from words, except a learner's explicit set, which is Editable as one value: **new kind** `phrase.setParts` (phrase ID + list) that replaces the set. Deterministic ID per pair. Devices stop running the backfill.
- **Open:** does a learner's explicit set survive the backfill (is it marked)? Not found in the model.

## 8. ExampleSentence

- **Owner:** `UserProfileId` (`VocabularyWordOwnership.cs:14`).
- **Create:** `SentenceStudio.Shared/Data/ExampleSentenceRepository.cs:341` (SaveGeneratedQuizHintAsync), `:370` (CreateAsync), `:451,518` (CreateFromReadingIfNewAsync); native `Adapters/NativeResourceStore.VocabularyExamples.cs:30` (AddOwnedExampleAsync), `:144` (CreateOwnedQuizSentenceHintAsync, AI quiz hint); Sam `CoachExampleSentenceHandlers.cs:244`.
- **Update:** `ExampleSentenceRepository.cs:602`; native `VocabularyBrowser.Examples.cs` (`SetOwnedExampleCoreAsync`, `SetOwnedExampleFlagAsync`).
- **Delete:** `ExampleSentenceRepository.cs:618`; native `NativeResourceStore.VocabularyExamples.cs:108`; Sam `CoachExampleSentenceHandlers.cs:273,508`.
- **Server-only writers:** owner stamping at start (`VocabularyWordOwnership.StampExampleSentencesAsync`, `Program.cs:602`), and on devices `ClaimOwnSentencesOnDeviceAsync` (`VocabularyWordOwnership.cs:92-103`).
- **References:** `VocabularyWordId` → VocabularyWord, `LearningResourceId` → LearningResource.
- **Merge rule:** none.
- **Proposal:** Editable, per field by `UpdatedAt`; tombstone. `row.upsert` + `row.delete` with reference checks (word and resource are the owner's).

## 9. VocabularyProgress

- **Owner:** `UserId`. Unique (`VocabularyWordId`, `UserId`).
- **Writers:** the shared scoring `VocabularyProgressService.RecordAttemptAsync` (`SentenceStudio.Shared/Services/VocabularyProgressService.cs:71`) used by the web and by native Cloze, Matching, Word Association (`progress.RecordAttemptAsync`); `VocabularyProgressRepository.cs:230,234` (SaveAsync); learner marks `VocabularyProgressRepository.Marks.cs:101` (ApplyLearnerActionAsync: Known, Practice again, Start over), reached by `VocabularyProgressService.SetLearnerMarkAsync` (`:485`), `POST /api/v1/vocabulary/{wordId}/status` (`Program.cs:1298-1330`), native `VocabularyBrowser.Marks.cs`; native quiz `Adapters/NativeQuizAttemptCommitterAdapter.cs:179` (CommitAsync), `:570` (RecordDirectConstituentExposuresAsync), `NativeQuizSentenceAttemptCommitter.cs:98`; device build provisional rows (`SentenceStudio.Native/Device/Quiz/DeviceQuizRows.cs`, `_sync_provisional`); v2 `DeviceSyncEndpoints.cs:378`; merge `LearningResourceRepository.cs:3258` (MergeLearningProgressAsync); device data fix `SyncService.cs:308` (FixKnownWordSchedulesAsync).
- **Delete:** `VocabularyProgressRepository.cs:257`; `LearningResourceRepository.cs:3273` (merge).
- **References:** `VocabularyWordId` → VocabularyWord; parent of VocabularyLearningContext.
- **Merge rules:** `VocabularyProgressConcurrentMerge` (`SentenceStudio.Shared/Services/VocabularyProgressConcurrentMerge.cs:12-50`): the stored row plus only the uploaded contexts the store lacks, re-scored; applied at `NativeOwnerSyncProvider.cs:172`. `NativeProgressIdentityReconciler` (`SentenceStudio.Native/Adapters/NativeProgressIdentityReconciler.cs`): two devices' first rows for one word adopt one ID on download. `VocabularyProgressFold`: replays every context into a keeper.
- **Proposal:** Calculated. Never uploaded; the server folds the history (`vocabulary.attempt`, exposures, marks) with `ReplayAttemptScoring` (`VocabularyProgressService.cs:166`). **New kind** `vocabulary.mark` (word, action, time) recorded as history, as the plan says for "I know this word". **New kind (or extension)** for exposures: `RecordDirectConstituentExposuresAsync` is not applied by v2 (`docs/nativeaot-phase0.md`, gaps).
- **Open:** a full replay needs all of a word's history; older progress was not all recorded as history (`docs/nativeaot-phase0.md`). Start each word from its current row as a baseline, or replay only what exists?

## 10. VocabularyLearningContext

- **Owner:** via `VocabularyProgress.UserId` (`DeviceSyncTables.cs:35-37`).
- **Create:** `VocabularyProgressService.RecordAttemptAsync` (as 9); `VocabularyLearningContextRepository.cs:116` (SaveAsync); native quiz `NativeQuizAttemptCommitterAdapter.cs:197,578`, `NativeQuizSentenceAttemptCommitter.cs:123`; device build `DeviceQuizRows.cs:117`, queued by `DeviceQuizAttemptCommitter.cs:170`; v2 `DeviceSyncEndpoints.cs:387`.
- **Update:** `VocabularyLearningContextRepository.cs:111` (SaveAsync on an existing row); server no-op touches `NativeOwnerSyncProvider.cs:241-245`.
- **Delete:** `VocabularyLearningContextRepository.cs:139`; CoreSync applies the owner's own deletes (`NativeOwnerSyncProvider.cs:450-514`) but keeps answers whose progress survives (`:485-493`, the 2026-11-13 fix).
- **References:** `VocabularyProgressId` → VocabularyProgress, `LearningResourceId` → LearningResource.
- **Merge rule:** none of its own; counted by `VocabularyProgressConcurrentMerge`.
- **Proposal:** History. Append once by `contextId` (`vocabulary.attempt`, exists). No device update or delete. Activities other than the quiz (Cloze, Matching, Word Association, Reading exposures) need to send the same kind; today only the device-build quiz does.
- **Open:** who may ever delete an answer (word delete, account delete only)?

## 11. VocabularyStageChange

- **Owner:** `UserProfileId`.
- **Create:** only the save hook `ApplicationDbContext.StageChanges.cs:86-115` (AddStageChanges), on every client whenever a progress row's stage moves; device build provisional `DeviceQuizRows.cs:169`, replaced on pull (`SentenceStudio.DeviceData/Sync/DeviceSyncClient.cs:218-224`).
- **Update/delete:** not found.
- **References:** `VocabularyWordId` → VocabularyWord.
- **Merge rule:** none.
- **Proposal:** Calculated (derived from progress, which is derived from history). Devices keep provisional rows. Already so in the contract.

## 12. DailyPlan

- **Owner:** `UserProfileId`. Unique (`UserProfileId`, `Date`, `Language`) (`ApplicationDbContext.cs:181`); random IDs.
- **Create:** `SentenceStudio.Shared/Services/Plans/PlanService.cs:224` (GenerateTodayCoreAsync), `SentenceStudio.Shared/Services/Progress/ProgressService.cs:1778` (InitializePlanCompletionRecordsAsync); API `PlanEndpoints.cs:33` (`/today/generate`) and `Program.cs:1282`; Sam `CoachPlanHandlers.cs` (`RegenerateTodayAsync`); native `Adapters/NativePlanCreationAdapter.cs` (`device.CreateIfAbsentAsync`, `lease.GenerateNativeTodayAsync`); device build `SentenceStudio.Native/Device/Plans/DevicePlanRows.cs:121,145`.
- **Delete:** `PlanService.cs:302` (ResetTodayAsync, API `DELETE /today` at `PlanEndpoints.cs:42`), `ProgressService.cs:618` (ClearCachedPlanAsync).
- **References:** parent of DailyPlanCompletion (by owner + date, not a foreign key).
- **Merge rule:** none; the unique index refuses a second plan for the day (`docs/nativeaot-phase0.md`, gaps).
- **Proposal:** Editable, deterministic ID per (owner, day, language), so two offline devices make the same row. Generation needs AI or the shared builder; **new kinds** `plan.generate` (device builds offline, server accepts the first and refuses later ones with `current`) and `plan.reset` (delete the day's plan and its completions as one change).
- **Open:** two devices both build today's plan offline with different items: whose plan stands, and what happens to the loser's completions?

## 13. DailyPlanCompletion

- **Owner:** `UserProfileId`. Unique (`UserProfileId`, `Date`, `PlanItemId`) (`ApplicationDbContext.cs:161`); random IDs (`ProgressService.cs:714`).
- **Create/update:** `ProgressService.cs:733` (MarkPlanItemCompleteAsync, `MinutesSpent += minutes` at `:673,692`), `:995` (UpdatePlanItemProgressAsync), `:1173` (StartAdHocSessionAsync), `:1862`; `PlanService.cs:226,580,747` (generation, Sam constraints, Sam undo); API `PlanEndpoints.cs:236` (StartAdHocAsync), `:36,39`; native `Activities/NativeActivityTimer.cs` (`UpdatePlanItemProgressAsync`); device build `SentenceStudio.Native/Device/Quiz/DeviceProgressService.cs:137`.
- **Delete:** `ProgressService.cs:1212` (DiscardAdHocSessionAsync), `PlanService.cs:573,722` (Sam).
- **References:** `ResourceId` → LearningResource, `SkillId` → SkillProfile (checked at `NativeOwnerSyncProvider.cs:664-669`), `PlanItemId` → an item inside the day's plan.
- **Merge rule:** none.
- **Proposal:** Editable, deterministic ID per (owner, date, plan item). `IsCompleted` and `CompletedAt`: last writer by `UpdatedAt`, but completed never returns to not completed. `MinutesSpent` is a counter: two devices' minutes must add. **New kind** `plan.progress` (item, minutes added, completed flag) instead of setting `MinutesSpent` by `row.upsert`, which loses one device's minutes.
- **Open:** should minutes be History (one row per timed session) with the total calculated?

## 14. ActivitySession

- **Owner:** `UserId`. ID deterministic per launch: `SyncIds.ActivitySession(userId, activityType, launchContextKey)` (`SyncIds.cs:49`); unique (`UserId`, `ActivityType`, `LaunchContextKey`).
- **Create/update:** `SentenceStudio.Shared/Services/ActivitySessionService.cs:130,162` (StageSnapshotAsync), `:166` (CompleteAsync), `:200` (AbandonAsync); native quiz `NativeQuizAttemptCommitterAdapter.cs:213`, `NativeQuizSentenceAttemptCommitter.cs:128`; device build `SentenceStudio.Native/Device/Study/DeviceActivitySessionService.cs:207` (queued `:215,235`); server `ActivitySessionUploadMerge.cs:100` (kept records).
- **Delete:** not found.
- **References:** none by column (state is JSON).
- **Merge rule:** `ActivitySessionUploadMerge`: later `UpdatedAt` wins; a different run of the same launch that loses is kept as its own record (`SyncIds.ActivitySessionRecord`), marked abandoned if it was in progress.
- **Proposal:** Editable, last writer by `UpdatedAt`, with the record-keeping rule ported. Either a **custom rule** on `row.upsert` for this table or a **new kind** `activity.save`. Device-only receipts (`ActivitySessionTypes.IsDeviceOnly`) are never queued.

## 15. SelfStudyRecent

- **Owner:** `UserProfileId`. ID deterministic: `SyncIds.SelfStudyRecent` (`SyncIds.cs:185`).
- **Create/update:** native only: `SentenceStudio.Native/EfNativeStudyQueries.cs:124` (RecordSelfStudyAsync); device build `SentenceStudio.Native/Device/Study/DeviceNativeStudyQueries.cs:245` (queued `:239,251`). No web writer found.
- **Delete:** not found.
- **References:** `SkillId` → SkillProfile; `ResourceIds` (text list) → LearningResource.
- **Merge rule:** `SelfStudyRecentUploadMerge`: later `LastStudiedAt` wins.
- **Proposal:** Editable, last writer by `LastStudiedAt` (port the rule into v2).

## 16. NumberMasteryProgress

- **Owner:** `UserProfileId`. ID deterministic `NumberSyncIdentity.MasteryId`; unique per bucket.
- **Writers:** `SentenceStudio.AppLib/Services/Numbers/NumberSessionService.cs:218` (SubmitAnswerAsync): counts, running mean latency and SM-2 state, updated per answer (`:220-254`). Web `SentenceStudio.UI/Pages/NumberDrill.razor`, native `Activities/NumberDrill/NativeNumberDrillPresenter.cs`.
- **Delete:** not found.
- **References:** none to synced tables (catalog codes only).
- **Merge rule:** `NumberMasteryUploadMerge`: later `LastReviewed` wins.
- **Proposal:** Calculated: every column is a fold of the bucket's `NumberAttempt` rows in `AttemptedAt` order (they carry bucket, correctness and latency). The device folds locally; the server folds on push.
- **Open:** SM-2's due date is computed from the time of folding (`LastReviewed = DateTime.UtcNow`); a replay must use `AttemptedAt` instead.

## 17. NumberAttempt

- **Owner:** `UserProfileId`.
- **Create:** `NumberSessionService.cs:183` (SubmitAnswerAsync). Update/delete: not found.
- **Proposal:** History, append once. **New kind** `number.attempt` (or a generic `history.add` for append-only tables, checked per table).

## 18. StreamHistory

- **Owner:** `UserProfileId` (nullable for legacy rows).
- **Create/update:** `SentenceStudio.Shared/Data/StreamHistoryRepository.cs:118` (SaveStreamHistoryAsync: insert, or update by the owner); native Shadowing `NativeShadowingAudio.cs`, quiz audio `SentenceStudio.Native.Android/AndroidQuizMedia.cs`; web How Do You Say, Number Drill, Vocab Quiz pages; device build `DeviceStreamHistoryStore.cs:83` (queued `:89`).
- **Delete:** `StreamHistoryRepository.cs:186` (DeleteStreamHistoryAsync), native `NativeHowDoYouSayPresenter.cs`.
- **References:** none to synced tables. Points at an audio file stored on the device.
- **Merge rule:** none.
- **Proposal:** Editable (it is a saved-phrase list, not history: rows are updated and deleted), last writer by `UpdatedAt`, tombstone. Needs `row.delete`, which v2 lacks.
- **Open:** the audio file is per device; should another device regenerate it from the row, or is the row device-local?

## 19. UserActivity

- **Owner:** `UserProfileId`.
- **Create/update:** `SentenceStudio.Shared/Data/UserActivityRepository.cs:105` (add) and `:97` (update when the ID exists); native `Activities/NativeActivityRecords.cs` and presenters (Cloze, Reading, Scene, Translation, Word Association, Writing: `activities.SaveAsync`); web Writing, Translation.
- **Delete:** `UserActivityRepository.cs:133`.
- **Proposal:** History: one graded answer per row. Append once (`history.add`).
- **Open:** is the update path used? Not traced; if not, the table is pure history.

## 20. WordAssociationScore

- **Owner:** `UserProfileId`. One row per round (`Models/WordAssociationScore.cs:7-33`).
- **Create:** `SentenceStudio.AppLib/Services/WordAssociationService.cs:173` (SaveRoundScoreAsync), native `Activities/WordAssociation/NativeWordAssociationScores.cs:48`. Update/delete: not found.
- **References:** `WordIds` (text list) → VocabularyWord.
- **Proposal:** History (the plan guessed Calculated; the code writes one row per round), append once.

## 21. MinimalPair

- **Owner:** `UserId`. ID deterministic `SyncIds.MinimalPair` (`SyncIds.cs:12`); unique (`UserId`, `WordA`, `WordB`).
- **Create:** `SentenceStudio.Shared/Repositories/MinimalPairRepository.cs:83`, native `Activities/MinimalPairs/NativeMinimalPairStore.cs:123`.
- **Delete:** `MinimalPairRepository.cs:161`, native `NativeMinimalPairStore.cs:152` (removes its attempts first at `:150`); re-parent on word merge `LearningResourceRepository.cs:2912,2928`, `ContentImportService.cs:2040`.
- **References:** both words → VocabularyWord.
- **Proposal:** Editable (create or tombstone). Deleting a pair should not delete its attempts (history); see open question.
- **Open:** keep attempts of a deleted pair?

## 22. MinimalPairSession

- **Owner:** `UserId`.
- **Create:** `MinimalPairSessionRepository.cs:52`, native `NativeMinimalPairStore.cs:175`. **Update:** `EndedAt` set once (`MinimalPairSessionRepository.cs:60-77`, `NativeMinimalPairStore.cs:218-230`). Delete: not found.
- **Proposal:** Editable, insert then end; `EndedAt` set once (first writer wins). `row.upsert` suffices.

## 23. MinimalPairAttempt

- **Owner:** `UserId`.
- **Create:** `MinimalPairSessionRepository.cs:180`, native `NativeMinimalPairStore.cs:212`. **Delete:** with its pair (`NativeMinimalPairStore.cs:150`, `LearningResourceRepository.cs:2911`).
- **References:** `SessionId`, `PairId`, `PromptWordId`, `SelectedWordId`.
- **Proposal:** History, append once.

## 24. Conversation

- **Owner:** `UserProfileId`. No `UpdatedAt`.
- **Create/update:** `SentenceStudio.Shared/Data/ConversationRepository.cs:217,222` (SaveConversationAsync) through `SentenceStudio.AppLib/Services/ConversationService.cs:220`, web `SentenceStudio.UI/Pages/Conversation.razor`. The native Conversation activity does not persist conversations (not found in `SentenceStudio.Native`).
- **Delete:** `ConversationRepository.cs:347` (with chunks `:346`), `:428` (DeleteOwnedAsync).
- **References:** `ScenarioId` → ConversationScenario (built-in IDs are fixed and never sync, `SyncIds.cs:27-41`).
- **Proposal:** Editable, per field, tombstone that also hides its chunks. Needs `UpdatedAt` for last-writer.
- **Done (branch gap-sync):** Editable through `row.upsert` and `row.delete`
  (`DeviceSyncTables.cs`), ordered by `CreatedAt`: there is no row time and no change of
  `Language` or `ScenarioId` after a conversation starts was found, so an edit is ordered only
  against a delete (a delete made later keeps it deleted). The server's delete removes its messages
  through the cascading foreign key, and the deletion and change logs carry them to the devices. The
  device store (`SentenceStudio.DeviceStores/Activities/DeviceConversationStore.cs`) queues each
  save and delete. No screen saves a conversation today: the web Conversation page
  (`SentenceStudio.UI/Pages/Conversation.razor`, also MAUI's) and the native Conversation activity
  keep the transcript in memory only, so the protocol is ready before any history appears.

## 25. ConversationChunk

- **Owner:** `UserProfileId`.
- **Create/update:** `ConversationRepository.cs:296` (add), `:300` (update), via `ConversationService.cs:86`. **Delete:** with the conversation (`:346,427`).
- **References:** `ConversationId` → Conversation (checked at `NativeOwnerSyncProvider.cs:640-649`).
- **Proposal:** History (one message per row), append once.
- **Open:** what does the update at `ConversationRepository.cs:300` change (grading added after the message)? If so, that part is Editable per field.
- **Done (branch gap-sync):** Editable, not History: the web page sets a message's grammar
  corrections and comprehension after the reply arrives (`Conversation.razor`, `SendMessage`), so a
  store that saves the message first saves it again graded, and an append-once row would lose the
  grade. `row.upsert` ordered by `SentTime` (unchanged by the grading, so the later save applies),
  with `ConversationId` a reference to the learner's own conversation; a message sent to a
  conversation deleted meanwhile is refused and leaves the device.

## 26. ConversationMemoryState

- **Owner:** `UserProfileId`. Unique per conversation (`SyncIds.ConversationMemory`, `SyncIds.cs:21`).
- **Writers:** not found (only the DbSet, `ApplicationDbContext.cs:541`, and the model mapping `:233-274`).
- **Proposal:** Server-only, read on device; or drop it from the registry if nothing writes it.

## 27. ConversationScenario

- **Owner:** `UserProfileId`; built-ins have fixed IDs and stay local.
- **Create/update:** `SentenceStudio.Shared/Data/ScenarioRepository.cs:212,219` (SaveAsync) via `SentenceStudio.AppLib/Services/ScenarioService.cs`; built-ins `ScenarioRepository.cs:166` (AddMissingBuiltInsAsync, `ScenarioService.cs:362`; native writes them without sync, `Activities/Conversation/NativeConversationAi.cs:136-149`).
- **Delete:** `ScenarioRepository.cs:275`.
- **Proposal:** Editable, per field, tombstone. Built-ins never pushed.

## 28. DiaryEntry

- **Owner:** `UserProfileId`. Unique (`UserProfileId`, `EntryDate`, `Language`) (`ApplicationDbContext.cs:198`); random IDs.
- **Create/update:** `SentenceStudio.Shared/Data/DiaryEntryRepository.cs:146,154` (UpsertAsync), web `DiaryEditor.razor`; native `Activities/Diary/NativeDiaryStore.cs:87` (UpsertAsync) and `SaveFeedbackAsync` (AI feedback).
- **Delete:** not found.
- **Proposal:** Editable, deterministic ID per (owner, date, language) so two offline devices write one entry; per field by `UpdatedAt` (text and AI feedback are separate fields).
- **Open:** two devices writing the same day's entry offline: later text wins, or keep both?

## 29. MonitoredChannel

- **Owner:** `UserProfileId`.
- **Writers:** `SentenceStudio.Shared/Services/ChannelMonitorService.cs:72,88,101` (Add, Update, Delete), from API `ChannelEndpoints.cs:16-19`, web `MediaImport.razor`, `ChannelDetail.razor`; Workers reset `LastCheckedAt` (`SentenceStudio.Workers/Worker.cs:57-61`). Native goes through the API (`SentenceStudio.Native/Adapters/NativeYouTubeImport.cs:270-383`, HttpClient). On MAUI the same service is registered locally (`SentenceStudio.AppLib/Services/CoreServiceExtensions.cs:45`); not traced end to end.
- **Proposal:** Server-only, read on device; edits stay online REST.

## 30. VideoImport

- **Owner:** `UserProfileId`.
- **Writers:** `VideoImportPipelineService.cs:245` (ImportFromUrlAsync), `:589,591` (SaveImportAsync); Workers stale marking (`Worker.cs:183-199`) and failed-import removal (`Worker.cs:53`); API `ImportEndpoints.cs:17-18`.
- **References:** `MonitoredChannelId`, `LearningResourceId`.
- **Proposal:** Server-only, read on device.

## 31. SceneImage

- **Owner:** `UserProfileId`. No timestamps.
- **Writers:** `SentenceStudio.Shared/Services/SceneImageService.cs:64,71` (SaveAsync), `:104` (DeleteAsync); native `Activities/Scene/NativeSceneImageStore.cs:193` (SaveAsync), `:131` (DeleteAsync); web `Scene.razor`.
- **Proposal:** Editable, per field, tombstone. Needs a timestamp for last-writer.
- **Photos (done):** a device's photo is uploaded to the API's media storage and the server makes the
  row (`scene-photo:` URL); removals go as `sceneImage.delete`; every client keeps an offline copy
  (docs/sync-contract.md, "Scene photos"). Still open: a link image added on a device stays on it
  (no write rule; no time column).

## 32. VocabularyLookup

- **Owner:** `UserProfileId`. ID deterministic `SyncIds.VocabularyLookup` (`SyncIds.cs:81`).
- **Create/update:** `SentenceStudio.Shared/Data/VocabularyLookupRepository.cs:145` (RecordAsync; updates the stored row's count and times otherwise); native Reading and Writing presenters (`lookups.RecordAsync`), web Reading, Writing.
- **Delete:** not found.
- **References:** `ResourceId` → LearningResource.
- **Merge rule:** `VocabularyLookupUploadMerge`: later `LastLookedUpAt` wins; the earlier `FirstLookedUpAt` of the two is kept.
- **Proposal:** Editable with a named rule (later last lookup, earlier first lookup; a count, if any, should add). **New kind** `lookup.record` (text, language, direction, time) so the server applies the rule rather than comparing whole rows.

## 33. VocabularyDuplicateDecision

- **Owner:** `UserProfileId`. ID deterministic `SyncIds.VocabularyDuplicateDecision` (`SyncIds.cs:126`).
- **Writers:** only inside the duplicate commands: `LearningResourceRepository.DuplicateDecisions.cs:400` (RecordAsync), undo sets `UndoneAt` (`:169-198`); native duplicates screens (`Features/Vocabulary/VocabularyDuplicates.cs`, `NativeResourceStore.VocabularyCleanup.cs`).
- **References:** `CopyIds`, `KeeperId` → VocabularyWord.
- **Proposal:** written only by the server as part of `vocabulary.merge`, `vocabulary.keepApart` and `vocabulary.undoDecision`; devices read it.
- **Built:** those three kinds (docs/sync-contract.md). A device makes the same decision row at once under the shared ID (`DeviceStores/Library/DeviceDuplicateDecisions.cs`) and the server's row replaces it on the next pull; an undone merge's copies come back under `SyncIds.RestoredDuplicateCopy` on both.

---

## (1) Client write paths v2 would break today

Every write a device makes to a table that is not `DeviceWritable` is refused
(`DeviceSyncEndpoints.cs:399-400`), and no device delete reaches the server at all. On a device-build
head, these user actions would be lost or bounced back by the next pull:

- **Words and resources:** create, edit, delete or move a word (Vocabulary browser, Reading "add
  word", onboarding starter set), create or edit a resource, link or unlink words, bulk tags and
  language, duplicate merge, keep apart, undo: `VocabularyWord`, `LearningResource`,
  `ResourceVocabularyMapping`, `PhraseConstituent`, `VocabularyDuplicateDecision`.
- **Examples:** add, edit, flag, delete, AI quiz hint: `ExampleSentence`.
- **Skills:** create, edit, archive, delete: `SkillProfile`.
- **Progress outside the quiz:** learner marks (Known, Practice again, Start over), Cloze, Matching and
  Word Association answers, phrase-part exposures: `VocabularyProgress`, `VocabularyLearningContext`
  (no `vocabulary.mark`; other activities do not send `vocabulary.attempt`).
- **Activities:** Number Drill (`NumberAttempt`, `NumberMasteryProgress`), Minimal Pairs (all three
  tables), Word Association rounds (`WordAssociationScore`), graded activity records
  (`UserActivity`), Diary (`DiaryEntry`), Scene link images added on a device (`SceneImage`; photos
  and removals are covered), lookups (`VocabularyLookup`).
- **Deletes in the six writable tables:** removing a saved phrase (`StreamHistory`), plan Reset
  (`DailyPlan`), discarding an ad hoc session (`DailyPlanCompletion`).
- **Silently wrong rather than refused:** the six writable tables are applied without the
  `*UploadMerge` comparisons, so a late offline push overwrites a newer value (`LearnerSetting`,
  `SelfStudyRecent`, `ActivitySession`); `DailyPlanCompletion.MinutesSpent` from two devices
  overwrites instead of adding; a second device's plan or diary entry for the same day is refused
  by the unique index because IDs are random.
- **Device-side backfills** (`SyncService.cs:300-308`: lexical type, phrase parts, Known-word
  schedules) would write rows that can never upload.

Not broken: `UserProfile`, `MonitoredChannel`, `VideoImport` on native (written through the API).

## (2) Cross-table actions that must be atomic (one push change)

| Action | Rows | Code today |
|---|---|---|
| Create a word in a resource | VocabularyWord + ResourceVocabularyMapping (+ ExampleSentence, PhraseConstituent) | `NativeResourceStore.VocabularyBrowser.cs:444-446`, `LearningResourceRepository.NativeResources.cs:131-135` |
| Create a resource with its vocabulary (import, YouTube, Sam set, onboarding) | LearningResource + VocabularyWord × n + ResourceVocabularyMapping × n | `LearningResourceRepository.cs:666-673`, `VideoImportPipelineService.cs:471-519`, `CoachVocabularySetApplicationService.cs:590-607` |
| Delete a word | VocabularyWord + its mappings (+ progress, examples, phrase parts, minimal pairs) | `LearningResourceRepository.cs:1581-1620` |
| Delete a resource | LearningResource + its mappings | `LearningResourceRepository.cs:745-801` |
| Merge duplicate words / undo | VocabularyWord, ResourceVocabularyMapping, VocabularyProgress (folded), VocabularyLearningContext, MinimalPair(+Attempt), PhraseConstituent, ExampleSentence, VocabularyDuplicateDecision | `LearningResourceRepository.cs:2726-2973`, `:3211-3273`, `LearningResourceRepository.DuplicateDecisions.cs:169-198,519-572` |
| Answer a question | VocabularyLearningContext + VocabularyProgress (+ VocabularyStageChange) + ActivitySession (+ DailyPlanCompletion) | `NativeQuizAttemptCommitterAdapter.cs:179-213`; v2 covers the first two in `vocabulary.attempt` |
| Phrase-part exposures with an answer | VocabularyProgress × n + VocabularyLearningContext × n for constituents | `NativeQuizAttemptCommitterAdapter.cs:544-578` |
| Number Drill answer | NumberAttempt + NumberMasteryProgress | `NumberSessionService.cs:183-218` |
| Generate or reset today's plan | DailyPlan + DailyPlanCompletion × n | `PlanService.cs:224-226`, `:290-302` |
| Delete a minimal pair | MinimalPair + its attempts | `NativeMinimalPairStore.cs:150-152` |
| Delete a conversation | Conversation + ConversationChunk × n | `ConversationRepository.cs:346-347` |
| Replace a phrase's parts | PhraseConstituent remove + add | `LearningResourceRepository.cs:1722-1726` |

Each is either one named change kind the server runs with its existing code, or (for the answer
case) History rows the server folds. If Calculated tables are never uploaded, the answer and Number
Drill rows reduce to one History change each.

## (3) The five `*UploadMerge` rules

All five sit on `LatestCopyUploadMerge` (`SentenceStudio.Api/Sync/LatestCopyUploadMerge.cs`): an
uploaded copy that meets the stored row of the same ID wins only when its timestamp is later
(`UploadIsNewer`, `:104-105`); a losing copy is dropped before CoreSync sees it, and a stored winner
is touched so the uploader downloads it. Only the owner's rows are read or written.

| Rule | Table | Compared column | Extra |
|---|---|---|---|
| `NumberMasteryUploadMerge` | NumberMasteryProgress | `LastReviewed` | none |
| `ActivitySessionUploadMerge` | ActivitySession | `UpdatedAt` | a different run of the same launch that loses is kept as its own record (`SyncIds.ActivitySessionRecord`), in-progress becomes abandoned |
| `VocabularyLookupUploadMerge` | VocabularyLookup | `LastLookedUpAt` | the earlier `FirstLookedUpAt` of the two copies is kept |
| `SelfStudyRecentUploadMerge` | SelfStudyRecent | `LastStudiedAt` | none |
| `LearnerSettingUploadMerge` | LearnerSetting | `UpdatedAt` | none |

The two other merge rules named in the plan: `VocabularyProgressConcurrentMerge` (stored progress
plus only the uploaded answers the server lacks, re-scored) and `NativeProgressIdentityReconciler`
(two devices' first progress rows for one word adopt one ID on download). Both disappear once
progress is Calculated.

## Decisions (Captain, 2026-12-19)

1. **Today's plan made on two devices offline.** Plans are built on the device by
   `DeterministicPlanBuilder`; `LlmPlanGenerator` (`Shared/Services/Plans/LlmPlanGenerator.cs`) is a
   placeholder that calls the same builder, so no AI is involved and an offline plan is possible.
   Rule: the first plan the server receives for an owner and day stands; the other device switches
   to it, and the minutes it recorded still count.
2. **Deleting a word or minimal pair keeps its answer history.** The row is hidden, not erased.
3. **Two offline edits of the same diary entry or resource text:** the later edit wins.
4. **Smart-resource word links are computed on the server.**
5. **Media lives in Azure storage, cached on the device** for offline use and quick playback.
   Speech clips already work this way (`Api/Speech/SpeechClipStore.cs` blob container; the device
   keeps them in `AudioCache` and regenerates a missing one,
   `Native/Activities/Shadowing/NativeShadowingAudio.cs:112`). Scene photos now work the same way:
   uploaded to the same container under `scene-images/`, recorded in the synced `SceneImage` rows,
   and kept on each device (docs/sync-contract.md, "Scene photos").
6. **MAUI is not retired.** It moves onto the new layer when cheapest: after iOS and Android are
   proven, before CoreSync is retired (phase 6).
