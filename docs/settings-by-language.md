# Settings by language

A learner who studies more than one language can hold different settings for each. This is the
contract every client follows (web, MAUI, the native heads and the Flutter port): the table,
the row ID, the setting names and values, and how a value is resolved.

The Captain approved the model and the schema change on 2026-12-17, with two decisions: quiz and
voice settings will follow the learner across devices (they are per device today), and the
profile's existing level becomes the current level, not a goal, for the language being studied
when it is moved.

## The rule

- Settings about the learner or the device are global: name, email, password, native language,
  the languages studied, theme, light or dark, text size.
- Every setting about how the learner studies has one value for all languages, and any language
  can hold its own value instead.
- Level and voice belong to one language and have no value for all languages.

A language's setting is its own value when it has one, otherwise the value for all languages.

## The table

`LearnerSetting` (migration `20261217140000_AddLearnerSetting`, PostgreSQL and SQLite, both
hand-written). Owner-scoped, synced in both directions, no foreign key.

| Column | Type | Meaning |
|---|---|---|
| `Id` | text, key | See "Row ID" |
| `UserProfileId` | text | The owner |
| `Language` | text | The study language as spelled below; empty for all languages |
| `Name` | text | The setting's name |
| `Value` | text, nullable | The value; null when the language has no value of its own |
| `UpdatedAt` | UTC instant | When the learner last changed it |

Index: owner + `UpdatedAt`.

**Language spelling.** Trimmed, and in the app's listed spelling when it is one of the app's
languages whatever its casing, so "korean" is "Korean" (`LearnerProfileOptions.NormalizeLanguage`,
the same rule plans use).

**Rows are never deleted.** Taking a language's own value away sets `Value` to null and moves
`UpdatedAt`, so the reset reaches the learner's other devices like any change. A device with no
row for the setting writes one with a null value, because another device may hold a value it has
not downloaded. A language with no row, or a row with a null value, uses the value for all
languages.

**Two devices, one setting.** The copy with the later `UpdatedAt` wins, on upload and on the
server (`LearnerSettingUploadMerge`), not whichever arrives last. A client that changes a row
whose stored `UpdatedAt` is ahead of its own clock stamps the change one millisecond after the
stored value, so the newer choice is not handed back as the older one. Until real time passes
such a stamp, two devices that both change the row are ordered by how many changes each made,
not by which was later.

### Row ID

One row per owner, language and name, with the same ID on every client:

`"ls:" + lower-case hex of the first 16 bytes of SHA-256(UTF-8(owner U+001F language U+001F name))`

where language is spelled as above, or empty for all languages (`SyncIds.LearnerSetting`). Test
vectors, checked in `LearnerSettingStoreTests.RowIdsMatchTheWrittenContract`:

| Owner | Language | Name | ID |
|---|---|---|---|
| `owner-1` | `Korean` | `level.current` | `ls:5da45dc67dcb9e5c6f2d54e5c7cccb63` |
| `owner-1` | `Chinese` | `display.language` | `ls:c9bc3a253f287cc67991afa04f8ba723` |
| `owner-1` | (empty) | `session.minutes` | `ls:db65ea2b384f03a1a46d4689b9035c36` |

## The settings

The list is `LearnerSettings.Definitions` in `src/SentenceStudio.Contracts/Profiles/`. A client
does not write a name, language or value the list does not allow. Sync stores whatever rows an
owner uploads, so a reader counts a row only when its ID is the contract's ID for its language
and name and the list allows its value; any other row is ignored.

| Name | Value | Value for all languages |
|---|---|---|
| `level.current` | A level, `scale:level` | None: one language only |
| `level.goal` | A level, `scale:level` | None: one language only |
| `session.minutes` | `5`, `10`, `15`, `20`, `30` or `45`, written exactly so | The profile's `PreferredSessionMinutes` |
| `display.language` | `native` or `target` | The profile's `DisplayLanguage`, read as below |

For session length and app language the value for all languages stays in the profile's column,
not in a row. A client from before this change keeps reading and writing that column, and a
newer client sees the same value, so nothing has to be copied between the two. A row for all
languages (empty `Language`) is refused for these settings. It is reserved for settings that
have no profile column, which is where the quiz settings will go.

### Levels

A level is stored with the scale it was chosen on: `cefr:B1`, `topik:3`.

| Scale | Levels | Used for |
|---|---|---|
| `cefr` | `A1` `A2` `B1` `B2` `C1` `C2` | Every language but Korean |
| `topik` | `1` to `6` | Korean |

A value on either scale is valid for any language, so a level chosen before a language had its
own scale is kept as it was. TOPIK 1 to 6 and CEFR A1 to C2 correspond by position
(`LanguageLevelScales.OnScale`). That is approximate: one published linking study maps them so,
and the exam's administrator publishes no table. "TOPIK I" and "TOPIK II" are the exam's two
papers, not levels.

### App language

`native` shows the app in the learner's native language, `target` in the language being
studied; either falls back to English where the app has no translation
(`LearnerLanguageSettings.InterfaceCulture`).

The profile's `DisplayLanguage` is the choice for all languages, read this way
(`LearnerLanguageSettings.DisplayChoiceFromProfile`):

| Profile value | Choice |
|---|---|
| `Target` | `target` |
| A language that is being studied and is not the native language | `target` for that language, `native` for the others |
| Anything else, or none | `native` |

So a profile set to Korean shows Korean while studying Korean and the native language while
studying Chinese. A display language that is neither the native language nor the one being
studied (a Korean speaker who reads the app in English while studying Japanese) has no place in
the two-way choice and becomes `native`.

## Reading and writing

`LearnerSettingStore` (`src/SentenceStudio.Shared/Data/`) loads an owner's own values and sets
or takes away one. Every call names the owner; an absent owner reads nothing and writes nothing.
`LearnerLanguageSettings.Resolve` gives the settings in effect for one language, with a flag
on each overridable setting saying whether the value is the language's own.

## What this step does not do

The table, its sync, the list of settings and the resolver are in place; nothing reads them
yet, so no screen has changed. Still to do:

1. **Settings screens and the readers.** The plan's session length, the level given to
   sentence hints and Sam, and the app's language read the resolver, and Settings shows the
   language picker. The profile's `TargetCEFRLevel` is moved then, once, on the server: it
   becomes `level.current` for the language the learner is studying at that moment, stored on
   the `cefr` scale. Until that step it stays where it is.
2. **Quiz and voice settings** move from device storage into rows, with rows for all languages.

A client from before this change edits the profile's level column only; after step 1 a newer
client does not read that edit.

## Checks run

- `LearnerSettingStoreTests` (35 cases, real SQLite): a language's own value, a reset, the
  clock rule, a change made after a sync replaced the row, rows the contract does not describe,
  two learners kept apart, an absent owner, every refusal in the list, the ID vectors, the
  scales and the profile's display language.
- `SqliteMigrationApplicationTests.AddLearnerSetting_AddsAnEmptyTableKeepsEveryRow_AndStoresASetting`
  against the compiled iOS and Android models (`scripts/validate-mobile-migrations.sh
  --validate-native-sqlite-only`): up from the previous migration with a profile row kept, a
  setting stored, and down again.
- `LearnerSettingSyncPostgresTests` (PostgreSQL 17, through the API's sync endpoints): a
  setting reaches the owner's other device with its value, the later copy wins and is sent to
  the device that lost, and a reset reaches the other device; another
  learner never receives, overwrites or plants a row; the migration up, down and up again.
