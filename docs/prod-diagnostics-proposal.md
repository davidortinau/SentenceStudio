# Proposal: production diagnostics through the admin API

Status: proposal, 2026-12-20. Not built. Needs the Captain's approval, and an independent review
before it is built.

## Problem

Agents (Claude sessions, the feedback-check job) and the deploy runbook answer the same
production questions again and again by connecting to the production PostgreSQL server directly:

- Which migrations are applied, and did the new one land?
- Row counts per table, compared with the backup taken before a deploy.
- Are objects that a migration should have removed still there (for example, CoreSync's
  `__core_sync_*` tables and `__{table}_ct_*` triggers after `20261220180000_DropCoreSyncTracking`)?
- Did a device's sync reach the server: when did each device last push, and how many changes were
  applied or refused?
- One learner's counts: words, progress rows, answers, hidden rows, field times.
- Values the devices cannot read, such as the `-infinity` timestamps that emptied the native
  Vocabulary list on 2026-12-19 (`src/SentenceStudio.DeviceData/Sql.cs`, `ParseTime`).

Each of these questions costs a full direct-access cycle today:

1. `scripts/prod-db-access.sh open` adds a firewall rule for the machine's address and writes the
   database credentials to `~/.sstudio-prod-db-access/pg.env`.
2. The agent runs SQL by hand in a `postgres:16` container.
3. `close` deletes the rule, which lifts the server's delete lock for about a minute, and then
   checks that the lock is back.

The documented alternative is worse. Step 6 of `docs/deploy-runbook.md` pulls the full
administrator connection string out of Key Vault into shell variables.

### What this costs

- **Every check is an Azure change.** AGENTS.md requires the Captain's go before any `az`
  command, so a read-only question becomes an approval request. On 2026-12-20, after the phase 6
  deploy, there were three direct-access sessions in 20 minutes: 3:51 PM, 4:06 PM and 4:09 PM CST.
  The third was denied by the Captain; its answer was already known from the apps.
- **The credential is the administrator's.** The session runs with the owner role of the whole
  database, which can write and drop anything. Only discipline keeps it read-only. AGENTS.md has to
  say "Production database queries are read-only unless he approves a write" because nothing else
  enforces it.
- **The firewall and lock change every time.** Each cycle opens the server to one more address, and
  closing it lifts the delete lock for about a minute. If `close` is skipped (an agent stops, a session dies), the rule and the
  unlocked state stay until someone notices.
- **The queries are ad hoc.** The 4:06 PM session failed on a column that does not exist
  (`SyncChange."ChangedAt"`). Each agent rediscovers the schema, and a wrong query can be slow on
  production, or quietly wrong.
- **The results are not recorded.** What was checked, and what it showed, lives only in a session
  transcript. Transcripts expire after 14 days.

## Proposal

A read-only diagnostics surface in the API, under the existing admin route group:
`GET /api/admin/diagnostics/...`. It answers a fixed, reviewed set of questions, and an agent
reaches it with a scoped admin agent token. There is no database credential, no firewall change
and no `az`.

### What already exists and is reused

The admin portal (`docs/admin-portal-plan.md`, `src/SentenceStudio.Api/Admin/`) already has
everything needed for safe agent access:

- **Agent tokens** (`AdminAgentTokens.cs`, `Persistence/AdminAgentToken.cs`):
  - format `ssadm_<id>_<secret>`, with 256 random bits of secret;
  - only a SHA-256 digest is stored, and the token is shown once;
  - it expires after 30 days (`AdminAgentTokenLimits.Lifetime`) and can be revoked;
  - it records its last use, and travels in its own header, not `Authorization`.
- **Per-route permissions** (`AdminTokenPermissions`, `.AllowAdminToken(...)`): a route accepts a
  token only if it names the permission, and the account tools never accept one.
- **The audit trail** (`AdminAudit.cs`, `.WithAdminAction(...)`): every admin request is logged
  with its actor, its action and its target.
- **Read models for sync**: `AdminSyncHealthReader` and `AdminSyncRecordsReader` already read
  per-device push records and the change log for the sync health pages.

The feedback-check job already signs in with such a token ("weekly-triage-2026-12", holding
`reports`).

### What is new

1. **A new token permission, `Diagnostics = 8`** (wire code `diagnostics`), added to
   `AdminTokenPermissions`. Values are only ever added, never renumbered, as the enum requires. It
   grants nothing else: no learner content, no triage, no account tools.
2. **Diagnostics routes, each a fixed query in code**, read-only, returning only counts, times,
   identifiers and schema names:

   | Route | Answers |
   |---|---|
   | `GET /diagnostics/schema` | Applied migrations, newest first, for every DbContext (app, Coach, Feedback, Admin); pending migrations the running build knows about; the build's commit and revision |
   | `GET /diagnostics/tables` | Row count per table (exact for tables under a size limit, else `pg_class.reltuples`, and it says which) |
   | `GET /diagnostics/leftovers` | Objects that must not exist: tables, triggers and functions matching named patterns (CoreSync's first), each with its count |
   | `GET /diagnostics/sync` | Pushes and changes applied per hour over the last 24 hours, devices seen, the latest push time, refusals if recorded |
   | `GET /diagnostics/learners/{id}` | One learner's counts: words, hidden rows, progress, answers, plans, conversations, field times; plus their devices and last push |
   | `GET /diagnostics/values` | Counts of values clients cannot read, per table and column: `±infinity` timestamps, NULLs in columns the device schema requires, IDs not in canonical form |

   Routes take no SQL, no table names and no free-form filters. A new question means a new
   route, reviewed like any other change.
3. **Read-only in the database, not just by convention.** Each request runs in a transaction
   opened `READ ONLY` (`SET TRANSACTION READ ONLY`), with a statement timeout (for example 5 s), so
   a write is refused by PostgreSQL and a slow query is cut off. A stronger option is in "Options"
   below.
4. **No learner content.** Responses carry counts, times, GUIDs, table and migration names. They
   never carry words, sentences, conversation text, names, email addresses or tokens. The
   per-learner route takes the profile ID; it doesn't search by name or email, because the
   existing search route already posts those in the body for exactly this reason.
5. **Audited and rate-limited.** Each route has its own `AdminActions` value, so the Audit page
   shows who asked what and when. A rate-limit policy per token (for example 30 requests per
   minute) keeps a looping agent from loading the database.
6. **A script for agents: `scripts/prod-diagnostics.sh <report> [args]`.**
   - It reads the token from the macOS keychain, never from a file in the repository or from the
     command line.
   - It calls the route and prints the JSON, with times converted to America/Chicago as AGENTS.md
     requires.
   - It needs no `az` and no Captain's go for each call, because it changes nothing in Azure.
7. **Docs and rules.**
   - AGENTS.md, the deploy runbook's Step 6 and the e2e-testing skill name the script as the first
     way to check production.
   - Direct database access (`prod-db-access.sh`) stays only for backups, restores and writes the
     Captain approves.
   - A quality gate keeps diagnostics routes read-only: a test runs every route against a
     PostgreSQL user without write rights and expects success.

### How the token is issued

The Captain creates the token in the admin portal: Tokens page, permission `diagnostics`, name
for example `diagnostics-lilliput-2027-01`. He copies it once into Lilliput's keychain (or an agent
does it from his paste). It expires after 30 days like every agent token. He revokes it on the same
page at any time.

There is no Key Vault secret, no app setting and no Azure change.

## Justification

- **Least privilege.** Today a read-only question runs with the database owner's credential. With
  this, it runs with a token that can only reach six read-only routes, inside a read-only
  transaction.
- **No Azure changes for reading.** Firewall rules and the delete lock are no longer touched to
  answer a question, so a forgotten `close` cannot leave production open. The Captain's go
  stays required for what deserves it: deploys, backups, restores and writes.
- **Correct and repeatable.** The queries are written once, tested against real PostgreSQL
  (Api.Tests already runs PostgreSQL tests against `APP_OPERATION_PG_TEST_CONNECTION`), and
  reviewed. No more rediscovering column names in production.
- **Recorded.** The audit log keeps what was asked and when, beyond the 14 days a transcript lasts.
- **Fewer interruptions for the Captain.** Post-deploy checks become one script call each, run
  without asking, and he sees the results in the report.
- **Small.** It reuses the token, permission, audit and authorization machinery that the
  feedback check already proves in production. The new code is one enum value, one route group,
  six readers, one rate-limit policy, a script and tests.

## Options

1. **A dedicated PostgreSQL role.** Have the diagnostics readers connect as a role granted only
   `SELECT` (and `pg_read_all_stats`) instead of the app's role, so even a coding mistake cannot
   write. Stronger than a read-only transaction, but it needs a second connection string and a
   role created on the server: an Azure change and a schema-adjacent change for his approval.
   Recommended as a follow-up, not a blocker.
2. **Pages in the admin portal.** The same readers could back a Diagnostics page for the Captain.
   Cheap once the routes exist; optional.
3. **The deploy script calls it.** `scripts/prod-deploy.sh after` could call `schema` and
   `leftovers` and fail the deploy check on a pending migration or a leftover object. That turns
   today's manual Step 6 into a gate.

## Alternatives considered

- **Keep direct access, but script the queries.** It fixes the ad hoc queries, but keeps the owner
  credential, the firewall changes and the approval per check.
- **A read-only database user over the firewall.** Better credential, same firewall and lock
  churn, and still Azure changes per check.
- **Application Insights / Log Analytics queries.** They see requests and logs, not table contents
  or schema state. Useful alongside this, not instead.
- **A generic "run this SELECT" admin endpoint.** Rejected: it is direct database access with
  extra steps. One prompt-injected or mistaken query could read learner content or run expensive
  scans, and review can no longer reason about what the endpoint returns.

## Risks and how they are handled

| Risk | Handling |
|---|---|
| The token leaks | It is scoped to `diagnostics`, which returns no content, and lasts at most 30 days. It is revocable at once, and every use is audited with its last-used time |
| A report is slow on a large table | Statement timeout per request; approximate counts above a size limit; rate limit per token |
| A report leaks learner content through a future change | Response types contain only counts, times and IDs. A test serializes each response and refuses strings outside an allow-list of field names |
| A diagnostics route is used to write | Read-only transaction, plus the gate test against a user without write rights; Option 1 adds a read-only role |
| Agents stop checking the real database | Backups, restores and approved writes still use `prod-db-access.sh`. Diagnostics answer questions; they don't replace a backup |

## Effort and order

1. Add the permission, the route group, the `schema`, `tables` and `leftovers` readers, the
   read-only transaction, the audit actions, the rate limit, and tests on real PostgreSQL.
2. Add the `sync`, `learners/{id}` and `values` readers, and the content allow-list test.
3. Write the script, and update AGENTS.md, the runbook's Step 6 and the e2e-testing skill.
4. Deploy (with the Captain's go). He creates the token; the script is checked against production
   once; then `prod-deploy.sh after` gains the `schema` and `leftovers` gate (Option 3).

## Decisions for the Captain

1. Build it as proposed?
2. The token: an agent token with the new `diagnostics` permission (recommended), or the
   Captain's own admin sign-in?
3. Option 1, a dedicated read-only database role: now, later, or not at all?
4. Option 3, the deploy-script gate: yes or no?
