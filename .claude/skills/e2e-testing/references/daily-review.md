# Daily Review and Conjugation E2E tests

Rules: `docs/daily-review-plan.md`. Learning matrix: `docs/daily-review-learning.md`.
Routes: web `/daily-review` and `/conjugation`; native tiles `native.study.tile.daily-review` and
`native.study.tile.conjugation`; controls start with `native.daily-review.`.

## Data

A Korean learner with, on the day before (the learner's own day): one finished plan step; two wrong
`VocabularyLearningContext` answers on one verb (듣다) and one each on two other words. Three
`DailyReviewWord` rows whose `NextVisitOn` is today. At least three more words, so choices can be built.
A session stack has stand-in AI and no speech: every sentence comes back as wrong and audio shows a
message. Use a real model for the sentence and phrase rows.

## Study

| Step | Verify |
|------|--------|
| Open Study with a 20-minute plan | Daily Review is step 1; the Guided card says "3 words returning, 1 to work on"; no word is named, also not in accessible names |
| Look at the steps past the study time | Their numbers are muted, they open, and "min to go" and the step count leave them out |
| Open the step past the study time and leave without answering | No dialog |
| Answer once and leave; or finish a round | A dialog offers the study time that plans the step, over Study or over the summary; not again that day, and not for 14 days after Keep |
| Take the longer study time | Saved at once; today's plan is made again on Study, finished steps stay finished, only this language's study time changed |
| Finish every step after missing words today | "words gave you trouble today" card; Quick pass asks up to three; Not today hides it for the day |

## Session, one row for each kind of step

| Step | Do | Verify |
|------|----|--------|
| Start | Open it | What comes first is large and has the button; no word is named and nothing looks like a field |
| Start | Leave in the middle and open it again | "Pick up where you left off", then the same step with the same text |
| New word, first question | Different word | The other candidates; after the first answer it is gone |
| Recall | Miss it | What was typed stands over the answer, the syllables that differ marked; the answer is typed once under them with the keyboard still up; "I was correct" is offered; no audio before the answer |
| Type a form | Type 고라요 for 골라요 | One syllable marked, the rule for 르; for 골랐요 no rule |
| Sentence | Leave the word out, then check the same text again | First it is sent back and nothing is counted; the second time it is graded |
| Sentence | Use a changed form (이 일에 익숙해졌어요) | Right, or "could not be graded"; never wrong for the form |
| Meaning, then a form | Miss the form | What changed, Spot the forms and Type a form follow; hitting it skips them |
| Spot the forms | Choose some wrong ones | Right ones are marked by symbol or words, not only colour |
| Say it | Play, record, play mine, skip | The audio is exactly the phrase shown; the recording is gone on the next step |
| Sentence | Write one that says something wrong (지난 주에 여행 갈 거예요) | Still right for the word, with the corrected sentence under it and the changed words marked |
| Offer | Add a word | It gets its own turn, then the offer comes back without it |
| Mix | Miss a form in the word's turn | The same form is typed again in the mix |
| Finish | Put the missed form right | "You fixed 골라요 today", first try over the mix, a known word that changes the same way, when each word comes back; the plan step is done and Next opens the next one |
| Finish | Offline, or with stand-in AI | The rules' own words; nothing waits longer than 15 seconds |

Leave in the middle of a typed answer, restart the app, and open it from the other place (plan or
tile): the same step with the same text. Change the pose of a foldable in the middle of a step.

## Conjugation

Each word's forms are recognized, then typed. A word coming back in Daily Review is not used.
Nothing is written except minutes.

## Database

```sql
select "Kind","Step","WasCorrect",count(*) from "DailyReviewAnswer" where "UserProfileId"=:owner group by 1,2,3;
select "VocabularyWordId","VisitsDone","NextVisitOn","MissedStep","CompletedAt" from "DailyReviewWord" where "UserProfileId"=:owner;
-- The same before and after a whole session:
select count(*), sum("TotalAttempts"), sum("MasteryScore"), max("NextReviewDate") from "VocabularyProgress" where "UserId"=:owner;
select count(*) from "VocabularyLearningContext";
```
