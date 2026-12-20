# Server Migrations: PostgreSQL EF Migrations and Device Schema Files

> The folder name `ef-dual-provider-migrations` is kept because other files link to it. The
> dual-provider rule (a PostgreSQL and a SQLite migration for each change) ended because no client
> runs EF any more. EF Core lives only in the server project `src/SentenceStudio.Data.Ef`. The
> SQLite EF migrations, `tests/SentenceStudio.SqliteMigrations.Tests`,
> `scripts/validate-mobile-migrations.sh` and the CI job `test-sqlite-migrations` were removed.

**USE WHEN:** Adding or changing database schema.

**PATTERN:** Two separate stores, two separate mechanisms.

- **Server (PostgreSQL):** EF Core migrations in `src/SentenceStudio.Data.Ef/Migrations`. The
  DbContext, EF repositories and services are in the same project (namespace unchanged).
- **Devices (native iOS/Android and MAUI):** plain SQL on `Microsoft.Data.Sqlite` in
  `src/SentenceStudio.DeviceData`. Add a new `src/SentenceStudio.DeviceData/Schema/NNN_*.sql` file,
  applied in order by `PRAGMA user_version`. Never edit a shipped schema file.

## A shared schema change

1. A PostgreSQL EF migration in `src/SentenceStudio.Data.Ef/Migrations`.
2. When devices store the table: a device schema file, plus the sync contract
   (`docs/sync-contract.md`, `src/SentenceStudio.Api/Sync/V2/DeviceSyncTables.cs`, and a step in
   `tests/SentenceStudio.Sync.Simulation.Tests`).
3. Server-only tables (the sync v2 change log, deletions, hidden rows, field times, word merges)
   take step 1 only.

## Step-by-step: the PostgreSQL migration

1. Change the entity class and `OnModelCreating`.
2. Write the migration by hand from an existing one in `src/SentenceStudio.Data.Ef/Migrations`
   (copy, rename the class and id, adapt `Up` and `Down`), and update
   `ApplicationDbContextModelSnapshot.cs` when the model changes. `dotnet ef migrations add` failed
   on the old multi-target Shared project; Data.Ef targets `net11.0` only, but scaffolding there
   has not been tried yet.
3. Check the migration class and its designer carry `[DbContext(typeof(ApplicationDbContext))]` and
   `[Migration("<id>")]`. A migration class without `[Migration("id")]` is invisible to EF and is
   silently skipped.
4. Run the static guard, which checks `src/SentenceStudio.Data.Ef/Migrations` only and fails if
   that folder is missing (CI job `migration-guard` runs it too):

```bash
bash scripts/validate-migration-attributes.sh
```

5. Prove the migration on scratch PostgreSQL (an isolated container or Aspire stack, never the
   Captain's live database): the migration id is in `__EFMigrationsHistory` and the schema is
   there. Valid DDL alone does not prove EF discovered and applied the migration.
6. Build the server hosts that reference the project (Api, WebApp, Workers).

## Rules

- Never use raw `ALTER TABLE` as a migration substitute.
- The API and its tests ignore `PendingModelChangesWarning` only for the known legacy timestamp
  drift, which `ApplicationModelDriftTests` pins; any other model change needs a migration.
- Never reset a database to make a migration pass.
- Never backfill ownership by guessing: an ambiguous owner stays unowned and is logged.
- Production schema changes need the Captain's approval; the API applies migrations at startup
  inside the lock-owning PostgreSQL session
  (`src/SentenceStudio.Api/Startup/PostgresApplicationStartupLock.cs`); there is no CoreSync
  provisioning step.
- Prefer a NEW migration over amending an applied one: EF never re-runs a migration recorded in
  `__EFMigrationsHistory`, so an amended `Up()` reaches only fresh databases.
- `20261220180000_DropCoreSyncTracking` drops CoreSync's tracking tables and triggers. It holds no
  learner data and needs the Captain's go before production.

## Validating DDL against PostgreSQL without touching data

Apply the DDL to a throwaway name on the local Aspire database, then drop it. This proves the
syntax and that existing data satisfies a new constraint.

```bash
RT="${ASPIRE_CONTAINER_RUNTIME:-podman}"
CID=$($RT ps --format '{{.Names}}' | grep -i '^db-')
PW=$($RT exec "$CID" printenv POSTGRES_PASSWORD)
$RT exec -e PGPASSWORD="$PW" "$CID" psql -U dbadmin -d sentencestudio -v ON_ERROR_STOP=1 \
  -c 'CREATE UNIQUE INDEX "tmp_probe" ON "MyTable" (...) WHERE "Col" = ...;' \
  && $RT exec -e PGPASSWORD="$PW" "$CID" psql -U dbadmin -d sentencestudio -c 'DROP INDEX "tmp_probe";'
```

## Success checklist

- [ ] Entity and `OnModelCreating` updated
- [ ] PostgreSQL migration in `src/SentenceStudio.Data.Ef/Migrations` with `[DbContext]` and `[Migration("<id>")]`
- [ ] `scripts/validate-migration-attributes.sh` passes
- [ ] Applied on scratch PostgreSQL; id and schema present in `__EFMigrationsHistory`
- [ ] If devices store the table: new `DeviceData/Schema/NNN_*.sql`, `DeviceSyncTables.cs`, `docs/sync-contract.md`, a simulation step
- [ ] Api, WebApp and Workers build
- [ ] Decision file in `.squad/decisions/inbox/` documenting the schema change
