# Vocabulary Quiz: what the learner learns

The items of `.squad/skills/learning-value-gate/SKILL.md` for the redesigned quiz. The redesign changes what is shown
after an answer. It does not change which words are asked, the directions, the prompts, the answers or the scoring.

## 1. Learning objective

Given a word in one language, seen, heard or pictured, the learner recognizes or writes it in the other, and after a
mistake sees what they answered beside what is right before going on.

## 2. Language roles

"Target" is the language being learned, "native" the learner's own.

| Direction | Prompt | Answer | Target language | Verdict |
|---|---|---|---|---|
| Target to native | target word, read | choose or type, native | read, meaning recalled | ship |
| Target to native | target word, heard ("Play again") | choose or type, native | heard, meaning recalled | ship |
| Target to native | target word with its picture | choose or type, native | read or heard | ship: no toggle hides the target word without its sound |
| Native to target | meaning, read or heard | choose, target words by letter, each heard | word recognized by ear | ship |
| Native to target | meaning, read or heard | choose, target words (sound off) | word recognized | ship |
| Native to target | meaning or picture | type, target | word written from memory | ship |
| Any | target word | write a sentence, target | word used | ship |

A native prompt with native answers cannot be built: the answers are always the other side of the prompt
(`VocabQuizSourcePolicy.CreateMultipleChoiceOptions`), and a turn whose prompt cannot be shown is refused
(`NativeQuizModality.CanPresent`).

## 3. What the learner does

Choosing: recognition. Typing the word: production. Typing the meaning: recall of meaning. Retyping a missed answer:
copying with attention to the marked part; it is never scored. Use it in a sentence: free production, graded for the
use of the word.

## 4. First use and empty states

- There is no start screen: the quiz opens on its first question.
- A saved run is offered again, with the question it goes on from.
- No words left: the totals, and fresh words or the end.
- Every word already known, no words, or nothing that can be asked: a message that says so.

## 5. Answer leakage

- What the other choices are in the other language, and a word that was only heard, are not in the state before the
  answer (`NativeQuizState.Asked`, `NativeQuizChoice.Other`), so no text, name or automation ID can hold them.
- Choices that are heard are called by their letters until they are answered.
- An answered choice does not show its other language. The choices come from the whole of the learner's words here, so
  their meanings can be asked later in the same round, and a word read a minute earlier would count as recalled. Only the
  word that was mixed up with this one is named, because that is the mix-up to clear.
- "How well you know this word" names no meaning and no answer.
- A sample sentence is in the target language only, and only for a target-language prompt.
- Sam is told that the answer is hidden (`NativeSamScreen.Quiz`).

## 6. Feedback

- A wrong choice stays until Next, with the word whose meaning was chosen. A right one goes on after the learner's own
  delay.
- A wrong typed word stands over the right one with the part that differs marked. A meaning is marked whole, because
  its letters say nothing about what was mixed up.
- The summary names the missed words and what was answered to each, says that they come back in a later round only for
  those that do, and mentions tomorrow's Daily Review only when its rule can take them.
- In a sentence only the changed part is marked. When the word was well chosen but its form is one of the things to
  change, it says that the word was used well, not that the form is right.
