# NativeAOT data plan, phase 1: the contract and the server

Plan: `docs/nativeaot-data-plan-2026-12.md`. Input: `docs/sync-table-inventory.md` (every synced
table's writers, kind and rule, and the Captain's answers of 2026-12-19). Protocol:
`docs/sync-contract.md`. Branch `nativeaot-data-phase0`, not pushed. Sync v2 runs beside CoreSync;
no shipped app uses it.

## What phase 1 built

| Step | What | Commits |
|---|---|---|
| 1. The later edit wins | Each device-writable table has a write rule (`DeviceSyncTables.cs`): a row's time column, or the change's time, must be at least the stored row's; the five CoreSync `*UploadMerge` rules carried over. A refused change gets the server's row back. | fae47951, 45b6fb56, 311d6656 |
| 2. Deletes | `row.delete`: the row goes and the existing deletion log (`SyncDeletion`, now with the device's time) refuses older edits, whoever deleted it; a later edit brings it back. Words and minimal pairs are hidden, never erased (`SyncHiddenRow`), so their answers and progress stay. | as above, 1149b14d |
| 3. One plan per day | Per-day IDs (`SyncIds.DailyPlan`, `DailyPlanCompletion`, `DiaryEntry`); the first plan the server receives for a day stands and a second device adopts it. `plan.progress` adds minutes instead of overwriting them. | as step 1 |
| 4. Change kinds | `vocabulary.create/update/delete/merge/mark`, `resource.create/delete/link/unlink`, `phrase.setParts`, `history.add`, `profile.update`: one transaction each, owner-checked, applied once per change ID; words and the profile merge field by field (`SyncFieldTime`). Smart lists are the server's. | d8e031e8, 1149b14d, 6b4b98e8, 12969e59 |
| 5. Server repairs | Word classification, phrase parts and the smart lists' words run on the server (at API startup and after a push that changed words), never on a device on sync v2. | 1b0ab19d, a3c7d841, 563a921a |

## Schema changes (approved by the Captain, 2026-12-19, before production)

All are PostgreSQL only, with no change to the EF model, so the shipped apps and their SQLite
databases are untouched; only the sync v2 endpoints read or write them.

- `20261219060000_AddSyncChangeLog`: the change log and its triggers (phase 0).
- `20261219180000_AddSyncDeletionChangedAt`: the device's time of a delete, added to the existing
  deletion log (`SyncDeletion`). It replaced a separate tombstone table that duplicated that log.
- `20261219220000_AddSyncHiddenRowAndFieldTime`: words and minimal pairs devices deleted, and when a
  device last set each merged field.
- `20261220000000_AddSyncWordMerge` (phase 2): which word each merge removed and the word kept.

Checked against existing tables (2026-12-19): only the tombstone table duplicated one
(`SyncDeletion`). `SyncHiddenRow` has no counterpart (no model has a hidden or deleted flag for
words or pairs); `SyncFieldTime` has none (no per-field times exist); `SyncWordMerge` is not
`VocabularyDuplicateDecision`, which records only duplicate-scan decisions with their undo data,
holds the merged copies as one joined string, and is not written by every merge.

The MAUI startup's Known-schedule fix does not move to the server: it decides Known from the score
alone, which `KnownRuleGuardTests` forbids outside the one rule, and the rows it repairs (scheduled
before PR #155) have been repaired by the MAUI devices and uploaded (`docs/sync-contract.md`,
"Server repairs").

## Gaps

Product-neutral, to do in phase 2 or when the feature that needs them moves:

- **Reads that do not see hidden words.** The web, MAUI, plans and Sam still show a word a device
  deleted. There is no single query to change: about 150 reads of `VocabularyWords` in Shared, the
  API and the WebApp, 87 of them through `OwnedBy`, and `SyncHiddenRow` is not in the EF model.
  Adding it to the model is a schema change for both providers. Smart lists (step 5) and sync v2 pulls
  already leave hidden words out.
- ~~Deletes made on the web or the API leave no tombstone~~: closed. Deletes use the existing
  deletion log, which every delete path writes.
- **Nothing on a device queues `row.delete` yet;** no device feature deletes those tables today.
- **Plan time:** a device can undercount its own minutes if a pull raised an item's minutes while its
  timer ran; a device whose plan lost keeps its minutes only for items in the surviving plan.
- **Links:** a device unlinking a word while another, not yet synced, links it again brings the
  link back.
- **Mark Known** refused for a word with no server progress keeps showing Known on the device until
  the word's next answer.
- **The profile has no last-changed time,** so an older device edit can overwrite a web edit of the
  same field.
- **Number Drill mastery** is calculated in the order answers reach the server, with the server's
  time for due dates.
- A refused word creation does not send back its example sentences.
- Conversation chunks, scene images and `NumberMasteryProgress` have no device write rule yet;
  scene photos need an upload to storage (Captain, 2026-12-19: media in Azure storage, cached on the
  device).
- The change log, tombstones and hidden rows are not cleared when an account is deleted (the change
  log's gap predates phase 1).
- The server and the web still give plans random IDs; the rule that returns the server's plan for
  the same day covers them.
- The device build still registers the EF `NativeResourceStore`, whose Resources list refreshes
  smart lists on the device. The device store that replaces it must not: smart lists are the
  server's.
- After a push the server refills the learner's smart lists, a few queries per list. If that shows
  in push times for a large account, refill only the lists a change can move.

## Checks

On scratch PostgreSQL (`ss-nativeaot-test-pg`, port 55439) and the local test projects; each
step's commit message and the session notes carry its counts. Step 5's
`tests/SentenceStudio.Api.Tests/Sync/DeviceSyncRepairsPostgresTests.cs` pushes a phrase without a
classification, with an answer and a deleted second phrase, and checks the classification, its
parts, the Phrases list (holding the phrase and not the deleted one, the other learner's list
untouched) and that one pull carries all three; and that a push of plan time alone repairs nothing.

## Running (2026-12-19, 9:15–9:20 AM CST)

Branch head 705a722b, on the isolated session stack (`scripts/session-stack.sh`, API
http://localhost:53235, its own PostgreSQL), not the Captain's stack.

- **Server.** The API was rebuilt and restarted in place (Aspire's `rebuild` command on the `api`
  resource), keeping the stack's database. `__EFMigrationsHistory` lists
  `20261219180000_AddSyncTombstone` and `20261219220000_AddSyncHiddenRowAndFieldTime`; the tables
  `SyncTombstone`, `SyncHiddenRow` and `SyncFieldTime` exist beside `SyncChange` and CoreSync's
  `__core_sync_ct`.
- **App.** The Debug iOS app on the device layer (`scripts/ios-build.sh sim --api
  http://localhost:53235 -- -p:NativeDataLayer=Device`) was installed over the existing app on the
  Proof and Measure iPads, data kept (Proof 310 answers at position 3041, Measure 310 at 3041).
- **Proof iPad.** Resumed the quiz and answered 우유 "milk" (3/10, "3 correct"); then More, Mark
  Known on 토다토. The log shows `pushed 3 (0 refused)` and `pushed 2 (0 refused)`; the outbox
  is empty. Screenshots: `~/work/sstudio-nativeaot-2026-12/phase1-proof-answer.png`,
  `phase1-proof-markknown.png`.
- **Server rows.** The learner has 311 answers; the progress row for 토다토
  (word 1a470b8b…) has `IsUserDeclared` true, declared 15:17:46 UTC (9:17 AM CST).
- **Measure iPad.** Relaunched: `pulled 5 rows, position 3048`; 311 answers and the 토다토 row
  declared Known. Study shows "1 known of 3,010 words" and "+1 known"
  (`phase1-measure-study.png`).
- **Beside CoreSync.** The v2 writes are in CoreSync's change log (`__core_sync_ct` id 10631 is
  the 토다토 progress row), so a MAUI device on CoreSync receives them. The CoreSync route
  `/api/sync-agent/store-id` answers 403 to an anonymous call (mapped, authorization on). A full
  MAUI sync round was not run.
- Before Mark Known this build threw on the device layer; it now saves and syncs.
