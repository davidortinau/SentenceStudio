# SentenceStudio Engineering Guide

Call the user **Captain**.

This guide holds the rules that need judgment. What a build or CI enforces is in
`docs/quality-gates.md`; a rule that can be checked becomes a gate there, not a sentence here. The
background (decision history, quotes, the review checklist) is in `docs/engineering-guide-full.md`.
`docs/feature-map.md` names every page, destination, activity and automation ID.

## Product direction

- **Android:** .NET for Android + Jetpack Compose (`jonathanpeppers/Microsoft.AndroidX.Compose`).
  **iOS / macOS:** .NET + SwiftUI (`davidortinau/Microsoft.SwiftUI`, `~/work/Microsoft.SwiftUI`),
  feature views shared between them. **Web:** the Blazor WebApp stays.
- **The MAUI apps still ship.** API, sync, schema, shared-service and shared Razor UI changes keep
  the MAUI heads building, migrating device databases without losing rows, and syncing with the
  same owner checks. MAUI runs on the same device data layer and sync v2 as the native apps; an
  updated install leaves its old `sstudio.db3` unread and starts fresh from a full pull
  (`docs/maui-device-layer-plan.md`). MAUI gets features only through the shared Razor UI. `MauiCompatibility` and
  `MauiServiceDefaults` never become dependencies of the WebApp, API, Workers, shared libraries,
  tests or native heads.
- Windows and Linux native heads are out of scope until the Captain adds them.
- Parity covers every client (web, MAUI, native heads, the future Flutter port). Never write
  "both apps".

## Native UI

- iOS feature UI and navigation is authored and rendered in SwiftUI (`NavigationStack`); Android
  UI, including dialogs and pickers, in Compose. App-authored UIKit, or Android widget/AppCompat
  UI, needs the Captain's approval for that exact use first (show necessity, alternatives,
  sources, data impact); the types are banned, and an approved use is a `#pragma` naming the
  approval's issue. Non-UI platform services are fine. No custom renderer that turns
  declarations into UIKit. No MAUI UI stack in native code; non-UI `Microsoft.Maui.*` packages
  such as Essentials only after checking their dependency closure.
- **Bridge standing approval:** when an approved feature is blocked by the SwiftUI bridge, add the
  view or modifier to the local bridge and publish a new local package version without asking:
  keep defaults for existing callers, read the framework source and prior art (Comet in
  `~/work/maui-labs`, read-only), add tests, keep the build, review and running-app checks. Not
  covered: new dependencies, architecture changes, upstream publishing, UIKit.
- Native code lives under `src/SentenceStudio.Native/`; shared native projects hold state,
  workflows, destinations, validation, text keys and service interfaces, no platform UI types.
  Reuse the domain, sync, grading, progress, localization and AI logic; never copy business rules
  per platform.
- The iOS head's folders, where a new file goes and how things are named:
  `docs/ios-ui-structure.md`.
- Ailoha only in Debug app heads. Compose: Material 3, stable test tags, Debug and Release/R8
  verified. iPhone and iPad layouts adapt; macOS behaves like a desktop app.
- Every control has a role, an accessible name, state and a stable automation ID. Not color alone.
  Lists virtualize. Safe areas handled once.

## Scope

- Build the smallest real user journey first, with real logic and storage, and review it running
  on every target platform. Expand shared foundations only for a demonstrated blocker. Reuse the
  proven API, auth, plan generation and sync paths; change the API only for an observed
  failure.
- A created screen keeps its full source UI and behavior until the Captain approves a change. Do
  not redesign unrequested behavior.
- Before infrastructure or tooling work, name the failing acceptance step it unblocks, or defer
  it. If more than half the work since the last checkpoint is tooling, return to product
  behavior. Progress reports start with the user-visible change.
- Tooling friction preempts product work only if it blocks the current work or has happened
  twice; otherwise record it (error, repro, versions) and continue. After 30 minutes on a blocker
  without progress, report and switch to independent work.

## Working style

- **Corrections become checks** (`docs/quality-gates.md`). Never raise a baseline or suppress a
  gate to get a change through; fix the finding.
- **Comments** say briefly why non-obvious code is as it is; the commit and pull request carry the
  history. Never a comment that argues a workaround is fine: fix the cause, or file an issue and
  name it.
- One piece of work per session; hand off through a short note under `docs/` or memory. Check
  prior sessions and docs before asking the Captain to repeat context.
- **Read before writing against a library or provider:** read its source or docs and check its
  constraints the first time; test through the real adapter or serializer, not only a fake.
- **Review before device testing:** code review on the diff, fix its findings, then test once.
- Use the scripts below rather than rebuilding their commands. Work directly; fan out to
  subagents only for large, independent work with separate file ownership.
- Add regression tests when a bug recurs. Reuse existing helpers before adding abstractions. For a
  guess with a feedback loop over five seconds, read first; after three failed evidence-based
  attempts, stop and reassess.
- Times shown to the Captain are his local time (St. Louis, `America/Chicago`), as in
  "7:41 PM CST", never UTC.
- Product decisions go through Squad state, not edits to `.squad/decisions.md`. Documentation
  goes under `docs/`, citing real paths, versions and observed results. WebApp/MAUI-affecting
  fixes from native work go in `docs/native-port-backports.md`; review cleanup findings in
  `docs/native-review-backlog.md`.

## Scripts

- `scripts/ios-build.sh sim|device`: builds the native iOS app and checks the .app (bundle, API
  URL, fresh assemblies or NativeAOT executable, shim, no Ailoha in Release, profile).
- `scripts/ios-sim.sh [UDID]`: build, install, launch and confirm on a simulator.
- `scripts/ios-phone.sh Duotopia [--yes]`: Release build against production, installed over the
  existing app; `--yes` only after the Captain approves that install. Duotopia's app is the
  NativeAOT device build: `scripts/ios-build.sh device -- -p:NativeAot=true -p:_IsPublishing=true`,
  then `scripts/ios-phone.sh Duotopia --yes --no-build`.
- `scripts/admin-api.sh diagnostics app|schema|tables|token|snapshot|diff`: the first way to check
  production (migrations, schema, row counts, the answering build; `docs/admin-api.md`). Claude
  sessions may run it without asking; the feedback check's sessions may not.
- `scripts/prod-db-access.sh status|open|close|backup` and `scripts/prod-deploy.sh
  check|deploy|after`: backups, restores and writes the Captain approves, and the deploy
  (`docs/deploy-runbook.md` is authoritative).
- `scripts/session-stack.sh`, `scripts/session-sim.sh`, `scripts/session-android.sh`,
  `scripts/pr-evidence.sh`: an isolated stack, a simulator, an emulator or a dev phone on it,
  and screenshots for a pull request.

## Git

- Work on a branch. Code review before every push, its findings fixed. Push only after the
  Captain approves. "Merge to main" or "ship it" means merge directly to `main`, no PR unless
  asked; autonomous issue work delivers through a PR.
- Start work from current `origin/main`, and when your branch merges move its checkout off it:
  `git fetch origin`, then `git switch --no-overwrite-ignore` with `--detach origin/main` or
  `-c <branch> origin/main` (the option stops git replacing an ignored local file that main now
  tracks). When the session-start warning (`scripts/checkout-currency-hint.sh`) says a
  checkout's rule files are behind, tell the Captain and follow the rules as they are on
  `origin/main`; move or merge that checkout only when he asks.
- Never rewrite history, force-push, amend, discard uncommitted changes, or use a bare
  `git stash` (denied in `.claude/settings.json`).

## Build, run and verify

- Check the SDK once per session (`dotnet --list-sdks`, `dotnet workload list`, and `global.json`
  if one exists; `.squad/skills/dotnet-sdk-detection/SKILL.md` if anything is unexpected). A local
  `global.json` is developer-specific; never replace it.
- Server and shared code is `net11.0`; WebApp and native follow their project files. Minimums:
  Android API 36, iOS 26, macOS 26. Name the real project and target framework in builds; no
  concurrent builds that share outputs.
- Native heads: simulator before a device, verify app ID, process, binary and visible state, act
  through stable IDs and confirm the state changed. WebApp: through Aspire with isolated database
  and storage, driven with Playwright (in the Copilot App, its Canvas browser first). Old MAUI
  heads: reference capture only (`maui-devflow-debug`).
- **Containers:** the local runtime is Podman (`ASPIRE_CONTAINER_RUNTIME=podman`; start the machine
  with `podman machine start` before `aspire run`). Scripts pick their CLI from that variable
  (`CONTAINER_CLI` overrides); write `podman`, not `docker`, in new commands and docs. CI and the
  admin-feedback sessions keep their own Docker.
- **Devices** (Duotopia, the Captain's Mac) are production: never uninstall, clear, reset or
  replace their apps without his permission in that turn. The macOS proof uses a separate Debug
  bundle ID and sandbox. The Android phones at Lilliput (Pixel 8, Pixel 5, S24) are dev phones;
  the Pixel 5 also carries production testing, so the same holds for the production app on it.
  Fix sessions reach them only through `scripts/session-android.sh` (a relay; Captain,
  2026-12-13), with an app ID of their own.
- **A build is not verification.** UI changes: run the current binary, reach the feature, act
  through Ailoha, capture the tree or a screenshot, check logs and persistence, and cover the
  applicable error, cancel, offline, restart, theme, text-scale, locale and accessibility states.
  Shared or data changes: focused tests, the real path on isolated SQLite or PostgreSQL, owner
  scoping and restart.
- Every closing response ends with a `Verified:` line naming the checks that ran, or what was
  blocked.

## Data, owners and migrations

- **Never delete or lose user data.** Before anything that can reset, overwrite or destroy data
  (uninstall, data clearing, database reset or destructive migration, keychain or preferences
  cleanup, deleting files outside task scratch, history rewriting, cloud deletion): make and
  verify a backup, name the step and the data at risk, ask the Captain in that turn, and prefer a
  non-destructive option. Cloud sync is not a backup: preserve unsynced rows (the device outbox
  and sync state), preferences, media, keychain entries, migration history and WAL/SHM files.
- **Azure:** no commands or deploys without the Captain's go (Claude asks before `az`, `azd` and
  the production scripts; `admin-api.sh diagnostics` is the standing exception for reading).
  Production database queries are read-only unless he approves a write.
  Schema changes need his approval.
- **Owner scoping:** every read, write, sync, export, media, preference, history, Sam and
  background operation resolves the owner from the trusted user scope, and passes the active
  user ID. An absent owner means no data and no write, logged; never an unfiltered query, never a
  guessed owner. Prove two-user isolation with real database tests.
- **Migrations:** EF Core runs only on the server (`src/SentenceStudio.Data.Ef`), so its
  migrations are PostgreSQL only (`src/SentenceStudio.Data.Ef/Migrations`,
  `.squad/skills/ef-dual-provider-migrations/SKILL.md`, `scripts/validate-migration-attributes.sh`),
  proven in `__EFMigrationsHistory` on scratch PostgreSQL; the SQLite EF migrations, their tests,
  `validate-mobile-migrations.sh` and the CI job `test-sqlite-migrations` were removed
  (`docs/nativeaot-phase6.md`). A table devices also store adds a
  device schema file and the sync contract (below). Never reset a database or backfill ownership
  by guessing; never validate against the Captain's live database. Sync stays owner-scoped; API
  startup migrations, backfills and seeding stay fenced by the same lock-owning PostgreSQL
  session.

## Device data, sync and NativeAOT

- **No EF Core and no CoreSync on any client.** The native and MAUI apps keep their data as plain
  SQL on `Microsoft.Data.Sqlite` (`src/SentenceStudio.DeviceData`; the stores the shared pages use
  are in `src/SentenceStudio.DeviceStores`, the native-only ones under
  `src/SentenceStudio.Native/Device`). `scripts/validate-platform-neutral-dependencies.py` refuses
  EF Core in a client project and CoreSync in any project; `scripts/ios-build.sh` refuses an app
  that holds either. Phone builds are NativeAOT (`-p:NativeAot=true -p:_IsPublishing=true`); Duotopia runs
  one since 2026-12-19. `docs/nativeaot-data-plan-2026-12.md` and `docs/nativeaot-phase*.md`
  hold the plan and what each phase proved.
- **Sync v2, the server decides.** Every device syncs through `/api/sync/v2/push` and `/pull`
  (`docs/sync-contract.md`); every table is history, editable or calculated. A new table, write
  rule or change kind updates `src/SentenceStudio.Api/Sync/V2/DeviceSyncTables.cs`, the contract
  and a step in `tests/SentenceStudio.Sync.Simulation.Tests`. Repairs and smart lists are
  computed on the server, never on a device.
- **Device schema** goes in a new `src/SentenceStudio.DeviceData/Schema/NNN_*.sql` (applied by
  `PRAGMA user_version`), never an edit to a shipped one; a table it adds is pulled again from
  the start for that table only, keeping the device's unsent changes.
- **NativeAOT-safe device code:** no reflection on device paths (source-generated JSON,
  `PromptModel` for Scriban prompts), nothing registered for a device build that reaches EF, and
  trimming and NativeAOT warnings fixed, not suppressed. Read server values as they really come:
  PostgreSQL sends `-infinity` and `infinity` for some times.

## Product rules

- **Learning Value Gate:** changes to an activity's modes, prompts, responses, toggles, defaults,
  hints, audio, photos or empty states pass `.squad/skills/learning-value-gate/SKILL.md`. No state
  may be native-language prompt plus native-language response.
- **Localization:** existing resources; test English and Korean, including Korean input; user
  text out of platform code where it can be shared.
- **Microsoft.Extensions.AI:** `[Description]` on structured-output DTOs, let MEAI serialize, no
  hand-written JSON schemas in prompts, tests without live network calls.
- **Errors:** never catch and return success or empty data; surface user-actionable errors; a
  cleanup failure must not block an independent data operation.
- **Async:** follow `.squad/skills/single-flight-async/SKILL.md`; no fire-and-forget persistence.

## Publishing

`docs/deploy-runbook.md` is authoritative, through the scripts above. Prove native Release builds
on a simulator first and get the Captain's approval before any production-identity install.
