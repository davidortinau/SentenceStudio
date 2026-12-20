# NativeAOT data plan, phase 0: the proof slice

Working notes and results of phase 0 of `docs/nativeaot-data-plan-2026-12.md`. Branch
`nativeaot-data-phase0` (worktree `~/work/copilot-worktrees/SentenceStudio/nativeaot-data`), started
2026-12-18 at 11:00 PM CST. Measurements and scratch files: `~/work/sstudio-nativeaot-2026-12/`.

The goal: the iOS app built with NativeAOT on a simulator signs in, pulls 3,000 words, shows Study,
answers one quiz question, and a second simulator shows the result. On the way: measure today's
app, and find every package other than EF that blocks NativeAOT.

## What is built

| Part | Where | State |
|---|---|---|
| Sync messages (pull, push, change kinds) | `src/SentenceStudio.Contracts/Sync/SyncContract.cs` | done |
| Server change log: per-owner counter, one trigger on every synced table, applied-change IDs | `src/SentenceStudio.Shared/Migrations/20261219060000_AddSyncChangeLog.cs` (PostgreSQL only, no model change) | done, applied on a session stack |
| Server endpoints `POST /api/sync/v2/pull` and `/push` | `src/SentenceStudio.Api/Sync/V2/` | done, checked with curl (below) |
| Device database, schema script, SQL helpers, outbox, sync client | `src/SentenceStudio.DeviceData/` (`IsAotCompatible`) | done, run on two simulators |
| Store interfaces the presenters move onto | `src/SentenceStudio.Shared/Data/Stores/IDeviceSliceStores.cs` | done (profile, resources, progress, skills, stream history); every host maps them to its EF repositories (`AddEfStores`) |
| Device (SQL) implementations of the stores and the slice's queries | `src/SentenceStudio.Native/Device/` | done for the slice: sign-in, Study, plan, quiz |
| iOS head on the device layer, NativeAOT build | `src/SentenceStudio.Native.iOS`, `-p:NativeDataLayer=Device -p:NativeAot=true` | done on a simulator (results below) |

## Rules for code on the device layer

These hold for every file under `src/SentenceStudio.Native/Device/` and `src/SentenceStudio.DeviceData/`.

- **No EF Core.** Plain SQL through `SentenceStudio.DeviceData.Sql` (`QueryAsync`, `ExecuteAsync`,
  `CountAsync`, `ExistsAsync`, reader helpers `Str`, `Time`, `Bool` ...). No reflection, no
  `dynamic`, no `Expression.Compile`, no reflection-based JSON (use a `JsonSerializerContext`).
- **One database per owner:** `DeviceDatabases.ForOwnerAsync(owner)`. Reads open a connection
  (`database.OpenAsync`); writes go through `database.WriteAsync((connection, transaction) => ...)`,
  one writer at a time.
- **Owner scoping as in the EF repositories:** an explicit owner argument, else the active owner from
  `IUserScopeProvider` (what the EF repositories call `ActiveUserId`). No owner: no rows and no
  write, logged. Never an unfiltered query, never a guessed owner. Every query filters by owner in SQL.
- **Same answers as EF.** A device method returns what its EF twin returns for the same rows: same
  filters (owner, target language, archived), same order, same defaults for absent data. Read the EF
  method first and port its semantics, including its edge cases. Each device method gets a parity test
  that runs the EF implementation and the device implementation over the same SQLite rows.
- **Values:** times are stored by `DeviceValues.Time` (UTC, fixed width) and read with `reader.Time`;
  pass `DateTime`, `DateOnly`, `bool` and enums as parameters directly (`DeviceValues.ToDb` converts
  them). The EF-created SQLite files used in tests store times in EF's format, which `reader.Time` reads.
- **Writes and sync.** Tables are of three kinds (plan, "Sync"):
  - *Editable* rows a device writes (`LearnerSetting`, `DailyPlan`, `DailyPlanCompletion`,
    `ActivitySession`, `SelfStudyRecent`, `StreamHistory`): write the row locally and, in the same
    transaction, `DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, table, id, fields, at)`
    with the fields that changed (all fields for a new row).
  - *History*: an answer is `DeviceOutbox.EnqueueAttemptAsync` (a `SyncVocabularyAttempt` whose
    `ContextId` is the ID of the `VocabularyLearningContext` row written locally).
  - *Calculated* rows (`VocabularyProgress`, `VocabularyStageChange`): written locally so the app works
    offline, recorded in `_sync_provisional`, never queued. The server calculates its own from the
    history; the next pull replaces the device's copy.
  - Device-only rows (the quiz's `NativeAttemptReceipt` sessions) are never queued.
- **Shared rules stay shared.** Scoring (`VocabularyProgressService.ApplyAttemptScoring`,
  `CreateNewProgress`, `CreateLearningContext`), plan building rules, grading: call the shared code;
  only the queries differ.
- **The head chooses.** Shared and Native are compiled once; nothing in them is `#if`. A head registers
  either the EF stores (today's build) or the device stores, in its own DI. Device registrations are
  extension methods in `src/SentenceStudio.Native/Device/` (for example `AddDevicePlanStores`).
- **Tests** go in `tests/SentenceStudio.Native.Tests/Device/`. An EF-created SQLite file can be read by
  the device layer after `PRAGMA user_version = 1` (so `DeviceDatabase.MigrateAsync` treats it as
  current): that gives the parity tests one set of rows for both implementations.

## Result (2026-12-19, 12:46 AM CST)

The goal is met on simulators. The iOS app built with NativeAOT and the device data layer
(`dotnet build src/SentenceStudio.Native.iOS -c Release -p:RuntimeIdentifier=iossimulator-arm64
-p:NativeAot=true -p:_IsPublishing=true -p:NativeDataLayer=Device -p:NativeApiBaseUrl=<stack>`, 72 s)
on the iPad Pro simulator `ECE41757`:

- signed in as e2e@test.local, pulled 6,988 rows (3,010 words, their progress and history) in 342 ms,
  and showed Study in 1.7 s from the sign-in tap (today: 5.3 s, of which CoreSync 2.6 s);
- Study: Korean, 3,010 words, 70% accuracy over 7 days, today's plan;
- resumed the quiz, answered 주문하다 correctly; the commit pushed 3 changes, 0 refused;
- the second simulator (`6A513374`, Debug build, device layer) pulled the 3 rows on its next start and
  shows the same: 310 answers, progress 2 attempts / 1 correct for the word.

The Debug (interpreter) build on the same layer ran the same journey earlier on both simulators.
Screenshot: `~/work/sstudio-nativeaot-2026-12/aot-study.png`.

On the way, the server sync was fixed for what the real app sent (commits on this branch): plan days
arrived as dates and made duplicate plans; partial updates of rows with required columns were refused;
a refused change left the device's copy in place; bad values failed the whole batch. Each has a test.

## Measurements

All on Lilliput, iPad Pro 11-inch (M5) simulator, iOS 27.2, against a session stack seeded with
`scripts/session-stack.sh seed many` (3,010 words, 306 answered). Times from the launch command to the
app's own `Startup:` log lines (`scripts`-free: `~/work/sstudio-nativeaot-2026-12/coldstart.sh`).

| | Today (CoreCLR, interpreter, R2R) | NativeAOT, EF still in (Sign In only) | NativeAOT, device layer |
|---|---|---|---|
| Launch to Sign In shown, signed out | not measured separately | 2.9 s (Main at about 2.4 s) | Main + 0.57 s |
| Launch to Study ready, signed in | 6.1 s (5.95 to 6.27, 3 runs) | blocked by EF | 5.06 s (5.02 to 5.08, 3 runs) |
| Main to services ready | 489 ms | 391 ms | about 450 ms |
| Sign-in tap to Study ready, first sync of 3,010 words | 5.3 s, of which CoreSync 2.6 s | blocked by EF | 1.7 s, of which the pull 0.34 s |
| Simulator app bundle | 983 MB (899 MB R2R framework) | 358 MB (one 367 MB unstripped executable) | 338 MB (one 346 MB unstripped executable) |
| NativeAOT warning lines | 983 | 983 | 860 (EF about 730, our code about 80, Scriban 10; no CoreSync or MessagePack) |

In the signed-in cold start, about 1.2 s passes between "database ready" and "session restored"
(`aot-device-coldstart.txt`). It is the shared sign-in readiness
(`NativeAuthPresenter.ResolveReadinessAsync`, `src/SentenceStudio.Native/NativeAuthPresenter.cs:331`):
it runs a sync round before routing even when a populated profile is already on the device. The empty
pull took 375 ms on a cold connection and routing followed about 550 ms later (not yet broken down).
Routing from local data and syncing after would save most of it; it changes sign-in behaviour for
every native head and its owner checks, so it waits for phase 3 and the Captain's go. EF is still compiled in for the screens not yet on
the device layer, which is most of the remaining warnings and size.

Simulator numbers say little about a phone: the time before `Main` was about 2.5 s in both builds
here, mostly the simulator's own launch. Device numbers come in phase 5.

Server side, local stack: a full pull of the account (6,977 rows: 3,010 words and links, 306
progress rows, their history) took 0.11 s in 7 pages, 2.9 MB of JSON.

## NativeAOT warnings of today's app, by package (the go/stop check)

`dotnet build -c Release -p:RuntimeIdentifier=iossimulator-arm64 -p:NativeAot=true
-p:_IsPublishing=true -p:TrimmerSingleWarn=false`: 983 warning lines
(`~/work/sstudio-nativeaot-2026-12/aot-today-warnings.txt`).

| Source | Warnings | Fate |
|---|---|---|
| EF Core (Query, Metadata, Infrastructure, Storage, ...) | about 750 | leaves the device in this plan |
| MessagePack, CoreSync | about 90 | leave with CoreSync |
| Our EF queries (`Expression.New` in LINQ projections) | about 40 | move to SQL in this plan |
| **Scriban** (`Template.Render` reads the model by reflection; `DynamicCustomFunction` uses `dynamic`) | 25 | **to fix**: give templates a `ScriptObject` of values instead of an object, or root the model types. Without it, prompts could render with empty fields once trimmed |
| `MaxLengthAttribute` on models | 8 | harmless (validation attribute) |
| Microsoft.Extensions.AI, OpenAI, ElevenLabs, YoutubeExplode, Azure Monitor, NAudio | 0 | none |

Verdict: nothing outside EF and CoreSync blocks NativeAOT; Scriban needs a change in how prompts are
rendered.

## Android NativeAOT under .NET 11 (2026-12-18)

SDK 11.0.100 carries `Microsoft.Android.Runtime.NativeAOT.37.android-arm64`. Today's Android head
builds with NativeAOT:

```
dotnet build src/SentenceStudio.Native.Android -c Release -p:RuntimeIdentifier=android-arm64 \
  -p:NativeAot=true -p:_IsPublishing=true -p:MicrosoftAndroidXComposeEnableBaselineProfile=false \
  -p:NativeAndroidApiUrl=<HTTPS API root>
```

- About 1 minute 45 s; a 39 MB APK holding one 85 MB `libSentenceStudio.Native.Android.so` and no
  assemblies (`~/work/sstudio-nativeaot-2026-12/android-aot-build-ok.log`).
- `PublishAot` must be set in the head (`NativeAot=true` does that): given on the command line it
  reaches the class libraries and fails with NETSDK1207.
- The Compose package's baseline-profile step needs `profgen` from the Android command-line tools,
  missing on Lilliput; it is unrelated to NativeAOT and was turned off for the trial.
- Not run: the Release build carries the production app ID. Running it is phase 4, under a
  development app ID on the Pixel 8 or an emulator.

## Protocol check on the session stack (2026-12-18, 11:45 PM CST)

- Full pull from position 0: 6,977 rows by table, position 3,011.
- Push of an answer, an `ActivitySession` row and a `VocabularyWord` change: applied, applied,
  refused ("Devices do not write VocabularyWord rows this way"). The same push again: duplicate,
  duplicate, refused.
- Pull after 3,011: three rows (the session, the new history row, the word's progress).
- On the first API start after the migration, start-up backfills on a freshly seeded stack wrote 3,008
  words and three learner settings once; a second restart wrote nothing.

## Open questions and gaps (phase 1 material)

- Progress is calculated on the server by applying each answer once, in arrival order. A full replay
  of history in answer order (two devices offline) needs `ReplayAttemptScoring` over all of a word's
  history, and older progress was not all recorded as history.
- The native commit's phrase-part exposures (`RecordDirectConstituentExposuresAsync`) are not applied
  by the server yet.
- Two devices that each make today's plan offline: the second plan is refused by the server's unique
  day index, and the pull replaces it. Its completions then point at a plan item that may differ.
- Editable rows are written generically by field with an owner check; per-table rules (the five
  `*UploadMerge` classes) are not ported.
- A row moving between owners is recorded as a delete for the old owner; not tested yet. Its child
  rows (a word's links and progress) do not follow the move, and a word with no owner goes to no
  device (code review, 2026-12-19).
- Screens still on EF in the device build (they fail or are refused there, not on the slice's path):
  onboarding save, skill save, plan Reset and Regenerate, the out-of-plan quiz, Settings and Languages
  (`LanguageSettingsCoordinator`, `ProfileCoordinator`), Library, the study board's other queries.
- The quiz on the device build: Mark Known and the photo-text choice show the save failure
  (`DeviceQuizLearnerWrites`), sentence questions are unavailable, and quiz audio needs the speech
  service (absent on a session stack).
- An answer the server refuses leaves the device's provisional progress for that word until the next
  full pull.
- Scriban still renders prompts from objects by reflection (10 warnings in this build).
- `CoreSyncProviderPackageTests` fails on Lilliput: the CoreSync provider archive in the local NuGet
  cache does not match the reviewed hash. Unrelated to this branch; it goes away with CoreSync.
