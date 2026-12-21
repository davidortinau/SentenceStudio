# Independent review of the production diagnostics proposal

Reviewer: a separate Fable session, read-only, 2026-12-20. Recorded as written.

**Verdict: build with changes.** The direction is sound and the token machinery holds up, but the proposal has one design hole, an incomplete decision list, and several wrong claims. Paths below are relative to `/Users/davidortinau/work/copilot-worktrees/SentenceStudio/prod-diagnostics`; "proposal:N" is a line in `docs/prod-diagnostics-proposal.md`.

## Blocking

**B1. Learner-chosen text reaches the agent.**
- `DeviceId` is only checked for non-blank (`src/SentenceStudio.Api/Sync/V2/DeviceSyncEndpoints.cs:247`) and stored as free text (`src/SentenceStudio.Data.Ef/Migrations/20261219060000_AddSyncChangeLog.cs:89-95`).
- `ChangeId` is any 100 characters (`DeviceSyncEndpoints.cs:254`), and `RowId` is client-chosen.
- The readers the proposal reuses return these verbatim (`src/SentenceStudio.Api/Admin/AdminSyncRecordsReader.cs:37-55`).
- So `sync`, `learners/{id}` and `values` ("IDs not in canonical form") would hand any registered user's string to an agent with a shell. That breaks "no learner content" (proposal:101) and is the prompt-injection path.
- The allow-list test on field names (proposal:180) does not constrain values.
- Fix: return a string only if it matches a strict pattern (GUID or hex, bounded length), otherwise count it as non-conforming. Never echo a non-canonical ID. Validate `DeviceId` at push.

**B2. The decision list hides the real decisions** (proposal:193-199). "Build as proposed?" silently approves three things:
- A standing, unasked production read path for agents, which changes the AGENTS.md Azure rule.
- Reversing the documented rule "No token can … read sync health" (`docs/admin-api.md:45-46`).
- Whether the feedback-check fix sessions get it. They read learner-written text and today "cannot use Azure, the production scripts" (`docs/admin-feedback-check.md:1016-1017`).

Each needs its own line. Decision 2's alternative (the Captain's own sign-in) is not a real option: it would give an agent the account tools.

## Should-fix

**S1. Read-only enforcement.** `SET TRANSACTION READ ONLY` is pool-safe because it is transaction-scoped, but it is weak here:
- `BeginTransactionAsync` throws under the Aspire retry strategy; the repo has hit this twice (`src/SentenceStudio.Data.Ef/Data/LearningResourceRepository.cs:701-704`, `RetryableTransaction.cs:12`).
- `schema` spans four contexts, so four connections and four transactions.
- The statement timeout is per statement. The learner reader issues about 70 (`AdminSyncHealthReader.cs:84-90,124-142`), so a request deadline is needed.
- The proposed gate test (proposal:119-120) fails as written. Every admitted request inserts and updates an audit row, fail closed (`AdminAudit.cs:229-230`), and may write `LastUsedAtUtc` (`AdminAgentTokens.cs:121-123`).
- Better, and already in the repo: `CoachOpportunityDigestConnection.ForReadOnly` (`src/SentenceStudio.Api/Coach/Opportunities/Digest/CoachOpportunityDigestConnection.cs:30,41-53`). Give diagnostics its own small data source from the same connection string, with `default_transaction_read_only=on`, `statement_timeout`, `lock_timeout` and a maximum pool size of 2. This needs no Azure change and is stronger than a per-request `SET`.

**S2. Rate limiting.** `UseRateLimiter` runs before authentication and the admin middleware (`src/SentenceStudio.Api/Program.cs:768-771`). An `AuthRateLimiting`-style policy would:
- key on an unvalidated header;
- answer anonymous callers 429, which breaks the bare-404 rule (`AdminAuthorization.cs:80-84`);
- leave refusals unaudited, logged as "Auth rate limit" (`Auth/AuthRateLimiting.cs:52`).

Limit inside the admin pipeline after admission, keyed by token ID, with a concurrency of 1.

**S3. Half of this already exists.** The proposal lists the readers as reused (proposal:72-73) but not the routes:
- `/sync-health/app` returns version, latest migration, applied and pending counts, devices and last push (`AdminSyncHealthEndpoints.cs:49-64`).
- `/sync-health/learners/{id}` returns per-table counts, devices and pushes (`:166-206`).

Three of the six "new" routes are token-safe variants of these. Extend them rather than add parallel readers.

**S4. Blind when it matters, and the gate is underspecified.**
- A failed migration crash-loops the API (`docs/deploy-runbook.md:734-737`), so the surface is down exactly then.
- A serving build always reports 0 pending for itself. The useful field is "applied migrations this build does not know".
- The Option 3 gate must assert that the answering revision is the new one.
- It must also handle a bare 404, which means dead token, lost admin list or missing route alike. Call `GET /api/admin/token` first.
- The token expires every 30 days, so the gate needs a monthly manual renewal. That is a second one for the Captain alongside the feedback token.

**S5. Token storage and script.**
- The settled convention is Key Vault with a standing go for that one secret (`docs/admin-portal-plan.md:171-173`, `scripts/admin-api.sh:128`). The proposal switches to the keychain without saying so (proposal:109,129).
- `admin-api.sh` already pins the production host and keeps the token off the command line (`:124-137,157`). Extend it rather than write a second script.
- Use one single-permission token per consumer. The UI allows mixing (`AdminTokens.razor:80-96`).

**S6. Missing reports.**
- Column, index and trigger inventory. Step 6's own second check is "do the new columns exist" (`deploy-runbook.md:730-732`), and no route answers it. An inventory also replaces `leftovers`, which is a list of one-off patterns that will rot.
- Deletes per table, per learner. This is the 527-answer incident class.
- One row's metadata by table and ID: exists, owner, times, hidden.
- A pre/post-deploy snapshot and diff. The backup records only three counts (`scripts/prod-db-access.sh:127-129`).

Defer `values`: it is speculative and needs the device schema inside the API.

**S7. Alternatives dismissed too quickly.**
- A scripted `verify` subcommand inside the deploy's existing approval is one approval per deploy, not per check (proposal:164-165 says otherwise).
- Leftover and row-count assertions fit the Step 4c rehearsal on the restored dump, with no production access (`deploy-runbook.md:569-590`).

## Wrong or overstated claims

- **proposal:75-76:** the feedback token holds all three permissions, not just `reports` (`docs/admin-feedback-check.md:1021`, `docs/admin-portal-plan.md:658`).
- **proposal:43-44:** a skipped `close` leaves the firewall rule and the admin credentials file, not an unlocked state. The lock is lifted only inside `close` (`prod-db-access.sh:73,89-97`).
- **proposal:48-49,142:** the audit keeps actor, action, target and status (`AdminAudit.cs:114-123`), not what a report showed. "Results are not recorded" stays unsolved.
- **proposal:70:** not every request is logged; refused callers get a 404 and no row.
- **proposal:15-16,91:** refused changes are not stored anywhere (`AdminSyncHealthContracts.cs:26-27`), only logged. So the dismissal of log queries (proposal:168-169) is wrong for that question.
- **proposal:133-135:** least privilege holds for the caller only. The queries still run on the API's connection, which is the server admin (`deploy-runbook.md:454-456`).
- **proposal:145-147:** "one enum value" understates the work. It also touches the `Known` and `All` lists (`AdminTokenPermissions.cs:34-43`), the error text (`AdminTokenEndpoints.cs:144-145`), the web Tokens page with English and Korean strings, `docs/admin-api.md` and the inventory tests.

Confirmed correct:
- token format, digest, 30-day life, revocation and header;
- per-route permissions, and bit 8 is free;
- the PostgreSQL test variable, which CI sets (`.github/workflows/ci.yml:312`);
- the migration and `ParseTime`;
- there is no `SyncChange."ChangedAt"`;
- the 3:49 PM CST Dec 20 deploy fits the session times.

## Token machinery

- **Widening:** not possible through the API. Permissions are set only at creation (`AdminAgentTokens.cs:58-68`), which needs an admin plus password (`AdminTokenEndpoints.cs:79-82`).
- **Revocation and expiry:** read from the database on every request, with no cache (`AdminAgentTokens.cs:88-100`). The creator is re-checked each time (`AdminAccessEvaluator.cs:96,127-137`), so a password change kills every token.
- **Header:** it makes the request token-only (`AdminAuthorization.cs:49-51`) and bypasses nothing. The password-again filter opens only for `LearnerContent`.
- **New exposure:** this is a 30-day bearer secret usable from any address on a public endpoint. Database access today needs Entra sign-in plus a firewall rule.

## Nice-to-have

- Always use exact counts; the data is tiny, and `reltuples` cannot be compared with a backup.
- `SyncAppliedChange` has no index on `AppliedAt` or `OwnerId` and is never pruned, so those queries scan the whole table. An index is a schema change needing approval.
- Escape `_` in the `LIKE` patterns for leftovers.
- Use a `REPEATABLE READ` snapshot so counts in one report agree.
- Have the script append each result to a dated local file, which fixes "not recorded".
- Add a deny rule for reading the token item directly.

## Recommendation

It is worth building for one operator, in a smaller form. Changes, in order:
1. Add the missing decisions (B2).
2. Use a read-only data source instead of a per-request `SET` (S1).
3. Filter strings in every response (B1).
4. Build step 1 as `schema` with inventory plus `tables` with snapshot and diff, by extending the sync-health routes and `admin-api.sh`.
5. Rate-limit after admission (S2).
6. Define the gate's revision and 404 behaviour before Option 3 (S4).
7. Defer `values`; drop `leftovers` in favour of the inventory.
8. Correct the claims above.

Verified: read-only review of the proposal and the cited code, scripts and docs in the worktree; nothing was built, run, or sent to any service.
