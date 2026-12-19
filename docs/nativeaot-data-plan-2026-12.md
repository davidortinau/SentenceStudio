# Plan: a device data layer and sync built for NativeAOT

Written 2026-12-18 for the Captain. It follows `docs/data-layer-investigation-2026-12.md` and
replaces that document's plan (section 6). Nothing here is started except where a status says so.

## The requirements this plan answers

Set by the Captain on 2026-12-18:

1. **NativeAOT is a hard requirement** for the native apps.
2. **Online and offline use on several clients of one account**: the desktop in the morning, the
   phone on the commute, an iPad at night. Each must work offline and agree afterwards.
3. **Only the Captain's account must be preserved.** Every device can be wiped and synced again.
   There are no other users yet.
4. **Any open source database or sync library is allowed**, CoreSync included or not. The cost of
   rewriting now is not a constraint. The design should be right.

## What was found

| Finding | Evidence |
|---|---|
| EF Core cannot run our queries under NativeAOT, and version 11 did not change that | The 11.0.1 precompiler gives 1,024 errors on the phone's model (10.0.11 gave 992). 482 are an EF bug whose fix is only on EF's development line; 452 are our own queries built in pieces. Branch `native-aot-11` |
| The problem is EF's run-time query compiler, not SQLite | `Microsoft.Data.Sqlite` generates no code at run time. In December a NativeAOT build of the iOS app started and drew Sign In; it failed at the first EF call (`docs/native-aot-ios.md` on the branch) |
| CoreSync has been the costliest part of the data layer | Two private package forks; the 2026-11-13 loss of 527 answers (restored); 1,745 corrupted progress rows with three suspected defects (`docs/coresync-suspected-defects.md`); unpublished fixes needed for NativeAOT |
| CoreSync copies rows, and our data needs rules that row copying does not have | Seven hand-written merge rules sit around it today: `src/SentenceStudio.Api/Sync/*UploadMerge.cs` (five), `NativeProgressIdentityReconciler`, and `VocabularyProgressFold` |
| CoreSync is .NET only | The planned Flutter client could not use it without reimplementing its wire format |
| The data layer's size | 47 entity sets, 37 synced tables, about 650 queries in about 105 files, 36 SQLite migrations, 2,148 lines of server sync code |

### Sync libraries considered

| Option | Result |
|---|---|
| Keep CoreSync (our forks) | Works today, as far as the Captain can tell. .NET only, generic row copying, needs NativeAOT work in a fork we would own alone, and carries the defects above |
| PowerSync | Client libraries are Apache 2.0, but the sync service is under the Functional Source License, which is source-available, not open source. The .NET client is in beta; nothing found on NativeAOT. Adds a service to run beside PostgreSQL |
| ElectricSQL | Apache 2.0. Syncs reads only, from PostgreSQL to clients. Offline writes are left to the application, which is the hard half |
| Dotmim.Sync | MIT, SQLite and PostgreSQL. .NET only; nothing found on NativeAOT. The same generic row copying as CoreSync |
| A document store (Shiny.DocumentDb and similar) | Solves NativeAOT on the device. Has no sync to PostgreSQL; the port that used it was local only |
| **A sync protocol of our own** | Recommended, below |

The web checks were made on 2026-12-18 and were shallow: one search each. PowerSync's NativeAOT
status in particular is "not stated", not "unsupported".

## The design

### In one paragraph

PostgreSQL on the server stays the one place the truth lives, and EF Core stays there. Each device
keeps a SQLite database it reads and writes with plain SQL, with no EF Core. Devices and server
agree through a small sync protocol of our own, written down as a contract that any client in any
language can implement. Learning history is synced as a list of things that happened, and progress
is calculated from that list, so two devices that study offline never overwrite each other.

### Server

- PostgreSQL and EF Core 11 are unchanged for the API, the WebApp and the Workers. The server has no
  NativeAOT requirement.
- The Captain's data stays where it is. Server schema changes are additions (below), each with a
  backup first and row counts compared before and after.

### Device

- **Storage:** SQLite, through `Microsoft.Data.Sqlite`. No EF Core, no sqlite-net, no reflection.
- **A new project** holds the device's data access (working name `SentenceStudio.DeviceData`): SQL
  text, hand-written or source-generated row readers, and the schema as numbered SQL scripts
  tracked with `PRAGMA user_version`. It sets `IsAotCompatible`, so the compiler rejects code that
  cannot run under NativeAOT.
- **A fresh schema.** Devices are wiped at cutover, so the 36 migrations collapse to one starting
  script, and the device's tables hold what the device needs rather than mirroring PostgreSQL.
- **Rules stay shared.** Grading, the progress calculation and scheduling live in code with no
  storage in it (`SentenceStudio.Domain`), used by the server and the device alike. Only the
  queries differ per side.

### Sync

A JSON protocol over HTTPS with two calls. The contract goes in `docs/sync-contract.md` with sample
JSON that every client's tests read, as the parity rule requires.

- **Pull.** "Give me everything of mine that changed after position N." The server answers with
  changed rows, deleted row IDs and a new position. A new device starts from zero and receives
  everything in pages.
- **Push.** The device keeps a queue of the changes it made. Each change has an ID made on the
  device, so sending it twice does nothing the second time. The server applies each change through
  the same rules the web app uses, and answers accepted or refused with a reason.
- **The server decides.** After a push, the next pull brings back the result, and the device takes
  it as the truth.

Every synced table is declared as one of three kinds, in one registry:

| Kind | Rule | First proposal of what belongs here |
|---|---|---|
| **History** | Rows are added and never changed. Two devices cannot conflict; a repeat is ignored by its ID | Quiz answers (`VocabularyLearningContext`), `NumberAttempt`, `MinimalPairAttempt`, `VocabularyStageChange`, `UserActivity`, `StreamHistory`, `ConversationChunk` |
| **Editable** | A change names the fields it sets. Different fields changed on two devices both survive; the same field goes to the later edit | `LearningResource`, `VocabularyWord`, `VocabularyList`, `ResourceVocabularyMapping`, `UserProfile`, `LearnerSetting`, `SkillProfile`, `DailyPlan`, `DailyPlanCompletion`, `ActivitySession`, `DiaryEntry`, `Conversation`, the remaining tables |
| **Calculated** | Never uploaded. The server calculates it from history; the device calculates the same thing locally so it works offline, and takes the server's value on the next pull | `VocabularyProgress`, `NumberMasteryProgress`, probably `WordAssociationScore` |

The kinds are a proposal from the table names and the merge rules in the code. Each table's write
paths are read before its kind is fixed (phase 1).

Other rules:

- **Deletes are marks, not removals.** A deleted row keeps its ID and a deleted time, and syncs like
  any change. A device never uploads a delete it did not make itself, which is what went wrong on
  2026-11-13.
- **Changes are caught in the database.** Each synced table gets a version column set by a
  PostgreSQL trigger from a per-owner counter. Whatever writes a row (API, WebApp, Workers, a
  repair script) is seen by the next pull. The counter's row lock keeps one owner's changes in
  order, so a pull can never skip one.
- **Owner scoping is in the SQL.** Every pull filters by the signed-in owner in the query, and
  every pushed change is checked against that owner. No owner means no data and no write.
- **"I know this word" is history too.** The user-declared fields on `VocabularyProgress` become a
  history row, so the calculated progress includes them.

### What this removes

CoreSync and both forks, MessagePack, the seven merge rules, the change-tracking tables on both
sides, EF Core on every device, the 36 SQLite migrations, the compiled model and its design
project, and the device-side waste items W1, W2, W3, W5, W8 and W9 of the investigation. W4 (the
server filtering each change set in C#) is fixed by the pull query.

### What it costs

- **We own a sync protocol.** This is where the bugs would be. The guards: a narrow problem (one
  user per account, the server decides), history that cannot conflict, and a simulation test that
  runs several virtual devices through random offline and online orders against a real PostgreSQL
  and requires that they end identical with no history lost.
- **Queries needed on both sides are written twice,** once for PostgreSQL through EF and once in
  SQL for SQLite. One test suite runs against both.
- **Device clocks decide between two edits of the same field.** Acceptable for one person's own
  devices; the server's order breaks ties.
- **It is a large change.** Roughly 650 queries move.

## Phases

Each phase ends with something running and a decision before the next.

| # | Phase | Ends with | Rough size |
|---|---|---|---|
| 0 | **Proof slice** | The iOS app built with NativeAOT on a simulator: sign in, pull 3,000 words, show the dashboard, answer one quiz question, and a second simulator shows the result | days |
| 1 | **Contract and server** | The contract document, the table registry, the server additions and the two endpoints, live beside CoreSync and unused by any shipped app | 1 to 2 weeks |
| 2 | **Device data project and sync client** | Every query a native app needs, tested on real SQLite; the simulation test green | 3 to 5 weeks, with phase 3 |
| 3 | **Native iOS on the new layer** | Every screen in `docs/feature-map.md` checked on a simulator against an isolated stack | with phase 2 |
| 4 | **Native Android on the new layer** | The same, on the emulator and the Pixel 8 | 2 to 3 weeks |
| 5 | **NativeAOT on** | Release builds with no trimming or NativeAOT warnings; Duotopia installed with the Captain's approval; cold start and app size measured against today | 1 to 2 weeks |
| 6 | **Retire the old path** | CoreSync, the merge rules, EF on devices and the old endpoints removed | 1 week |

The sizes are guesses. Phase 0 exists to replace them with a measurement.

### Phase 0 in detail

- Measure today's app first, so the gain can be shown: cold start, one sync round, app size.
- A minimal device data project: profile, resources, words, quiz answers, progress.
- A minimal pull and push on the session stack, for those tables only.
- Build with NativeAOT, run on a simulator, and collect every trimming and NativeAOT warning by
  package. The December build had about 140. The packages that reach the device (Microsoft.Extensions.AI,
  ElevenLabs, NAudio, Scriban, YoutubeExplode and others) are each checked here, because EF is not
  the only thing that can block NativeAOT.
- Check whether .NET 11 supports NativeAOT for the Android app well enough to plan phase 4 around
  it. Not checked yet.

**Go or stop:** if the slice runs under NativeAOT, the plan proceeds. If another package blocks it,
that is known within days, not after the rewrite.

### How the Captain's account is protected

- The server's data is changed only by additions until phase 6.
- Before each server schema change: a production backup, then row counts per table before and
  after. Schema changes need the Captain's approval when they are ready.
- CoreSync keeps working until the cutover, so the apps on Duotopia keep working throughout.
- At cutover, the old app syncs one last time before a device is wiped, so nothing unsynced is
  lost. Wiping a device is asked for in that turn, as always.
- Phase 6 removes server tables. That is the only destructive step, and it waits for a backup and
  an explicit go.

### How the work lands

New projects are additions, so they merge to `main` as they are built. The native apps choose
their data layer by a build property until every screen is checked; then the default flips. `main`
keeps shipping the current app the whole time.

## Decisions (the Captain, 2026-12-18 evening)

| # | Question | Decision |
|---|---|---|
| 1 | Replace CoreSync with a sync protocol of our own? | **Yes** |
| 2 | Calculate progress from history on the server, instead of each device uploading its own progress row? | **Yes** |
| 3 | The MAUI apps: move them, keep CoreSync alive for them, or retire them? | **"Yes all adopt the new way."** Read as: no client stays on EF Core and CoreSync, and the two sync systems never run side by side for shipped apps. Whether the MAUI apps are moved onto the new layer or retired at cutover is to be confirmed with him before phase 3; it does not affect phases 0 to 2 |
| 4 | Which apps must be NativeAOT, and in what order? | **iOS first.** Android follows (he has seen NativeAOT work well on Android elsewhere) and may be delayed if a real blocker appears. macOS follows iOS |
| 5 | Start phase 0? | **Yes** |

## Status

- 2026-12-18: plan approved; phase 0 not started. Start it from current `origin/main` on a new
  branch. Branch `native-aot-11` holds only the EF precompiler experiment and is not the base for
  this work; its NativeAOT build switches for the iOS head (`-p:NativeAot=true`, the simulator
  build recipe in its `docs/native-aot-ios.md`) are worth taking from it.
- Models: the Captain asked for Opus and Sonnet on this work, not Fable. Design, the sync protocol
  and NativeAOT diagnosis on Opus; query porting, tests and other mechanical work on Sonnet.

## Sources for the library comparison

- https://docs.powersync.com/client-sdks/reference/dotnet
- https://www.powersync.com/legal/licensing-terms
- https://www.powersync.com/blog/powersync-open-edition-release
- https://electric-sql.com/docs/guides/writes
- https://dotmimsync.readthedocs.io/
