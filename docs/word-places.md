# Word places

Which texts hold a word, so that moeum can say "You've met it in 3 places" ("You again?"). This is the data behind
that step of Daily Review (`docs/daily-review-plan.md`, "You again").

A place is a link between a word and a resource (`ResourceVocabularyMapping`). The sentence is not stored: the
finder reads it from the text when it is shown.

## The finder

`src/SentenceStudio.Shared/Services/WordPlaces/`: `WordPlaceFinder.For(words, language).Find(transcript)` gives, for
each word in the text, the first sentence that has it (as `ReadingLayout` shows it), where that sentence starts in the
transcript, and where the form is in the sentence. It is pure and NativeAOT-safe, so a device can use it to show
places. It makes no links there.

**A wrong place is worse than a missing one**, so what cannot be told is left out.

- **Korean.** A token is a word only when all of it is the word and endings or particles from closed lists.
  - Verbs and adjectives: the spellings `KoreanFormRules` gives the stem, its irregulars included, and the endings in
    `KoreanWordForms` (익숙해졌어요, 익숙한, 도와요, 들으면). 주다 and 보다 may be written to a verb, 지다 to an adjective. A stem
    whose class is not known is found only where every class is spelled the same (-고, -지만).
  - Nouns: with particles that fit the last sound (집을, 학교에서는), 이다, and 하다 or 되다 after two syllables or more.
  - One syllable: fewer particles and endings, and alone mostly only before a word that shows what it is
    (볼 수, 간 적).
  - `KoreanLookAlikes` lists what spelling does not tell: words with several meanings (배, 눈, 다리, 쓰다 are not looked for;
    말 is, when its meaning is "word"), tokens that are another word (하지만, 가지, 나는), and common verbs that share
    forms (사는 is 살다 and 사다). The lists are reviewed by hand, like those of `KoreanFormRules`.
  - Grammar words look like content words, so they are listed as a group: 것 as it is spoken (게 is no crab, 건데 no 걸다),
    말다 said politely (아프지 마시고 is no drinking), particles standing alone (와, 하고), and the parts of a phrase that
    take no particle (안 하다 is not in 안에서 하는). Each rule is as narrow as its mistake: 아버지 마시는 커피 is still drinking.
  - To check the lists, run the finder over real texts and read what each short word was found as, with the sentence.
    A mistake in a grammar word repeats in every text, and a single example rarely shows its kind.
- **Other languages.** Whole words in any case, and terms of several words that stand together. An inflected form is found
  only when it is the term or the lemma. A stored article (der Hund) is left off. Languages without spaces
  (Japanese, Chinese) have no whole words, so next to nothing is found.
- **Two words for one form.** The longer one is meant (공부하다 before 공부); otherwise neither. Copies of one word (one spelling,
  a shared meaning) are all found. An inflected entry (먹었어요) is found by its spelling, and by its lemma when no
  other entry fits.

5,000 words against a text of 50,000 characters take about 50 ms (Lilliput, Release: about 20 ms to make the finder, 15 to 35 ms to
read the text).

Known misses: honorific words (드시다 for 먹다), 지다 after a verb (만들어졌어요), compounds (사과나무 for 사과), words written
together (잘먹었어요), grammar patterns (-고 싶다), two terms in one entry (보다/봐요), a resource without a language.
Known mistakes it can still make: a verb with several senses in one spelling (나다, 보다) found in another sense than the
learner's.

## Linking

`WordPlaceLinks` (`src/SentenceStudio.Data.Ef/Data/`), on the server only:

- **A text comes in or changes**: the owner's words of its language in it are linked.
- **A word comes in, or gets another spelling, lemma or language**: it is linked to the owner's texts that hold it.

The web, imports, Sam and the workers save through EF Core: `WordPlaceLinkInterceptor` notes what a save writes and links
after it is committed, on a connection of its own. A device's push does it in its repairs (`DeviceSyncRepairs`). Text
written with `ExecuteUpdate` calls `WordPlaceLinkInterceptor.TextWrittenAsync`. A failure is logged and the save
stands; that text is then linked by its next edit or by the pass below.

It only adds links. It never makes a word, never links a smart list, My Words or another learner's word, and never puts
back a word the learner took out of the resource. (A link taken away before link times were kept, `AddSyncChangeTimeTriggers`, left no trace and can come back.) An edit
that removes a word from a text leaves its link. One save
reads at most 2,000,000 characters of texts, newest first.

## The pass over what is there

Texts from before this are linked by `WordPlaceBackfill`, at the API's start, inside the startup lock. **It is off.** Setting
`WordPlaces:Backfill` (environment variable `WordPlaces__Backfill` on the API):

| Value | What a start does |
|---|---|
| `Off` (default) | nothing |
| `Count` | logs how many links it would make ("Word places (Count): ..."), writes nothing |
| `Link` | makes them, and marks each text as read (`SyncFieldTime`, column `WordPlaces`) |

It goes learner by learner, one transaction per text. `WordPlaces:CharactersPerStart` (10,000,000) bounds one start; the
next goes on after the marked texts, and with every text marked it does nothing. In production: `Count`, read the log,
then `Link` with the Captain's go, then `Off`. To undo it there is no switch: the links it made are ordinary links.

## What links change

More words in a resource: its word count, its quiz, its share of Known words, which resource a plan picks (more words
score higher) and Sam's topics. A word's source, and so its colour, is that of its oldest resource
(`WordSources.OfWord`), so it can change. A word found in a text stays in My Words as well.
