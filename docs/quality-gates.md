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
| `scripts/validate-code-rules.py` | CI job `code-rules` | an empty catch of every exception (`catch { }`, `catch (Exception) { }`, comments only); emoji in source; `async void` in a Razor file that is not subscribed to an event there (the analyzer does not see Razor) |
| `scripts/warning-ratchet.py` | CI build matrix | a build with more compiler warnings, per project and code, than `scripts/warning-baseline.json` |
| `scripts/validate-migration-attributes.sh` | CI job `migration-guard` | a migration EF would not find |
| `scripts/validate-platform-neutral-dependencies.py` | CI job | a MAUI or Comet package reaching a platform-neutral project's actual restore or build |

The analyzers come from `Directory.Packages.props` (`GlobalPackageReference`, every project) and
`Directory.Build.props`; their severities are in the root `.editorconfig`. `lib/` holds vendored
code with its own `Directory.Build.props` (HelpKit); the gates do not reach it.

AsyncFixer's other rules stay warnings (blocking calls in async code, fire-and-forget inside a
`using`), so the ratchet holds their count; AsyncFixer01 (an unneeded async/await) is a suggestion.

## Baselines only go down

Two gates arrived with findings already in the code. They fail on new findings and list the old
ones:

- `scripts/code-rules-baseline.json`: the empty catch-alls known on 2026-12-03 (41 in 33 files).
  Clear one (catch the specific exception, or log it), then run
  `scripts/validate-code-rules.py --update-baseline`.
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
2. An analyzer rule: set its severity to `error` in `.editorconfig` and fix what it finds (or
   baseline it, as above).
3. A pattern no analyzer covers: add a rule to `scripts/validate-code-rules.py`, with a test in
   `scripts/tests/test_validate_code_rules.py`.
4. A rule about structure (which project may use what): an architecture test in the test project
   for that layer.

Then take the matching sentence out of AGENTS.md, or shorten it to a pointer here.
