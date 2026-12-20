# Quality gates

Deterministic checks that stop a build or CI run, so a rule does not depend on an agent reading
AGENTS.md. The principle (Captain, 2026-12-03): **when an agent is corrected, the correction
becomes a check here where it can, and a sentence in AGENTS.md only where it needs judgment.**

## The gates

| Gate | Where it runs | What it stops |
|---|---|---|
| Banned APIs (`RS0030`, `BannedSymbols.txt`) | every build | `Debug.Write*`, `Debug.Print`, `Trace.Write*`: log through `ILogger<T>` |
| `CA2254` | every build | a log message that is not a constant template (interpolated or built) |
| `AsyncFixer03` | every build | `async void` outside an event handler: make it `async Task`; a synchronous callback that starts it calls `RunAsync().Observe(ex => logger.LogError(...))` (`TaskFaults`), never a bare `_ =`, so a fault is logged when it happens |
| `scripts/validate-code-rules.py` | CI job `code-rules` | an empty catch of every exception (`catch { }`, `catch (Exception) { }`, comments only); emoji in source; `async void` in a Razor file that is not subscribed to an event there (the analyzer does not see Razor); a date or a dated attribution in a comment (the commit and pull request carry the history) |
| Native banned types (`BannedSymbols.Native*.txt`) | builds of `SentenceStudio.Native*` | the MAUI UI stack in native code; UIKit views and controllers in the iOS head; Android widgets and AppCompat in the Android head (the Captain's approval gate) |
| `scripts/validate-code-rules.py` (C#) | CI job `code-rules` | raw `CREATE`/`ALTER`/`DROP TABLE` outside a migration; ignoring `PendingModelChangesWarning`; a singleton `DbContext`; a committed `global.json` |
| `ResourceKoreanParityTests` | CI unit tests | an English string without its Korean one, or the reverse |
| `.claude/settings.json` | every Claude session in the repo | denied: force-push, amend, `reset --hard`, rebase, bare `git stash`; asked first: `az`, `azd`, the production deploy and database scripts, a phone install with `--yes` |
| `scripts/checkout-currency-hint.sh` | when a Claude session starts, resumes, is cleared or is forked, and for the session alone after a compaction (`SessionStart` in `.claude/settings.json`), in a checkout that has this script | nothing: it warns the Captain and the session when the checkout's rule files (AGENTS.md, CLAUDE.md, `.claude/`, `.mcp.json`, `.squad/skills/`) are behind `origin/main`, or when no fetch of `origin/main` is recorded for a day or more. The script moves nothing; what a session then does is in AGENTS.md (Git). Not reached: a checkout from before the script, until it is updated once; a session started in a folder inside the checkout, or a Copilot session, which do not run the hook; documents and scripts, which are as old as the checkout too. A fetch of one other branch, or one that failed, erases git's record of an earlier fetch of main, so the fetch line can show soon after one |
| `scripts/validate-pr-evidence.py` | the feedback check's automatic merge | a pull request that changes what a learner sees (Razor, native screens and presenters, styles, `AppResources`) without a "## Evidence" section holding a screenshot from the `evidence` branch (`scripts/pr-evidence.sh`) or `Evidence: none - <reason>` |
| `scripts/feature-map.py --check` | CI job `code-rules` | a page, destination, activity or automation ID added without regenerating `docs/feature-map.md` |
| `scripts/warning-ratchet.py` | CI build matrix | a build with more compiler warnings, per project and code, than `scripts/warning-baseline.json` |
| `scripts/validate-migration-attributes.sh` | CI job `migration-guard` | a migration EF would not find |
| `tests/SentenceStudio.SqliteMigrations.Tests` | CI job `test-sqlite-migrations`, against the Android build of the shared project; `scripts/validate-mobile-migrations.sh` runs it for iOS and Android | a change to a device data class with no SQLite migration (`SqliteSnapshotParityTests`; the MAUI and native apps do not check this on the device); a SQLite migration file the mobile build does not find; an upgrade that loses rows or migration history |
| Property tests (`tests/SentenceStudio.UnitTests/Properties`, CsCheck) | CI unit tests | a sync merge that loses attempts or depends on their order, a fold that loses counts or dates, a review schedule outside its bounds, for any of hundreds of generated cases; a failure prints the seed that reproduces it (`CsCheck_Seed=<seed>`) |
| The fuzz pass after a release (`docs/admin-feedback-fuzz.md`) | the feedback check, after a `/release` that deployed | a broken screen in the released commit going unseen: a session uses every destination and activity in the feature map on its own stack and the runner files what it found, with screenshots |
| `scripts/validate-platform-neutral-dependencies.py` | CI job | a MAUI or Comet package reaching a platform-neutral project's actual restore or build |
| `tests/SentenceStudio.Sync.Simulation.Tests` | CI job `test-api`, on PostgreSQL (fails if it skips for lack of a database) | a sync change that leaves devices disagreeing with the server: seeded runs of several devices going offline and online, restarting and losing replies, then checking every device matches the server, each answer is stored once, calculated rows match their history, outboxes are empty and another learner's rows never arrive (`docs/nativeaot-phase2-plan.md`) |
| No-EF device registration tests (`DeviceActivityPresenterTests` in `tests/SentenceStudio.Native.Tests`) | CI native test matrix | a service registered for the device build (`-p:NativeDataLayer=Device`) that asks for an EF repository or `ApplicationDbContext`, at registration or at run time |
| `tests/SentenceStudio.ReflectionFreeJson.Tests` | CI job | JSON on device and shared paths that needs reflection, which NativeAOT cannot do |

Not a gate yet: the NativeAOT device build's trimming and NativeAOT warnings
(`docs/nativeaot-phase5.md`). No CI job builds it, so they are counted by hand on each phone
build: zero on Android, two on iOS from EF's `ApplicationDbContext` constructors in the shared
project, which go when EF moves out of it. Fix a new one; never suppress it.

The SQLite migration rows above apply to the EF device schema, which only the MAUI apps use
now. The native apps' schema is `src/SentenceStudio.DeviceData/Schema/*.sql`, held by
`tests/SentenceStudio.Native.Tests` and the simulation.

The analyzers come from `Directory.Packages.props` (`GlobalPackageReference`, every project) and
`Directory.Build.props`; their severities are in the root `.globalconfig`, which the SDK finds by
itself and which, unlike `.editorconfig` sections, also reaches the C# Razor generates. Never add
it to a project a second time: duplicated keys are unset, which turns the gates off (the warning
ratchet fails a build that reports `MultipleGlobalAnalyzerKeys`). `lib/` holds vendored
code with its own `Directory.Build.props` (HelpKit); the gates do not reach it.

AsyncFixer's other rules stay warnings (blocking calls in async code, fire-and-forget inside a
`using`), so the ratchet holds their count; AsyncFixer01 (an unneeded async/await) and Blazor's BL0012 (an unneeded `StateHasChanged`) are
suggestions.

## Baselines only go down

Two gates arrived with findings already in the code. They fail on new findings and list the old
ones:

- `scripts/code-rules-baseline.json`: the findings the code-rules met when they arrived were
  fixed, or marked in place where they are deliberate: telemetry sinks and subscriber isolation
  that must swallow, the drift-warning ignores (held instead by `ApplicationModelDriftTests` and
  `SqliteMigrationApplicationTests`), the legacy device schema repairs in `SyncService` and
  the MAUI builder (issue 703), and a comment naming a document whose file name holds a date
  (issue 711). It lists nothing now; every finding fails the check.
- `scripts/warning-baseline.json`: compiler warnings per CI build. After fixing warnings, record the
  lower counts with `scripts/warning-ratchet.py record <build> <build log>` (the CI build matrix's
  `project` name and the output of its `dotnet build`).

A baseline is never raised to let a change through. Fix the new finding.

## Deliberate exceptions

A deliberate exception is marked where it is, so it is visible in review:

- `code-rules: allow <rule> (reason)` on the line or the line above, or a block between
  `code-rules: allow <rule> begin (reason)` and `code-rules: allow <rule> end`.
- For an analyzer rule, a `#pragma warning disable <id> // reason` around the smallest span,
  restored right after.

Each one needs a reason a reviewer can check. "It was hard" is not one.

## Adding a gate

1. A banned API: add its documentation ID and the message saying what to use instead to
   `BannedSymbols.txt`.
2. An analyzer rule: set its severity to `error` in `.globalconfig` and fix what it finds (or
   baseline it, as above).
3. A pattern no analyzer covers: add a rule to `scripts/validate-code-rules.py`, with a test in
   `scripts/tests/test_validate_code_rules.py`.
4. A rule about structure (which project may use what): an architecture test in the test project
   for that layer.

Then take the matching sentence out of AGENTS.md, or shorten it to a pointer here.

## Evidence on UI pull requests

Review looks at what a change does on screen, not only at its diff. A pull request that changes
UI carries screenshots under "## Evidence": take them on a session stack and a simulator (or
Playwright for the web app) with test accounts, then `scripts/pr-evidence.sh add <issue> <file>...`
puts them on the `evidence` branch (no shared history with main) and prints the Markdown. The
repository is public and nothing pushed to it can be taken back, so never a screenshot of the
Captain's phone or of production. The automatic merge waits for the Captain when the section is
missing (`scripts/validate-pr-evidence.py <pr>` says why).

`docs/feature-map.md` names every page, destination, activity and automation ID, generated from the
code, so a request, a session and Ailoha use the same names.
