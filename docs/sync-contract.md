# Device sync contract, version 2

The protocol between a device's own database and the server, replacing CoreSync
(`docs/nativeaot-data-plan-2026-12.md`). Every client that keeps a local database follows it: the
native iOS and Android heads first, then MAUI and a future Flutter port. Messages are C# records in
`src/SentenceStudio.Contracts/Sync/SyncContract.cs`; the server is
`src/SentenceStudio.Api/Sync/V2/`; the .NET device side is `src/SentenceStudio.DeviceData/Sync/`.

JSON uses web defaults: camelCase message properties; a row's columns keep the database's names.
Every request carries the signed-in learner's bearer token; the server takes the owner from the
token alone, never from the message.

## The rule: the server decides

Each synced table is one of three kinds (`DeviceSyncTables.cs` lists them):

| Kind | Tables | A device |
|---|---|---|
| History | `VocabularyLearningContext` (answers) | sends what happened (`vocabulary.attempt`); never edits |
| Editable | `LearnerSetting`, `DailyPlan`, `DailyPlanCompletion`, `ActivitySession`, `SelfStudyRecent`, `StreamHistory` | sends the fields it changed (`row.upsert`) |
| Calculated or server-owned | `VocabularyProgress`, `VocabularyStageChange`, words, resources, skills, profile, ... | only reads; a local copy made offline is provisional and replaced by the next pull |

What a pull brings replaces the device's copy, except a row the device still has a change queued for.

## Sync round

Push first, then pull, one round at a time per device database.

### `POST /api/sync/v2/push`

```json
{
  "deviceId": "7f0c2c8e-2a49-4c1e-9d3b-0b1f3d1a6e55",
  "changes": [
    {
      "changeId": "4b8f9a1e-0c55-4d0e-8a51-2f0e6b7c9d10",
      "kind": "vocabulary.attempt",
      "at": "2026-12-18T23:41:07.512Z",
      "data": {
        "contextId": "e3c1d9a4-5b6f-4a7e-8c9d-0e1f2a3b4c5d",
        "vocabularyWordId": "0b9d7c1e-...",
        "activity": "VocabularyQuiz",
        "inputMode": "Text",
        "wasCorrect": true,
        "difficultyWeight": 1.0,
        "contextType": null,
        "learningResourceId": "a1b2c3d4-...",
        "userInput": "사과",
        "expectedAnswer": "사과",
        "responseTimeMs": 2140,
        "userConfidence": null,
        "penaltyOverride": null,
        "learnedAt": "2026-12-18T23:41:07.512Z"
      }
    },
    {
      "changeId": "9a0e7d6c-...",
      "kind": "row.upsert",
      "at": "2026-12-18T23:41:09.003Z",
      "data": {
        "table": "ActivitySession",
        "id": "5d4c3b2a-...",
        "fields": { "Status": 2, "CompletedAt": "2026-12-18 23:41:09.0030000", "UpdatedAt": "2026-12-18 23:41:09.0030000" }
      }
    }
  ]
}
```

Answer, one result per change in the same order:

```json
{ "results": [
  { "changeId": "4b8f9a1e-...", "status": "applied" },
  { "changeId": "9a0e7d6c-...", "status": "refused", "reason": "A value does not fit its column.",
    "current": { "table": "DailyPlan", "id": "5e6f...", "row": { "Id": "5e6f...", "...": "every column" } } }
] }
```

- `applied`: done. `duplicate`: this change ID was applied before; nothing happened again.
  `refused`: it can never apply (another learner's row, a table devices do not write, a value of the
  wrong type, a second plan for the same day). A refusal records nothing, so sending it again is
  refused again.
- A refused `row.upsert` carries `current`: the server's copy of the row, in the pull's row form
  (`row: null` when the server has none, or it is another learner's). The device removes every
  answered change from its outbox, refused ones included, and puts `current` in place of its own
  copy, so a refused edit does not linger on the device. A change with no answer stays queued.
- A value the database rejects (PostgreSQL SQL state class 22 or 23: wrong type, NOT NULL, unique,
  foreign key) refuses that change only; the rest of the batch still applies.
- A server error (HTTP 5xx, a timeout) answers nothing: everything stays queued and is sent again
  with the same change IDs.
- `vocabulary.attempt`: kept once under `contextId` and scored into the word's progress with the
  shared scoring (`VocabularyProgressService.ApplyAttemptScoring`). The word must be the learner's.
- `row.upsert`: when the row exists (read `FOR UPDATE`) an `UPDATE` of only the named fields; when
  absent, an `INSERT` of the named fields. Not `INSERT ... ON CONFLICT`: PostgreSQL checks NOT NULL
  on the proposed row before the conflict, which refused every partial update of a row with required
  columns. A new row therefore names every required field. The owner column is set by the server;
  naming another owner is refused.

### `POST /api/sync/v2/pull`

```json
{ "position": 3011, "cursor": null, "limit": 1000 }
```

```json
{
  "rows": [
    { "table": "VocabularyProgress", "id": "c9d8e7f6-...", "row": { "Id": "c9d8e7f6-...", "UserId": "45d7...", "VocabularyWordId": "0b9d...", "MasteryScore": 0.42, "UpdatedAt": "2026-12-18T23:41:10.218734", "...": "every column" } },
    { "table": "LearnerSetting", "id": "11aa22bb-...", "row": null }
  ],
  "position": 3014,
  "cursor": null,
  "more": false
}
```

- `position` 0 (or any `cursor`) is a full copy: every row of the learner, table by table, paged;
  keep sending the returned `cursor` until `more` is false. Otherwise the pull returns each row the
  learner's change log moved after `position`, newest state only.
- `row: null` means the row is gone (deleted, or no longer the learner's).
- A row is every column of the table under its database name. Times are UTC; the device stores them
  as fixed-width text `yyyy-MM-dd HH:mm:ss.fffffff`. A PostgreSQL `date` column (`DailyPlan.Date`,
  `DailyPlanCompletion.Date`) is sent as that day's midnight, a time like every other, so the device
  compares it with what it wrote. Booleans are `true`/`false` (stored 1/0).
- The device writes each page and the returned `position`/`cursor` in one transaction, so a pull
  interrupted at any point resumes where it stopped.
- A device skips a pulled row while it holds a queued change to it (for `VocabularyProgress`, a
  queued answer for the same word). A device's provisional progress row for a word is replaced by
  the server's, and its answers are re-pointed to the server's row.

## Server side

`20261219060000_AddSyncChangeLog` (PostgreSQL): a counter per learner (`SyncOwnerVersion`), one
entry per changed row (`SyncChange`: owner, table, row, version, deleted), and applied change IDs
(`SyncAppliedChange`). A trigger on every synced table records each insert, update and delete for
the row's owner (and, when a row moves between learners, a delete for the old one). The triggers are
`DEFERRABLE INITIALLY DEFERRED` constraint triggers: they run at commit, so a transaction holds a
learner's counter row only for the moment of its commit and two writers cannot deadlock on it.

Tests: `tests/SentenceStudio.Api.Tests/Sync/DeviceSyncPostgresTests.cs` (two learners on PostgreSQL),
`tests/SentenceStudio.Native.Tests/Device/Sync/DeviceSyncClientTests.cs` (the device side on SQLite).
