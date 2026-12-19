# NativeAOT data plan, phase 1: the contract and the server

Plan: `docs/nativeaot-data-plan-2026-12.md`. Input: `docs/sync-table-inventory.md` (every synced
table's writers, kind and rule, and the Captain's answers of 2026-12-19). Protocol:
`docs/sync-contract.md`. Branch `nativeaot-data-phase0`, not pushed. Sync v2 runs beside CoreSync;
no shipped app uses it.

## What phase 1 built

| Step | What | Commits |
|---|---|---|
| 1. The later edit wins | Each device-writable table has a write rule (`DeviceSyncTables.cs`): a row's time column, or the change's time, must be at least the stored row's; the five CoreSync `*UploadMerge` rules carried over. A refused change gets the server's row back. | fae47951, 45b6fb56, 311d6656 |
| 2. Deletes | `row.delete`: the row goes and a tombstone (`SyncTombstone`) refuses older edits; a later edit brings it back. Words and minimal pairs are hidden, never erased (`SyncHiddenRow`), so their answers and progress stay. | as above, 1149b14d |
| 3. One plan per day | Per-day IDs (`SyncIds.DailyPlan`, `DailyPlanCompletion`, `DiaryEntry`); the first plan the server receives for a day stands and a second device adopts it. `plan.progress` adds minutes instead of overwriting them. | as step 1 |
| 4. Change kinds | `vocabulary.create/update/delete/merge/mark`, `resource.create/delete/link/unlink`, `phrase.setParts`, `history.add`, `profile.update`: one transaction each, owner-checked, applied once per change ID; words and the profile merge field by field (`SyncFieldTime`). Smart lists are the server's. | d8e031e8, 1149b14d, 6b4b98e8, 12969e59 |
| 5. Server repairs | Word classification, phrase parts and the smart lists' words run on the server (at API startup and after a push that changed words), never on a device on sync v2. | 1b0ab19d, a3c7d841, 563a921a |

## Schema changes that need the Captain's approval before production

All three are PostgreSQL only, with no change to the EF model, so the shipped apps and their SQLite
databases are untouched; only the sync v2 endpoints read or write them.

- `20261219060000_AddSyncChangeLog`: the change log and its triggers (phase 0).
- `20261219180000_AddSyncTombstone`: rows devices deleted.
- `20261219220000_AddSyncHiddenRowAndFieldTime`: words and minimal pairs devices deleted, and when a
  device last set each merged field.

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
- **Deletes made on the web or the API leave no tombstone,** so a device's older full copy can bring
  the row back.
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
