# Cloze: what the learner learns

The items of `.squad/skills/learning-value-gate/SKILL.md` for the redesigned Cloze. The redesign changes what is shown
after an answer. It does not change the sentences, the choices, which answers are right or the scoring.

## 1. Learning objective

Given a sentence in the target language with a word missing, and what the sentence means, the learner writes or picks
the word in the form the sentence needs, and after a mistake sees their answer against the right one before going on.

## 2. Language roles

| Way | Prompt | Answer | What is practiced | Verdict |
|---|---|---|---|---|
| Type | target sentence with a blank, its meaning in the native language | type, target | the word and its form, written from memory | ship |
| Choose | the same | choose, target words in a form | the word that fits, recognized | ship |

No state asks in the native language and answers in it: the answer is always a word of the target sentence.

## 3. What the learner does

Typing: production in context. Choosing: recognition in context. Typing a missed word again: copying with attention to
the marked part; it is never scored. Hearing the sentence, once answered: listening to the word in place.

## 4. First use and empty states

- There is no start screen: it opens on its first sentence.
- No words, or no sentence that could be used: a message that says so, and the way back.
- Sentences that could not be written: an error, never an empty round.

## 5. Answer leakage

- The blank has one width for every word, so it does not say how long the word is.
- A sentence whose word cannot be blanked is dropped.
- The sentence can be heard only once it is answered; nothing is fetched before.
- Sam is told that the answer is hidden (`NativeSamScreen.Cloze`).

## 6. Feedback

- A wrong choice stays until Next, with the learner's choice shown in the same sentence. A right one goes on after the
  delay set for the quiz, and not while the sentence is being heard.
- A wrong typed word stands over the right one with the part that differs marked, and is typed again.
- An answer that differs only in its particle is right, and the form that stands in the sentence is shown.
- The finish lists each missed sentence with its meaning and what was typed or chosen, to be read once more.
