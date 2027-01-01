# Daily Review: implementation plan

Written 2026-12-28 against `b5b5388`. This describes what Daily Review is, what was decided and how it is built.

**What it is.** Daily Review is a new first step in the daily plan. It brings back the words the Captain missed in the previous plan, gives one of them a focused turn, and repeats each on later days until it holds. Nothing in it is scored.

**Build order.** The iPhone Duo comes first, because it is the Captain's main device. Then phone, web, tablet and desktop. Each milestone below ships on every client before the next one starts.

## Decisions after the plan was written

The Captain's answers of 2026-12-28, and what reading the code changed. They win over the text below.

1. **The phrase in "Say it".** It plays exactly the phrase on screen. The phrase is the word's saved
   example sentence when it has one. Otherwise AI writes one around the rule-made form, and the form
   rules check that the sentence holds that form before the learner sees it. The forms themselves
   still come only from the rules.
2. **Steps past the session length stay in the plan** (milestone 3). What no longer fits, such as the
   writing or translation step on a 20-minute day, is shown as the next step up in study time: its
   number is muted, it can be done, and it offers to raise the study time.
3. **Milestone 1 covers more places than section 2 names.** `ProgressService.ReconstructPlanFromDatabase`
   (web) also failed on an unknown step, and its caller then generated a new plan over today's.
   `CoachPlanProjection` showed one as Vocabulary Review. `PlanStepTypes` now reads a
   stored step type for all of these. Sam's wire format already falls back for a name an older client does not know.
4. **Meaning in a conjugated form waits for milestone 4**, which brings the form rules. Milestone 2
   uses dictionary forms.
5. **No English for conjugated forms.** Rules cannot write "if I listen" reliably, so a form is asked
   for by its ending, and meaning choices use dictionary meanings.
   So a form is never asked with "What does this mean?" (골랐어요 means "chose", not "to choose"): the question
   is which word it is a form of.
6. **A missed visit answered right the next day counts as that planned visit**; the next gap starts there.
7. **Milestone 5 adds microphone permission** to the web and the MAUI heads, which record nothing today
   (the MAUI heads already reference `Plugin.Maui.Audio`).

8. **What happens to a step a build does not know.** It is left out of the items, the totals and Sam's
   view. Opening the app never changes the plan. Adjusting it (Regenerate in the native apps, a change
   through Sam, an undo) keeps the hidden step; clearing the day's plan, which Regenerate does on the web and MAUI, clears all of it. Generate on a day
   with nothing to show adds steps beside the hidden ones.

### The design revision

A second plan (`~/work/sstudio-daily-review-2026-12/design/plan.md`, with pictures) replaces the look and
wording of every screen, the start and finish screens and the study-time offer. It wins over this plan on
those. The Captain's answers to it:

1. **Typing is never in squares.** Every answer, a word, a form or a sentence, is typed in one line of large text
   on a rule; a sentence wraps. Squares, one syllable each, only show a word: what was typed over what is right.
2. **The mix asks for a form that was missed.** A word whose typed form was missed earlier in the session
   comes back in the mix as that form, typed (of several, one whose stem changes). Everything else in the mix
   stays multiple choice.
3. **The finish screen is not a fixed sentence.** "You fixed 골라요 today" is an example: what the learner
   reads is made from what they did, and holds feedback, what to do next and encouragement.
4. **The study-time card is gone** from every Study screen; the offer is a dialog after the extra practice.

What reading the code changed: a new word's first visit starts by recalling the word, so "starting with the form
you missed" is said only of a missed visit, which repeats just that; a wrong tile that is a form of a look-alike says
which word it belongs to; a word whose visits are done has no return date; theme colors are never corrected for
contrast, only reported. iOS keeps the size of a field that is being typed in, so the room decides it and a very long
answer scrolls. The keyboard still suggests words with autocorrection off.

How the finish is written: the headline, the words and the instruction come from rules
(`DailyReviewFinishing`). The lines that speak to the learner are asked of the reasoning model at low effort
(6 to 8 seconds; the rest of the screen does not wait) and refused when they claim more than the facts. The first
version let AI write the instruction too, and it explained the ㄹ of 고르다 wrongly; grammar stays with the rules. The
faster models claimed corrections that had not happened.

The offer of a longer study time counts what the planner gives the quiz and the other steps first, so the time it names
does plan the step (`StudyBoardRules.Upgrade`). Its limits (once a day, 14 days after a no) are kept on the device.

Built on every client, not released. What ran (2026-12-29): whole sessions on simulators and an emulator (closed
Duo, iPhone, iPad, Android phone and tablet widths) with the real model and speech, in the web app with stand-in AI,
and in the MAUI iOS app; light and dark, English and Korean, large text. Not seen: the opened and partly
folded Duo, a real recording on iPhone, a screen reader, and MAUI on Android, Mac or Windows.

Not confirmed by the Captain yet: those limits, the order of the finish headlines, and Next as the finish screen's main
button.

## Status

- Milestone 1: built, not released. What ran (2026-12-28), isolated stack: a made-up step ("MoonWalk") added
  to today's plan in the database reached the native iOS, native Android and MAUI iOS apps, and the web;
  each showed the other three steps and their 20 minutes. On Android, Regenerate replaced a step and
  kept the hidden one, and the quiz opened from the plan.

- Milestones 2 to 6: built for iPhone and iPad, not released. The learning review is in
  `docs/daily-review-learning.md`. What ran (2026-12-28), isolated stacks: whole sessions, the word swap,
  Conjugation, the quick pass and the longer study time on an iPhone Duo simulator (closed) and an iPad
  simulator (two columns, Korean); one session with the real model grading sentences and writing a phrase,
  and real speech. After a session no score, attempt count or review date had changed.
  Not seen: the opened and partly folded Duo (the simulator needs Device Hub, which needs the Accessibility
  permission) and recording (this Mac has no microphone; the message for that case was seen).

- Android: built, not released. What ran (2026-12-28), emulator and isolated stack, Debug: whole sessions,
  Conjugation, the quick pass, leaving and coming back in the middle of a step, recording and playing it back,
  Korean, light and dark, large text, tablet widths and both folded postures (simulated); one whole session in a
  Release/R8 build. Not seen: TalkBack, offline, a real phone, audio that plays (the stack has no speech).
  Where it differs from iPhone: the title is only in the app bar; standing half-folded on a table, a typed step
  is whole in the upper half, because the keyboard covers the lower one; TalkBack does not announce feedback,
  because the Compose package has no live region.

- Web and MAUI: built, not released. What ran (2026-12-28), isolated stack with stand-in AI and no speech: whole
  sessions, Conjugation, the quick pass, "Not today", the longer study time, a reload in the middle of a typed
  answer, light and dark, Korean, 360 to 1900 pixels wide; and a whole session in the MAUI iOS app on a
  simulator, synced and unscored. Not seen: a real voice recorded in MAUI, MAUI on Android, Mac or Windows,
  a screen reader. On the web a recording never leaves the browser.
  Two things there reach further: the web app's `Permissions-Policy` now allows its own pages the microphone,
  and a learner whose time zone is not known yet waits for the browser's before a plan is made, which settles
  the evening problem below.

More that was decided while building:

- **A step is finished when its words are**, on whichever client and from wherever it was opened: saving a
  finished session completes the day's step. Like every step it is also marked done when its minutes are used up.
- **Steps past the study time** keep the plan order from 100 on (`PlanStepTypes.FirstExtraPriority`), are in no
  total and never "next". The offer is the shortest longer time that would plan one more step, for the
  language being studied only.
- **A grade that did not find the word is no verdict**, because the quiz's check does not know every form.
- **Conjugation saves nothing but its minutes.** It leaves out words that are coming back.
- **"Due Words"** is the title of newly made lists. Lists already stored keep "Daily Review" until this runs
  on the server, with the Captain's go:
  `update "LearningResource" set "Title"='Due Words', "UpdatedAt"=now() where "IsSmartResource" and "SmartResourceType"='DailyReview' and "Title"='Daily Review';`

Known limits of an older build, left as they are:

- A day holding only steps it does not know says the plan could not be made. Regenerate adds steps.
- After it regenerates, a hidden step can tie with a new one on order; a client that knows Daily Review
  must put it first itself (milestone 3).

To settle in milestone 3: the web's first load in the evening made a plan for the next (UTC) day before
it knew the browser's time zone. Daily Review picks its words from "the latest finished day", so the web
must know the learner's day before it makes a plan.

## 1. What the Captain approved

The Captain approved the research, the approach and the prototype on 2026-12-28.

| Topic | Decision |
|---|---|
| Name | "Daily Review" |
| Scoring | None. It never changes mastery, Known status or a review date |
| Which words | Words missed in the previous plan, most-missed first. An answer overridden with "I was correct" is not a miss |
| How many | One planned new pick. After it, the learner may add up to two more |
| When misses return | The next plan day. When today's plan ends, a quick pass of about 3 minutes is offered, and it is optional |
| Order in a session | Returning words, then the new pick, then the offer to add, then a mix of every word, then a finish screen with no score |
| Return visits | The next day, about 3 days after that, then about a week after that. A miss repeats only the missed step and adds one visit, tomorrow |
| Afterwards | The Vocabulary Quiz takes the word over again. Until then the word stays out of the planned quiz |
| Place | First in Guided. Also an always-available tile in Self Study, opening the same session |
| Length | It ends when the words are done. No clock |
| Speech | Record and listen back, never graded, always skippable |
| Korean forms | Written rules with tests. Never AI output |
| New activity | Conjugation (recognize forms, then produce them), used inside Daily Review and on its own |
| Reading and listening | The plan keeps at least 8 minutes for input, even when that takes it past the session length |

Not included: scoring speech, reviewing grammar points, a button to drop a word early, and replacing the review schedule with FSRS.

## 2. Before you start

1. **Older builds fail on an unknown plan step.** `MapCards` in `src/SentenceStudio.Native/NativeDashboardPresenter.cs` throws on an activity type it does not know, so a synced plan holding `DailyReview` would break the Study page on a build without it. `PlanConverter.FromDto` and `PlanDayRules.MapItem` turn an unknown type into Vocabulary Review, which is wrong but does not crash. Make all three skip an unknown step, and release that to every client before any client or the API can put the new step in a plan (milestone 1).
2. **The database change is approved.** The Captain approved the two new tables in section 5 on 2026-12-28. Any other schema change, or a deploy, still needs the Captain's go.

A separate fix is under way so a word's review date moves out at most once a day. Daily Review keeps its own dates and does not depend on it. Check whether it has merged before you touch `VocabularyMasteryCalculator`; this plan needs no change there.

## 3. Layout, Duo first

### One split for every step

Build each step as two groups, and let the layout only decide where they go:

- **Subject**: progress, the instruction, the Korean or English prompt, audio, and feedback.
- **Action**: the choices, field, form grid or recorder, with its buttons at the bottom.

| Window | Layout | Pictures |
|---|---|---|
| Duo closed (466 by 678) | One column: Subject, Action, buttons at the bottom. Progress is one line | `01` to `04` |
| Duo open on its side (951 by 669) | Subject on the left, Action on the right, side by side | `05` to `13` |
| Duo open upright (669 by 951) | One column, 560 wide at most | `14`, `15` |
| Duo partly folded | Subject and Action on the two sides of the hinge, in equal halves. Like a book: left and right. Standing on a table: above and below | `16`, `17` |
| Phone | One column | `18` to `20` |
| Tablet, 700 or wider | Side by side, 960 wide at most in total | `21` |
| Web, macOS and MAUI desktop | One centered column, 640 wide at most, as the quiz does | `22`, `23` |

The inner sizes are in `ReadingComponent.cs`. The outer size is Apple's published screenshot size divided by three; confirm it on a simulator. The pictures fix grouping, order and wording. Bars, keyboards, tab names and icons in them are only indicative: use the app's own.

The pictures and the prototype source are kept outside the repository, in
`~/work/sstudio-daily-review-2026-12/`.

### Follow what the app already does

- **Side by side:** use the test in `ReadingComponent.Body` (width at least 700, and on a phone height at least 500). On a phone draw it with `ArrangementView`, `Style = "split"`, as Reading does. On an iPad use an `HStack`, because the system would stack the two when it is upright.
- **Partly folded:** `controller.IsHingePartlyOpen`, and halves with `SplitArrangementLayoutRatio(0.5)`, as `DashboardSections.Halves` does. Check this before the width test, since a partly folded Duo held upright is narrower than 700.
- **Android:** put the rule in `src/SentenceStudio.Native/NativeAdaptiveLayout.cs` beside `ReadingSplitsAtHinge` and `StudyInHalves`, with tests in `NativeAdaptiveLayoutTests`. Use `NativeWindowPosture` for the hinge.
- **Web:** copy the shell from `VocabQuiz.razor` and follow `.squad/skills/blazor-activity-layout-shell/SKILL.md`. Do not add a second pane.
- **Bars:** keep Back in the system toolbar and let the system place it. On the closed Duo and on its side that is the edge rail, which holds only plain buttons with an image. Keep progress in the page, not the toolbar. Hide the tab bar as other activities do.
- **Apple's guidance:** [Designing for iPhone Duo](https://developer.apple.com/design/human-interface-guidelines/designing-for-iphone-duo) asks for small moves between poses, the same controls in every pose, and navigation kept outside an arrangement view.

### Must hold on Duo

- **Typing while closed.** This is the tightest case. With the keyboard up, the prompt, field and Check are all visible without scrolling. After a miss, the correct answer and the field are both visible. Shrink the prompt and spacing before anything scrolls.
- **Opening, closing or folding mid-step** keeps the step, typed text, selected forms, recording and keyboard focus. Hold all of these in the presenter, not the view, and keep the same element keys in every layout.
- **Nothing sits on the hinge** when partly folded.
- **On its side with the keyboard up,** the prompt stays beside the field.
- Largest text size: a side-by-side layout goes to one column when a pane can no longer hold a whole word of the prompt.

### Study page

- **Tile:** Daily Review is the first entry in `StudyBoardRules.Tiles`, an ordinary tile the same size as the others, in the `OpenPractice` group so it is available without content. The highlight around it in the pictures only points it out; do not draw it. It carries the plan's step ring and a short line: "3 returning", "Resume", or nothing. That line is a new optional field on the tile. It must also appear in the accessible name.
- **Guided card:** one caption, "Daily Review", over "3 words returning, 1 to work on". When the plan is finished: "3 words saved for tomorrow".
- **Quick pass card:** directly under the Guided card, in the focus column, so it lands correctly in all four Duo poses. "Not today" hides it for the day.
- **Conjugation** is a second new tile in the `Build` group.
- With nothing returning and nothing missed there is no plan step and no Guided line. The tile stays, and opens an empty state that says why it is empty and links back to Study.

## 4. How a session works

### Choosing words

- **Source day:** the latest day before today, in the learner's own time zone, with at least one finished plan step in this language. Saved answers do not record which plan step they came from, so count every word missed that day.
- **A miss:** a `VocabularyLearningContext` row with `WasCorrect = false`. The quiz saves an override as correct, so overridden answers are already left out. Join through `VocabularyProgress` for the word and its owner.
- **Leave out:** Known words, sentences, words in another language, and words already in Daily Review.
- **Rank:** most misses, then the latest miss, then word ID so every device agrees.
- **Planned pick:** the first. The next two are the swap and add choices. With more than five words returning, there is no planned pick; the learner may still add one.
- The choice depends only on a finished day, so every device works out the same one. Save a swap in the session.

### Visits

A word picked on day D returns on D+1, then 3 days after that visit, then 7 days after that one, then it is done. A late visit stays waiting, and later gaps count from the day it was actually done. A miss in a visit sets the next visit to tomorrow and does not use up a planned visit. A missed step inside the first session does not add a visit.

### Steps

| Step | Returning word | New pick | Built from |
|---|---|---|---|
| Recall or meaning | Yes, first and unaided | Yes | Quiz grading: `INativeQuizGrader`, `FuzzyMatcher`; `GermanAnswerMatcher` for German |
| What changed, spot the forms, type a form | Only if a form was missed | Verbs and adjectives, when the first answers show the form is the trouble | New form rules (section 6) |
| Say it | No | Yes | Record and play back |
| Write a sentence | Yes | Yes | Quiz sentence grading: `INativeQuizSentenceGrader`, never `INativeQuizSentenceCommitter`, which scores |
| Mix | Once each | Once each | Choices from the learner's own words |

- A new pick starts with meaning in dictionary form, then in a conjugated form. Skip what the learner already knows.
- After a wrong typed answer, show the right one and have it typed once before going on.
- "I don't know" counts as a miss. "I was correct" is offered wherever the quiz offers it.
- If sentence grading is unavailable, check only that the word is used (`KoreanPredicateMatcher` for verbs), say it was not graded, and carry on.
- Never name returning words before they are recalled: not on the start screen, the tile, in accessible text or in a file name.
- Leaving keeps the place until the end of the day. Tomorrow starts fresh, and visits not done stay waiting.

### You again

The last step of the mix, at most one a day: a word the learner met in two texts or more and has not used in a
sentence of their own. First its places, then, with "Use it in a sentence", the sentence step every word has.

- **Learning objective.** From the sentences a word was met in, the learner works out how it is used and writes a new one
  with it. Every state has the word and its sentences in the language being learned; the word's meaning is shown, and a
  sentence's meaning only when it is asked for. The answer is always typed in the language being learned.
- **Which word** (`DailyReviewAgainRules`). Linked to two texts that hold it (`docs/word-places.md`), not Known, not in Daily Review.
  It was not used yet: no right sentence in Daily Review, the quiz or an activity that grades what was written. The same word on
  every device for one day; of ten, the one met in the most places. One text kept twice is one place, and a "sentence" over 120
  characters is none.
- **Later**, or a sentence that was not right, rests the word four days. It is kept as an answer with the step `Later`, without a
  verdict, so it syncs and needs no table. No reader counts it as work on the word.
- **The saved session** holds a plain `Sentence` step with `places`. An app from before reads the step without them.
- The search runs beside the session, which never waits for it, and a session it finds nothing for is as it was.
- No score, no visit, and not on the finish screen.
- The translation is Reading's (`ReadingText.TranslationPrompt`), asked for by a tap, one sentence at a time, and kept in the session.

### Quick pass

Offered when every step of today's plan is finished and today has at least one eligible miss. It asks one question for each of up to three words. It never changes visits or tomorrow's pick.

## 5. Data

Use the existing `ActivitySession` row for a session in progress: type `DailyReview`, one per learner, language and day, with its JSON documented in `docs/activity-session-format.md`. Guided and Self Study open the same row.

Two new synced tables:

| Table | Kind | Holds |
|---|---|---|
| `DailyReviewWord` | Editable, by `UpdatedAt` | One row per word and pick: `Id`, `UserProfileId`, `VocabularyWordId`, `Language`, `SourceDay`, `PickedOn`, `VisitsDone`, `NextVisitOn`, `MissedStep`, `CompletedAt`, `CreatedAt`, `UpdatedAt` |
| `DailyReviewAnswer` | History, add only | One row per answer: `Id`, `UserProfileId`, `VocabularyWordId`, `DailyReviewWordId` (null in a quick pass), `SessionDay`, `Kind` (visit, new, mix, quick pass), `Step`, `Prompt`, `ExpectedAnswer`, `UserInput`, `WasCorrect` (null when not judged), `ResponseTimeMs`, `AnsweredAt` |

Why a separate answer table: score rebuilds replay every `VocabularyLearningContext` row, so an unscored answer saved there would become a score. Keeping them also gives a future FSRS schedule next-day recall results to learn from.

- Give `DailyReviewWord` a fixed ID in `SyncIds` from owner, word and `PickedOn`, so two offline devices make one row.
- Server: PostgreSQL migration in `src/SentenceStudio.Data.Ef/Migrations`, including the `sync_change_log` and deletion triggers other synced tables have.
- Device: `src/SentenceStudio.DeviceData/Schema/004_daily_review.sql`, or the next free number.
- Sync: add both to `src/SentenceStudio.Api/Sync/V2/DeviceSyncTables.cs` as rows of a word, `docs/sync-contract.md`, and steps in `tests/SentenceStudio.Sync.Simulation.Tests`. Cover a word that is deleted, and one merged into another: its rows move to the word that is kept.
- Every read and write names the owner. Test two learners.
- Recordings stay in memory or a temporary file and are deleted when the step ends. They never sync.

## 6. Code map

New names are suggestions. Paths without "new" exist at `b5b5388`.

**Shared rules**, in `src/SentenceStudio.Shared/Services/DailyReview/` (new), with no platform or database types:

- `DailyReviewRules`: ranking, visits, estimate, limits.
- `DailyReviewSession`: builds the steps and inserts repair steps after a miss.
- `KoreanFormRules`: makes the forms. Start with 아/어요, 았/었어요, (으)면, 고, 아/어서, 지만, 잖아요, the noun-modifying forms, and 아/어졌어요 for adjectives only. Cover regular stems, 하다, ㅡ, ㄹ, 르, ㅂ, ㄷ, ㅅ and ㅎ. Spelling does not tell an irregular stem from a regular one (듣다 and 받다, 돕다 and 입다), so keep a reviewed word list. **A word it is not sure of gets no form steps.** Use `Lemma` and `PartOfSpeech` on `VocabularyWord`.
- Form tests: a table of expected forms checked against a published Korean dictionary, plus a round trip through `KoreanPredicateMatcher`. In "spot the forms", no wrong choice may also be a correct form: 들었어요 comes from both 듣다 and 들다, so it can never be a wrong choice for 듣다.

**Plan**

- Append `DailyReview` and `Conjugation` to the end of `PlanActivityType` in `Services/Progress/IProgressService.cs`, then follow every `switch` on it: `PlanConverter`, `EnglishPlanCopyProvider`, `PlanActivityModality`, `StudyBoardRules.TileRoute`, `NativeActivityCatalog`, `PlanActivityPresentation`, the activity log, and Sam's tools in the API.
- `DeterministicPlanBuilder.BuildActivitySequenceAsync`: add Daily Review before step 1. In `DetermineVocabularyReviewAsync`, leave out words still in Daily Review.
- Add the queries to `IPlanBuildQueries`, with both forms: `EfPlanBuildQueries` and `DevicePlanBuildQueries`.
- Estimate 2 minutes for each returning word, 5 for the pick and 2 for the mix. Once a learner has five logged sessions, scale by their own times.
- **Room for the quiz.** A settled day is about 13 minutes of Daily Review plus 8 of input, which fills a 20-minute plan. Give the quiz whatever is left. If that is under 3 minutes, leave it out that day, but never on two plan days in a row; on the second day include it and let the plan run over. Otherwise due words would never be scored.

**Shared native**: `src/SentenceStudio.Native/Activities/DailyReview/` (new) for the presenter, contracts, text keys and automation IDs. Follow the presenter recipe in `NativeActivityCatalog.cs`, above all that Back always works during a slow AI call. Device rows go in `src/SentenceStudio.DeviceStores/ActivityTables/`.

**iOS and macOS**: `Views/Activities/DailyReviewComponent.cs` (new), registered in `ActivityPages.Create`. Reuse `ActivityParts`. The Study page is `Views/Dashboard/StudyBoardComponent.cs`.

**Android**: `AndroidSliceShell.DailyReview.Compose.cs` (new). The Study page is `AndroidSliceShell.StudyBoard.Compose.cs`.

**Web and MAUI**: `src/SentenceStudio.UI/Pages/DailyReview.razor` (new, `/daily-review`), `Pages/Index.razor`, `Shared/StudyGuidedCard.razor`, `Shared/StudyActivitiesCard.razor`. These also need an EF store for the web and a device store for MAUI.

**Recording**: `INativeVoiceAudio` captures and plays PCM on iOS and Android, but it was built for voice conversation. Use it if it can record without starting a conversation; otherwise add a small recorder interface beside it. The web needs a `MediaRecorder` script.

**Text**: English and Korean in `AppResources.resx` and `AppResources.ko.resx`. Take the English from the pictures and prototype, leaving out lines that begin "Prototype only".

**Rename**: the smart word list titled "Daily Review" becomes "Due Words" in `SmartResourceService.cs`. Change the title only. The stored type stays `DailyReview`, because row IDs are built from it. Rename existing rows on the server, which is a data change that needs the Captain's go.

## 7. Milestones

Each one is a small journey the Captain can use. Build and review it on Duo, bring it to the other clients, then stop for the Captain's review. Do the code review before device testing.

1. **Safe with new steps.** Unknown plan steps are skipped on every client. *Done when* a plan holding a made-up step opens on web, iOS, Android and MAUI with its other steps working.
2. **One word, tile only.** Tables, sync, choosing words, visits, and a session with recall, meaning, typing, a sentence, the mix and the finish screen. Opened from the tile, not in the plan. All Duo poses. *Done when* a word missed on day 1 is worked on day 2, returns on day 3, and its mastery, Known status and review date have not changed.
3. **In the plan.** The first Guided step, the Guided line, the quiz exclusion, the 8 minutes for input and the quiz rule. Turn this on only after milestone 1 is on every installed client.
4. **Forms.** The form rules, the three form steps, and Conjugation on its own.
5. **Speaking.** Record, play the example, play mine, skip.
6. **Add words, quick pass, and "Due Words".** Up to two added words and the end-of-plan offer.

## 8. Acceptance

**Rules (unit tests).** Ranking and ties; override is not a miss; a missed visit moves the next one to tomorrow; late visits; midnight and time zone change; more than five returning; nothing to review; the 8-minute and quiz rules; no Daily Review word in the planned quiz; session rebuilt the same from its saved state.

**No scoring (real PostgreSQL and SQLite).** Finish a full session, then rebuild scores. Every `VocabularyProgress` and `VocabularyLearningContext` row is unchanged.

**Learning Value Gate.** Write the six items `.squad/skills/learning-value-gate/SKILL.md` asks for, with one matrix row per step type. The objective: "Given a cue, the learner recalls a word they recently missed, recognizes and produces its conjugated forms, and uses it in a sentence, on several later days." Add cases to `.claude/skills/e2e-testing/references/`.

**Duo, by hand on a simulator, then on the phone with the Captain's go:**

| Check | Closed | Open, side | Open, upright | Partly folded |
|---|---|---|---|---|
| Study: tile, Guided line, quick pass card | Yes | Yes | Yes | Yes, in halves |
| Type an answer, miss it, type the right one | Keyboard up, no scrolling | Prompt beside field | Yes | Yes |
| Spot the forms | Yes | Side by side | Yes | Nothing on the hinge |
| Record, play back, skip | Yes | Yes | Yes | Yes, standing on a table |
| Change pose in the middle of each of these | Nothing lost | Nothing lost | Nothing lost | Nothing lost |

A repo note says simulators could not unfold (`docs/known-words-plan.md`), and another that Duo screenshots need `simctl io <udid> screenshot --display=1` (`docs/handoff-lilliput.md`). Try Device Hub in Xcode, which Apple recommends for poses. Whatever a simulator cannot show, list for the Captain to check on the phone.

**Every client.** Light and dark, English and Korean, largest text, offline, leave and resume, restart, VoiceOver or TalkBack, two learners. Then `scripts/feature-map.py` and `scripts/pr-evidence.sh`.

## 9. Yours to decide

Spacing, type sizes and symbols within the app's styles; how the closed Duo compresses while typing; the largest-text switch point; class names; and how work splits into pull requests. Record a layout departure in `docs/native-port-departures.md`.

Ask the Captain about anything that changes section 1, touches existing data, adds a dependency or needs UIKit.

## 10. More detail

- Clickable prototype: https://claude.ai/artifact/BHRxBqEG82zotUS2GkmaZ4. Its code is in `prototype/prototype-source.html`; the example words, feedback text and step order are in the script at the end. It shows a phone and a computer; the pictures here replace it for layout.
- Research and reasoning: https://claude.ai/artifact/KiCdk8wtMBVEenHSntEBS3. You should not need it to build.
