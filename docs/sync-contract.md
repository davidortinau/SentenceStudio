# Device sync contract, version 2

The protocol between a device's own database and the server, and the only one: CoreSync was removed
in phase 6 (`docs/nativeaot-data-plan-2026-12.md`, `docs/nativeaot-phase6.md`). Every client that keeps a local database follows it: the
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
| Editable | `LearnerSetting`, `DailyReviewWord`, `DailyPlan`, `DailyPlanCompletion`, `ActivitySession`, `SelfStudyRecent`, `StreamHistory`, `DiaryEntry`, `VocabularyLookup`, `Conversation`, `ConversationChunk` | sends the fields it changed (`row.upsert`), a removal (`row.delete`), time on a plan item (`plan.progress`) |
| Media | `SceneImage` photos | uploads the photo (the server makes the row), removes with `sceneImage.delete` ("Scene photos" below) |
| Calculated or server-owned | `VocabularyProgress`, `VocabularyStageChange`, words, resources, skills, profile, ... | only reads; a local copy made offline is provisional and replaced by the next pull |

What a pull brings replaces the device's copy, except a row the device still has a change queued for.

## Sync round

Push first, then pull, one round at a time per device database. Once per device database, after
the pull, the rows it kept before their table synced are queued and pushed ("Rows kept before
sync" below).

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

`deviceId` is the install's id: a GUID in .NET's form (lowercase, `8-4-4-4-12`), made once and
kept across restarts. A push with anything else is answered 400 and nothing in it is applied: the
admin and diagnostics reads hand device ids on, so one must not carry text a client chose
(`docs/admin-api.md`, "Diagnostics"). A port that makes its own (Swift's `UUID().uuidString` is
uppercase) lowercases it.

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
- A refused `row.upsert`, `row.delete` or `plan.progress` carries `current`: the server's copy of the
  row, in the pull's row form (`row: null` when the server has none, or it is another learner's). A
  refused change of any other kind carries `rows`: the server's copy of each row it named (by ID, a
  null row when there is none; by a column, such as a word's progress or a resource's links, every
  matching row). The device removes every answered change from its outbox, refused ones included,
  and puts `current` and `rows` in place of its own copies, so a refused edit does not linger on the
  device. A change with no answer stays queued.
- A row that points at a row the server does not hold for this learner (a message whose
  conversation is not there) is refused. When the learner deleted that row (the deletion log names
  them), `current` is as above, so the device removes its copy. Otherwise the parent may still be
  on its way (queued after the child, or by an older build), so a refused change whose row the
  server does not hold either carries no `current`: the device keeps its row, and sends it again
  once the parent has arrived. Whether another learner holds that ID is not told.
- A value the database rejects (PostgreSQL SQL state class 22 or 23: wrong type, NOT NULL, unique,
  foreign key) refuses that change only; the rest of the batch still applies.
- A server error (HTTP 5xx, a timeout) answers nothing: everything stays queued and is sent again
  with the same change IDs.
- `vocabulary.attempt`: kept once under `contextId` and scored into the word's progress with the
  shared scoring (`VocabularyProgressService.ApplyAttemptScoring`). The word must be the learner's.
  An answer made before the word's Practice again or Start over (made elsewhere, arriving first),
  or before the practice that grew the word back from one, counts in the totals but leaves the
  score, streaks and schedule as the reset and the answers after it set them. An answer never
  removes a Known mark (`AfterLiveAttempt`).
- **When a stage changed.** `VocabularyStageChange.ChangedAt` is the time of the answer (`learnedAt`) or
  mark (`at`) that changed it, not of its arrival: a word learned offline on Monday and synced on Tuesday
  became Known on Monday, on every device (`ApplicationDbContext.SaveMadeAtAsync`). It is never later than the
  server's clock, and always later than the word's change before it (by a microsecond when the answer is
  older), so a word's changes in the order of their times each begin at the stage the one before ended at.
  What the web and the API do is timed as it is saved. Changes recorded before this rule keep their time.
- `row.upsert`: when the row exists (read `FOR UPDATE`) an `UPDATE` of only the named fields, if the
  table's write rule allows it (below); when absent, an `INSERT` of the named fields. Not
  `INSERT ... ON CONFLICT`: PostgreSQL checks NOT NULL on the proposed row before the conflict, which
  refused every partial update of a row with required columns. A new row therefore names every
  required field. The owner column is set by the server; naming another owner is refused.
  `form` beside `fields` (optional) says whether the learner made the edit in the row's own form (`true`); only
  a resource's is read ("Where a resource is from").
- `row.delete` (`{ "table", "id" }`, timed by the change's `at`): removes the learner's row unless it
  was changed after `at`; other devices pull it as `row: null`. Every delete is in the server's
  deletion log (`SyncDeletion`, AddSyncDeletionLog, filled by a trigger on each owned table for every
  delete path: devices, the web, cascades, CoreSync). A device's delete adds its own time
  (`ChangedAt`); any other is timed by the server (`DeletedAt`). A `row.upsert` of a deleted ID timed
  before the latest delete is refused, one timed after it makes the row again. Deleting a row the
  server does not hold is logged too, and an ID last deleted for another learner is refused. Rows with history
  of their own (words, minimal pairs) are not deleted this way: they are hidden by change kinds of
  their own, and keep their history (Captain, 2026-12-19).
- `plan.progress` (`{ "id", "date", "planItemId", "addMinutes", "completed" }`, timed by `at`): the
  minutes this device spent on the item since it last sent any, added to the server's (0 to 240, the
  total capped at 240 as every client caps it), so two devices' time on one item both count; a
  completion keeps the earliest completion time. The item is found by learner, day and plan item,
  not by `id`, so time counts on the server's row even when that row has another ID. A refusal (no
  such item that day) brings back the server's row for the item, or a null row under `id`.

### Change kinds for words, resources, history and the profile

Each is one transaction on the server: it applies whole or not at all. Owners are always the
signed-in learner; a row of another learner's, named anywhere in a change, refuses it.

| Kind | `data` | What the server does |
|---|---|---|
| `vocabulary.create` | `{ "id", "fields", "resourceIds" }` | makes the word when absent (the device's columns; `CreatedAt`/`UpdatedAt` default to `at`), then links it to each resource under `SyncIds.ResourceLink`. A named resource the learner deleted meanwhile is left out: the word is kept, and the change is answered `refused` with the word and, for that link, a null row |
| `vocabulary.update` | `{ "id", "fields", "base" }` | merges field by field (below) |
| `vocabulary.delete` | `{ "id" }` | hides the word (below); refused when the word was changed after `at` |
| `vocabulary.merge` | `{ "keeperId", "mergedIds", "decision" }` | runs the web's merge (`LearningResourceRepository.MergeInCallerTransactionAsync`), serializable: links, answers and progress move to the keeper, the copies go, and each copy is recorded in `SyncWordMerge` (copy, keeper). With `decision` (`{ "termKey", "decidedBy", "reason", "meaning", "language" }`, the AI's call) it runs `MergeAndRecordInCallerTransactionAsync` instead: every copy must be of `termKey`, the keeper takes `meaning` and `language` (null keeps its own), and the merge is recorded as a duplicate decision (ID `SyncIds.VocabularyDuplicateDecision`, kind `Merged`, with its undo record). A refused merge (a word hidden or another learner's) sends back every word it names with their links, sentences, minimal pairs and pair answers, phrase parts, progress and answers, and the decision it would have made |
| `vocabulary.keepApart` | `{ "copies": [{ "id", "meaning", "language" }], "decidedBy", "reason", "termKey" }` | the web's Keep Apart (`KeepApartInCallerTransactionAsync`), serializable: two or more of the learner's words of one term (`termKey`), each given its `meaning` and `language` when named; records the `KeptApart` decision under its shared ID, so the duplicate scan leaves them out. `decidedBy` is `Learner` or `Ai`. A refused one sends back its copies and, as removed, the decision |
| `vocabulary.undoDecision` | `{ "decisionId", "wordIds" }` | the web's Undo (`UndoDuplicateDecisionInCallerTransactionAsync`), serializable: the fields the decision changed go back unless edited since; an undone merge brings each removed copy back under `SyncIds.RestoredDuplicateCopy` (decision, copy), the ID the device gave it, with the learner's resources it was in; its answers stay with the kept word. Refused for another learner's decision or one undone already; a refused one sends back the decision and the words in `wordIds` (what the device's undo changed or brought back) with their links. When the merge was refused too (a copy was deleted elsewhere), the copies the device brought back never exist on the server: a device removes them with their links and calculated progress, and the server notes each in `SyncWordMerge` as the word it was a copy of, so an answer given on one counts there |
| `vocabulary.mark` | `{ "wordIds", "mark" }` (`known`, `practiceAgain`, `startOver`) | sets progress as the web does (`VocabularyProgressRepository.ApplyLearnerActionAsync`), timed by `at` (never later than the server's clock): a word whose mark was made after `at` (on another device, on the web, or a word grown back to Known) keeps it, so between two marks the later one stands whichever arrives last; a mark with any word left alone for that reason is refused and brings back the progress of every word it named; the words it did change stay changed. Mark Known is refused in Practice-led |
| `resource.create` | `{ "id", "fields", "words", "linkWordIds" }` | makes the resource, each new word (linked to it), and links the existing words. A word of the start (ID `sw:`) that the learner already has is not made ("Words of the start" below) |
| `resource.delete` | `{ "id" }` | `row.delete` of the resource: its links go, its words stay; a word it leaves in no resource goes into My Words (below), and My Words itself is refused while it is some word's only resource |
| `resource.link`, `resource.unlink` | `{ "resourceId", "wordIds" }` | adds each pair once (under `SyncIds.ResourceLink`), or removes the pairs; a pair linked or unlinked later than `at` keeps that later state (below) |
| `phrase.setParts` | `{ "phraseWordId", "partWordIds" }` | replaces the phrase's parts that are the learner's words, as the web's phrase editor does (under `SyncIds.PhrasePart`) |
| `history.add` | `{ "table", "id", "fields" }` | keeps a `DailyReviewAnswer`, `NumberAttempt`, `WordAssociationScore`, `MinimalPairAttempt` or `UserActivity` row once by its ID; a word it names that was merged away (`SyncWordMerge`, followed to the last keeper) counts for the keeper; a Number Drill answer refolds the mastery of its bucket from every answer in it (`NumberMasteryFold`), calculated here |
| `history.correct` | `{ "table", "id" }` | a Number Drill answer the learner overrode as correct after it was sent: sets `IsCorrect` and refolds the bucket once; refused for a missing answer or another learner's, nothing changes when it is already correct |
| `profile.update` | `{ "id", "fields", "base" }` | the learner's own profile, merged field by field; only the fields a learner edits (not `Email`, `Id`, `CreatedAt`) |
| `sceneImage.delete` | `{ "id" }` | removes the learner's Describe a Scene image and, once the push is committed, its stored photo (below); a row already gone is done, another learner's is refused |

- **Field by field.** A field applies when the server's copy still holds the value the device last
  saw (`base`: nobody else changed it), or when this edit is not older than that field's last
  change: when it was last set (`SyncFieldTime`), else the row's `UpdatedAt` (the profile has no row
  time: a field nobody has changed since the trigger below was added takes the edit). A device's edit records the device's time; the web, the API, Sam and the
  server's jobs record the server's time through a trigger (`AddSyncChangeTimeTriggers`), so an
  offline edit made before the web changed that field loses when it arrives. So two devices' edits
  of different fields both stand, and the later edit of one field wins, wherever it was made. An
  edit none of whose fields applies is refused and the device takes the server's row.
- **A resource's form** names only the fields the learner changed in it, compared with the values the form
  loaded, not with the row as it is now: the row may have been pulled anew while the form was open. So an
  edit of the title on a copy from before another device's harvest leaves the transcript, the type and every
  other field alone, on the device, on the server and in the web's save. The one rule is
  `LearningResourceValues` (`src/SentenceStudio.Shared/Models/`): a store gives each resource it reads the
  values it was read with (`LearningResource.Loaded`). No text and empty text count as the same, and no type or
  language as `Other`. With nothing changed nothing is written or sent, and `UpdatedAt` stays; words added are
  a `resource.link` of their own. The row is still settled by its `UpdatedAt`: an edit older than the
  server's row is refused whole. So *a resource has one unsent edit at most*: a device folds the one still queued
  into the new one (every field of both, the newer value, the later time, a new change ID), a harvest's too, and a
  field changed back is sent as it was. Otherwise a title saved at 10:00 would be refused for the tags the web
  changed at 10:30, though the learner saved the resource again at 11:00. An edit that a push is sending meanwhile
  is sent again in the new one. The earlier edit's fields then count as made at the later time. An app from before this rule sends every field of its form, so its later
  edit on a stale copy still overwrites what it did not change.
- **Links by time.** When a word was last linked to or unlinked from a resource is kept per pair
  (`SyncFieldTime`, row `ResourceId/VocabularyWordId`, column `Linked`): a device's change at its
  time, the web's at the server's (the same trigger; smart resources are left out). A
  `resource.link` or `resource.unlink` changes only the pairs it is not older than. When it names a
  pair changed later, the rest of it still applies, but it is answered `refused` with the server's
  link rows for every pair it named, so the device that sent it takes the later state (a removed
  link comes back to it, or a link it made goes).
- **Hidden, not erased.** A deleted word or minimal pair stays on the server with its answers and
  progress (Captain, 2026-12-19), listed in `SyncHiddenRow`; a pull sends it as `row: null` and a full
  copy leaves it out. Deleting a word also removes its links to the learner's resources and its
  phrase parts, and hides its minimal pairs; its progress and example sentences stay on the server
  but are no longer sent to devices (pulled as `row: null`), and a device removes them when it
  deletes the word. The web deletes the same way on PostgreSQL (`HiddenRows.HideWordAsync`), so
  every client hides. On the server a hidden row is out of every read through one named EF Core
  query filter (`HiddenRows.Filter`, PostgreSQL only) on words, progress, example sentences and
  minimal pairs, for the learner who hid it; answer history is not filtered, and the few writes
  that must still reach a hidden word's progress (a late answer) ask for it with
  `IgnoreQueryFilters([HiddenRows.Filter])`. An edit, link or merge of a hidden row is refused;
  a refused delete (the word was changed after it) sends back the word with its links and minimal
  pairs. A minimal pair made again after its delete (a `CreatedAt` later than when it was hidden)
  comes back with its answers.
- **Smart resources are the server's.** A device never makes one (`IsSmartResource` and
  `SmartResourceType` are the server's), and an edit, delete, link or unlink of one is refused: the
  server chooses their words (Captain, 2026-12-19).
- **My Words.** Every word is in at least one resource that is not a smart list, since the daily plan
  reaches a word only through one. A word that would be in none goes into the learner's My Words list
  of its language: its own `Language`, else that of the resource it is leaving, else the learner's
  target language (blank, `Unknown` and `Other` are no language). The rule is
  `src/SentenceStudio.Shared/Services/MyWords.cs`, carried out on devices by `DeviceMyWords` and on the
  server by `MyWordsLinks`.
  - *The list* is an ordinary resource (`Title` "My Words (Korean)", the language by its English name
    whatever the display language, `Tags` "my-words", `MediaType` "Vocabulary List") under
    `SyncIds.MyWords`: `mw:` and the first 16 bytes, as lower-case hex, of the SHA-256 of `owner U+001F
    language`, language trimmed and lower-case; so devices that make it offline make one. The ID is
    what marks it: a learner may change its title and tags.
  - *Its language is fixed.* Every client keeps the stored one when it saves the list. A `row.upsert`
    that names another (an app from before the rule) is applied without it and answered `refused` with
    the row as it stands.
  - *A device* applies it at the end of the learner's action, in the same transaction (a word added
    with no resource, taken out of its last one, left by a deleted resource, given another language,
    kept or brought back by a merge or its undo), and queues one `resource.create` of the list with the
    words in `linkWordIds`, also when it holds the list already: `resource.create` leaves a list that is
    there as it is, makes one another device deleted again, and links the words either way.
  - *The server* applies it too, for apps from before the rule and for two devices that each took one of
    a word's last links: a deleted resource's words in that change, and the words of a push's
    `vocabulary.create`, `resource.unlink` and `vocabulary.update` of `Language` once all its changes are applied (a device may save a word and link it in two changes), in a transaction of its own; if that
    fails the push fails and is sent again, and the repairs run either way (a change answered
    `duplicate` counts for both). The device receives the link with its pull.
  - *A word and its resource belong in one change:* a device names the resources of a new word in its
    `vocabulary.create`, and queues a word's new links before the ones it removes. An app from before
    the rule queues them apart, and a push (200 changes) or a sync can end between them. So the server
    marks a link it made for a push (`SyncFieldTime`, row `ResourceId/VocabularyWordId`, column
    `PlacedByPush`, the time of the change that left the word in no resource): when a link of that word
    to another resource arrives, made within 10 minutes of that time, the word leaves My Words again.
    Linking the word to My Words itself (`resource.create` of the list) removes the mark.
  - *My Words itself* is not deleted, and a word is not taken out of it, while that would leave a word in
    no resource: a device refuses it, the server refuses the delete and puts an unlinked word back. A
    word given another resource stays in both; one given another language leaves the old language's list.
  - Deleting a word, and undoing an add, never make the list. Words that had no resource before the rule
    are left as they are until something of the above happens to them.
- **Words in texts.** The server links a learner's own words to the learner's texts that hold them
  (`docs/word-places.md`): when a text comes in or changes, and when a word is added or gets another spelling,
  lemma or language. No device does this; it receives the links with its pull, and a text made offline has
  them after its first sync.
  - *Links are only added*, under `SyncIds.ResourceLink`, and no link time is recorded for them: a `Linked` time
    is the learner's own. So a pair that has one and no link was taken apart by the learner, and is not linked
    again; a device's `resource.unlink` of any age still applies to a link the server made.
  - *My Words* keeps a word that was found in a text, as it keeps one the learner gives another resource.
  - *A word form takes out only what it showed.* A link that arrives while the form is open stays when it is saved.
- **Where a resource is from.** `LearningResource.SourceKind` is what the learner chose: `drama`, `reading`,
  `class`, `audio`, `app` or `list`, or null when the resource's type says it. Where a *word* came from is
  worked out from its resources and never stored or sent: `src/SentenceStudio.Shared/Services/WordSources.cs`,
  the one rule for devices, server and web.
  - *The server has the column first.* A server from before it refuses a change that names it, and a device
    removes a new resource whose `resource.create` was refused. So the server is deployed before an app that
    sends it.
  - *A device names it only when the learner set it*: in a `resource.create` when one was chosen, in a
    `row.upsert` when this edit changed it (null when it was taken back), as for every field of the form.
    So neither an app from before the column nor a page opened before another device's choice clears it.
  - *"Harvest transcript"* changes a resource's type to `Transcript`, which would make a video's words
    reading. The device keeps the source the old type gave in its own row and sends the type and the
    transcript, without a source. The server takes a `row.upsert` of the type
    `Transcript` with `"form": false`, or without `form` and without a title, for a harvest, and when its stored row has no choice it stores the source that
    row's old type gave. So a choice made on another device meanwhile stands. The web's importer writes
    under the same condition.
  - *A resource form* sends `"form": true`, so the type chosen in it is never taken for a harvest. In a folded edit
    `form` says who set the type last. One that holds a harvest and a type or source set in the form names `SourceKind`
    too, as the device's row has it, since the server's row never saw the form's. An app from before this rule sends no `form`, and always names the title: that tells its form from a harvest, and its own
    harvests name no title and are right. A later edit it makes on a stale copy still writes the old type back.
  - *It is settled with the row*, by `UpdatedAt` like the other fields: an older offline edit that names it
    is refused and the device takes the server's row.
  - *The server checks it.* A value it knows is stored in lower case. One it does not (a newer app's) is left
    out and the rest of the change applies; the device takes the server's row with its next pull.
  - *An app that is updated later* copies the resources once more (`005_resource_source_kind.sql` puts the
    table in `_sync_catchup`), since its earlier pulls left the column out.
- **Words of the start.** What the start makes (`docs/moeum.md`, "Milestone 7") has IDs from owner, draft and item: `st:` a
  resource, `sw:` a word, `sk:` the skill (`SyncIds.StartResource`, `StartWord`, `StartSkill`), so a draft saved twice or on two clients is one
  set of rows. When a `resource.create` brings an `sw:` word whose term (`VocabularyDuplicatePolicy.NormalizeTargetTerm`) the learner already has
  in that language, the server links theirs instead and remembers the two in `SyncWordMerge`, so answers made on the device's copy count
  for it. A word they had deleted is shown again with its history, changed at the time of the change; one deleted after that time stays deleted. The rest of the change applies; it is answered
  `refused` with a null row for the word, and theirs arrives with the pull.
- **References.** A row a device writes may only point at the learner's own rows: an example
  sentence's word and resource, a minimal pair's words, a pair answer's session, pair and words.

### Scene photos

Describe a Scene photos live in the API's media storage, the blob container the speech clip cache
uses (`ConnectionStrings:media-container`, Azurite locally), under
`scene-images/{owner:N}/{id:N}.{ext}`; the API makes the container with `CreateIfNotExists` at the
first write when it is missing. Every client keeps a copy for offline use. Code:
`src/SentenceStudio.Contracts/Media/ScenePhotos.cs` (names and limits),
`src/SentenceStudio.Api/Media/` (store and routes), `src/SentenceStudio.DeviceData/Media/DeviceScenePhotos.cs`
(device).

- **A photo's row.** `SceneImage.Url` is `scene-photo:{id:N}.{ext}`: the row's ID without dashes and
  the format's extension. The ID is the GUID as `Guid.ToString()` writes it (lowercase, with
  dashes); an upload under any other spelling is refused (`400`), and a removal under one leaves
  every photo alone, since it would name another row but the same file. PNG, JPEG, GIF and WebP, told by their first bytes; at most 8 MB.
- **Taking one on a device.** The device writes the file as `{id:N}.{ext}` in
  `{AppData}/SceneImages/{owner:N}/` and a row with `native-scene-image:{id:N}.{ext}`; nothing goes
  in the outbox, and the row stays on the device (a pull never removes it) until the upload.
- **Upload.** Each sync round, before the push: `PUT /api/media/scene-images/{id}` with the bytes for
  every such row of the learner. The server stores the photo and makes the learner's row with the
  `scene-photo:` URL, answering `{ "id", "url" }`; the device's row takes that URL and the file stays
  as the offline copy. The same upload again (an answer lost) finds the row and stores nothing more.
  `410` means the photo was stored before (that answer lost) and removed on another device since:
  the device removes its row and file too. `409` (the ID is another learner's, or a link image's),
  `413` and `415` are final: the photo stays
  on that device and is not sent again until the app starts again. `503` (no storage configured),
  any other failure, or no network leaves it queued for the next sync. A row removed on the device
  while its upload was on the way is queued as `sceneImage.delete`.
- **Other devices.** The row arrives by pull like any other. The photo is fetched on first view,
  `GET /api/media/scene-images/{id}` with the learner's token (the learner's own row only, else
  `404`), and kept under the same file name; later views read the copy, offline too.
- **Removal.** A device removing an image the server may hold (any of the learner's rows but a photo
  not uploaded yet) queues `sceneImage.delete` in the same transaction; the server removes the row
  (devices pull it as removed and drop their copy) and then the stored photo. A photo that cannot be
  removed from storage is logged; the row is gone either way. The web removes a stored photo through
  `DELETE /api/media/scene-images/{id}` (row and photo).
- **The web** shows a stored photo through its own route `/media/scene-images/{id}`, which fetches it
  from the API as the signed-in learner; the browser holds no token.

A link image (`https://...`) added on a device still stays on that device: `SceneImage` has no write
rule yet (it has no time column to order edits by). Its removal is sent, so a link the web added and a
device removed goes everywhere.

### Write rules

`DeviceSyncTables.cs` gives every editable table a rule; they carried over the CoreSync upload merges
that were removed in phase 6.

| Table | Edits ordered by | Also |
|---|---|---|
| `LearnerSetting` | `UpdatedAt` | |
| `SelfStudyRecent` | `LastStudiedAt` | |
| `DailyReviewWord` | `UpdatedAt` | one row per learner, word and day picked (`SyncIds.DailyReviewWord`), the same on every device; the earliest `CreatedAt` is kept. A merge moves the rows to the word kept, a row sent later for the word merged away counts for the word kept, and a word with two open rows is visited as one |
| `StreamHistory` | `UpdatedAt` | |
| `ActivitySession` | `UpdatedAt` | another run of the same launch (another `StartedAt` second) that loses is kept as its own record (`SyncIds.ActivitySessionRecord`), abandoned if it was in progress. Of two saves of one Daily Review session the further one is kept, however old |
| `DailyPlan` | `UpdatedAt` | one per day: first creation wins; key (owner, `Date`, `Language`) |
| `DailyPlanCompletion` | `UpdatedAt` | one per day and item: first creation wins; key (owner, `Date`, `PlanItemId`) among rows not archived; `MinutesSpent` only through `plan.progress` |
| `DiaryEntry` | `UpdatedAt` | key (owner, `EntryDate`, `Language`); the later edit wins (Captain, 2026-12-19) |
| `VocabularyLookup` | `LastLookedUpAt` | `FirstLookedUpAt` keeps the earlier time |
| `SkillProfile` | `UpdatedAt` | |
| `LearningResource` | `UpdatedAt` | edits only (a new one comes with `resource.create`); never a smart resource; an unknown `SourceKind` is left out ("Where a resource is from") |
| `ExampleSentence` | `UpdatedAt` | its word and resource are the learner's |
| `MinimalPair` | `UpdatedAt` | its words are the learner's; `row.delete` hides it |
| `MinimalPairSession` | `UpdatedAt` | |
| `Conversation` | `CreatedAt` | it has no row time: its fields are set when it starts, so an edit is ordered only against a delete; deleting it removes its messages (the foreign key cascades) |
| `ConversationChunk` | `SentTime` | one message, written once; its grading may be added after it by the device that sent it; its conversation is the learner's; `row.delete` takes back a message no reply came to (its `at` must be its `SentTime` or later) |

- **Later edit wins.** An edit of a stored row applies when its time (the rule's column as sent, or
  the change's `at` when it does not name it) is the stored one's or later; otherwise it is refused
  and the server's row comes back. A refused older edit still lowers the `KeepEarliest` columns
  it sent (a lookup's first time). PostgreSQL compares the times at the microsecond it keeps. Times
  are the devices' clocks; the server's own writes use the server's.
- **First creation wins.** A device's new plan or plan item has the ID every device makes for that
  learner, day (and item or language) (`SyncIds.DailyPlan`, `SyncIds.DailyPlanCompletion`;
  `SyncIds.DiaryEntry` for diaries). A second device's new row under that ID, told apart by another
  `CreatedAt`, is refused, and that device takes the server's row; the time it logged still counts
  through `plan.progress`. The same device sending its own new row again is the same creation.
- **Same key, another ID.** A new row the server refuses while it holds another row with the same
  key (a plan the web made for that day under a GUID) brings that row back as `current`; the device
  removes its own row and keeps the server's.

### Rows that are one per day

`SyncIds.DailyPlan`, `SyncIds.DailyPlanCompletion` and `SyncIds.DiaryEntry`
(`src/SentenceStudio.Shared/Services/SyncIds.cs`) are "dp:", "dc:" and "de:" and the first 16
bytes, as lower-case hex, of the SHA-256 of `owner U+001F yyyy-MM-dd U+001F language` (trimmed,
lower-case, empty when none) or `owner U+001F yyyy-MM-dd U+001F planItemId`. Every client that makes
these rows builds them the same way. Rows made before, and rows the server or the web make, keep
their GUIDs; the key rule above covers them. An item a regenerated plan drops is archived under its
ID and, if the plan takes it back the same day, made active again with the time already on it.

### `POST /api/sync/v2/pull`

```json
{ "position": 3011, "cursor": null, "limit": 1000, "tables": null }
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
- `tables` (optional, a list of table names) limits a full copy to those tables: the copy holds
  only their rows, and its `cursor` pages through only them. A change-log pull ignores it.
- **Tables a device gains.** A device schema version that adds tables, or a column to one, lists them in its
  own `_sync_catchup` table. Before its next ordinary pull, a device that has pulled before (position
  above 0, no copy in progress) copies just those tables, `position: 0` with `tables`, keeping
  each page's cursor in `_sync_catchup` so an interrupted copy resumes; when the copy ends it
  empties the list. Its position for every other table is unchanged. A row of those tables the
  device still has a change queued for is skipped as on any pull, so nothing unsynced is lost; a
  change to them after the device's position arrives through the ordinary pull that follows. A
  first full copy covers every table and empties the list too.

## Server repairs

Devices on sync v2 run no data repairs. A MAUI device still runs them at its startup
(`SyncService.InitializeDatabaseAsync`, `src/SentenceStudio.Shared/Services/SyncService.cs`) until
it moves to this protocol; the device layer's `DeviceSyncService.InitializeDatabaseAsync` does
nothing. The server runs each of them, and devices receive what they change through their pull:

| Repair | When the server runs it | For whom |
|---|---|---|
| Word classification (`VocabularyClassificationBackfillService`) | API startup (fenced session); after a push that applied a change to words | all learners at startup; the pusher after a push |
| Phrase parts (same service) | API startup; after a push, for the phrases it created, changed or answered that have no parts | as above |
| Words in texts (`WordPlaceLinks`) | after a push that wrote a resource's text or language, or a word's spelling, lemma or language; after the same saves by the web, the API and the workers (`WordPlaceLinkInterceptor`) | the pusher, or the owner of what was saved |
| Smart lists' words (`SmartResourceService.RefreshAllSmartResourcesAsync`) | after a push that applied an answer, a word change, a resource made with words, or a profile edit | the pusher |

After a push the repairs run in `DeviceSyncRepairs` (`src/SentenceStudio.Api/Sync/V2/DeviceSyncRepairs.cs`)
once the push's changes are committed, so the device's pull in the same round carries their result.
A repair that fails leaves the push's results as they are; it is logged and runs again after the
learner's next such push. Smart lists never hold a word a device deleted (`SyncHiddenRow`).

The MAUI startup's third repair, moving Known words' reviews to 60 days (`FixKnownWordSchedulesAsync`),
does not move to the server: it decides Known from the score alone, against `VocabularyKnownRule`
and the learner's own marks (`KnownRuleGuardTests`). It repairs rows scheduled before PR #155, which
the MAUI devices have repaired and uploaded at every start since; the server's scheduler and the
web never write such a schedule.

## Server side

`20261219060000_AddSyncChangeLog` (PostgreSQL): a counter per learner (`SyncOwnerVersion`), one
entry per changed row (`SyncChange`: owner, table, row, version, deleted), and applied change IDs
(`SyncAppliedChange`). A trigger on every synced table records each insert, update and delete for
the row's owner (and, when a row moves between learners, a delete for the old one). The triggers are
`DEFERRABLE INITIALLY DEFERRED` constraint triggers: they run at commit, so a transaction holds a
learner's counter row only for the moment of its commit and two writers cannot deadlock on it.

`20261219180000_AddSyncDeletionChangedAt` (PostgreSQL, no model change): adds `ChangedAt` to the
existing deletion log (`SyncDeletion`), the device's time of a `row.delete`. An earlier build of this
branch made a separate tombstone table; the migration drops it where a local database has it.

`20261219220000_AddSyncHiddenRowAndFieldTime` (PostgreSQL, no model change): the words and minimal
pairs devices deleted (`SyncHiddenRow`), and when a device last set each field it merges field by
field (`SyncFieldTime`). `20261220000000_AddSyncWordMerge` (PostgreSQL, no model change): each word a
merge removed and the word kept (`SyncWordMerge`), so a later answer to the copy reaches the keeper.

`20261220150000_AddSyncChangeTimeTriggers` (PostgreSQL, no model change): the triggers that record
the server's time in `SyncFieldTime` for a changed profile or word field and for a link made or
removed outside the device sync. The push turns them off for its own transaction
(`set_config('sentencestudio.device_sync', 'on', true)`) and records the device's times itself.

`20261231230000_AddLearningResourceSourceKind` (PostgreSQL): the nullable column `SourceKind` on
`LearningResource`; no row is changed.

### Rows kept before sync

Conversations stayed on the device before they synced, so the server never heard of them, and a
message sent in one now would be refused. Device schema script 003 (`_sync_backfill`) lists the
conversations the device holds at the upgrade (rowids up to the largest then). After the next pull,
`DeviceSyncBackfill` queues each of the learner's listed conversations, then every message of
those conversations (one sent since the upgrade included), as `row.upsert`, in batches of 500
rows each in its own write, and pushes them; the list is emptied as it goes, so it happens once
and a sync stopped halfway goes on where it stopped. After the pull, a row the server already
holds goes back as the server has it; a conversation the server deleted is refused and removed.
Rows of another owner, or of none, stay as they are.

On the device: a refused `vocabulary.mark` for a word the server holds no progress for removes the
row the mark made there (and its stage change), unless an answer to the word is still queued; a pull
that removes a word removes the progress and stage changes the device calculated for it offline
(the server sends the rows its answers now count in).

Not covered yet: the server does not yet refill smart
resources when words change. A row the web or the API deletes is compared by the server's time of the
delete, so an offline device's edit made before it is refused even if the device's clock is behind; a device's own minutes on an item can be undercounted when a pull
raised the item's minutes while its timer ran (the device sends only what passes the larger value);
the change log, the deletion log and the field times are not yet cleared when a learner's account is
deleted.

Scene photos: `tests/SentenceStudio.Api.Tests/Media/ScenePhotoEndpointsPostgresTests.cs` (two learners
on PostgreSQL), `AzureBlobScenePhotoStoreAzuriteTests.cs` (the real store on Azurite),
`tests/SentenceStudio.Native.Tests/Device/Activities/DeviceScenePhotosTests.cs` (the device side),
`tests/SentenceStudio.Sync.Simulation.Tests/ScenePhotoSimulationTests.cs` (two devices and another
learner end to end).

Tests: `tests/SentenceStudio.Api.Tests/Sync/DeviceSyncPostgresTests.cs` and
`DeviceSyncKindsPostgresTests.cs` (two learners on PostgreSQL),
`tests/SentenceStudio.Native.Tests/Device/Quiz/DeviceLearnerWritesTests.cs` (Mark Known, the
photo-text choice and the starter skill on the device),
`tests/SentenceStudio.Native.Tests/Device/Sync/DeviceSyncClientTests.cs` (the device side on SQLite).
Rows kept before sync: `tests/SentenceStudio.Native.Tests/Device/Activities/DeviceConversationBackfillTests.cs`,
`DeviceSyncPostgresTests.A_message_whose_conversation_has_not_arrived_is_refused_without_removing_the_devices_copy`
and `ConversationSyncTests.Conversations_kept_before_sync_reach_the_server_when_one_is_continued_after_the_upgrade`.

`tests/SentenceStudio.Sync.Simulation.Tests`: the seeded run (conversation steps among the others),
`OfflineEditSyncTests` (a title edited on a copy from before a harvest; a word learned the day before its sync),
`ResourceSourceSyncTests` (an app with `SourceKind` and one from before it on one resource, and the later
update), `ResourceLinkRaceTests` (a link removed and made again out of order), `WebEditOrderTests` (a
device's older offline edit against the web's later one), `KnownWordMarkSyncTests` (marks against
answers and other marks, from devices and the web) and `ConversationSyncTests`.
