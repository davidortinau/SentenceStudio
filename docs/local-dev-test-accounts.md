# Local-dev test accounts

SentenceStudio seeds stable development-only accounts so Captain and agents do not keep creating one-off accounts like `flutter-e2e-{guid}@test.local` while testing local AppHost builds. These accounts are fixtures for local development only.

| Purpose | Email | Password | Display name |
|---|---|---|---|
| Captain's daily-driver | `captain@test.local` | `Captain1!` | Captain |
| iOS auto-login | `testsailor@test.local` | `TestPass123!` | Test Sailor |
| E2E / scripts | `e2e@test.local` | `E2E1234!` | E2E Tester |

All three accounts are seeded with `EmailConfirmed=true` and a linked `UserProfile` using `NativeLanguage=English`, `TargetLanguage=Korean`, and `TargetCEFRLevel=A1`.

## Source of truth

The fixture list lives in `src/SentenceStudio.Api/Auth/DevTestAccountSeeder.cs`. The seeder runs only for the API in Development and is idempotent on AppHost startup.

## Adding a new fixture

Update these files together:

1. `src/SentenceStudio.Api/Auth/DevTestAccountSeeder.cs`
2. `docs/local-dev-test-accounts.md`
3. `.github/copilot-instructions.md`

Keep fixture emails clearly local, such as `name@test.local`. Do not add real-looking production emails or production-like passwords.

## Rotation policy

These passwords are not secrets; they are development-only fixtures. Never reuse them for production, demos backed by production data, or any external service. If a fixture password needs to change, update the seeder, this doc, and Copilot instructions in the same commit.

## Sample data and the stand-in AI on a session stack

`scripts/session-stack.sh up` starts an isolated stack with no Azure sign-in, so its AI is a
stand-in, and `e2e@test.local` starts empty. After `up`:

```sh
scripts/session-stack.sh seed
```

gives `e2e@test.local` one skill ("Ordering at a café"), one vocabulary-list resource ("At the
café", a four-line dialogue and ten Korean words with English), and six quiz answers on the first
six words (two wrong), so Today's Plan, the vocabulary and progress screens, and quizzes have
content. `seed languages` adds a Spanish skill and resource of ten words and puts Spanish among
the profile's study languages (the Study language toggle, target-language scoping); `seed many`
adds 30 Korean lists of 100 words, ten answered in each (3,000 words, for screens that work per
word); `seed reading` adds three texts for the Reading activity, one of each shape a transcript
takes ("A camera under the chair": scenes with speakers; "Starting again": paragraphs, a line
break inside a sentence and a quoted line; "A walk by the river": ten sentences with no breaks).
It goes through `POST /api/v1/dev/sample-data?set=basic|languages|many|reading`
(`src/SentenceStudio.Api/Dev/DevSampleDataEndpoints.cs`), which writes through the repositories
as the signed-in learner. The route exists only in Development with `DevSampleData:Enabled`, serves
only the fixture accounts above, and adds nothing on a second run. The script refuses any API
address but the one `up` started for that worktree.

The stand-in AI (`AI:StandIn`, `src/SentenceStudio.Shared/Services/StandInChatClient.cs`) replaces
the chat clients of the API, web app and workers. Every plain answer is the fixed text "Stand-in
reply: …"; a structured answer is the requested type filled from its JSON schema (strings "Stand-in
reply", the first value of each enum, null where allowed, empty lists). So Sam answers and the
screens around an answer can be checked; the content means nothing. It never calls a tool, so Sam
proposes no writes. Voice (ElevenLabs) and realtime stay unavailable. The setting is off by default,
forwarded by the AppHost only in a local run, and a host that is not Development refuses to start
with it.

## Testing against an established database instead

Seeded fixtures start empty of real learning history. When you need a worktree to have vocabulary,
plans, and progress — for Today's Plan, progress, or Learning Coach work — clone an established
local database volume instead of seeding by hand. See `docs/local-dev-database-volumes.md`.
