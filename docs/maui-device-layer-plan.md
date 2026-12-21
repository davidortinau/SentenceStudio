# MAUI apps on the device data layer

The Captain, 2026-12-19: the MAUI apps are not retired; they move onto the new layer when cheapest,
after the native iOS and Android apps are proven and before CoreSync is retired (phase 6 of
`docs/nativeaot-data-plan-2026-12.md`). The approved plan reads "all adopt the new way": no client
stays on EF Core and CoreSync. This is the plan for that move, and batch 1 of it.

MAUI is not built with NativeAOT, so EF Core itself is not what forces the move; CoreSync is. Phase 6
removes CoreSync, the merge rules and the old endpoints, and a MAUI install still on CoreSync would
stop syncing then.

## Status, 2026-12-19 (branch maui-device-layer, not pushed)

The move is done on the branch; the sections below are the plan as written before it.

- **Cut-over.** `SentenceStudioAppBuilder` registers `AddSharedUiDeviceData` (one SQLite database
  per owner under `AppData/device/<owner>/device.sqlite`) and the v2 sync (`ActiveProfileDeviceSync`)
  instead of `AddDataServices`, `AddSyncServices` and CoreSync. The old `sstudio.db3` is left on
  the device, unread and not deleted. `MauiDeviceDataSourceContractTests` pins this.
- **Composition.** The SharedUi device composition lives in `SentenceStudio.Native`
  (`Device/SharedUi`); `SentenceStudio.MauiCompatibility` references Native. Nothing references
  MauiCompatibility.
- **Gates.** `SharedUiDeviceHostTests`: every `[Inject]` of every shared component resolves and
  reaches no EF type (the open-gaps list is empty), and every service of ours the composition
  registers resolves.
- **First launch of an install signed in from before:** its device database has never pulled, so
  `InitializeDatabaseAsync` marks the first sync as running and the router waits for it instead of
  sending the learner to onboarding. The startup sync runs after the silent session restore.
- **Server-owned features.** Channels and video imports go to `api/channels` and `api/imports`
  (`ApiYouTubeLibrary`, no retries on its POSTs); `CleanupStaleImportsAsync` returns 0 because the
  server owns import state. Custom conversation scenarios are read only on devices: saving one
  throws instead of reporting it saved.
- **Kept on EF:** the DEBUG migration-validation mode (`MigrationValidationOptions`) still uses
  `AddMigrationValidationDataServices`; it validates the old database and is never on in Release.
- **Left for later:** Shared and AppLib still reference the CoreSync packages (the server and the
  validation mode use them); they go with phase 6. (Done in phase 6: no client references EF Core
  or CoreSync, `docs/nativeaot-phase6.md`.)
- **Ran:** the MAUI iOS head on an iPad simulator against an isolated stack: sign-in, full pull
  (3,013 words), Home, Vocabulary, a quiz answer written locally and pushed (200, outbox empty),
  restart with the row kept and the startup sync pulling.

## How MAUI reaches data today

| Layer | What it uses | Where |
|---|---|---|
| Database | One EF Core SQLite file, `sstudio.db3` in the app data folder, migrated at start | `Common/Constants.cs`, `SyncService.InitializeDatabaseAsync` (`Shared/Services/SyncService.cs:87`) |
| Sync | CoreSync's SQLite provider over the same file, its tracking tables `__CORE_SYNC_CT`, `__CORE_SYNC_REMOTE_ANCHOR`, `__CORE_SYNC_LOCAL_ID`; owner-checked wrapper | `AppLib/ServiceCollectionExtentions.cs:25-97` (`AddSyncServices`, `AddOwnerCheckedSync`), `SyncService` |
| Startup repairs | Word classification, phrase parts, Known schedules, run on the device | `SyncService.cs:300-308` |
| Repositories | 20 concrete EF repositories registered as singletons or scoped | `AppLib/Services/CoreServiceExtensions.cs:76-116`; `AddEfStores` forwards the store interfaces to them (`:91`) |
| Services over `ApplicationDbContext` | progress, plans, plan progress, activity timers, numbers, AI-backed activity services | `Shared/Services/*`, `AppLib/Services/*` (Clozure, WordAssociation, Teacher, Translation, NumberSession) |
| Shared Razor UI | about 45 files name an EF repository or `ApplicationDbContext`; most use `UserProfileRepository` (30 uses), `LearningResourceRepository` (18), `ExampleSentenceRepository` (8, through `IServiceProvider`), `DiaryEntryRepository`, `UserActivityRepository`, `StreamHistoryRepository`, `SkillProfileRepository`; three pages resolve `ApplicationDbContext` | `src/SentenceStudio.UI/Pages/*` (`Index.razor`, `DebugHealth.razor`, `VocabularyWordEdit.razor` for the context) |

The shared Razor UI also runs in the WebApp, on the server, where EF over PostgreSQL stays. So the
UI cannot simply lose EF: every seam it uses needs an EF implementation for the web and a device
implementation for MAUI.

## What moves

1. **Seams, not page rewrites.** The native work already made the seams the UI needs:
   `IUserProfileStore`, `IUserProfileWriteStore`, `ILearningResourceStore`, `ISkillProfileStore`,
   `ISkillProfileEditStore`, `IVocabularyProgressStore`, `IStreamHistoryStore` (`Shared/Data/Stores`),
   with EF implementations registered by `AddEfStores`. Pages and AppLib services switch from the
   concrete repository to the interface, one feature at a time. The WebApp keeps resolving the EF
   implementation; nothing changes for it. Where a page needs a call no interface has yet, the
   interface grows (EF and device implementation together, as batch A of the native phase 2 did).
2. **Device implementations are shared, not copied.** The device stores now live under
   `src/SentenceStudio.Native/Device`. That project carries native presenters and slice contracts but
   no platform UI types. MAUI must not take a dependency on native UI, and the cleanest line is to
   move the stores (and their registrations) into a project of their own,
   `SentenceStudio.DeviceStores`, referenced by `SentenceStudio.Native` and by `SentenceStudio.AppLib`.
   This is a file move with namespaces kept; no behaviour changes.
3. **Sync.** MAUI registers `DeviceSyncClient` and the device sync service instead of CoreSync. There
   is no build switch (Captain, 2026-12-19: "Don't bother with the switch"): the move is made on this
   branch and the MAUI heads cut over in one step when it merges.
4. **Startup repairs** do not run on the device layer; the server does them after each push
   (phase 1 step 5). The Known-schedule fix goes with CoreSync.
5. **EF out of `SentenceStudio.Shared`.** `ApplicationDbContext`, its migrations and the EF
   repositories and services move into a project of their own that the API, WebApp, Workers and
   tests reference and no device build does. That also removes the last two NativeAOT warnings
   (EF's requirements on the context's constructors).

## An existing MAUI install

Captain, 2026-12-19: "I'm not concerned about old data in Maui apps on device." A MAUI install on the
new layer starts a new device database (`{root}/{owner}/device.sqlite`) and fills it with a full pull
after sign-in. Rows the old database held that the server never had are not carried over. The old
EF database file (`sstudio.db3`) stays where it is: nothing reads, writes or deletes it. The
legacy-install move written first on this branch (backup, pending-change check, report) was removed
with this decision.

## Batches

| # | Batch | Files it owns |
|---|---|---|
| a1 | **Device stores MAUI needs in their own project** (`SentenceStudio.DeviceStores`): the stores that implement the shared store interfaces (`Native/Device/Stores`, `Progress`, `History`), namespaces kept; Native references it. The stores behind native-only contracts (`INativeResourceStore`, the quiz, plan and activity seams) stay in Native: MAUI's pages do not use those contracts | `src/SentenceStudio.DeviceStores/*`, project files |
| a2 | **EF out of Shared** into its own project | `src/SentenceStudio.Shared/Data/*`, `Migrations/*`, the EF services, project files |
| b | **MAUI host on the device layer**: AppLib registers the device database, sync client and stores instead of EF and CoreSync | `AppLib/Services/CoreServiceExtensions.cs`, `AppLib/ServiceCollectionExtentions.cs`, a new `AppLib/Services/DeviceDataRegistration.cs`, the head project files |
| c | **Shared Razor UI on the store interfaces**: pages and AppLib services take store interfaces; the three `ApplicationDbContext` pages move behind a store; WebApp keeps the EF implementations | `src/SentenceStudio.UI/Pages/*`, `AppLib/Services/*Service.cs`, `Shared/Data/Stores/*` (new members, EF and device implementation together) |

Order: a1, a2, then b and c together (both are needed before a MAUI build on the new layer starts).

## Size, measured 2026-12-19 (after batch a1)

- **a1 done:** `SentenceStudio.DeviceStores` holds the device profile, resource, skill, progress and
  stream-history stores, the answer and progress writers and their registrations. Every other store
  under `Native/Device` implements a native-only contract (`INativeResourceStore`, the quiz, plan,
  study and activity seams) and stays there.
- **a2, EF out of Shared:** 74 Shared files use EF outside the 73 migration files, and about 38
  other Shared files name types declared in them. One blocks the split directly:
  `DeterministicPlanBuilder` falls back to `new EfPlanBuildQueries(...)` when no `IPlanBuildQueries`
  is registered; that fallback has to become a registration first. Until batch b, AppLib (and through
  it Native) still references the EF project, so the two NativeAOT warnings go only when b lands.
- **b and c, what MAUI's pages and AppLib use:** files in `SentenceStudio.UI` and `AppLib` that name
  each EF-backed type: `UserProfileRepository` 36, `LearningResourceRepository` 25,
  `VocabularyProgressService` 15, `ProgressService` 14, `SkillProfileRepository` 13,
  `ApplicationDbContext` 9, `UserActivityRepository` 8, `StreamHistoryRepository` 7,
  `VocabularyLookupRepository`, `NumberSessionService`, `MinimalPairRepository` and
  `DiaryEntryRepository` 4 each, `ExampleSentenceRepository` and `ConversationService` 3,
  `SceneImageService` 2. Each needs an interface the WebApp keeps on EF and a device
  implementation; the existing store interfaces cover only part of `UserProfileRepository`,
  `LearningResourceRepository` and `SkillProfileRepository`. b without c gives a MAUI app whose pages
  fail at run time, so they land together.

## Tests

- **Simulation:** a MAUI device joins `tests/SentenceStudio.Sync.Simulation.Tests` as a fourth device
  for the first learner once batch b exists, and the end checks must still hold.
- **No EF on the MAUI host:** the device-registration test that resolves every service with the EF
  repositories set to throw extends to the MAUI host.
- **Running app:** the MAUI iOS head on a simulator against an isolated stack: sign-in, full pull,
  Study, a quiz answer synced, the Library vocabulary list, restart; cross-checked on a native
  simulator. Then MAUI Android and MacCatalyst.
- **WebApp:** its tests and a Playwright pass over the pages batch c touches.

## Sync with an expired access token (fixed on parity-2026-12)

On main, `ActiveProfileDeviceSync` skipped every sync while `IAuthService.IsSignedIn` was false,
and that is false once the cached access token expires (`IdentityAuthService.IsSignedIn`), so
background syncs stopped silently until something else refreshed the token. Branch
`parity-2026-12` treats a stored session (`HasStoredSessionAsync`) as signed in and lets the
first request refresh the token. With no session at all, Sync now (`SyncNowAsync`,
`SynchronizeForReadinessAsync`) throws `UnauthorizedAccessException` instead of reporting
success; background syncs still skip and record nothing. A failed run is recorded as abandoned
only when the owner changed or the session is gone, so offline with an expired token is an
Offline failure, and a pass stopped by an account switch runs again for the new owner. Tests:
`tests/SentenceStudio.Native.Tests/Device/Sync/ActiveProfileDeviceSyncFirstSyncTests.cs`.

## Decisions for the Captain

- **Installing a device-layer MAUI build on Duotopia,** with his go.

## On Duotopia

At 7:02 PM CST on 2026-12-19, a Release build of main b495ca51 was installed over the MAUI app
`com.simplyprofound.sentencestudio` (signed with the SentenceStudioiOS profile, against
production). The old database was backed up first to `~/sstudio-duotopia-maui-backup-20261219`
(4,680 words, integrity ok); `Library/sstudio.db3` stays on the phone, unread. The first pull
filled `Library/device/<owner>/device.sqlite` with the same counts as the native app's database
on the same phone: 4,092 words, 2,472 progress rows, 94 resources, 805 plan rows; nothing queued.
"SS MAUI" (`com.simplyprofound.sentencestudio.maui`) was left alone.
