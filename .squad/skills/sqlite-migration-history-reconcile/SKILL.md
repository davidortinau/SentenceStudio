
# SQLite Migration History Reconciliation (retired)

This skill is retired. No client runs EF Core any more, so there are no SQLite EF
migrations to generate or reconcile. The native iOS and Android apps and the MAUI
apps keep plain SQL on `Microsoft.Data.Sqlite` in `src/SentenceStudio.DeviceData`
(the Captain decided old MAUI EF data is not carried over,
`docs/maui-device-layer-plan.md`).

Go instead to:

- server schema changes: `.squad/skills/ef-dual-provider-migrations/SKILL.md`
  (PostgreSQL EF migrations in `src/SentenceStudio.Data.Ef/Migrations`);
- device schema changes: a new `src/SentenceStudio.DeviceData/Schema/NNN_*.sql`
  file applied by `PRAGMA user_version`, never an edit to a shipped one, with the
  sync contract (`docs/sync-contract.md`).
