# Activities redesign: the shared screens

Vocabulary Quiz, Cloze, Writing, Translation, Word Association and Describe a Scene take the look of
Daily Review (`docs/daily-review-plan.md`). The Captain's plan and pictures are outside the repository, in
`~/work/sstudio-activities-redesign-2026-12/activities-redesign/`. It is built in milestones, and each one
is shown to the Captain before the next.

## Milestone 1: the pieces, taken out of Daily Review

Daily Review draws with these pieces and looks and behaves as before. An activity gives them its own
automation IDs, texts and actions; none of them reads an activity's state.

| Piece | iOS and macOS (`Views/Activities/`) | Android (`AndroidSliceShell.*.Compose.cs`) | Web and MAUI (`Shared/Activities/`) |
| --- | --- | --- | --- |
| Panes for every pose, a step, buttons side by side | `ActivityScreen.cs`: `Practice`, `Plain`, `Pair` | `ActivityScreen`: `RenderActivityScreen`, `ActivityPair` | `.practice-*` in `app.css` |
| Start and finish on the theme's colour | `ActivityScreen.Chapters.cs`: `Chapter`, `Message`, `Under`, `ChapterButton` | `ActivityScreen`: `ActivityPage` with `Chapter`, `ActivityMessage`, `ActivityUnder`, `ActivityChapterButton` | `ChapterScreen` |
| Typing line | `TypingLine.cs` | `TypingLine` | `TypingLine` |
| You wrote / Correct / Type it | `AnswerParts.Missed` | `AnswerParts`: `MissedAnswerRows` | `AnswerRows` |
| Sentence over its corrected one | `AnswerParts.Corrected`, `.Sentence` | `AnswerParts`: `CorrectedSentence`, `PlainSentence` | `SentenceRows` |
| Choices before and after answering | `AnswerParts.Choices` | `AnswerParts`: `AnswerChoices` | `AnswerChoices` |
| Right or wrong, and why | `AnswerParts.Verdict` | `AnswerParts`: `VerdictLines` | (Daily Review's `StepExplained`) |
| Round sound button | `AnswerParts.Circle` | `AnswerParts`: `HearButton` | `.practice-circle` |
| A word in squares | `WordSquares.cs` | `WordSquares` | `WordSquares` |

The rule for where the two groups go is `NativeAdaptiveLayout.ActivityLayout` with the `Activity*` widths
beside it. iOS adds what only it knows: the hinge from the system and the height of a phone on its side.

## Milestone 2: the graders and the marks in a sentence

- **The reply.** `GradeResponse` also carries `corrected_sentence`, `sentence_meaning` and, for a scene,
  `look_at`, `true_sentence` and `true_sentence_meaning`. They are `[NotMapped]` and optional: an older
  server leaves them out. The API has to be deployed before an app that uses them.
- **`SentenceComparison`** marks only the part of a word that changed (약속[을], 약속[에]). When more than
  half of the longer word differs the whole word is marked. `Places` says how many things there are to change.
- **`SentenceCorrection`** decides what to show. A correction that is missing, has a note in it or is mostly
  another sentence is not shown as one; the recommended sentence is then a suggestion with nothing marked.
  With nothing to change, a different recommended sentence is another way to say it.
- **Daily Review** uses both. A sentence that used the word well now shows its correction even at 100%
  accuracy, because accuracy only means that it would be understood.
- **Scene, for milestone 8:** a change to the sentence comes before `look_at`, since the grader often answers
  "nothing" or "picture" beside a sentence it corrected.

### The model check

46 learner sentences over the three prompts (correct, wrong particle, ending, word or spelling, several
mistakes, English mixed in, not true of the picture, two in German), 4 to 7 runs of each, through the API of
an isolated stack with the real model. The sentences, scripts and replies are in
`~/work/sstudio-activities-redesign-2026-12/grader-check/`. Changes are points out of 100 against the old
prompts on the old server, with twice the standard error.

| | Accuracy | Fluency | Words used right |
| --- | --- | --- | --- |
| The old grader against itself: Writing and quiz | -1.9 ± 1.8 | -0.6 ± 1.4 | +0.7 ± 1.9 |
| New: Writing and quiz | -1.8 ± 1.4 | -1.2 ± 1.0 | +0.1 ± 1.6 |
| New: Translation | -2.2 ± 1.9 | +1.3 ± 2.4 | -0.1 ± 1.1 |
| New: Scene | +3.8 ± 3.3 | +1.1 ± 0.7 | -0.7 ± 1.6 |
| Old app on the new server: Writing and quiz | -4.3 ± 1.4 | -1.8 ± 1.4 | +0.3 ± 1.7 |
| Old app on the new server: Translation | -2.0 ± 1.6 | -1.5 ± 1.8 | -0.7 ± 1.4 |
| Old app on the new server: Scene | -0.6 ± 3.3 | +0.2 ± 1.0 | -1.6 ± 1.8 |

- Replies at 80 or more, which is what makes an activity row correct: 61% before, 63% new, 59% for an old
  app on the new server.
- Correct sentences left as they were: 89 of 90. Mistakes put right: 131 of 140. It never noticed 싶는데 for
  싶은데, and the old grader gave that 100% too.
- What to look at again, with a correction coming first: 62 of 65.
- Time: 5.6 seconds in the middle, 5.2 before.
- Word Association: the same points for all 20 entries in three runs, with reasons of 4 to 11 words in place
  of 8 to 25.

Two things to know when a prompt changes. What a `[Description]` says reaches apps that are already
installed, whose prompts are older: "in the learner's own language" on an existing field turned half of their
explanations Korean. And long descriptions of the new fields lowered the scores, so the rules are in the prompts.

## Milestone 3: the Vocabulary Quiz

What the learner sees is in the plan's `sheet-quiz.png`; the learning gate's items are in
`docs/vocab-quiz-learning.md`. The rules and the wording are shared code, in
`src/SentenceStudio.Shared/Services/VocabQuiz/`, because the web page has its own quiz logic:

- **`VocabQuizRound`**: the first wrong answer to each word in a round, which words count as missed, one mark for
  each question, and that a wrong choice waits for Next.
- **`VocabQuizText`**: the question, the verdict, the summary, how well a word is known, and a graded sentence.
- **`VocabQuizWordFacts`**: the facts behind "How well you know this word", with the reason the word is chosen or typed.

The first wrong answer is saved with the run (`wrongAnswer`, `docs/activity-session-format.md`), so it is in the
summary after leaving and coming back. A run saved by an app that does not keep it shows the missed word alone.

`NativeQuizState` carries what the native screens need and nothing early: `Asked` and each choice's `Other` are null
until the question is answered. `MissesComeBack` is true when the quiz is from the plan or a step of today's
plan is finished, which is when Daily Review takes the misses.

The quiz adds two things to the shared pieces: the plain list of choices (`AnswerParts.Listed` on iOS), which Cloze
uses next, and the Next button that fills during the delay.

**Nothing moves when a choice is answered**, in the quiz and in Cloze (`ActivityScreen.Steady` on iOS). A choice keeps its
size, its text and a place for the check or cross; the button's place is kept before there is a button; the title has one
size and room for what replaces it. In two panes the word begins at a fixed height and the explanation is at the foot. In
one column the choices stand on the buttons and the explanation fills the space over them.
A sample sentence opened before the answer is the same piece, in the same place, as the one shown after a right answer.
A picture that only a right answer brings, and its Show image button, stand with what is said of the answer, small in one
column; a word that was heard keeps its large button and takes the place of the button's label. At the largest text sizes
in one column the lines about a wrong Cloze choice still push the choices down, because the page is already full.

Group headings in the finish lists are bands (`ActivityScreen.Group`), and the lists begin at the top. A plain load is a
spinner in the middle; where the AI writes sentences, Cloze shows the coming screen in outline and Translation its panel.

## Milestone 4: Cloze

What the learner sees is in the plan's `sheet-cloze.png`; the learning gate's items are in `docs/cloze-learning.md`.
The rules and the wording are shared code, in `src/SentenceStudio.Shared/Services/Cloze/`:

- **`ClozeSentence`**: the sentence with its blank, and the sentence with something else in the blank.
- **`ClozeRound`**: which answer is right (a typed one may have another particle, a choice may not) and a mark for
  each sentence.
- **`ClozeText`**: the question, the verdict, what differs and the finish.

Only the first answer to a sentence is recorded and counted. Typing the word again records nothing. A round is not
saved: leaving ends it, as before.

The marks and the filling Next are now pieces that the quiz and Cloze share (`RoundParts.cs` on iOS). Cloze uses the
quiz's delay and its setting. At large text the line to type on is brought into view after a miss, in the quiz too
(`ActivityScreen.Reveals`).

The arrows are gone: a sentence is left by answering it, and an answered one is in the finish.

### On the web and in MAUI

`Pages/Cloze.razor` follows the shared `ClozeRound` and `ClozeText`. The pieces the quiz page added are now in
`Shared/Activities/` and both pages use them: `RoundProgress`, `TypedWord`, `AnswerExplained`, `NextButton` (fills during
the delay) and `CheckButton`. `HearButton` is new: it plays a sentence from the learner's clip cache, and taking it off
the screen stops the sound. The page opens in the live page only, so a prerender neither waits for the AI nor asks it twice.

## Milestones 5 to 8: Writing, Translation, Word Association, Describe a Scene

What the learner sees is in the plan's `sheet-*.png` pictures; the learning gate's items are in
`docs/sentence-activities-learning.md`. The rules and the wording are shared code, which the native presenters and the web
pages both call:

- **`Services/Sentences/WrittenSentence`**: a sentence and what the grader made of it. Its `Verdict` decides what is shown.
- **`SentenceText`**: the feedback (title, reason, the lines to compare, scores) and the finish (message, what to remember,
  averages, the sentences in groups). `WritingText`, `TranslationText` and `SceneText` add what only they ask.
- **`TranslationTiles`**: which tiles are used follows from what is on the line, so editing the line and tapping a tile
  never disagree.
- **`Services/WordAssociation/AssociationText`**: points, the checked answers and the finish.

| Piece | iOS and macOS | Android | Web and MAUI |
| --- | --- | --- | --- |
| Feedback and finish | `SentenceParts.cs` | `AndroidSliceShell.SentenceParts.Compose.cs` | `SentenceFeedback`, `SentenceFinish` |
| Words to tap | `WordChips.cs` | `AndroidSliceShell.WordChips.Compose.cs` | `WordChips`, `WordChip` |

What happens where the plan left it open:

- **Writing:** Finish is also on the writing screen while the line is empty, once there are three sentences.
- **Translation:** "Skip this sentence" stands in Check's place while the line is empty, and beside Check after a failed
  check. A skipped sentence has no mark and is not in the finish.
- **Word Association:** an answer the grader left out stays on the line's screen and can be checked again.
- **Scene:** "Look closer" goes back to the whole picture and keeps what is typed. A picture chosen in the gallery after
  sentences were written waits behind the finish, as "Another picture" does. A deleted picture's sentences go to the finish too.
  "Another picture" with only one picture says so.
- **At large text** on a phone the line stays over the keyboard with the main button alone; the other button is there again
  when the keyboard is put away.
