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
| `quiz.direction` | `TargetToNative`, `NativeToTarget` or `Mixed` | A row; default `TargetToNative` |
| `quiz.autoplay.word` | `true` or `false` | A row; default `true` |
| `quiz.mnemonic` | `true` or `false` | A row; default `true` |
| `quiz.advance.ms` | `1000` to `10000` in steps of 500 | A row; default `2000` |
| `quiz.prompt.text`, `quiz.prompt.audio`, `quiz.prompt.photo` | `true` or `false` | A row each; defaults `true`, `true`, `false` |
| `quiz.choices.hidden` | `true` or `false` | A row; default `false` |
| `quiz.choices.reveal.ms` | `0` (tap only), `3000`, `5000` or `10000` | A row; default `0` |
| `reference.translations.hidden` | `true` or `false` | A row; default `false` |
| `intro.study`, `intro.library`, `intro.settings`, `intro.sam`, `start.finished` | `true` or `false` | A row for all languages only in use; default `false`. Not in Settings (`docs/moeum.md`, "Milestone 7") |
| `voice` | The speech provider's voice ID: 1 to 64 letters, digits, `-` or `_` | None: one language only |

For session length and app language the value for all languages stays in the profile's column,
not in a row. A client from before this change keeps reading and writing that column, and a
newer client sees the same value, so nothing has to be copied between the two. A row for all
languages (empty `Language`) is refused for these settings. The quiz settings have no profile
column: their value for all languages is a row with an empty `Language`, and with no row at
all the default in the table is in effect. See "Quiz and voice" below.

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

`UserProfileRepository.GetLanguageSettingsAsync(owner)` is the one read every client and the API
use. It returns a `LearnerSettingsOverview`: the native language, the language being studied,
every language the learner studies (`LearnerProfileOptions.StudyLanguages`: the profile's
languages and the languages the learner has content in, the list the Study header offers), the
profile's values for all languages and the learner's own values. From it:

- `For(language)` and `Studied` give the settings in effect, with a flag on each overridable
  setting saying whether the value is the language's own.
- `InterfaceCulture` is the app's language now. Every host applies it at sign-in and startup.
- `Studied.SessionMinutes` is the plan's session length; `Studied.CurrentCefr` is the level the
  quiz's sentence hints are chosen and written for (a TOPIK level as the CEFR level in the same
  position; none when the language has no level, and then sentences of any level are used).

`SetLanguageSettingAsync` gives a language its own value or takes it away; the value for all
languages is saved to the profile (`SavePreferredSessionMinutesAsync`,
`SaveDisplayLanguageAsync`). Every call names the owner; an absent owner reads nothing and
writes nothing. `LearnerSettingStore` is the row-level code under them.

## Settings

The same rules on every client (`LearnerSettingsOverview`):

- The picker (All languages, then each language) shows only with two or more study languages.
  A learner with one language sees that language's settings.
- `WritesOwn(scope, name)`: looking at one language of several, a change is that language's
  own. With one language, a change is the value for all languages, which every client reads,
  unless that language already holds its own value.
- A language's own value is marked "Only for Korean" with "Reset to All languages". In All
  languages, a setting that some language overrides says so.
- `AppLanguageIsAChoice(scope)`: the app language is a choice for a language only when the two
  choices show different languages. For an English speaker studying Chinese both show English,
  so it is shown as fixed, with the reason.
- Levels are chosen on the language's scale and shown on it whatever scale they were stored on.

### Native heads

`LanguageSettingsCoordinator` and `LanguageSettingsView`
(`src/SentenceStudio.Native/Features/Settings/`) hold the scope, the writes and the text for the
native heads; a head draws the view and calls the coordinator. The iOS Settings list shows it
above its pages (`Views/Settings/LanguageSettingsSections.cs`): a segmented picker, menu pickers
for the settings, and a row per language with its level in All languages. The picker's first
segment reads "All" ("전체", `LanguageSettings_All`) on the native heads, so three segments fit
the iPad's Settings column; the hint under it and every other text say "All languages". Each
control saves as it changes, one change at a time.

The Android Settings list shows the same above its profile row
(`AndroidSliceShell.LanguageSettings.Compose.cs`, wired in `AndroidSliceShell.LanguageSettings.cs`):
Material 3 cards with a segmented row for the picker, a menu for each setting and a button per
language in All languages. Where the row would cut a label it is a menu instead
(`NativeAdaptiveLayout.SegmentLabelsFit`: five choices or more, the 360 dp list pane of a
tablet, larger text). The saving line and the error sit under the control they are about. The controls carry
the IDs of `NativeLanguageSettingsAccess`; a segment is `native.settings.language.scope.all` or
`.scope.<language>`, a menu choice `<control>.option.<n>`. A confirmed Sync now in Settings reads
the settings again. The Android Study header has no language switch yet, so the studied language
changes on the Profile page, whose save applies the app language and reads the settings again.

- A language's own value, and a level, is a row written on the device, which syncs.
- The value for all languages is a profile column, and native profile sync is download-only, so
  it goes to the server first, alone (`PUT /api/v1/profile/me/study-settings`, below), and the
  device's row then takes the same value. Offline or refused, the control keeps the stored value
  and `LanguageSettings_SaveFailed` shows above its section; saved at the server but not on the
  device, it says so (`LanguageSettings_SavedNotHere`) and the next download brings it.
- A request for the value a control already shows is not a change: nothing is stored or sent.
  (A menu reports a tap on its checked choice; storing it would give a language that follows
  All languages a value of its own.)
- A change that moves `InterfaceCulture` is applied at once, as is a switch of the study
  language in the Study header.
- The iOS and Android Profile pages no longer have Display Language, Session Duration or Target
  CEFR Level, and the Profile form (`ProfileDraft`, `NativeProfileFields`) no longer holds them:
  a Profile save (the iOS Study header's language switch is one) sends the name, the native
  language and the studied language, and nothing else. Android was the last reader of their six
  `Profile_*` strings, which are removed.

### The profile API

A device's copy of the profile can be behind the server, so no native save sends a study
setting the learner did not just change:

- `PUT /api/v1/profile/me/study-settings`, body `{ "preferredSessionMinutes": 45 }` or
  `{ "displayLanguage": "Target" }` (or both): each is written alone, to the token owner's
  row. A session length must be one of the listed lengths, a display language `English`,
  `Korean` or `Target`; one bad value refuses the whole request. Answers the profile.
- `PUT /api/v1/profile/me`: `displayLanguage`, `preferredSessionMinutes` and `targetCefrLevel`
  may be null or absent, which leaves each as stored, "never chosen" included. The native
  heads leave all three out. A client from before this change sends all three and is handled
  as before.

A Profile save still sends the name and both languages from the device's copy, as it did before
this work, so a save from a device that has not yet downloaded a rename made elsewhere puts the
old name back (`docs/native-review-backlog.md`).

The API must be deployed before a native build that uses either: an older API refuses a profile
save without the three fields and has no study-settings route, and the app then shows the save
as failed.

## Quiz and voice

The quiz settings and the speech voice were kept on each device (per learner on the web, per
device on a phone). They are rows now, so they follow the learner, and a language can hold its
own quiz settings.

- **In effect** for a language: its own row, else the row for all languages, else the default
  (`LearnerSettingValues.InEffect`, `LearnerQuizSettings.Resolve`). If rows leave all three
  prompt types off, the word is shown as text.
- **A voice** belongs to one language. No row means the language's built-in default voice. A
  client checks a stored ID against the voices offered when it speaks, as before.
- **Where Settings writes** follows `LearnerSettingsOverview.WritesOwn`, as for session length:
  a learner with two or more languages who is looking at one changes that language's row; All
  languages, or a learner with one language, changes the row for all languages. "Reset to All
  languages" writes the language's row with no value.
- **On a device** the preferences the quiz and the speech code read
  (`VocabularyQuizPreferences`, `SpeechVoicePreferences`) hold the values in effect for the
  language being studied. `DeviceStudySettings` (`src/SentenceStudio.AppLib/Services/`) is their
  only writer: `ApplyAsync` copies the rows onto them, and `SetAsync` / `SetVoiceAsync` store a
  change as a row and then apply. A client calls `ApplyAsync` once the owner is known, after a
  sync, after the studied language changes and after a change in Settings. A phone's
  preferences belong to the device, so the apply also stops a second learner on the phone from
  getting the first learner's values.
- **The move.** The first apply on a device moves what the device held into rows: each quiz
  value that differs from the default becomes the row for all languages, each chosen voice its
  language's row, and only where the learner has no row for it yet. The rows are stamped
  1970-01-01, so a value chosen anywhere since wins a sync; two devices that both held a
  non-default value for the same setting are settled by whichever syncs last. The device then
  sets `vocab_quiz_settings_moved_to_rows` (per learner on the web, per device on a phone) and
  never moves again.
- **Left where they were:** "show text with photo" and Learning mode (profile columns), the
  Conversation pace and the Reading speed (device preferences), and `vocab_quiz_autoplay_sample`,
  which no screen sets and nothing reads.
- A client from before this change ignores these rows (its list does not have their names) and
  keeps its own device values.
- The server's sync does not check a row's name, so an API from before this change carries
  these rows between devices. Sam does not read or change them.

**Learning value.** No mode, prompt type, toggle or default is added or changed: a language's
settings are one of the combinations a device could already hold, and the quiz reads them
through the same preferences, so its own guards (`NativeQuizModality`, and the prompt rules in
`VocabQuiz.razor`) apply as before. One combination
is new: a language's own value and the value for all languages are chosen at different times,
so together they can leave every prompt type off although each Settings screen keeps one on for
the scope it shows. `LearnerQuizSettings.Resolve` shows the word as text then.

## The profile's old level

Before this, the profile held one level (`TargetCEFRLevel`). It becomes the current level of the
language the learner is studying, once per learner, stored on the `cefr` scale
(`LearnerLevelBackfill`): at API startup inside the fenced session, and on every profile save,
so a new learner's onboarding level arrives the same way from any client. A learner who has a
`level.current` row for any language, with or without a value, is left alone, so a language
taken up later never inherits the old level. The row is stamped 1970-01-01, the oldest possible
copy, so a level the learner chose anywhere wins the sync over it.

A client from before this change still edits the profile's level column; newer clients no
longer read it.

## Sam

Sam reads and writes the same values, for the language being studied, by the signed-in owner.

- **Reads.** The three settings tools (`get_learner_settings_summary`,
  `get_current_profile_summary`, `get_learner_profile_summary`) report what is in effect: the app
  language by name, the session length, the current level and the goal on the language's scale
  ("TOPIK 3" for Korean whatever scale it was stored on, "B1" otherwise; null when none is set),
  and whether the session length and app language are the language's own
  (`CoachStudySettings`). The result's `TargetLevel` is the goal; `CurrentLevel` is new.
- **Reply language.** Sam's own copy, and the receipts that are translated (adding and removing
  a word), use `InterfaceCulture` (`CoachLanguageResolver`,
  `CoachWriteOwnership.InterfaceCultureAsync`). A learner with no app language chosen anywhere
  is still answered in their native language, as before; once a language holds its own choice
  Sam follows the app, which shows English for a native language it is not translated into.
  The settings card's own text is English, as it was.
- **Level** (`propose_preference_change`, setting `cefr_level`; the Captain approved Sam changing
  it on 2026-12-17, Squad decision 3b354d1b): writes `level.current` for the studied language. A CEFR level is stored as `cefr:<level>` for any language; for Korean a TOPIK
  level ("TOPIK 3", "3", "3급") is stored as `topik:<n>`, and for another language it is refused.
- **Session length** (`session_minutes`): goes where `WritesOwn(studied language,
  session.minutes)` says, the studied language's own value or the profile's, and resizes today's
  plan as before. Only the six listed lengths are accepted for either store.
- The card names the language when the change is that language's alone. The approval carries
  the language and the store its card named and is refused, with nothing written, when either
  changed before it was accepted; a card from before a language could hold its own value
  named the profile's. Undo puts back what that store held (no own value again when the
  language had none) and leaves a value the learner changed since.
- Sam does not change the app language or the goal level; both are declined as before.

## Still to do

1. **Quiz and voice settings**: the list, the rows and the device layer are in ("Quiz and
   voice"); each client's Settings screen and its apply calls follow.
2. Done: the Android Study header has the language switch, as iOS has ("Native heads: quiz and
   voice (step 3)", "The Android head").
3. Done: the web and MAUI Study page has the language switch, "Add a language" and the start
   view of a language with nothing to study, and the web Profile no longer has Target Language
   ("Web and MAUI: the Study language switch"). Not yet run in the MAUI apps on a device.

## Checks run

- `LearnerSettingStoreTests` (real SQLite): a language's own value, a reset, the clock rule, a
  change made after a sync replaced the row, rows the contract does not describe, two learners
  kept apart, an absent owner, every refusal in the list, the ID vectors, the scales and the
  profile's display language.
- `LearnerLevelBackfillTests` (real SQLite): the old level moves once, never to a second
  language and never over a reset; every profile save path gives a learner their first level;
  the overview's languages, resolution and Settings decisions.
- `DeterministicPlanBuilderConstraintsTests`: the studied language's own session length sets
  the plan's budget, and another language's does not.
- `SqliteMigrationApplicationTests.AddLearnerSetting_AddsAnEmptyTableKeepsEveryRow_AndStoresASetting`
  against the compiled iOS and Android models (`scripts/validate-mobile-migrations.sh
  --validate-native-sqlite-only`): up from the previous migration with a profile row kept, a
  setting stored, and down again.
- `LearnerSettingSyncPostgresTests` (PostgreSQL 17, through the API's sync endpoints): a
  setting reaches the owner's other device with its value, the later copy wins and is sent to
  the device that lost, and a reset reaches the other device; another learner never receives,
  overwrites or plants a row; the migration up, down and up again; the old level moves once per
  learner.
- Sam, with no model call: `CoachLevelChangeHandlerTests`, `CoachSessionMinutesHandlerTests`
  and `CoachReplyLanguageTests` (real SQLite), `CoachWriteDomainsPostgresTests` and
  `CoachVocabularyAlreadyLinkedUndoPostgresTests` (PostgreSQL 17, through the approval ledger),
  `CoachToolBehaviorCharacterizationTests` for the read tools. Not yet run against a live model.
- `LanguageStudySettingsTests` (the web card rendered with real SQLite): a change made looking
  at one language of several is that language's own and a reset takes it away; a change in All
  languages, or with one study language, is the profile's value; the app language is applied
  only when the change moved it; a refused value is said; the other learner is untouched.
- The web Settings card in a browser on an isolated stack (two study languages, English and
  Korean display): the picker, TOPIK and CEFR levels, a language's own session length and its
  reset, the app language following the studied language, values kept across a reload; and an
  API restart giving two untouched learners their first level.
- `NativeLanguageSettingsTests` (real SQLite, a stand-in for the profile API): one language
  without a picker, two with one; TOPIK and CEFR levels as a language's own rows; a language's
  own session length and its reset; the value for all languages sent to the server and then
  stored; a refused, failed or absent server leaving the stored value and the error; the app
  language as a choice or fixed; a double tap as one store; the value already shown stored nowhere; an owner change during the request;
  an absent owner; a Profile save that sends no study setting and leaves the device's copy of
  them alone; a learner who never chose a level or an app language not given one by another
  save; and a change the server took that the device could not store, whether its write
  answered no or failed.
- `ProfileMeEndpointTests` and `NativeApiProfileRemoteStoreTests`: the study-settings route
  writes only what was sent, for the token's owner; absent or null study fields on the profile
  save are left as stored, on SQLite and on PostgreSQL with two owners; the exact JSON the
  native client sends is the JSON the API accepts.
- The iOS Settings list on iPad and iPhone simulators against an isolated stack (two study
  languages): the picker; Korean at TOPIK 4 with a goal; Korean's own session length, "Only for
  Korean" and its reset; Spanish on the shared value with CEFR levels and a fixed app language;
  the notes in All languages; values kept across an app restart and brought back by sync after
  a reinstall; Korean's app language switching the whole app to Korean and back, and following
  the Study header's language; the session length for all languages on the server's profile
  row; the save failing with the API stopped and the stored value staying; a Profile name save
  keeping the session length; dark, light, an accessibility text size and Korean.
- The Android Settings list on the session emulator (411 dp wide, Debug build, an isolated
  stack, two study languages), driven by test tag: the picker and its hint; Korean at TOPIK 4
  with a goal; Korean's own session length, "Only for Korean" and its reset; Spanish on the
  shared value with CEFR levels and the fixed app language with its reason; the levels and the
  "Korean uses its own setting" note in All languages; values kept across an app restart;
  Korean's app language switching the whole app to Korean and its reset switching it back, the
  app opening in Korean after a restart, and the Profile page's target language (Spanish, then
  Korean) moving it; the session length for all languages on the server's profile row; in
  airplane mode the saving line, then the error, the stored value kept and the server
  unchanged, while a language's goal still saved on the device; a Profile name save keeping the
  display language and session length; dark, light, 150% text (the picker as a menu in English,
  segments in Korean) and Korean; roles, names and checked state read from the system
  accessibility tree. Not run on a device: one study language (no picker), the tablet's two
  panes, TalkBack itself. The Release build (R8) compiles and opens its sign-in screen; it
  refuses the stack's HTTP API, so Settings was not reached in Release.
- Both native apps again on the final code, against one isolated stack with the server's rows
  read after each step (iPad simulator, then the session emulator signed in to the same
  learner): the choice a menu already shows, tapped for a language that follows All languages,
  stored no row; a language's own session length stored one row; the session length for all
  languages changed only that profile column, with a display language and a level the learner
  never chose still empty; a Profile name save, and on iOS the Study header's language switch,
  changed only the name or the studied language.

## Web and MAUI: quiz and voice (step 3)

The shared Razor UI (`src/SentenceStudio.UI`), which the web app and the MAUI apps run. Its
Settings page is one page of cards: Appearance, then **Languages**, then **Quiz**, then the rest.

**The Languages card.** `Shared/LanguageStudySettings.razor` (title `Settings_LanguagesSection`) holds
the page's one Language control, the settings of step 2 and the voice.

- The Language control is a select labelled "Language": "All languages", then each study
  language. It shows only with two or more study languages, with the scope hint under it. The
  card raises `ScopeChanged`, and `Pages/Settings.razor` passes the language on to the Quiz card
  as `Scope`.
- Voice is one control with no language to pick (`Shared/LanguageVoicePicker.razor`):
  - a study language is chosen: that language's voice, labelled "Voice";
  - All languages: the voice of the learner's native language, labelled "Voice for English"
    (`LanguageSettings_VoiceFor`), because the quiz speaks native-language prompts with it;
  - a learner with one study language, who has no Language control: both, each labelled with
    its language;
  - no control for a language the app has no voice list for (the lists: Korean, English,
    French, German, Spanish).
  A choice is stored as it is made, through `LearnerDeviceSettings.SetVoiceAsync`. The voice
  already shown stores nothing. A choice that was refused or failed shows the page's error
  toast and the picker goes back to the voice in use.

**The Quiz card.** `Shared/LanguageQuizSettings.razor` (title `Settings_QuizSection`) holds the quiz
settings only and follows the Languages card's Language control, saying under its title which
language it is on. It shows the learner's rows for that language (`GetLanguageSettingsAsync`,
`LearnerQuizSettings.Resolve`), not the device's preferences.

- Each quiz control stores as it changes; the slider stores when it is let go, and its label
  follows while it moves. A choice of the value already shown stores nothing. A change that was
  refused or failed shows the page's error toast and the control goes back to the stored value.
- Looking at one language of several: a value of its own is marked "Only for Korean" with
  "Reset to All languages"; in All languages a setting some language holds for itself has the
  "Korean uses its own setting." note. The marker and the note are
  `Shared/LanguageSettingOwnership.razor`, which the Languages card uses too.
- At least one prompt type stays on, judged on the values in effect for the language shown:
  turning the last one off shows the notice and puts text back on (text first, then the other,
  so the rows never hold all three off).
- `quiz.choices.reveal.ms` is a row of four buttons (Tap only, 3, 5, 10 s) under Hide answer
  choices, shown only while that switch is on, as on iOS. The quiz page starts one timer per
  hidden question; Show answers, the next question or leaving the quiz cancels it.

Save Preferences is gone from this page: it only wrote the quiz and voice preferences again.
Two resource keys lost their last reader and are removed: `SavePreferences` (no prefix) and
`Profile_LearningPreferences` (the Languages card's earlier title). `Settings_SavePreferences`
stays for the native apps; `Settings_VoiceQuizSection` went when the native heads renamed
their page Quiz. The language being studied is changed on the Study page ("Web and MAUI: the
Study language switch").

**Automation IDs.**

- Languages card: `language-settings`; the Language control `language-settings-scope` (a
  select; its options keep `language-settings-scope-all` and `language-settings-scope-<language>`);
  the hint `language-settings-scope-hint`; a voice `language-settings-voice-<language>` (the
  select's id and `data-testid`, as in `language-settings-voice-korean`); the step 2 controls as
  before.
- Quiz card: `language-settings-quiz`; its scope line `language-settings-quiz-scope-hint`; a
  failed load `language-settings-quiz-load-failed` with `language-settings-quiz-reload`. Per
  setting, `language-settings-<x>-own`, `-reset` and `-note` with `<x>` one of `quiz-direction`,
  `quiz-autoplay`, `quiz-mnemonic`, `quiz-choices-hidden`, `reference-translations-hidden`,
  `quiz-prompt-text`, `quiz-prompt-audio`, `quiz-prompt-photo`, `quiz-advance`. The controls
  keep their element ids (`dirForward`, `dirReverse`, `dirMixed`, `autoplay`, `showMnemonic`,
  `hideQuizChoices`, `hideReferenceTranslations`, `useTextPrompt`, `useAudioPrompt`,
  `usePhotoPrompt`, `autoAdvance`). The ids `language` and `voice` are gone.

**One way in.** `Services/LearnerDeviceSettings.cs` (scoped) is what the shared pages call. It
names the signed-in learner from the preference store on every call and goes through
`DeviceStudySettings`; with no learner it does nothing. A failed apply or save is logged and
answers false, so a page still opens on the values the device held. No shared page writes a quiz
or voice preference itself
(`LanguageQuizSettingsTests.NoSharedPageWritesAQuizOrVoicePreferenceItself` reads the sources).
The writers that were rerouted: the Settings page's per-control stores and its Save
Preferences, and the voice picker on How Do You Say (`SetVoiceAsync` for the language being
studied; a refusal is said and the picker goes back).

**Where the rows are applied.** A page that reads these preferences awaits
`LearnerDeviceSettings.ApplyAsync()` before its first read:

| Page | Reads |
| --- | --- |
| `Pages/VocabQuiz.razor` | the quiz settings and the voice |
| `Components/ReferenceSentencesSection.razor` (the word editor) | hidden reference translations |
| `Pages/HowDoYouSay.razor`, `Pages/Conversation.razor`, `Pages/Shadowing.razor`, `Pages/NumberDrill.razor` | the voice |
| `Shared/LanguageStudySettings.razor`, `Shared/LanguageQuizSettings.razor` | the first apply's move, before the rows are shown |

and `Pages/Index.razor` (the Study page) applies after its language switch, which is where the
web and MAUI apps change the language being studied. That covers the four cases: the first read of a web circuit or a MAUI
app start with the owner known, a studied-language change, a page opening on the web (another
device may have changed a row), and a MAUI sync: `ISyncService` has no event for a finished
sync other than the first one, so the MAUI apps apply at each of these pages instead. An apply
with nothing changed reads the learner's settings once and writes nothing.

**Checks run.**

- `SettingsLanguagesCardTests` (the real Settings page on SQLite with two learners): the cards
  in the order Appearance, Languages, Quiz; the Language control as a select that both cards
  follow, moved by a language in the All languages list too, and not taking a language the
  learner does not study; a chosen study language's voice; the native language's voice in All
  languages, named; both for a learner with one study language; no control for a language
  without a voice list; the voice already shown stored nowhere; a refused voice said and the
  picker back on the voice in use; the other learner's rows untouched.
- `LanguageQuizSettingsTests`, `SettingsVoiceAndQuizStoredAsMadeTests`: a language's own quiz
  value and its reset; All languages writing the row for all languages and showing the note;
  one study language with no Language control; the value already shown stored nowhere; a
  refused value said and the control back on the stored value; a studied-language change on the
  Study page changing what the quiz reads; the first apply's move of the voices a device held.
- `VocabQuizHiddenChoicesTests`, `ReferenceSentenceTranslationHidingTests`,
  `HowDoYouSayPageTests`: a row stored elsewhere is what the quiz and the word editor show when
  they open, for the language being studied and that learner only; the How Do You Say voice is
  the language's row.
- `WebStudySettingsMoveTests` (the real `WebPreferencesService` file): the first apply moves
  each learner's own web preferences into their own rows, once; a change is the signed-in
  learner's row; with no learner nothing is applied or stored.
- In Chromium against an isolated stack (`scripts/session-stack.sh`, two study languages), with
  the stack's `LearnerSetting` rows read after each step: the card order; the select driving
  both cards; "Voice for English" in All languages stored as English's `voice` row and Korean's
  voice as Korean's; Korean's own quiz setting with "Only for Korean" and the note in All
  languages; a voice the app does not offer refused, said and the picker back; everything kept
  across a reload; a learner with one study language seeing both voices and no Language
  control; the page in Korean; no console or page errors. Before the regrouping, on the same
  kind of stack: the quiz opening on Korean's own settings, then on Spanish's after the Profile
  page changed the studied language, and back. The stack has no speech provider, so no voice
  was heard.
- Not run: the MAUI apps on a device.

## Web and MAUI: the Study language switch

The shared Razor UI's Study page (`Pages/Index.razor`) now does what the native Study header
does. The rules are shared by every client in `StudyLanguageChoices`
(`src/SentenceStudio.Shared/Data/StudyLanguageChoices.cs`); `NativeStudyBoard.Languages`,
`NativeStudyBoard.AddableLanguages` and the native dashboard's content check forward to it.

- **The heading** (`Shared/StudyLanguageSwitch.razor`) is the language being studied, above the
  focus switcher. With another language to switch to or to add it is a Bootstrap dropdown menu
  (the dropdown is the level-2 heading, since Bootstrap finds the menu beside its button):
  "Switch language" with the languages studied (`menuitemradio`, the current one checked),
  then "Add a language" with the languages the app teaches less those studied and the
  learner's own. While a switch or Quick Start is running the menu is disabled and busy.
- **A choice** is checked against the switch read again from the database for the signed-in
  learner (a language it does not offer, or no learner, is refused, logged and said), then saved
  as the Profile page saves: `UserProfileRepository.GetAsync` for the active learner, the
  target language set, `SaveAsync`. Then, as a Profile save did, `LearnerDeviceSettings.ApplyAsync`,
  Sam's name, and the app language (`DisplayCultureApplier`, only when the culture changes: on
  the web that reloads the page); then the page reads everything again. A save that did not
  take keeps the stored language and shows `Study_LanguageUnavailable` under the heading. Only
  the target language changes: a language chosen and left empty is not in the profile's
  languages and is offered under "Add a language" again once another is chosen.
- **Offline.** The web app's database is the server's, so the switch has no offline case of its
  own: a database that cannot be reached is a failed save. The MAUI apps save on the device,
  as the Profile page did, and the profile syncs up with the next sync.
- **The start view.** A learner with no resource of their own and no word keeps the welcome
  ("Start Your Language Journey"). Otherwise, when the language being studied has no resource
  of the learner's own (smart lists do not count), no skill and no word, the page shows "Start
  studying German" and its description (`Dashboard_StartLanguageTitle`,
  `Dashboard_StartLanguageDescription`) with Quick Start and Create Your Own; the switch is
  above it whenever it is a menu, in both views.
- **Quick Start** works in every language. Korean keeps the vetted pack
  (`StarterPack`); any other language gets the AI starter list the native heads use
  (`GetStarterVocabulary.scriban-txt`, through `LearningResourceRepository.GenerateStarterVocabularyAsync`),
  each word once, tagged with the language. Either is saved with its words in one transaction,
  and then "{language} Basics" is made when the learner has no skill in that language (the
  skills of other languages do not count; before this, the web made it only for a learner with
  no skills at all). A failed pack makes no skill, so the start view stays. An empty AI answer
  (offline included) says `Dashboard_StarterCreateFailed` and saves nothing.
  `Dashboard_StarterUnavailable` lost its reader and is removed.
- **Profile.** No Target Language; Native Language is in Personal Information under Email. A
  save sends the stored target language unchanged, and a save that did not take now says so
  (`NativeProfile_SaveFailed`). `Profile_TargetLanguage` and `Profile_LanguageSettings` lost
  their last reader and are removed. Onboarding still sets the first target language.

**Automation IDs** (`data-testid`, and `id` on the controls): `study-language`,
`study-language-menu`, `study-language-heading` (no menu), `study-language-option-<language>`,
`study-language-add-<language>`, `study-language-error`; the start view `study-start`,
`study-start-title`, `study-start-description`, `study-start-language`,
`study-start-quick-start`; Profile `profile-native-language`.

**Checks run.** `StudyLanguageSwitchTests` (the real page and repositories on SQLite with two
learners): the switch's languages and "Add a language" per learner; a language's content by a
resource of the learner's own, a skill or a word, smart lists and the other learner's content
not counting; the menu with the current language checked and the learner's own language not
offered; the plain heading and the busy menu; Korean to Spanish saving only the signed-in
learner's target language and showing Spanish's start view; German added and left, offered
again; a refused save keeping Korean with the message; a language not offered and no learner
refused; the welcome for a learner with nothing; Quick Start in German with the AI's words and
"German Basics" beside a Korean skill; an empty AI answer saving nothing; the Profile page.
`DashboardStarterCreationTests` (the AI list for Spanish and French, the skill after the pack)
and `LanguageQuizSettingsTests` (the quiz following the Study switch).

In Chromium against an isolated stack (`scripts/session-stack.sh`, `seed languages`, the
stand-in AI), with the stack's `UserProfile` read after each step: the menu opening with Korean
checked and English not offered; Korean to Spanish set the server's target language to Spanish
(Spanish has content, so its dashboard); German added set it to German and showed "Start
studying German" with the switch in the view; back on Korean, German was under "Add a
language" and not among the studied; the other test learner's language unchanged; Quick Start
in German made "German Starter Pack" (one word: the stand-in's fixed reply) and "German
Basics"; the Profile page without Target Language, a name save keeping the target language;
the menu and Profile in Korean (언어 전환, 언어 추가); no console or page errors. Not run: the
MAUI apps.

## Native heads: quiz and voice (step 3)

The shared native layer (`src/SentenceStudio.Native`) holds the rules; the iOS and Android heads
draw them. What is said of iOS below holds for Android too; "The Android head" lists where it is
drawn there and what differs.

- **One writer.** Every quiz and voice control stores through `DeviceStudySettings.SetAsync` or
  `SetVoiceAsync`, by way of `LanguageSettingsCoordinator.SetQuizAsync` / `SetVoiceAsync` /
  `ResetAsync`. `NativeQuizSettings.Save`, `NativeQuizTiming.TrySet` and How Do You Say's own
  voice write are gone. `DeviceStudySettings.ApplyAsync` runs after sign-in and session restore
  and at the end of onboarding (`NativeAuthPresenter`), after a confirmed sync
  (`OwnerBoundNativeSyncReadiness`), after a profile save, which is also the Study header's
  language switch (`ProfileCoordinator`), and after each stored setting.
- **Settings menu (iOS).** The Profile card, then Appearance, Languages, Quiz, and the rest.
- **Languages page.** `LanguageSettingsView` and `LanguagesComponent`: a Language row drawn as a
  menu ("All languages", then each language studied; only with two or more), the level and Study
  sections with their marks, and the voice. `LanguageVoicesCoordinator.Languages` decides the
  voice rows: under a language, that language's voice; under All languages, the voice of the
  learner's own language ("Voice for English"); a learner with one language sees both.
- **Quiz page.** `QuizSettingsView` and `SettingsCoordinator`: quiz settings only, with the same
  Language row on the same choice as the Languages page.
- **Profile page (iOS).** No Target Language; Native Language is under Personal Information. A
  save sends the stored target language unchanged.
- **Study header.** The switch lists the languages studied and, under "Add a language",
  `NativeStudyBoard.AddableLanguages` (the offered languages, less those studied and the
  learner's own). Either choice goes through `ProfileCoordinator` (`SetTargetLanguage`, save)
  and reloads the page.
- **A language with nothing to study.** `NativeDashboardPresenter` shows the start view
  (`NativeDashboardState.StartLanguage`, texts from `NativeStudyStart`) when the language has no
  resource of the learner's own (smart lists do not count), no skill and no word, after one sync
  has had the chance to bring them. Quick Start makes the starter resource and a
  "{language} Basics" skill for that language; the switch stays in reach. A language chosen and
  left empty is not in the list once another is chosen.

Checks run are in `tests/SentenceStudio.Native.Tests` (`NativeQuizSettingsByLanguageTests`,
`NativeStudySettingsApplyTests`, `NativeStudyStartByLanguageTests`) and
`tests/SentenceStudio.Native.iOS.Tests` (`NativeQuizSettingsByLanguageContractTests`), on real
SQLite with two owners. On an iPad simulator against a session stack (learner studying Korean and
Spanish): a Korean-only session length, voice, autoplay and prompt direction, an English voice
under All languages and a Spanish prompt direction each became one `LearnerSetting` row on the
server after a sync; the values were kept across a restart; the vocabulary quiz prompted in
English while studying Spanish and in Korean while studying Korean; adding German from the Study
switch set the server's target language to German and showed the start view; going back to
Korean left German out of the list; Quick Start made "German Basics" and a starter resource; a
Profile name save changed neither the target language nor a setting row.

### The Android head

The Compose head (`src/SentenceStudio.Native.Android`) draws the same pages from the same shared
views and coordinators.

- **Settings menu.** `AndroidSliceShell.SettingsPages.Compose.cs`: the profile row, then
  Appearance, Languages (`native.settings.row.languages`), Quiz (`native.settings.row.voice-quiz`,
  the ID it had as Voice and Quiz), Learning mode and the rest. The Debug preview, which has no
  profile, has no Languages row.
- **Languages page.** `AndroidSliceShell.LanguageSettings.Compose.cs`: the Language row is a menu
  at every width (`LanguageScopeMenu`, from `LanguageSettingsView.ScopeMenu`), then the level and
  Study cards with their marks, then the voices card from `LanguageVoicesCoordinator`
  (`NativeLanguageVoicesAccess` IDs). The voices are read when the page is shown.
- **Quiz page.** `AndroidSliceShell.Settings.Compose.cs`: the same Language row (the one scope of
  `LanguageSettingsCoordinator`), then the quiz controls, each tagged
  `NativeQuizSettingsAccess.Control(name)` with its "Only for" mark, reset and note under it. No
  voice, and no reveal-delay control (the Compose head never had one). The controls wait while a
  Languages change is being stored, as on iOS.
- **Profile page.** No Target Language; Native Language is in Personal Information under Email.
- **Study header.** `AndroidSliceShell.StudyLanguage.Compose.cs`: the header is the language
  being studied and, with another language to switch to or to add, opens a menu
  (`native.study.language.menu`, `.picker`, `.option.<language>`, `.add`, `.add.<language>`).
  `SwitchStudyLanguage` is the iOS path: the owner check, the shared `ProfileCoordinator` save,
  then the profile row and Study read again; a save that did not take shows
  `Study_LanguageUnavailable` and leaves the language. A Profile page left open takes the new
  language (or reads the profile again when it has no edits), so its next save cannot put the
  earlier language back.
- **Start view.** Titles from `NativeStudyStart`; the switch is in the view
  (`native.dashboard.newuser.language`) whenever there is another language to go to or to add.
- **One writer, and the registration.** Nothing in the head writes the quiz or voice preferences
  (the Debug preview's fixture goes through `DeviceStudySettings.SetAsync` too).
  `AndroidPlanServiceRegistrations.AddStudySettings` registers `DeviceStudySettings` with a
  profile repository of its own on the root provider: this head validates scopes and keeps its
  repositories scoped, and as a plain singleton the service stopped the app at its first screen.
- `Settings_VoiceQuizSection` is gone from the resources: the Android Quiz page was its last
  reader.

Checks run for Android are in `tests/SentenceStudio.Native.Android.Tests`
(`AndroidQuizSettingsByLanguageContractTests`, `AndroidLanguageSettingsContractTests`,
`AndroidStudySettingsCompositionTests` on real SQLite). On the session emulator (API 36, Debug)
against a session stack, signed in as the learner who studies Korean and Spanish: the menu order;
the Language menu on both pages showing the one choice; a Korean-only session length, voice and
prompt direction, an autoplay value set for Korean and reset, each one `LearnerSetting` row on
the server after Sync now and kept across a restart; the vocabulary quiz prompting in English
while studying Korean and in Spanish while studying Spanish; German added from the Study header
set the server's target language and showed "Start studying German" with the switch in the view;
back on Korean, German was under "Add a language" again; Quick Start on French made "French
Basics" and the starter list; a Profile name save changed neither the target language nor a
setting row; a learner of one language saw no Language row, both voice rows and the Study menu
with only "Add a language", and a voice chosen for English became that learner's row alone; in
flight mode the switch said the language could not be changed and Korean stayed. Also shown in
Korean, in light and dark, and at 150% text.
