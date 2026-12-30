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

## Built with the activity that needs it first

Daily Review has none of these, so there was nothing to take out: the Next button that fills during the
delay (quiz), suggested words (Writing), word tiles (Translation), the list of checked answers (Word
Association) and the picture beside the work (Scene).
