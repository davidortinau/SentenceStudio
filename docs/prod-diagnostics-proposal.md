# Proposal: production diagnostics through the admin API

Status: revision 2 (2026-12-20), approved. Steps 1 and 2 are built on branch
`prod-diagnostics-proposal`, not deployed; step 3 (deploy, the token and its Key Vault secret
`admin-diagnostics-token`) waits for the Captain. Revision 1 was reviewed independently
(`docs/prod-diagnostics-review.md`); this revision answers that review, and "Changes since
revision 1" says how.

The Captain's answers: the standing read path for Claude sessions, yes; the feedback check's
sessions stay out and its token does not get the permission; the token in Key Vault as
`admin-diagnostics-token`, created later by him; refuse a non-GUID device id at push, yes; build,
yes. A `diagnostics` token reads `/sync-health/app`, `schema` and `tables`; the learner routes
stay closed to tokens. As built, a live token without the permission is answered 403
`not_allowed_for_token`, as on every admin route, and only a stranger or a dead token gets the
bare 404 (`docs/admin-api.md`).

## Problem

Agents and the deploy runbook answer the same production questions again and again by connecting
to the production PostgreSQL server directly:

- Which migrations are applied, and did the new one land?
- Does the schema hold what the migration says: new columns, indexes and triggers present, removed
  ones gone? An example of a removed one is CoreSync's `__core_sync_*` tables and
  `__{table}_ct_*` triggers after `20261220180000_DropCoreSyncTracking`.
- Do the row counts per table match the backup taken before the deploy?
- Did a device's sync reach the server, and when did each device last push?
- What are one learner's counts, and did anything of theirs get deleted?

Each question costs a full direct-access cycle today:

1. `scripts/prod-db-access.sh open` adds a firewall rule for the machine's address. It also writes
   the database administrator's credentials to `~/.sstudio-prod-db-access/pg.env`.
2. The agent runs SQL by hand in a `postgres:16` container.
3. `close` deletes the rule and removes the credentials file. Deleting the rule lifts the server's
   delete lock for about a minute; `close` then checks that the lock is back.

The documented alternative, Step 6 of `docs/deploy-runbook.md`, is worse: it pulls the full
administrator connection string out of Key Vault into shell variables.

### What this costs

- **Every check is an Azure change.** AGENTS.md requires the Captain's go before any `az`
  command, so a read-only question becomes an approval request. On 2026-12-20, after the phase 6
  deploy, there were three direct-access sessions in 20 minutes: 3:51, 4:06 and 4:09 PM CST. The
  Captain denied the third, because the apps had already answered it.
- **The credential is the administrator's.** Each session can write and drop anything. Only
  discipline keeps it read-only.
- **A skipped `close` leaves production open.** If an agent stops or a session dies between
  `open` and `close`, the firewall rule stays, and so does the administrator credentials file on
  disk, until someone notices.
- **The queries are ad hoc.** The 4:06 PM session failed on a column that does not exist
  (`SyncChange."ChangedAt"`). Each agent rediscovers the schema, and a wrong query can be slow on
  production, or quietly wrong.
- **Nothing is kept.** What was checked, and what it showed, lives only in a session transcript,
  and transcripts expire after 14 days.

## Proposal

Two read-only reports, added to the admin API's existing sync health routes. An agent reaches them
with a scoped admin agent token through the existing `scripts/admin-api.sh`. Each result is kept
in a dated local file. There is no database credential and no firewall change.

### What already exists

- **Agent tokens.**
  - Code: `src/SentenceStudio.Api/Admin/AdminAgentTokens.cs`, `Persistence/AdminAgentToken.cs`.
  - A token is 256 random bits, stored only as a SHA-256 digest and shown once.
  - It expires after 30 days. Revocation and expiry are read from the database on every request.
  - It travels in its own header. A request that carries the header is judged as a token and
    nothing else.
  - Permissions are fixed when the token is created, which needs an admin and their password.
  - The creator is checked again on every request, so changing the password ends every token.
- **Per-route permissions** (`AdminTokenPermissions`, `.AllowAdminToken(...)`): a route accepts a
  token only if it names that permission. The account tools never accept one.
- **The audit trail** (`AdminAudit.cs`): every admitted admin request is recorded with its actor,
  action, target and status. Refused callers get a bare 404 and leave no row.
- **The sync health routes** (`AdminSyncHealthEndpoints.cs`).
  - `/sync-health/app` already returns the API version, the latest migration, applied and pending
    counts, devices seen and the last push.
  - `/sync-health/learners/{id}` already returns one learner's per-table counts, devices and
    pushes.
  - Today they accept only the Captain's sign-in: `docs/admin-api.md` says no token can read sync
    health.
- **`scripts/admin-api.sh`.** It pins the production host, and reads the token from Key Vault
  (`dbkv-rsn72awybem6s`) without putting it on the command line. It refuses to send the
  production token anywhere else. The feedback check already uses it.
- **A read-only connection pattern** (`CoachOpportunityDigestConnection.ForReadOnly`). It opens
  the database with `default_transaction_read_only=on` set when the connection starts, so
  PostgreSQL refuses a write whatever the code does.

### What is new

1. **A `diagnostics` token permission** (`Diagnostics = 8`, wire code `diagnostics`). The changes:
   - add it to `AdminTokenPermissions`, its `Known` and `All` lists and the error text;
   - add it to the Tokens page in English and Korean, and to `docs/admin-api.md`, with tests;
   - keep the rule that values are only ever added, never renumbered.

   It grants only the diagnostics reports: no learner content, no triage, no account tools.

2. **A separate read-only data source for diagnostics.** It uses the API's own connection string
   with these settings:
   - `default_transaction_read_only=on`;
   - a statement timeout of 5 s and a lock timeout of 1 s;
   - a maximum pool size of 2;
   - its own application name, so it shows up in `pg_stat_activity`.

   Each statement runs on its own, outside a transaction, so a table's lock lasts only as long as its
   read (a report-long transaction would hold every lock, and a migration's `ALTER TABLE` waiting
   behind it would queue the app's queries), and each request has a 15 s deadline for the whole request. It uses no EF transaction, which avoids the retry
   strategy's conflict with `BeginTransactionAsync` (`RetryableTransaction.cs`).

   The audit row and the token's last-used time are written by the existing pipeline, through the
   app's own connection, as they are today.

3. **The first two reports, served by the existing sync health route group.**

   | Route | Answers |
   |---|---|
   | `GET /sync-health/schema` | Applied migrations per DbContext, newest first, from each `__EFMigrationsHistory`. Also: migrations the database has that the answering build does not know, the build's commit and revision, and an inventory of tables, columns (name, type, nullable), indexes, triggers and functions in the app's schemas |
   | `GET /sync-health/tables` | Exact row count per table, and the time of the snapshot |

   - **The inventory replaces a list of leftover objects.** "Is CoreSync gone?" becomes "the
     inventory has no `__core_sync` table and no `_ct_` trigger", and "does the new column exist?"
     is answered in the same report.
   - **Counts are always exact.** The data is small (84 tables, about 5,000 words), and an estimate
     cannot be compared with a backup.

   The existing `/sync-health/app` and `/sync-health/learners/{id}` routes also start accepting a
   `diagnostics` token, after the string rule below is applied to them.

4. **Strings in responses must match a pattern, or they are counted, not returned.**
   - Device IDs, change IDs and row IDs come from clients: `DeviceId` is only checked for being
     non-blank at push (`DeviceSyncEndpoints.cs`), and a change ID is any 100 characters.
   - A diagnostics response returns such a value only if it is a canonical GUID, or lowercase hex
     of bounded length. Otherwise it reports a count of non-conforming values.
   - Schema names are returned only if they match `^[A-Za-z0-9_]{1,63}$`, so a name an attacker
     could create cannot carry text.
   - The push endpoint also starts refusing a `DeviceId` that is not a GUID.
   - A test serializes every diagnostics response type from hostile input, and fails if any string
     value falls outside these patterns.

5. **A rate limit inside the admin pipeline, after admission.** It is keyed by token ID, with a
   concurrency of 1 and 30 requests a minute. It is not an `AuthRateLimiting` policy: those run
   before authentication (`Program.cs`), would key on an unchecked header, and would answer
   strangers 429 instead of the admin area's bare 404.

6. **`scripts/admin-api.sh diagnostics <report>`, a subcommand of the existing script.**
   - It reads a separate Key Vault secret, `admin-diagnostics-token`. The feedback check's token
     stays separate, and each token has one permission.
   - It prints the JSON with times in America/Chicago.
   - It appends each result to a dated file, `~/sstudio-diagnostics/YYYY-MM-DD.jsonl`, so the answer
     outlives the transcript.
   - `diagnostics snapshot <name>` saves the counts and the inventory under a name.
     `diagnostics diff <before> <after>` compares two snapshots and prints only what changed.
   - Before any report, it calls `GET /api/admin/token`. That tells "this token is dead or
     revoked" apart from a bare 404 on a route the build does not have yet.

7. **Docs.**
   - AGENTS.md, the runbook's Step 6 and the e2e-testing skill name `admin-api.sh diagnostics` as
     the first way to check production.
   - `prod-db-access.sh` stays for backups, restores and writes the Captain approves.

### Who may use it

- **Allowed:** Claude sessions working on deploys and fixes for the Captain, and the deploy
  script.
- **Not allowed:** the feedback-check fix sessions. They read text learners wrote, and their rules
  bar them from production scripts (`docs/admin-feedback-check.md`). That stays as it is. The
  feedback check's own token does not get the new permission.

### What it does not cover

- **A failed migration.** It crash-loops the API (runbook Step 6), so these routes are down
  exactly then. A deploy that fails that way still needs the logs, and `prod-db-access.sh` with
  the Captain's go.
- **Refused changes.** They are not stored anywhere, only logged
  (`AdminSyncHealthContracts.cs`), so the logs remain the way to see them.
- **The connection's own rights.** The queries still run under the API's database login, which is
  the server administrator. The read-only setting is enforced by PostgreSQL itself, but a
  dedicated read-only role would be stronger still (Later, item 3).

## Justification

- **Least privilege for the caller.** Today a read-only question runs with the administrator's
  credential. With this, it runs with a token that reaches only read-only reports, over a
  connection PostgreSQL holds to read-only.
- **No Azure changes for reading.** The firewall and the delete lock are no longer touched to
  answer a question, so a forgotten `close` cannot leave production open. The Captain's go is
  still needed where it matters: deploys, backups, restores and writes.
- **Correct and repeatable.** The queries are written once, tested on real PostgreSQL (Api.Tests
  runs against `APP_OPERATION_PG_TEST_CONNECTION`, which CI sets), and reviewed. Nobody has to
  rediscover the schema in production.
- **Kept.** The audit records who asked and when. The local results file records what the answer
  was.
- **Small, because it extends what exists.** It adds two routes and the permission to an existing
  route group, plus a subcommand to an existing script. It reuses the token, audit and
  authorization code that the feedback check already relies on in production.
- **Useful between deploys.** A check in the deploy script would cover the deploy itself. It would
  not cover a question like "did Duotopia's sync reach the server?" an hour later; this does.

## New exposure, stated plainly

Today, reading the database needs an Entra sign-in plus a firewall rule. With this, anyone holding
the diagnostics token can reach the reports from any address for up to 30 days. What limits the
damage:

- the token sits only in Key Vault and in a script's memory;
- it is scoped to reports that return counts, times, well-formed IDs and schema names;
- it is rate-limited and audited;
- it can be revoked at once on the Tokens page.

## Alternatives considered

- **Script the queries, keep direct access.** This fixes the ad hoc queries. It keeps the
  administrator credential, the firewall changes and an approval per check.
- **A `verify` step inside the deploy script.** This is one approval per deploy rather than per
  check, and worth having. But it covers only the deploy, not the questions between deploys.
- **Check on the restored backup in the rehearsal (runbook Step 4c).** This is the right place for
  "does the migration leave row counts unchanged", and it needs no production access. It already
  ran for phase 6, and it complements this proposal rather than replacing it.
- **Application Insights or Log Analytics queries.** They see requests and logs, not table
  contents or schema. They remain the way to see refused changes.
- **A generic "run this SELECT" endpoint.** Rejected: it is direct access by another name, and
  review could no longer say what it returns.
- **The Captain's own admin sign-in for agents.** Rejected: it opens the account tools as well.

## Risks

| Risk | Handling |
|---|---|
| The token leaks | Scoped to `diagnostics`, lasts at most 30 days, revocable at once, every use audited |
| Learner-chosen text reaches an agent | The string patterns in item 4, the hostile-input test, and the push refusing a non-GUID device ID |
| A report writes, by mistake or by a later change | The connection is read-only at the PostgreSQL level; a test runs each report and expects writes from that connection to fail |
| A report is slow | 5 s statement timeout, 15 s request deadline, pool of 2, one request at a time per token |
| A deploy check reads the old revision | The response names the build's commit and revision; the check compares them with what was deployed |
| The token expires unnoticed | The script's token check names the expiry; a 30-day renewal joins the feedback token's |

## Order of work

1. Add the permission, the read-only data source, `schema` and `tables`, the string patterns, the
   rate limit, and tests on real PostgreSQL. Open `/sync-health/app` to the token.
2. Add the `admin-api.sh diagnostics` subcommand with the results file, `snapshot` and `diff`,
   and the docs.
3. Deploy, with the Captain's go. He creates the token and the Key Vault secret. The script is
   run once against production.

### Later, each to be proposed on its own

1. **The deploy check.** `prod-deploy.sh after` calls `schema`, checks the revision, and fails on
   unknown migrations or named objects that must be gone. It needs the token's revision and
   404 handling from step 2.
2. **More reports:**
   - deletes per table and per learner, the class of the 2026-11-13 incident;
   - one row's metadata (exists, owner, times, hidden);
   - sync activity per hour.

   Indexes on `SyncAppliedChange` (`AppliedAt`, `OwnerId`) may be needed first. That is a schema
   change for his approval.
3. **A dedicated read-only PostgreSQL role** for the diagnostics connection. It needs a role on the
   server: an Azure change for his approval.
4. **A Diagnostics page in the admin portal**, reading the same reports.
5. **Values clients cannot read** (`±infinity` timestamps, non-canonical IDs). Deferred: it needs
   the device schema's rules inside the API.

## Decisions for the Captain

1. **A standing read path for agents.** May Claude sessions read the diagnostics reports in
   production without asking each time? This changes AGENTS.md's "ask before Azure" rule for this
   one script and one secret, as the feedback token's secret already has.
2. **Reverse the rule that no token reads sync health** (`docs/admin-api.md`), for a token holding
   only `diagnostics`.
3. **Keep the feedback-check fix sessions out** (recommended), or give them the reports too?
4. **The token in Key Vault** as `admin-diagnostics-token`. Creating it is a one-time Azure change
   for your go. Reading it afterwards falls under decision 1.
5. **Refuse a non-GUID device ID at push.** Every current client sends a GUID. An old build that
   did not would have its pushes refused.
6. **Build steps 1 to 3 as above?**

## Changes since revision 1

What changed, and the review finding (B for blocking, S for should-fix) it answers:

- **B1:** strings are returned only if they match a pattern, otherwise counted; the push checks
  device IDs.
- **B2:** the decisions are split out: the standing read path, reversing the token rule, and the
  fix sessions. "Use the Captain's sign-in" is dropped.
- **S1:** a read-only data source replaces the per-request `SET TRANSACTION READ ONLY`, and a
  request deadline is added.
- **S2:** the rate limit moves after admission.
- **S3:** the routes extend sync health, and the script extends `admin-api.sh`.
- **S4:** the deploy check moves to Later, with its revision and 404 handling defined.
- **S5:** the token is kept in Key Vault, one permission per token.
- **S6:** the schema inventory replaces the leftovers list. Snapshot and diff are added. Deletes
  and row metadata are listed for later. `values` is deferred.
- **S7:** the deploy-script and rehearsal alternatives are restated fairly.
- **Corrected claims:**
  - the feedback token's permissions;
  - what a skipped `close` leaves;
  - what the audit records;
  - that refused changes are only logged;
  - least privilege covering the caller only;
  - the size of the permission change.
- **Nice-to-haves taken:** exact counts, a snapshot per report, and a local results file.
