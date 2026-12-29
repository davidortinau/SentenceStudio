# Daily Review and Conjugation: what the learner learns

The six items of `.squad/skills/learning-value-gate/SKILL.md`. The rules are in
`src/SentenceStudio.Shared/Services/DailyReview/`; every client runs the same ones.

## 1. Learning objective

Given a cue, the learner recalls a word they recently missed, recognizes and produces its conjugated
forms, and uses it in a sentence, on several later days.

## 2. Language roles

"Target" is the language being learned, "native" the learner's own. There is no direction setting,
no photo and no toggle that hides text: each step has one fixed prompt and one fixed answer.

| Step | Prompt | Audio | Answer | Target language | Verdict |
|---|---|---|---|---|---|
| Recall | native meaning | none until answered, then the word | typed, target | produced from memory | ship |
| Meaning | target word | the word | choose, native | read or heard, meaning recognized | ship |
| Which word is it a form of | target conjugated form | the form | choose, native (the word's dictionary meaning) | form read back to its word | ship |
| What changed | target word and four of its forms | the word | none | explained exposure | ship: always followed by two steps that ask for the forms |
| Spot the forms | target word | the word | choose, target forms | forms told apart from a look-alike's or from misspellings | ship |
| Type a form | target word and target ending | the word; once answered, the form | typed, target | form produced | ship |
| Say it | target phrase, with its meaning | exactly the phrase shown | spoken aloud, target | spoken, compared by the learner | ship; can be skipped, never graded |
| Sentence | target word | the word | typed, target | used in a new sentence | ship |
| Mix, verb or adjective | target word | the word | choose, native | meaning recognized | ship |
| Mix, other words | native meaning | none until answered | choose, target | word recognized among target words | ship |
| Offer | no question | | | | not a question |

A native prompt with native choices cannot be built: `DailyReviewSteps.Choice` takes both the prompt
and the options from one flag (`asksWord`), so one side is always the target language. With fewer
than two usable wrong choices a choice step is left out, or becomes Recall in the mix.

## 3. What the learner does

Recall and Type a form: production of a form from memory. Meaning, Which word is it a form of, and Mix:
recognition. Spot the forms: discrimination of forms. Sentence: free production, graded for use of
the word. Say it: spoken imitation of a heard model.

## 4. First use and empty states

- No plan finished yet, or nothing missed: the plan has no Daily Review step. The tile opens a page
  that says there is nothing to review and why, and leads back to Study.
- First day with misses: one word to work on, starting with its meaning and then its forms.
- Nothing returning is named before it is recalled. The start screen, the tile, the Guided line and
  their accessible names give counts only.
- Conjugation with no Korean verb or adjective it is sure of says so. Languages other than Korean
  have no form rules, so Daily Review there has no form steps and Conjugation shows its empty state.

## 5. Answer leakage

- A Recall or native-prompt mix step has no audio until it is answered, so the button's accessible
  name cannot give the word away (`NativeDailyReviewPresenter.AudibleText`).
- Wrong choices never share a meaning with the right one, and a form that also belongs to the other
  word is never a wrong choice (들었어요 is a form of 듣다 and of 들다).
- Sam is told what is asked and that the answer is hidden (`NativeSamScreen.DailyReview`).
- Forms come from written rules, never from AI. AI writes a phrase around a rule-made form, and it
  is used only when it holds that form unchanged.

## 6. Acceptance cases

`.claude/skills/e2e-testing/references/daily-review.md`.

## What it never does

No answer here changes mastery, Known status or a review date. Answers are kept in their own table,
`DailyReviewAnswer`, because score rebuilds replay every `VocabularyLearningContext` row.
