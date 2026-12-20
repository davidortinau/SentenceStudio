# Data layer investigation: EF Core, Shiny DocumentDb, compiled models and NativeAOT

2026-12-17 and 18, on Lilliput. Asked by the Captain after Allan Ritchie ported the app to his
Shiny libraries (`https://github.com/shinyorg/sentencestudio`), replacing EF Core with
Shiny.DocumentDb. Questions: is that swap right for us, why is our data layer slow, why are we not
using compiled models, and what stands between us and NativeAOT.

Captain's direction, 2026-12-18: **first remove our own waste and get fully onto NativeAOT.**

## Summary

- **Do not replace EF Core with DocumentDb now.** Allan's port proves DocumentDb can hold the
  app's data on one device. It dropped sync, auth, the API and migrations of existing data, which
  are the hard parts of our data layer.
- **No measurement here has shown EF Core itself to be the slow part.** Every slowdown that was
  measured and diagnosed was query shape or UI rendering. Cold start, model building, device
  migration, CoreSync provisioning and a sync round have never been timed on a device.
- **NativeAOT is where EF Core really blocks us.** The 2026-12-03 trial (branch `native-aot-ios`,
  not merged) built and started the app under NativeAOT and stopped in EF: EF 10 refuses every
  LINQ query when dynamic code is unavailable unless the query was precompiled at build time, and
  its precompiler (experimental) failed on our query shapes.
- **A compiled model is necessary for NativeAOT and not sufficient.** It removes run-time model
  building. It does not remove the interpreter: queries still need dynamic code.
- **Order of work:** measure, remove waste that does not depend on the storage choice, wire the
  compiled model into every mobile build, move every project to .NET 11 and EF 11, then retry
  query precompilation. If that
  fails, the choice is between an AOT-clean store on devices (DocumentDb or plain SQL) and
  staying on the interpreter; that choice needs numbers from the first steps.

## What was read

| Source | Version | How |
|---|---|---|
| Allan's port, `shinyorg/sentencestudio` | `94707eb` (2026-12-15) | Read only; not built or run |
| Shiny.DocumentDb source, `shinyorg/DocumentDb` | 15.2 (2026-12-17) | Read only |
| Shiny docs source, `shinyorg/documentation` (shinylib.net) | 2026-12-17 | Read only |
| This repository | `main` at `3fb95e5a` | Read only |
| Branch `native-aot-ios` | `6add4921` (2026-12-03) | Read only |
| Microsoft EF Core docs | pages dated 2026-04 to 2026-12-14 | Read |

Nothing in this investigation was built, run or timed. Counts come from searches of the source.

## 1. Allan's port

- **A rewrite, not a branch.** Three commits, no shared history. MAUI XAML pages drawn by his
  Skia backend (Platform.Maui.Skia), six heads (macOS, iOS, Android, Windows, Linux, Web).
- **Local only.** Its `PORTING.md` lists auth, sync, the API gateway, Aspire, telemetry and the
  server as dropped: "there is no backend and one local user". AI and speech keys are typed into
  Settings and stored unencrypted in the local database.
- **Size.** Core 52,791 lines (data layer 9,895), app 26,177 lines of C# and 7,430 of XAML.
- **Tests.** No test project. A self-test hook writes one word and checks that 21 repositories
  resolve.

### Libraries used

| Concern | Library | Version | Fit for us |
|---|---|---|---|
| Storage | Shiny.DocumentDb (SQLite, IndexedDB) | 15.1.0 | Section 2 |
| Navigation, dialogs | Shiny.Maui.Shell | 8.0.1 | MAUI XAML; off our direction (SwiftUI, Compose, shared Razor) |
| Controls | Shiny.Maui.Controls | 3.1.6 | MAUI XAML; same |
| Speech | Shiny.Speech (native, Azure, ElevenLabs, OpenAI, Typecast, Whisper) | 4.1.0-beta.2 | Beta; nothing we lack today |
| AI chat | Shiny.AiConversation | 4.1.0-beta.2 | Beta; our Sam runtime is our own |
| DI registration | Shiny.Extensions.DependencyInjection | 6.0.3 | Attribute registration; no need |
| Localization | Shiny.Extensions.Localization.Generator | 2.1.2 | Strongly typed resources with a build check that every key exists; worth a look later |

### How the port uses DocumentDb

Our data is relational: words, resources, a many-to-many mapping between them, progress per word
per learner. The port could embed very little, so it kept the join table as documents and joins in
C#.

- **39 document types**, each in its own table; 12 have unique indexes copied from our EF model.
  Ids are strings, as ours are since the sync-all-tables work.
- **No query indexes.** No `CreateIndexAsync` or equivalent anywhere. The owner id is filtered
  about 100 times and is never indexed on the large tables.
- **Loads, then filters.** 18 whole-table loads with no filter (all `ResourceVocabularyMapping`
  rows for every plan build, `DeterministicPlanBuilder.cs:450`; all words,
  `VocabularyEncodingRepository.cs:52`) and 61 places that filter, group or count in memory after
  loading. About 60 `GroupBy` calls run in memory; 0 sums, minimums or maximums run in the store.
- **About 9 loops that query or write per item.**
- **Cascades are written by hand** (`LearningResourceRepository.Store.cs:156-275`) and committed
  atomically through a session; the checks that decide them run outside the session.
- **Workarounds recorded in the port's own code** (`DocumentStoreExtensions.cs:9-18`): `.Date` in
  a filter "silently matches nothing", `Max`/`Min` over a date throws, chained `OrderBy` is not
  `ThenBy`, and `Upsert` cannot clear a value.
- **No schema versioning code** (no upcasters), no optimistic concurrency.

This is reasonable for a demo with one user and little data. It is unmeasured at the Captain's
scale (4,466 words, 2,908 lemmas).

## 2. Shiny.DocumentDb as a library

**What it is.** A document store: each object is one JSON row (`Id`, `TypeName`, `Data`,
`CreatedAt`, `UpdatedAt`) in SQLite, PostgreSQL, IndexedDB and about a dozen other backends. LINQ
is translated to `json_extract` SQL by a visitor. It targets `net10.0` and `net11.0`, is MIT
licensed, and has about 2,600 test attributes in its repository.

**Strengths.**

- Built for AOT and trimming: source-generated `System.Text.Json`, no `Expression.Compile`, no
  reflection when `UseReflectionFallback` is false.
- No model building and no migrations to run at start.
- Unique and filtered unique indexes, expression indexes on JSON paths, sessions for atomic
  multi-document writes, change notifications, full-text search.

**Limits that matter to us.**

- No navigation properties, no `Include`, no foreign keys, no cascades. A `Join` exists on the
  relational providers.
- Query subset: no multi-key `GroupBy`, no `Distinct`, no date arithmetic, no projection into
  anonymous types.
- Schema change: old documents keep their old shape. "Upcasters" fix them as they are read, but
  SQL filters and indexes see the stored shape until `UpgradeDocuments` rewrites them.
- Young and fast-moving: 1.0 on 2026-03-06, 15.2 on 2026-12-17; 55 releases and 15 major
  versions in nine months.

**Its published benchmarks** (SQLite, Apple M5 Pro, .NET 10; `comparison.mdx`):

| Case | DocumentDb | EF Core (compiled queries, no tracking) |
|---|---|---|
| Get by id, flat | 2.73 µs | 8.69 µs |
| Query by name over 1,000 rows, no JSON index | 160.52 µs | 25.13 µs |
| Same query with a JSON index | about 6 µs | 25.13 µs |
| 1,000 single inserts, flat | 35.14 ms | 93.02 ms |
| Get all 1,000 nested orders | 1.36 ms | 11.88 ms (`Include`) |

DocumentDb wins where a graph is embedded in one document, and loses on flat queries unless a
JSON index exists. The Dapper and sqlite-net insert figures on that page are not like for like:
DocumentDb turns on WAL (`SqliteDatabaseProvider.cs:132`), EF turns it on when it creates the
database, and the benchmark never sets it for the other two.

**Sync.** `Shiny.DocumentDb.AppDataSync` (net11.0 only) connects the store to `Shiny.Data.Sync`,
an outbox and inbox engine over REST:

- A local write on a registered type is queued; pulled changes are applied to the store.
- The server is ours to write: one endpoint per type, a cursor feed, delete records, and 409
  answers for conflicts. No server library implements it.
- The write and its queue entry are two stores, not one transaction (the docs say so; a crash
  between them is "reconciled by the next pull").
- On Apple platforms each queued change is one background upload; batching is not used there.
- Set-based writes (`ExecuteUpdate`, `ExecuteDelete`) on a synced type throw.

Shiny also ships EF Core add-ons (`shinyorg/efcore`: outbox, temporal history, seeding, SQLite
full-text). None of them is client sync.

## 3. Our data layer today

### Shape

| Item | Count | Where |
|---|---|---|
| Entity sets in `ApplicationDbContext` | 47 | `src/SentenceStudio.Shared/Data/ApplicationDbContext.cs` |
| Other contexts (server only) | Coach 11, Feedback 3, Admin 2 | `src/SentenceStudio.Api/*/Persistence` |
| Repository classes | 16 (15,571 lines in `Shared/Data`) | shared by the API, WebApp and every device head |
| Migrations | 37 PostgreSQL, 36 SQLite, hand-written | `src/SentenceStudio.Shared/Migrations` |
| Synced tables (CoreSync) | 37 | `src/SentenceStudio.Shared/SharedSyncRegistration.cs` |
| Server sync code (owner scoping) | 2,148 lines | `src/SentenceStudio.Api/Sync` |
| `.Include(` / `.ThenInclude(` | 59 / 15 | mostly `Shared/Data` |
| `AsNoTracking(` | 409 | |

`ApplicationDbContext` has two shapes: it derives from `IdentityDbContext<ApplicationUser>` on the
server (`net10.0`, PostgreSQL) and from `DbContext` on mobile targets (`net11.0-*`, SQLite). The
same repositories run against both.

### What has been measured

| What | Result | Cause found |
|---|---|---|
| Resources list load (`docs/learning-resources-perf-optimization.md`) | 952 ms to 5 ms | An unneeded `Include`, tracking |
| Vocabulary page load (`docs/vocab-management-perf-optimization.md`) | 1,968 ms to 589 ms | A three-level `Include` chain for two booleans |
| Vocabulary progress query (`docs/performance-optimization-vocab-loading.md`) | 27 ms and up per query | An IN list of 1,700 parameters |
| Reading page (`docs/PERFORMANCE-ANALYSIS.md`) | 2,524 ms layout | UI rendering |
| iOS watchdog kills, 2026-11-12 (commit `8f8487ed`) | memory +970 MB to +71 MB | A SwiftUI view per word |
| Server migration rehearsal (`docs/release-2026-11-native-platform-heads.md`) | 8 migrations in 215 ms; API start 3.2 to 4.4 s | Not a problem |

None of these blamed EF Core itself.

### What has never been measured

Cold start on a device, EF model building, a device migration, CoreSync provisioning, the
duration and row counts of a sync round, and what the interpreter costs EF's queries on iOS.

### Waste visible in the code (all unmeasured)

| # | Waste | Where | Depends on the storage choice? |
|---|---|---|---|
| W1 | Three `CREATE INDEX IF NOT EXISTS` statements on every profile read | `src/SentenceStudio.Shared/Data/UserProfileRepository.cs:127-129` | No |
| W2 | CoreSync provisioning re-runs before every sync | `src/SentenceStudio.Shared/Services/SyncService.cs:392`, `:482` | No |
| W3 | MAUI blocks launch on database setup (`Task.Run(...).Wait()`), which patches columns twice, migrates, runs three backfills and provisions | `src/SentenceStudio.MauiCompatibility/Setup/SentenceStudioAppBuilder.cs:260`; `SyncService.cs:231-312` | No |
| W4 | The server reads each sync change set whole, then filters it to the owner in C# | `src/SentenceStudio.Api/Sync/NativeOwnerSyncProvider.cs` | No |
| W5 | Every write starts a sync attempt (83 call sites) | `Shared/Data` repositories | No |
| W6 | Vocabulary page projection query, estimated at 200 ms, never built | `docs/vocab-management-perf-optimization.md:74` | EF only |
| W7 | Native bulk delete calls the store once per word; the duplicate scan runs an extra IN-list query | `docs/native-review-backlog.md:326`, `:334` | No |
| W8 | No compiled model: the model is built at first use, under the interpreter on iOS | Section 4 | EF only |
| W9 | Native heads run `MigrateAsync` on the first activation of every launch; with the drift check on, that builds the design-time model each time (from memory of EF's migrator, not checked in the 10.0.11 source; to be confirmed by timing) | `src/SentenceStudio.Native/Adapters/NativeOwnerStores.cs:116-121`; `src/SentenceStudio.Shared/Data/SqliteMigrationBackup.cs:70` | EF only |

### CoreSync

CoreSync has been the costliest part of the data layer so far:

- Two local package forks: `CoreSync.Sqlite 0.1.129-local4` and `CoreSync.PostgreSQL
  0.1.129-local3` (`Directory.Packages.props:165-175`).
- 2026-11-13: a downloaded delete's cascade was uploaded as the device's own deletes and removed
  527 of the Captain's answers on the server (restored; `docs/progress-count-repair-2026-11-13.md`).
- Three suspected defects, none confirmed by a repro, tied to 1,745 corrupted
  `VocabularyProgress` rows (`docs/coresync-suspected-defects.md`).
- PR 700 notes that CoreSync needs its own changes under NativeAOT (unpublished
  `0.1.130-aotfix` packages).

## 4. Compiled models and NativeAOT

### Why we are not using a compiled model

1. **The first Release failure was worked around, not fixed.** EF threw "Model building is not
   supported when publishing with NativeAOT" on iOS Release, and the interpreter was turned on
   (`src/SentenceStudio.iOS/SentenceStudio.iOS.csproj:18-23`).
   `docs/ios-release-troubleshooting.md:57-61` names the compiled model as the proper fix; it was
   not done.
2. **`dotnet ef` cannot load `SentenceStudio.Shared`.** The project is multi-targeted, its
   migrations are hand-written and split by provider, and the context has two shapes. Generating
   a compiled model needs a design-time project that compiles Shared's mobile sources for the
   Mac.
3. **That tooling was built on 2026-12-03 and never merged.** Branch `native-aot-ios` (worktree
   `~/work/copilot-worktrees/SentenceStudio/native-aot`, 3 commits, 311 behind `main`) has:
   - `src/SentenceStudio.MobileEfDesign`, the design-time project;
   - `scripts/ef-mobile-model.sh`, which regenerates the model and has a `--check` mode;
   - `src/SentenceStudio.Shared/Data/CompiledModels`, 89 generated files (about 35,000 lines);
   - a fix-up for an EF 10.0.11 generator bug (a property named `Source` collides with a lambda
     parameter, CS1503).

   The model is compiled only into builds with `-p:NativeAot=true`, and the branch stopped at
   queries, so nothing reached `main`.
4. **Nobody measured what it would save.** Microsoft's guidance is that "compiling small models
   is typically not worth it", meaning hundreds to thousands of entity types. Ours has 47. That
   guidance assumes a JIT; on iOS our model is built under the interpreter, which is unmeasured.

### What a compiled model does and does not do

- **Does:** removes run-time model building at the first use of the context.
- **Does not:** let us drop the interpreter. EF 10's query compiler throws `QueryNotPrecompiled`
  for every LINQ query when `RuntimeFeature.IsDynamicCodeSupported` is false (from the
  2026-12-03 reading of the 10.0.11 source). Without the interpreter or a JIT, a compiled model
  alone gets as far as the first query.
- **Costs:** the model must be regenerated on every change to an entity or `OnModelCreating`
  ("must be manually synchronized", EF docs). A stale model is a run-time fault, so it needs a
  gate. Global query filters are unsupported; we have none.

### What it would take to use it on `main`

1. Bring the design-time project and the script from the branch; regenerate the model against
   current `main`.
2. Compile `Data/CompiledModels` into every mobile target (not only NativeAOT builds) and call
   `UseModel` in the two mobile registrations:
   `src/SentenceStudio.Shared/Data/ServiceCollectionExtensions.cs:16` (MAUI) and
   `src/SentenceStudio.Native/Adapters/NativeOwnerStores.cs:487` (native heads).
3. Add `scripts/ef-mobile-model.sh --check` as a quality gate in CI, so a model change without a
   regenerated model fails the build. Fix sessions need `dotnet-ef` installed.
4. On native heads, call `MigrateAsync` only when migrations are pending (the backup helper
   already asks for the pending list), so an ordinary launch does not build the design-time
   model for the drift check (W9).
5. Time the first use of the context before and after, on a Release simulator build and on a
   device, for MAUI and native heads.

The tooling exists, so this is about a day of work, most of it verification across the heads.
Each later model change then also regenerates the model.

### NativeAOT status (from `docs/native-aot-ios.md` on the branch, 2026-12-03)

Main's Release iOS build is CoreCLR with the interpreter (`UseInterpreter=true`; the bundle ships
`libcoreclr.framework` and 194 IL assemblies). Under that build EF's query delegates are
interpreted, because iOS cannot JIT.

**What worked.** `-p:NativeAot=true` builds for the simulator, the bundle is one native
executable, and the app starts and draws Sign In. About 140 trim and AOT warnings.

**Blockers, in order.**

| # | Blocker | State |
|---|---|---|
| 1 | Model building | Solved on the branch by the compiled model |
| 2 | The drift check before migrating builds the design-time model and throws under NativeAOT | Approved 2026-12-18: the check moves to the build (branch `drift-check-build-time`) |
| 3 | Every LINQ query must be precompiled: about 650 query call sites across Shared, Native, AppLib and the head, 35 raw SQL calls, about 11 queries built in pieces | Stock EF 10.0.11: 992 error lines. With seven upstream precompiler fixes applied to a private EF build: 544. Remaining: member chains on parameters, the owner-scoping helpers that return queries, collection `Contains`, query syntax |
| 4 | Running EF's ordinary query compiler under NativeAOT instead | Fails on generic instances over value types that EF creates by reflection; rooting them needs a list tied to EF's private methods. A dead end |
| 5 | CoreSync under NativeAOT | Not started; needs changes in the Captain's fork |
| 6 | The trim warnings that matter at run time | Not started |

**What has changed since.** EF Core 11.0.0 and 11.0.1 are published (seen on the package mirror,
2026-12-18). Precompiled queries are still labelled experimental and "not yet suited for
production use" in Microsoft's docs. EF 11 targets `net11.0` only; Shared's server target and the
API are `net10.0`, so EF 11 needs the server projects on .NET 11 (decided 2026-12-18, plan step 4). Whether 11.0.1 contains the precompiler fixes named on the branch is not checked.

### The routes to NativeAOT on iOS

| Route | What it keeps | What it costs | Risk |
|---|---|---|---|
| A. EF with precompiled queries | Schema, migrations, CoreSync, shared repositories | EF 11 (and .NET 11 on the server projects, or two EF versions), rewriting the query shapes the precompiler rejects, regenerating on every query change | Experimental feature; outcome depends on Microsoft |
| B. Plain SQL on devices over the existing schema | Schema, CoreSync | A second implementation of about 650 queries for devices, while the server keeps EF; device migrations as scripts | Two copies of the query logic to keep equal |
| C. DocumentDb on devices | Nothing of the device schema | Section 5 in full: new storage, new sync, data conversion on every device | Largest change; young library |
| D. Stay on CoreCLR with the interpreter | Everything | Nothing | NativeAOT not reached |

Routes B and C both split the repositories, which today are one implementation shared by the
server and every device.

## 5. What replacing EF Core with DocumentDb would cost

- **Storage:** 47 entity sets and 16 repositories (about 15,600 lines) rewritten; joins and
  cascades by hand; aggregates in SQL strings or in memory.
- **Migrations:** 73 migrations stop mattering for new installs, but every existing device
  database must be converted without losing a row, including unsynced rows, CoreSync state and
  preferences (AGENTS.md, "Data, owners and migrations"). The MAUI apps still ship and must
  convert too.
- **Sync:** CoreSync tracks relational tables with triggers and cannot stay as it is. The
  replacement is `Shiny.Data.Sync` on .NET clients plus hand-written endpoints for 37 types, a
  change feed that also covers writes made on the web, delete records and conflict rules. The
  future Flutter client could use neither library; it needs a written wire contract either way.
- **Server:** keeps EF Core for Identity, Sam (Coach), admin and feedback. The web app's queries
  are relational.
- **Owner isolation:** every owner check and two-user proof redone on the new store.

## 6. Plan

Each step ends with numbers or a running build, and a decision before the next.

1. **Measure.** On an isolated session stack seeded to the Captain's scale: cold start by phase
   (model building, migration and drift check, column patches, backfills, provisioning), one sync
   round on the device and on the API (rows, time, time in the owner filter), and the five
   heaviest screens. Native iOS and MAUI iOS on a Release simulator build, then a device with the
   Captain's approval.
2. **Remove waste that does not depend on the storage choice:** W1, W2, W3, W4, W7, then W5 if
   the numbers say so. One change at a time, each measured.
3. **Compiled model on every mobile build** (section 4, "What it would take"), with W9. This is
   needed by route A and is worth having on route D.
4. **Move every project to .NET 11 and EF Core 11** (Captain, 2026-12-18: .NET 11 is released, so
   all projects can move). This covers the API, WebApp, Workers, the shared server targets, the
   tests, the container images and CI, and is deployed and verified on its own before step 5.
   **Status, 2026-12-18:** done on branch `dotnet-11` (commit `c3e7aac2`), not deployed. What the
   move found: EF Core 11.0.1 needs SQLitePCLRaw 3.0.5 (from 2.1.13) on every device;
   `sqlite-net-pcl` could not follow and was removed (it was used only for attributes); Npgsql 11
   removed multiplexing; a query can no longer read a nullable enum through
   `x == null ? null : x.ToString()` (two owner export queries); SQLite date-as-text comparisons
   lose their `CAST`. EF Core 11.0.1's `QueryCompiler` still throws `QueryNotPrecompiled` when
   the runtime has no dynamic code (read in its source), so step 5 is still the question.
   `Microsoft.EntityFrameworkCore.Tasks` 11 generates the compiled model and precompiled queries
   from the build (stages `EFScaffoldModelStage`, `EFPrecompileQueriesStage`); it was an unused
   reference on AppLib and stopped the iOS build, so it was removed there and is the package to
   attach to the right project in steps 3 and 5.
5. **Retry query precompilation on EF 11.0.1,** time-boxed. Record the error count against the
   544 of 2026-12-03 and the list of query shapes left. This decides whether route A is real.
6. **Decide the route** with the numbers from 1 to 5. If route A is not real, run a short trial
   of routes B and C on three paths (vocabulary list with progress, a quiz answer write, the
   dashboard summary) under NativeAOT on a simulator, with the pass mark set beforehand.
7. **CoreSync under NativeAOT and the trim warnings,** on routes A and B. On route C, the sync
   contract instead.

Android can JIT, so NativeAOT there is a separate question from this EF blocker and is not in
this plan.

**Status of step 5, 2026-12-18 evening:** the .NET 11 move is on `main` (PR 886, `7a333bf9`), with the
existing-database upgrade proven on the Pixel 8 and an iOS simulator. The December 3 branch is merged
forward as `native-aot-11` (worktree `~/work/copilot-worktrees/SentenceStudio/native-aot-11`, not pushed).
`dotnet ef dbcontext optimize --nativeaot --precompile-queries` with the 11.0.1 tool writes the compiled
model (95 files) and then reports 1,024 query errors, against 992 with stock EF 10.0.11:

- 482: `IdentifierName of type ParameterSymbol` (any query that reads a method parameter). This is EF's
  bug. Its fix (`acbbdb677`, 2026-10-02) and the six after it are on EF's `main` only; none is in the
  `v11.0.1` tag (checked with `git merge-base --is-ancestor`).
- 452: "Dynamic LINQ queries are not supported" (queries built in pieces or through our helpers that
  return a query). These are ours to rewrite under any EF version.
- 28 `ReadOnlySpan` argument, 26 query syntax, 20 nested type `DbLease`, 4 non-`IQueryable` first parameter.

So EF Core 11.0.1 does not make precompilation closer than EF 10 did.

## Decisions for the Captain

| # | Question | Recommendation or decision |
|---|---|---|
| 1 | Before a native app updates its database, EF checks that nobody changed a data class without writing the matching migration (`PendingModelChangesWarning`). Keep running that check on the phone, or run it only when we build? | Run it only when we build. It catches a developer mistake, gives the same answer on every phone, costs a full model build on the phone, and cannot run under NativeAOT. `tests/SentenceStudio.SqliteMigrations.Tests` already asserts it (`HasPendingModelChanges`), run by `scripts/validate-mobile-migrations.sh`; no CI workflow runs that project today, so it would be added to CI. The MAUI apps already skip the check on the device (`Data/ServiceCollectionExtensions.cs:20-24`). **Decided, 2026-12-18: check at build time, not on the device.** Branch `drift-check-build-time`: the migrating context in `NativeOwnerStores` ignores the warning, and a new CI job `test-sqlite-migrations` runs the tests against the Android build of the shared project |
| 2 | Move the API, WebApp, Workers and shared server target to .NET 11 so EF 11 can be used everywhere? | **Decided, 2026-12-18: yes, all projects move to .NET 11** (plan step 4) |
| 3 | W1 moves three index statements out of a repository. If they are not already in a migration, adding them is a schema change on both providers. | Open; approve when step 2 reaches it |
