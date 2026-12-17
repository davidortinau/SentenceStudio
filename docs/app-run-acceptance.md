# What a fix must show running

One list, read by the fix sessions (`docs/admin-feedback-fix.md`), checked by the runner
(`scripts/admin-feedback-runs.py`) and held by the reviewer (`.github/workflows/pr-review.md`).
When the three disagree, this file is the one to change.

Why it exists (Captain, 2026-12-15): of 77 first reviews that said "Fix first" between
2026-11-28 and 2026-12-15, 34 asked for nothing but a run of the app the session had skipped or
done in part (iOS run when Android changed too, Korean never set, a settings screen shown
instead of the feature), and the share merged on the first review fell to 8% after
2026-12-08. A session and its reviewer that read the same list stop disagreeing about done.

## Which clients

The runner reads the pull request's diff against `main`:

| Changed | Run on |
|---|---|
| `src/SentenceStudio.Native.iOS/**` | iOS simulator |
| `src/SentenceStudio.Native.Android/**` | Android emulator (or the Pixel 8) |
| `src/SentenceStudio.Native/**` (shared native state, presenters, text) | iOS and Android |
| `src/SentenceStudio.UI/**`, `src/SentenceStudio.WebApp/**` | the web app in a browser |
| only `AppResources*.resx` | iOS, Android and web |
| `tests/`, `docs/`, `scripts/`, Markdown | nothing |

Anything else under `src/` (the API, workers, shared services) needs no run by itself: no
screen changed. A session that judges a listed client needs no run (the change there is a
rename, or no screen reaches it) records that with `scripts/session-runs.sh skip <client>
"<reason>"`; the runner accepts the skip and the reviewer judges the reason.

## What a run shows

- **The case the issue describes**, reached the way a learner reaches it, and what the learner
  now sees. Not the screen before it, not a settings switch without the screen it changes.
- **Each case the change adds or alters on screen**: a new branch, an error, an empty state.
  One screenshot each where it shows something.
- A before screenshot only when the difference is not plain from the after.

## Korean

A Korean run (the app's display language set to Korean: `scripts/session-sim.sh locale ko`,
`scripts/session-android.sh emulator locale ko`, the profile setting on the web) is required
on each client that needs a run when:

- the change adds or changes text in `AppResources*.resx`, or
- the issue is about Korean text, Korean input or layout that depends on text length.

Otherwise English is enough, and a reviewer does not ask for Korean.

## Sizes, themes and devices

Only when the issue is about them: a layout fault at iPad width, a large text size, a theme.
A case reported run is not asked for again at another size, language or device.

## Data

`e2e@test.local` on the session stack. `scripts/session-stack.sh seed` gives a skill, ten
Korean words and quiz history; the named sets in `docs/admin-feedback-fix.md` ("Running the
app") give several study languages or a large word list. A case that needs data no set has is
made through the app or the API during the run.

## The proof test

The runner reports a session's named test as verified, partly or not shown
(`docs/admin-feedback-fix.md`, "The proof"). For the reviewer:

- **verified**: the fix has its test.
- **partly** (the test calls members the fix adds, so it cannot build against `main`): it
  counts as the fix's test when it asserts what the learner gets and the app run shows the
  case. It is not a `Must fix`; a test that could have been written against `main` is at
  most a `Should fix`.
- **not shown** (passes without the fix): no test fails without the fix. That is a
  `Must fix`.

## The session's own review

Before it pushes, a session runs `scripts/session-review.sh`, a review by the same rubric on
its own diff, and fixes what it finds. The runner checks that the review and every required
run were made on the pull request's head (`src/` exactly as pushed), and sends the session
back once when one is missing. What it found is said on the pull request as a `RUNS:` line.

## What no session can show

What Sam actually says (the stack's AI is a stand-in), voice, a phone other than the Pixel 8
for the native Android app, production data. Never a `Must fix`: a check for the Captain.
