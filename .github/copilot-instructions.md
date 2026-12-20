# Copilot Coding Agent — Squad Instructions

## Active native replacement instructions

For work under `src/SentenceStudio.Native*/` and the replacement app, read
`AGENTS.md` at the repo root first ("Native UI"). The MAUI/MauiReactor/DevFlow guidance
below governs the **MAUI heads**, which still ship, not the new native heads.
Captain's 2026-10-03 directive is: "All SwiftUI for iOS is our goal. If
anywhere we absolutely must use UIKit, raise that with me first for approval.
The same goes for Jetpack Compose on Android. Revise the plan and whatever
instructions you have noted so we don't make this mistake in the future for
this project. Then go do the refactoring."

iOS feature content, forms, lists, selectors, dialogs, and navigation must
actually render in SwiftUI (`NavigationStack`/`NavigationLink`/path for
navigation); Android actual UI/navigation must render in Jetpack Compose.
An app-authored `SwiftView`-to-UIKit renderer, `UINavigationController`, or
Android widget/AppCompat UI is not a fallback. Before **any** actual app-authored
UIKit/Android-widget use, including host/bootstrap/service/picker cases, bring
Captain the minimal necessity, alternatives, citations, and data impact and
obtain explicit approval for that exact use. Apple's internal SwiftUI
implementation is not an app-authored violation. Preserve the 177 required
source states/56 open findings, approved native navigation *behavior*,
proven services, data safety and historical evidence; no runtime parity is
conferred by this architecture correction. The older generic-hosting
"preferred UI" note is superseded, not rewritten.

You are working on a project that uses **Squad**, an AI team framework. When picking up issues autonomously, follow these guidelines.

## Required Reading: AGENTS.md

**Before any code work**, read `AGENTS.md` at the repo root. It is the authoritative source for this project's conventions. Copilot may load it for you; read it either way. It covers (non-exhaustive):

- **Product direction and scope**: native heads replace the MAUI apps (SwiftUI on iOS and macOS, Jetpack Compose on Android); the MAUI apps still ship and the Blazor WebApp stays. Product behavior comes first: tooling friction preempts it only when it blocks the current work or has happened twice.
- **Data preservation rules**: NEVER uninstall apps, drop databases, or wipe SecureStorage without explicit per-turn confirmation.
- **Build & run commands**: name the real project and target framework. Server and shared code is `net11.0`, the MAUI heads target `net11.0-*`, and the WebApp and native heads follow their project files. Native iOS builds and runs through `scripts/ios-build.sh` and `scripts/ios-sim.sh`; the WebApp runs through Aspire. When a MAUI desktop head is needed it is `net11.0-macos`, not Mac Catalyst (see "Preferred MAUI dev head" below). (Note: `dotnet build -t:Run` is obsolete as of .NET 11 Preview 4 — use `dotnet run`.)
- **Device data and NativeAOT**: the native and MAUI apps use no EF Core. Their data is plain SQL in `src/SentenceStudio.DeviceData` (schema in `Schema/NNN_*.sql`, applied by `PRAGMA user_version`), synced through sync v2 (`docs/sync-contract.md`); the native heads build with `-p:NativeDataLayer=Device` and publish with NativeAOT. No reflection on device paths, nothing EF reachable from a device registration, and trimming and NativeAOT warnings fixed, never suppressed. A new sync table or change kind updates `DeviceSyncTables.cs`, the contract and a step in `tests/SentenceStudio.Sync.Simulation.Tests`.
- **EF Core migrations** (server and web; SQLite copies while any SQLite EF path remains, until CoreSync retires): dual-provider (PostgreSQL + SQLite); server-only sync tables are PostgreSQL only. `dotnet ef migrations add` scaffolds only the PostgreSQL copy; the SQLite copy under `Migrations/Sqlite/` is hand-written and **MUST carry `[DbContext]` + `[Migration("<id>")]`** or it is silently skipped on mobile (shipped to devices twice). Never use raw SQL ALTER TABLE. Run `scripts/validate-migration-attributes.sh` (also CI-enforced) + `scripts/validate-mobile-migrations.sh` before shipping. See `.squad/skills/ef-dual-provider-migrations/SKILL.md`.
- **Validation gate**: every UI/behavior change must be validated by running the app end-to-end (the `e2e-testing` skill): native heads through Ailoha, the WebApp through Aspire with Playwright, the old MAUI heads for reference capture only (`maui-devflow-debug`) — "it builds" is not sufficient.
- **No emoji in UI / code output / logs** — use Bootstrap icons or plain text. This one is a CI check on source (`scripts/validate-code-rules.py`), listed with the other gates in `docs/quality-gates.md`, where AGENTS.md sends you for what a build or CI enforces.

If anything below conflicts with AGENTS.md, **AGENTS.md wins**.

## Preferred MAUI dev head: macOS (AppKit), NOT Mac Catalyst

**Captain has corrected this default 5+ times across distinct sessions** — most recently: *"don't use net11.0-maccatalyst, use net11.0-macos instead. I keep telling you that. Remember it."* Whenever a MAUI desktop head is needed (the MAUI apps still ship; AGENTS.md has a session run them for reference capture only), default to the macOS (AppKit) head unless Captain has explicitly asked for Mac Catalyst.

- **Default MAUI desktop head**: `dotnet run -f net11.0-macos --project src/SentenceStudio.MacOS/SentenceStudio.MacOS.csproj`
- **Use Mac Catalyst only when**: the bug is iOS-shaped (touch gestures, SafeAreaEdges, Catalyst-specific entitlements) AND Captain has explicitly named that surface.

If you find yourself about to run `-f net11.0-maccatalyst` "to verify the fix" without Captain having named that surface — stop and use `-f net11.0-macos` instead.

## Squad Model Policy

All Squad coordinator and agent dispatches must use GPT models exclusively.

- Default to `gpt-6-sol` with `max` reasoning effort and `long_context`.
- Never select or fall back to Anthropic/Claude, Gemini, or any other non-GPT model.
- If `gpt-6-sol` is unavailable, use another GPT only if it supports and verifies `max` reasoning effort and `long_context`; otherwise stop. No lower tier is an acceptable fallback.
- Do not omit the model parameter as a fallback because the platform default may select a non-GPT provider.
- If no GPT model is available, stop and report the model availability failure rather than dispatching with another provider.

## Coordinator Canary Check

**Scope: this check applies ONLY to the top-level Squad Coordinator.** Spawned sub-agents skip it. Establish coordinator identity from the selected agent/session, **not** from the presence of a canary. A known Squad coordinator checks `agent_instructions` on EVERY session start, before doing any work.

Require the HEAD marker near the start and the distinct EOF marker as the final line of the coordinator payload. If either is missing or misplaced, the known coordinator MUST fail closed. A missing HEAD is not evidence that the agent is non-Squad; a wholly absent payload cannot be classified by canary text alone and requires a host-level identity check. Do not treat an earlier mention of the EOF marker as proof that the payload is complete.

**When either canary is missing for a known Squad coordinator, you MUST:**
1. **STOP** — do not proceed with standard Squad behavior.
2. **WARN the user** with this exact message:
   ```
   ⚠️ Squad coordinator (squad.agent.md) appears to be missing or truncated. A required canary token was not found. Do NOT proceed with standard Squad behavior — Squad's safety rails are incomplete. Please restart your session.
   ```
3. Do not continue with normal Squad routing, spawning, PR, or branch-protection behavior after emitting the warning.

GitHub issue assignment to @copilot is blocked for Squad: the issue interface does not enforce `max` reasoning effort and `long_context` alongside the GPT model. Do not assign manually, via a label, or via an automation token until an interface can set and verify all three settings.

## Team Context

Before starting work on any issue:

1. Read `.squad/team.md` for the team roster, member roles, and your capability profile.
2. Read `.squad/routing.md` for work routing rules.
3. If the issue has a `squad:{member}` label, read that member's charter at `.squad/agents/{member}/charter.md` to understand their domain expertise and coding style — work in their voice.

## Test accounts

Canonical Squad test credentials live at **`.squad/test-accounts.md`**. **Read it before inventing accounts for E2E verification; do not duplicate credentials in instructions or logs.**

- If the canonical account doesn't exist on the target environment (fresh sim, fresh local DB, fresh Azure deployment), register it via the app's standard Register flow — do NOT create a new test-only account out of band, and do NOT use Captain's real credentials for automated flows.
- Applies to webapp E2E (Playwright), Mac Catalyst, macOS, iOS Sim, and any other surface that needs auth.

## Capability Self-Check

Before starting work, check your capability profile in `.squad/team.md` under the **Coding Agent → Capabilities** section.

- **🟢 Good fit** — proceed autonomously.
- **🟡 Needs review** — proceed, but note in the PR description that a squad member should review.
- **🔴 Not suitable** — do NOT start work. Instead, comment on the issue:
  ```
  🤖 This issue doesn't match my capability profile (reason: {why}). Suggesting reassignment to a squad member.
  ```

## Branch Naming

Use the squad branch convention:
```
squad/{issue-number}-{kebab-case-slug}
```
Example: `squad/42-fix-login-validation`

## PR Guidelines

**Interactive sessions: do NOT open PRs.** Captain is a solo developer who merges directly to `main`. When he says "merge to main" / "ship it" in a session he is driving, commit and merge straight into `main` — no PR, no `gh pr create`, no `create_pull_request` tool — then push. See AGENTS.md › "Git", which also asks for a branch, a code review with its findings fixed before the push, and a push only after Captain approves. `main` CI runs on `push`, so nothing is lost. Open a PR only if Captain explicitly asks.

**The guidance below applies ONLY to autonomous cloud Coding Agent work on an assigned GitHub issue**, where a PR is the async delivery + review channel:

When opening a PR:
- Reference the issue: `Closes #{issue-number}`
- If the issue had a `squad:{member}` label, mention the member: `Working as {member} ({role})`
- If this is a 🟡 needs-review task, add to the PR description: `⚠️ This task was flagged as "needs review" — please have a squad member review before merging.`
- Follow any project conventions in `.squad/decisions.md`

## Cite, don't invent — for PR bodies, issue bodies, and commit messages

Any factual claim that ends up in a PR description, GitHub issue body, commit message, changelog entry, or release note **must be verifiable from something you just read or ran**. This includes:

- **Version numbers** — SDK versions, package versions, TFMs. Read the `.csproj` `<TargetFramework>`, a `global.json` if one exists (none is committed), or run `dotnet --info`. Do NOT name a version because it "sounds right" or "is probably the current one".
- **File paths and line numbers** — open the file and confirm before citing in a PR body.
- **Behavior descriptions** — "this fixes X" claims must come from a test run, a logged repro, or a code-read; not a hunch.
- **CI / workflow names** — confirm `.github/workflows/{name}.yml` exists before referencing it.

If you cannot verify a claim, **omit it** or mark it explicitly: `_(unverified — Captain to confirm)_`. The Brot upstream-issue incident (June 2026) — Captain caught a fabricated SDK version with *"why did you note 11 preview 4 in the issue filed?"* — is the failure mode this rule prevents.

## Decisions

If you make a decision that affects other team members, submit your own proposal
with `squad_decide` or `squad_state_write` to:
```
.squad/decisions/inbox/copilot-{brief-slug}.md
```
The Coordinator decides whether to accept it; Scribe merges accepted entries
into the shared decisions file and deletes each inbox entry after verifying
the merge. On non-local state backends, never write mutable state directly.

## Clarify the surface before investigating

This solution spans the native iOS (SwiftUI) and Android (Compose) heads, the MAUI heads (Mac Catalyst, iOS, Android, Mac AppKit), the Blazor WebApp, and the ASP.NET Core API. Same C# code, very different runtime context — per-device SQLite vs. shared Postgres, `MauiPreferencesService` vs. singleton `WebPreferencesService`, single-user device vs. multi-tenant server.

Before deep investigation of any reported bug, **confirm which surface the user actually hit** (Mac Catalyst Debug? iOS on Duotopia? Production WebApp? Aspire-local API?). Asking one clarifying question up front is cheaper than reproducing in the wrong environment for 30 turns. If the user already named the surface (e.g. "production"), do not start by reproducing locally on the device head — the failure modes don't overlap.

**Hard surface-lock rule (added after the Brot session, June 2026):** Once Captain names a surface — "production webapp", "iOS sim", "local Aspire", "Duotopia", "Mac AppKit" — that IS the surface. Do NOT silently switch to a different one because it's faster to instrument or because your tools work better there. Real failure patterns from that session:

- Captain said *"Again, local env not production"* — agent kept investigating local Aspire because prod log access was harder. **Wrong.** Use prod-targeted diagnostics (query prod Postgres via the connection string, read Azure Container Apps logs, etc.).
- Captain said *"I'm using the web app which is what I already told you"* — agent built Mac Catalyst to repro. **Wrong.** The webapp uses singleton `WebPreferencesService`; Mac Catalyst uses per-device `MauiPreferencesService` — multi-tenant bugs literally cannot manifest in the wrong head.
- Captain said *"the relinking of my account was in the local postgres environment, not azure production where I'm seeing Brot"* — agent had been chasing a local-only artifact. **Wrong.** Production data is its own thing; local "fixes" do not propagate.

If the user-named surface is genuinely unreachable (e.g., production logs you don't have access to), **say so and ask** — *"I can't reach production logs directly — can you paste the log line, share a screenshot, or confirm I can use {Y} as a proxy?"* Switching surfaces unilaterally without that ask is the bug pattern.

## Build parallelism foot-gun

Do not run `dotnet build` against multiple projects in this solution back-to-back in parallel shells. Projects share generated ref assemblies (e.g. `ServiceDefaults.dll`) and concurrent writes trigger `MSB3026` / `MSB3883` file-lock errors that look like real build failures but are pure contention.

How to build:
1. One project at a time, named with its target framework, as AGENTS.md asks: `dotnet build src/{Project}/{Project}.csproj -f {tfm}`. CI builds per project too; nothing builds the solution file (`src/SentenceStudio.sln`).
2. For several projects, sequence the builds in a single shell with `&&`, never in parallel.
3. If you must run parallel `dotnet` invocations, target unrelated solutions only.

## Multi-tenant data scoping rule (NON-NEGOTIABLE)

The WebApp and API are multi-tenant. Every repository method that filters by `UserProfileId` / `ActiveUserId` / equivalent **must** treat an empty user identifier as "no data", not as "give me everything".

**Pattern (established in `src/SentenceStudio.Shared/Data/LearningResourceRepository.cs` after the May 2026 cross-tenant leak hotfix):**

```csharp
public async Task<List<Foo>> GetFoosAsync(string? userId = null)
{
    userId ??= _userScope.ActiveUserId;
    if (string.IsNullOrEmpty(userId))
    {
        _logger.LogWarning("GetFoosAsync called with no active userId — returning empty");
        return new List<Foo>();
    }
    return await _db.Foos.Where(f => f.UserProfileId == userId).ToListAsync();
}
```

**Forbidden anti-pattern:**

```csharp
// NEVER do this — leaks cross-tenant data
var q = _db.Foos.AsQueryable();
if (!string.IsNullOrEmpty(userId)) q = q.Where(f => f.UserProfileId == userId);
return await q.ToListAsync();
```

Rules:
- Empty userId → log a warning + return empty/null/false/zero (matching the method's return type).
- Never throw — would 500 the Blazor circuit.
- Never fall through to an unfiltered query.
- Applies to read AND write paths: write methods with no active user should refuse, not create orphan rows.

This rule applies to every repository, every method, every PR. If you're touching a repository, audit it before declaring the task done.

## Pre-completion checklist — the `Verified:` line

The global Copilot instructions already require a `Verified:` line on every task-closing response. For SentenceStudio specifically, "verified" means one of these — pick the row matching the change type, and **say it explicitly in your closing message**:

| Change type | What the `Verified:` line must name |
|------------|--------------------------------------|
| Native UI/behavior change (SwiftUI, Compose) | `Verified: built + ran the current binary on {simulator or emulator; for macOS the separate Debug proof app}, reached {screen}, acted through Ailoha, captured the tree or a screenshot, behavior matches expectation.` |
| MAUI UI/behavior change | `Verified: built + ran on net11.0-macos, navigated to {page}, took screenshot, behavior matches expectation.` |
| Webapp change | `Verified: built webapp, ran via aspire, opened https://localhost:{port}/{path}, behavior matches expectation.` |
| API / data / repository change | `Verified: unit tests pass ({n}/{n}), and {specific repro of the code path against a real DB row}.` |
| Device schema (`DeviceData/Schema/*.sql`) | `Verified: Native.Tests pass on real SQLite (a fresh database and an upgraded one), Sync.Simulation.Tests pass, the device-layer app ran on a simulator and pulled the new table.` |
| EF Core migration | `Verified: scripts/validate-migration-attributes.sh passes, migration DISCOVERED + applied on real SQLite (native head __EFMigrationsHistory + new schema present, WAL accounted for), Up + Down clean on a DB backup.` |
| Doc-only / internal refactor | `Verified: not applicable — {one-line reason}.` |

A closing message that ends with *"want me to deploy?"*, *"ready for review?"*, *"let me know if you want me to smoke-test it next"* — **without a `Verified:` line above it — is malformed by definition.** The verification must run BEFORE the closing message, not be offered as an optional next step.

Captain has caught this skipped-gate pattern at least 3 times across sessions (*"did you actually run e2e tests?"*, *"I cannot believe you did since the first thing you have to do is navigate..."*, *"Did you verify it with any e2e testing? devflow etc?"*). The gate exists to prevent exactly that. If you genuinely cannot verify (no simulator handy, no prod access), say so explicitly and ask Captain to verify — but do NOT skip the `Verified:` line.
