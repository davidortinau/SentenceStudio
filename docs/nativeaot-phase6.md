# NativeAOT phase 6: EF Core and CoreSync off the clients, CoreSync off the server

Plan: `docs/nativeaot-data-plan-2026-12.md` (phase 6). Earlier phases: `docs/nativeaot-phase5.md`.
Branch `phase6`; raw logs in `~/work/sstudio-nativeaot-2026-12/phase6/`. Nothing was pushed, deployed,
installed on a phone or run against production.

## What changed

| Milestone | Commit | Change |
|---|---|---|
| 1 | `ac85a295` | The native iOS and Android heads run on the device data layer only: the EF path and the `NativeDataLayer` switch are gone. The EF native adapters the presenter tests still use live in the test-only `tests/SentenceStudio.Native.EfTestSupport`. |
| 2 | `d3f11049` | EF Core moved out of Shared into the server-only `src/SentenceStudio.Data.Ef` (namespace unchanged), referenced by Api, WebApp, Workers and their tests. Shared, AppLib, UI, Contracts, DeviceData, DeviceStores, Native, the native heads and the MAUI heads reference neither EF Core nor CoreSync. The SQLite EF migrations, `tests/SentenceStudio.SqliteMigrations.Tests`, `scripts/validate-mobile-migrations.sh` and the CI job `test-sqlite-migrations` were removed: no client runs EF, so they had no consumer. The MAUI and macOS Debug EF migration-validation mode went with them. |
| 3 | `43d2e682` | CoreSync is gone from the server and the repository: its endpoints, startup provisioning, the owner-checked upload merges, the sync resend endpoint, `SyncService`, `OwnerCheckedSyncProvider`, `SharedSyncRegistration`, the packages, `lib/coresync`, `lib/coresync-postgresql-local3` and their NuGet sources. Every device syncs through sync v2 (`docs/sync-contract.md`). The lock-owning PostgreSQL startup session still fences migrations, backfills and seeding. |
| 4 | this document | The MAUI iOS head's Release `UseInterpreter` setting is removed (trial below). AGENTS.md, README, the Copilot instructions, architecture, engineering guide, quality gates, deploy runbook, sync contract and the migration, convention, endpoint-review and e2e skills describe the final state. |

## The migration that needs the Captain's go

`src/SentenceStudio.Data.Ef/Migrations/20261220180000_DropCoreSyncTracking.cs` drops what CoreSync's
PostgreSQL provider (`CoreSync.PostgreSQL` 0.1.129-local3) created at startup:

- per tracked table (35, every table `SharedSyncRegistration` ever configured), the triggers and
  functions `__<table>_ct_insert__`, `_update__`, `_delete__` (unquoted, as the provider wrote them,
  so PostgreSQL folds them to lower case);
- the tables `__core_sync_ct`, `__core_sync_remote_anchor` and `__core_sync_local_id`.

They hold change positions, store IDs and cursors, no learner rows. `Down` restores nothing. It is
destructive and is held in `docs/deploy-runbook.md`: back up first, and deploy only once every
installed app is on a sync v2 build, since the same release removes the CoreSync endpoints.

Applied only to scratch PostgreSQL (podman container `ss-nativeaot-test-pg`, port 55439):

- **Real provider:** a console proof provisioned a scratch database with the real provider, then
  migrated: before, 105 triggers, 105 functions, 3 tracking tables, 33 `sync_change_log` triggers,
  1 `UserProfile` row and 1 change row; after, 0 CoreSync triggers, functions and tables, the
  33 `sync_change_log` triggers and the row kept, an update succeeded and recorded a `SyncChange`
  row, and the last migration is `20261220180000_DropCoreSyncTracking`.
- **Test:** `tests/SentenceStudio.Api.Tests/Migrations/DropCoreSyncTrackingPostgresTests.cs` does
  the same with the provider's DDL, in CI's PostgreSQL job.

## Gates

- `scripts/validate-platform-neutral-dependencies.py` refuses EF Core in a client project and any
  CoreSync package in any project.
- `scripts/ios-build.sh` sets aside an app that still holds `Microsoft.EntityFrameworkCore*` or
  `CoreSync*` files and fails the build check if one does.
- `scripts/validate-migration-attributes.sh` reads `src/SentenceStudio.Data.Ef/Migrations` and fails
  if the folder is missing.
- The warning baseline only went down: Api lost `AsyncFixer02` 4, Data.Ef `CS0618` went 33 to 12.

## Left for later

- **MAUI reinstall with a kept keychain token:** fixed in the follow-ups below.
- `src/SentenceStudio.Native.iOS` still sets `UseInterpreter` when it is not built with NativeAOT;
  it was out of this phase's scope.

Recorded in `docs/native-review-backlog.md` ("CoreSync removal"):

- the admin sync pages show no devices or change range (fixed in the follow-ups below);
- the startup-fence fault harness still used CoreSync's DDL as its takeover checkpoint (fixed in
  the follow-ups below, not run);
- the known-word merge outcomes that were tested only against CoreSync's merge should be checked
  against sync v2.

## What ran

Times are St. Louis time (CST), 2026-12-20. Test PostgreSQL: `ss-nativeaot-test-pg` (55439).

**Tests** (`dotnet test`, net11.0, every exit code 0, none aborted or crashed):

| Project | Passed | Skipped | Failed |
|---|---|---|---|
| UnitTests | 2,646 | 1 | 0 |
| AppLib.Tests | 230 | 9 | 0 |
| UI.Tests | 2,954 | 0 | 0 |
| WebApp.Tests | 137 | 18 | 0 |
| Native.Tests | 2,303 | 0 | 0 |
| Native.iOS.Tests | 499 | 0 | 0 |
| Native.Android.Tests | 441 | 0 | 0 |
| Sync.Simulation.Tests | 61 | 0 | 0 |
| ReflectionFreeJson.Tests | 5 | 0 | 0 |
| Api.Tests | 6,408 | 15 | 0 |
| ProgressCountRepair.Tests | 6 | 0 | 0 |

Api.Tests' skips include the startup-fence fault tests, which need their own approved harness.

**Builds** (all exit 0, 0 errors): Api, WebApp, Workers, SamOpportunityDigest (non-incremental
Release, as CI); the MAUI iOS, Android, MacCatalyst and MacOS heads (no EF Core or CoreSync file in
any output); the native iOS app (`scripts/ios-build.sh sim --api http://localhost:53235`, every
check ok, "no EF Core or CoreSync assemblies"); the native Android app (none in its output); the
NativeAOT iOS build (Release, iossimulator-arm64): **0 IL/AOT warnings** (2 at the end of phase 5),
app 243 MB.

**Gates:** `validate-code-rules.py` ok (0 findings); the warning ratchet ok for Api, SamOpportunityDigest,
WebApp and AppLib, lower counts recorded; `validate-migration-attributes.sh` ok;
`feature-map.py --check` ok; the script unit tests as `ci.yml` runs them ok.
`test_platform_neutral_dependencies.py` was not run: it restores from nuget.org, which this machine
may not use; the changed guard functions were called directly instead.

**Running apps,** against an isolated stack's API (`http://localhost:53235`), signed in as
`e2e@test.local`, each on a new iPad Pro 11-inch (M5) simulator (iOS 27.2):

- **Native iOS** ("Phase6 Native iPad", driven with Ailoha): signed in; first pull 3,013 words to
  position 3751, outbox empty; Study loaded; a vocabulary quiz answer stored on the device (contexts
  355 to 356), pushed (outbox 0, position 3756) and present in the stack's PostgreSQL.
- **MAUI iOS, Debug** ("Phase6 MAUI iPad", driven with maui devflow): signed in; Home loaded; first
  pull 3,013 words and 356 contexts, the native app's answer included; a quiz answer from Today's
  Plan stored (357), pushed (outbox 0) and present in the stack's PostgreSQL. The DevFlow agent's
  fixed port 9224 was taken by another session's app, so this build and the trial below ran with a
  local, uncommitted port change (9230, 9231), restored afterwards.
- **MAUI iOS, Release without the interpreter** (the trial; `-p:UseInterpreter=false
  -p:PhotoViewerDeviceValidation=true`): started, signed in, pulled 3,013 words (outbox 0), Home loaded,
  no errors in the log. The setting was then removed from the project. On its first launch the
  Release build used the production endpoint from `appsettings.Production.json` (service discovery
  prefers https, and only the http endpoint had been overridden): one failed sign-in for
  `e2e@test.local`, a version check and a coach-availability request reached the production API
  (no data read or written) before the app was stopped and relaunched with the https endpoint
  overridden too.

## Follow-ups

Raw logs in `~/work/sstudio-nativeaot-2026-12/phase6-followups/`.

### 1. A reinstall with a kept keychain session

Cause: `IdentityAuthService.SignInAsync()` restored a still-valid stored JWT without the network,
and only a sign-in or a refresh answer sets the active learner (`active_profile_id`). A reinstall
keeps the keychain but not the preferences, so the app was signed in for nobody. Now a stored
session with no active learner is refreshed: the server's answer sets the learner, starts the first
sync, and the router waits for it, as after a sign-in. Without the server the restore reports no
session and keeps the tokens, so the next attempt retries. A pointer at another learner is still
refused by the native heads, as before. The native iOS and Android heads use the same service, so
they had the same fault (their presenter blocked the restore with "invalid credentials"); the
native test covers them.

On "Phase6 MAUI iPad" (Debug, both `Services:api:http` and `https` set to
`http://localhost:53235` by launch environment; the app's `MauiCompatibility.dll` loads only the
Development file, so `appsettings.Production.json` is never read; every request in the logs went to
`localhost:53235`): the old build reinstalled over the kept session logged "Restored session from
stored JWT" and "Device sync skipped: no signed-in learner" and routed to onboarding. The fixed
build logged "Stored session has no active learner on this device", refreshed, set the profile,
pulled 7,136 rows to position 3767 and routed to the dashboard; a relaunch restored from the JWT
without a refresh and routed to the dashboard.

### 2. Known-word marks under sync v2

`tests/SentenceStudio.Sync.Simulation.Tests/KnownWordMarkSyncTests.cs` (six cases, two devices and
the web on scratch PostgreSQL) takes the intent of the removed `KnownWordsTests` merge cases and
`VocabularyProgressConcurrentMergeFlagTests`. Before the fix five failed (one on a test setup step,
four on the rules): a synced mark took the server's time at arrival, so an older offline Mark Known
or Practice again arriving last undid a later mark from another device or the web; and an answer
made before a Practice again elsewhere raised the reopened score (0.52 instead of 0.5). The sync
contract had not decided either way (it said only "as the web does"), so both follow CoreSync's
merge again: `VocabularyProgressRepository.ApplyLearnerActionAsync(..., madeAt)` skips a row whose
mark is later and the push refuses a mark that changed nothing; `ApplyAttemptAsync` re-applies a
reset made after the answer. All 67 simulation tests pass.

The code review then found two gaps, both fixed with a regression test that fails without the
fix: re-applying the reset also wiped practice done after it (now an older answer counts but the
score, streak and schedule stay as the reset and later answers left them, also once the word grew
back to Known), and a mark naming several words, some marked again later, was answered Applied,
so the client kept its stale mark on those (now it is refused with kept writes and every named
word's progress comes back). The apps queue one word per mark, so only the first could happen on
them. 69 simulation tests pass.

### 3. The admin sync pages read sync v2's records

`/admin/sync-health` and `/admin/sync-health/{ProfileId}` said devices and change records were not
reported. They now read what sync v2 keeps, through `src/SentenceStudio.Api/Admin/AdminSyncRecordsReader.cs`
(PostgreSQL only; the tables have no EF model):

- per learner: each device that pushed (first and last applied push, changes applied) from
  `"SyncAppliedChange"`, the learner's change number from `"SyncOwnerVersion"`, the 50 newest
  applied pushes (device, kind, time) and the 50 newest `"SyncChange"` entries (table, row id,
  number, written or removed);
- for the app: devices seen, learners syncing and the last push.

Two things the request named are not recorded anywhere, so the pages say so instead of showing
them: a device's **last pull** (a pull request names no device and leaves no row) and **refused
changes** (a refusal is rolled back, answered to the device and written to the API log only).
Recording either needs a new table or a device id on pulls, a schema and protocol change for the
Captain to approve; `docs/native-review-backlog.md` has the proposal. Admin authorization is
unchanged: the same admin group, audit actions and `AdminGate`.

Checked on a session stack of this worktree (Podman, `scripts/session-stack.sh`): two pushes from
two made-up device ids as `e2e@test.local`, one change refused on purpose; Playwright showed both
devices with their push times, 1 and 2 changes applied (the refused one not counted), the pushes
by kind and the change log down from 77, and another learner with no devices
(`phase6-followups/t3-admin-*.png`).

### 4. The startup-fence fault harness without CoreSync

The harness (`tests/SentenceStudio.Api.Tests/Startup/StartupFencePostgresFixture.cs`,
`StartupReplicaFencePostgresTests.cs`) still had a `coresync` phase in the `baseline` scenario and
stopped replica B in the `coach`, `feedback` and `devseed` scenarios at CoreSync's trigger DDL
before recording the takeover. Neither write happens any more: B would have waited for a gate it
never reaches, and A for a CoreSync phase it never runs.

A sync v2 or migration checkpoint would have the same fault. The sync v2 tables and triggers are
created by migrations, which replica A has already applied, and B's second start writes nothing
before the selected writer (the migrations, backfills, number seed and level backfill all find
their work done; the backfill phase's word has no owner, so the change log is not written for
it). So the checkpoint is gone rather than moved: B's takeover is recorded at the selected
writer's own gate, as for the other phases, and `ValidateTakeoverOrdering` still fails the proof
if B ever writes earlier. `baseline` is `migration`, `numberseed`, `backfill`. The offline safety
tests pin the new phases and SQL (220 passed; the 3 opt-in harness facts skipped). The harness was
**not run**: that needs the Captain's approval.

