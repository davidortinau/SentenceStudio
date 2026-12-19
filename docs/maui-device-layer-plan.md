# MAUI apps on the device data layer

The Captain, 2026-12-19: the MAUI apps are not retired; they move onto the new layer when cheapest,
after the native iOS and Android apps are proven and before CoreSync is retired (phase 6 of
`docs/nativeaot-data-plan-2026-12.md`). The approved plan reads "all adopt the new way": no client
stays on EF Core and CoreSync. This is the plan for that move, and batch 1 of it.

MAUI is not built with NativeAOT, so EF Core itself is not what forces the move; CoreSync is. Phase 6
removes CoreSync, the merge rules and the old endpoints, and a MAUI install still on CoreSync would
stop syncing then.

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
3. **Sync.** MAUI registers `DeviceSyncClient` and the device sync service instead of CoreSync, behind
   a build switch (`MauiDataLayer=Device`, mirroring the native `NativeDataLayer=Device`), so a shipped
   MAUI build changes only when the switch is turned on by default.
4. **Startup repairs** do not run on the device layer; the server does them after each push
   (phase 1 step 5). The Known-schedule fix stays a CoreSync-build repair.

## Moving an existing install without losing a row

An installed MAUI app has `sstudio.db3`: EF schema, CoreSync tracking, and possibly local changes
CoreSync has not uploaded yet, or rows it uploaded and the server left out (rows the server could not
place for the owner, `NativeOwnerSyncProvider.cs:430`). The move must never lose either.

The order on the first start of a device-layer MAUI build (batch 1 builds steps 1 to 6 as
`LegacyInstallMigration` in `SentenceStudio.DeviceData/Legacy`):

1. **Nothing to do** when there is no `sstudio.db3`, or the owner's device folder already has the
   migration marker (`legacy-migration.json`).
2. **Unsynced changes go up first, through CoreSync.** Count the local changes CoreSync has not
   uploaded: `__CORE_SYNC_CT` rows with no source (`SRC IS NULL`, made on this device) above the
   remote anchor's `LOCAL_VERSION`. If there are any, run one CoreSync sync (the caller passes it in;
   the CoreSync code stays in the MAUI build until phase 6) and count again. If any remain (offline,
   server refused, sign-in expired), stop and keep running on the old path; try again next start.
   The device layer never starts while CoreSync still holds something only this device has. That
   sync is the one the old build runs at every start; it is the only write the old file gets.
3. **Back up.** Copy `sstudio.db3` into `{device root}/{owner}/legacy-backup-{UTC time}/` with
   SQLite's online backup API, read-only on the source, so committed WAL content is included and the
   original file, its `-wal` and `-shm` are never written. Check the copy with `PRAGMA
   integrity_check` and compare every table's row count with the source. A failed check stops the
   move; nothing else happens. The backup is taken here, after the upload and just before the first
   step the old path never takes, so it holds exactly the state moved from, and a start that stops at
   step 2 leaves no copy behind.
4. **Full pull** into the new device database through the v2 sync client.
5. **Reconcile.** For every synced table in both databases, list the rows the signed-in learner owns
   in the old file that are not in the new one (same owner rules as `SyncRowOwners`: an owner column,
   or the owner of the parent resource, progress row or phrase word). These are rows the server never
   had or refused. Each is written to `local-only-rows.json` in the backup folder (table and ID; the
   full row is in the backup copy) and counted in the log. They are not discarded: the backup copy is
   kept, and importing them into the outbox is batch 5's decision (below).
6. **Marker.** Write `legacy-migration.json` with the backup folder, the counts and the time, and
   only then let the device layer serve the app. The old `sstudio.db3` stays where it is, untouched,
   until phase 6 and the Captain's go.

## Batches

Each batch has its own files; registrations go in one file per batch, as in native phase 2.

| # | Batch | Files it owns |
|---|---|---|
| 1 | **Foundation and the move of an existing install** (this branch): `LegacyInstallMigration`, the CoreSync pending-change reader, backup with verification, reconciliation report, marker; tests on real SQLite with an EF-migrated, CoreSync-provisioned old database | `src/SentenceStudio.DeviceData/Legacy/*`, `tests/SentenceStudio.UnitTests/Data/LegacyInstallMigrationTests.cs` |
| 2 | **Device stores in their own project** (`SentenceStudio.DeviceStores`), moved from `Native/Device`; Native references it | `src/SentenceStudio.DeviceStores/*`, project files, `Native/Device/*Registration.cs` |
| 3 | **MAUI host on the switch**: `MauiDataLayer=Device` registers the device database, sync client and stores in AppLib instead of EF and CoreSync, calls `LegacyInstallMigration` at sign-in | `AppLib/Services/CoreServiceExtensions.cs`, `AppLib/ServiceCollectionExtentions.cs`, a new `AppLib/Services/DeviceDataRegistration.cs`, the head project files |
| 4 | **Shared Razor UI on the seams**: pages and AppLib services take store interfaces; three `ApplicationDbContext` pages move behind a store; WebApp unchanged | `src/SentenceStudio.UI/Pages/*`, `AppLib/Services/*Service.cs`, `Shared/Data/Stores/*` (new members, EF and device implementation together) |
| 5 | **Local-only rows**: decide and build what happens to rows step 5 lists (queue each as its change kind, or show them to the learner) | `DeviceData/Legacy/*`, `DeviceStores/*` |
| 6 | **Switch on**: the MAUI heads build with the device layer by default, after the journey below passes on every MAUI head | head project files |

Order: 1, 2, then 3 and 4 together (both needed before a MAUI build on the switch can start), 5, 6.

## Tests

- **Real SQLite, old schema:** an old database made from EF's model and CoreSync's own
  provisioning (`SqliteSyncProvider.ApplyProvisionAsync`), synced to a CoreSync server store, with
  synced, unsynced and left-out rows, run through `LegacyInstallMigration` (batch 1, done:
  `tests/SentenceStudio.UnitTests/Data/LegacyInstallMigrationTests.cs`). Batch 3 adds the same run
  on a file made by the real MAUI start (`SyncService.InitializeDatabaseAsync`, SQLite migrations).
- **Simulation:** a MAUI device joins `tests/SentenceStudio.Sync.Simulation.Tests` as a fourth device
  for the first learner once batch 3 exists: it starts on an old database with unsynced changes, moves,
  and the end checks must still hold.
- **Running app:** the MAUI iOS head on a simulator against an isolated stack, on an install that has
  used the CoreSync build first: unsynced answer made offline on the old build, then the device-layer
  build installed over it, then sign-in, the answer on the server, Study, the Library, a quiz answer,
  restart. Then the same on MAUI Android and MacCatalyst.
- **WebApp:** its tests and a Playwright pass over the pages batch 4 touches.

## Decisions for the Captain

- **Batch 5, rows the server never had:** queue each one again as a change (it may be refused again),
  or show them to him to keep or drop. Until he decides, they stay in the backup copy and the report.
- **Batch 6, when the MAUI heads switch on by default,** and an install of a device-layer MAUI build
  on Duotopia, each with his go.
