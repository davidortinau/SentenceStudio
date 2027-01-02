# moeum

moeum (모음, "gathering") is the new look and the mountain of the learner's words. The plan and its pictures
are outside the repository, in `~/work/sstudio-moeum-2026-12/`. It is built in milestones, and each one is
shown to the Captain before the next. This page records what each did and where it differs from the plan.

## Milestone 1: the theme, its fonts and the icons

moeum is the eleventh theme, `moeum`, in dark and light, chosen like the others. The default theme and the
values of the other ten are as before.

| What | Where |
| --- | --- |
| Name, main colours, web fonts | `src/SentenceStudio.Contracts/Theme/ThemeCatalog.cs` |
| Every colour of the native apps | `src/SentenceStudio.Native/Features/Settings/NativeThemeColorTable.cs` |
| Every colour of the web and MAUI, and what Bootstrap colours itself | `src/SentenceStudio.UI/wwwroot/css/app.css`, two sections named moeum |
| iOS buttons and faces | `src/SentenceStudio.Native.iOS/Styling/ThemeAppearance.cs` |
| Android roles and faces | `AndroidThemeTokens.cs`, `AndroidVisualTheme.cs`, `AndroidThemeFonts.cs` |

`NativeThemeColorTableTests` compares the native table with the CSS, so the two cannot part.

### Colours the plan does not give

The page, card, line, text, orange and green are the plan's. These were chosen for it. The numbers are the
contrast with the page and the card.

| Role | Dark | | Light | |
| --- | --- | --- | --- | --- |
| Danger | `#FF7488` | 7.3, 6.4 | `#B5173A` | 6.4, 5.7 |
| Warning | `#FFC94D` | 12.4, 10.8 | `#B07000` | 3.9, 3.5 |
| Info | `#9CC4E4` | 10.3, 9.0 | `#2F6690` | 5.9, 5.3 |
| Accent | `#FF9FC6` | 10.0, 8.7 | `#B82F66` | 5.5, 5.0 |
| Secondary | `#A06F57` | 4.4, 3.9 | `#8F5F49` | 5.2, 4.6 |
| Tertiary text | `#B8937F` | 6.8, 5.9 | `#7C5946` | 6.0, 5.3 |
| Secondary background | `#2A1107` | | `#FFF4EA` | |
| Raised surface | `#43200F` | | `#FFDDC6` | |
| Word lists (source) | `#9A7BFF` | 6.0, 5.2 | `#5A2BA8` | 8.6, 7.7 |

The alerts, as fill, text and line, with the contrast of the text on the fill:

| Alert | Dark | | Light | |
| --- | --- | --- | --- | --- |
| Success | `#0D2A1C` `#8FE6B9` `#2C6B4A` | 10.4 | `#DDF2E4` `#0A5534` `#9FD4B5` | 7.6 |
| Danger | `#3D0C16` `#FFB0B8` `#8C2F40` | 9.6 | `#FDE0E3` `#8A0F2C` `#EDA9B4` | 7.8 |
| Info | `#1C2630` `#B5D6EC` `#3B5568` | 10.1 | `#E4EEF5` `#1D4866` `#A9C6DA` | 8.2 |
| Warning | `#3A2A05` `#FFD978` `#8A6914` | 10.2 | `#FFF0C7` `#6B4700` `#E6C777` | 7.3 |

Text on a fill: `#2A0F05` on orange (7.2), on dark mode's green, red, yellow and blue (6.9 or more); white on light
mode's green, red and blue (6.1 or more); black on light mode's warning (5.2).

Below 4.5 for text or 3 for a line or an icon, and left as they are, because the app never corrects a
theme's colour:

- The line: dark 2.2 on the page, 1.9 on a card; light 1.9 and 1.7. It outlines fields and buttons.
- Orange as a fill on the light page (2.4) and card (2.2): a mark for a right answer in a round, a switch.
- The alerts' lines, all but dark mode's warning.
- White on dark mode's secondary (4.3): the "Unknown" badge on the web.

### Three places that take another colour than their neighbours

- **Orange text in light mode** is `#B23A0A`. The table had a role for it, which iOS used; the web now has
  `--ss-primary-ink` and Android `PrimaryText`. On Android Material's own primary is this one, because text
  buttons, fields and progress draw with it, and a filled button is made with `Filled`, which gives it the
  button's orange. The other themes keep their primary in all of these places.
  A round one is `FilledIcon`, because the facade's own takes no colours. On iOS what is written on a red
  button is `ProminentDangerText`, and a swipe action, whose label the system draws white, has `SwipeFill`.
- **Tiles on Study** are the page's colour in light mode and the raised surface's in dark (`TileSurface`,
  `--ss-surface-tile`).
- **What is selected** is the button's orange with dark text on Android (tab, segment, chip) and on the web
  (menu, switch, check box). The tab bar of iOS is the system's: its icon takes the orange.
  Material draws the unfilled part of a slider with the same role, so that takes the line's colour (`Track`).

### The source colours

`NativeThemeColorTable.Sources` and `--ss-source-*` hold one light and one dark set for every theme: drama,
reading, class, audio, app, list, and unsorted, which is the theme's quiet text. Milestone 3 draws with them.
Lists
have the blue of other apps, as the design has five colours ("Other apps and lists"); their names and counts stay apart.

### Fonts

Bricolage Grotesque ExtraBold for large headings and large numbers, Instrument Sans in four weights for the
rest, both under the SIL Open Font License, as the static files of their makers' repositories
(`font-provenance.json` in the iOS head has the commits and hashes, `Licenses/` the licences).

- iOS has the files; Android takes the same ones from the iOS head's folder; the web and MAUI have WOFF2
  copies in `src/SentenceStudio.UI/wwwroot/fonts/`, so MAUI needs no network for them.
- "Large" is 22 points and up. Smaller headings are Instrument Sans, as in the pictures.
- Neither has Korean. The iOS app and the web and MAUI carry Noto Sans KR in five weights; a browser fetches a weight (650 kB) only when
  a page shows Korean in it. Nothing is asked of Google any more.

- Neither has Korean. That is Noto Sans KR at the weight of the text ("The design itself" below).

### Icons

Study is a mountain in every theme: `mountain.2` on iOS, `ic_mountain` on Android, `.ss-icon-mountain` on the web
and in MAUI, where Bootstrap Icons has none. Settings was a toothed gear on all of them and stays.

### Not as in the plan

- The plan's contrast test is not there. The numbers are above.
- The titles in the navigation bar of iOS are the system's size and take Instrument Sans.
- On Android a member the Compose package calls by name needs a keep rule, or only Release fails: the fonts
  needed one for `FontStyle` (`proguard-compose-jni.cfg`).
- Android's Guided card keeps its two icons in the text's colour, as in every theme.

## Milestone 2: Study and the Library, met and known, Add Word

Built for iOS, with every rule the other clients need in shared code. No schema change.

### Met and known

**Met** is every word the learner has in the language they study: recorded to them, in a resource or not,
practised or not. **Known** is `VocabularyKnownRule`, in the learner's learning mode. A word is in a language
as `TargetLanguageScope` says: by its own language, or, when it has none, by a resource of its owner that is
not a smart list.

| | Server | Device |
| --- | --- | --- |
| The rule | `VocabularyWordOwnership.MetBy` | `DeviceStoreAccess.MetWord` |
| Study's header | `GetVocabSummaryCountsAsync`, summed by `VocabProgressSummary.Met` | the same, `DeviceVocabularyProgressStore` |
| The Library's Vocabulary count | `VocabProgressSummary.Met`, and the mountain's own number when it is read | `NativeLibraryCounts` (`DeviceProfileReads`) |
| The Vocabulary list as it opens | the `language:` filter (`TargetLanguageScope.IsWordIn`) | the same, `VocabularyFilterState` |

- Before, the header left out a word in no resource, and the Library counted every language.
- New, Learning, Review and Known split the met words: each word is in one. So a word in no resource can be
  counted under Review although it is never due: what is due still asks for a resource (`GetDueVocabularyAsync`
  and the plan are as they were). Only Sam reads these parts; his word search already counted so.
- Progress of a word that is not the learner's, or is in another language, counts nowhere (the Brot tests).
- Sam's `TotalWordCount` is the same number, so it now equals `VocabularyScreenWordCount`.

`DeviceMetWordsTests` holds the three counts together in three languages for two owners.

### Study

- The header has "1,284 met" beside an open ring and "376 known" beside a filled dot, and the accuracy on the
  next line. One element, read out as one sentence. With no right answer in seven days there is no accuracy line.
- No text under 17 points, in every theme: `AppController.PageStyle` is the style with that floor
  (`AppStyle.Readable`), and the pages of `Views/Dashboard` and `Views/Library` use it. Other screens' roles
  keep their sizes. Bold stays bold; both text size settings still apply.
- A tile's name is now 17 points, so a tile needs 118 instead of 104. This gives four columns on an opened
  Duo and two on a phone, as in the pictures, and one where two would cut a word. In very large text the
  cards and the activities are under each other on a wide window too (`StudyBoardSideBySide` with the text size).
- A plan step's mark is a ring with its number, filled from the bottom as the step goes on and solid when it is done.
- The counts are read again on coming back to Study, without reloading the plan. A read that fails keeps the last ones.

### The Library

- **Add Word** is first in Quick add. It opens the form Vocabulary's plus opens, over the page that is open or
  over none, and Add, Cancel and Back return there. It has its own browser, so a search, a place in a list or an
  unsaved draft under it is kept. A short message says the word was added. Opening another page beside it closes an
  empty form; with something typed the form asks to add or discard first (`NewWordForm.TryLeave`).
- A word added while a resource is open under the form shows in that resource's words, and an unsaved edit of the
  resource stays (`NativeResourcePresenter.RefreshVocabularyAsync`). A new learner's first word loads Study again, which
  then has a plan.
- Quick add's tiles stand on the page, without a card around them.
- The counts are read again after every action on a resource, a word, a skill, a pair or an import, after a word
  is added, and when the language studied changes.
- In the lists a word's status is on its first line and a resource's date beside its kind, so that larger text is
  not cut. In very large text a row stacks (`NativeAdaptiveLayout.RowsStack`).
- On iPad the strip behind the tab bar is the page's colour, in every theme (`containerBackground`, new in the
  SwiftUI package).

### On the web and MAUI

**The Library is a page**, `/library`, and the navigation has the apps' four places. Every old address still opens.

| Before, in the sidebar | Now |
| --- | --- |
| Dashboard | Study, the same address (`/`), and so is the page's title |
| Activity | History in Study's header (as before), and Settings, Account |
| Learning Resources, Vocabulary, Minimal Pairs, Skills | The Library's list, each with its count |
| Import Content, Media Import | The Library's Quick add (YouTube Import) |
| Profile, Feedback, Logout | Settings, Account, at the top |
| Settings | Settings |
| The host's own (Admin, with its number) | Where it was, under the four, only for who has it |
| | Library |
| | Sam, by the coach's name: the panel over the page, or `/coach` where the server has no panel. Not there for a learner without Sam |

- A place keeps where it was left, and a tap on the one that is open goes to its first page, as on a tab of iOS
  (`NavigationMemoryService`). An activity belongs to Study, everything in the Library to the Library.
- On a narrow window the four are in the menu behind the button in the header. A bar of tabs at the bottom is not built: the
  activities have their own controls there.
- The Library's pages have a way back to it, and Profile and Feedback one to Settings. A page opened from somewhere else than usual
  carries it in its address (`returnTo`, `ReturnTo.cs`, which takes only pages of this app).
- **The places open as pages and not beside the list.** They arrange themselves by the width of the window (Bootstrap's
  breakpoints), and in what is left beside a menu and a list their titles and filters would be cut. So the list stands beside
  the mountain from the width of Study's board, and alone when narrower.
- Add Word opens the word's page and comes back. So do Quick add's others.
- No text under 17 pixels on Study and in the Library, in every theme: `.readable-page` on the page's `main`. Sizes are in
  the text's own size, so the board and the Library stack where larger text needs it.
- A resource's card has its title on a line of its own and the buttons beside its source, because the larger text left no room
  for it. Its date is beside its kind.
- `InvalidateVocabSummary` is called where the pages add, import, move or delete words, and when a resource's page is left.

Checked against the version before: no ID, test ID or action of Study, Resources and Vocabulary is gone. New are a way back on
Resources and Vocabulary, and the source line of a list row has the date under it on a phone.

### Not as in the plan or its pictures

- "Your mountain", source colours and "TOPIK words" are not there; they belong to later milestones or wait.
- The titles of Study and Library are the system's bar titles, not large text on the page.
- The open place in the Library's list keeps its check mark where the picture has an arrow.
- The number in a step's mark is 17 points, larger than drawn.

### For Android and the web

| Need | Use |
| --- | --- |
| The header's texts and its spoken sentence | `StudySummaryText.From(summary, text)` |
| How many words were met | `VocabProgressSummary.Met`, `NativeLibraryCounts` |
| Columns of the tiles on Study, and when the board stacks | `NativeAdaptiveLayout.StudyTileColumns`, `StudyBoardSideBySide` (Android already follows both) |
| Columns and lines of Quick add | `NativeAdaptiveLayout.QuickAddColumns`, `QuickAddLabelsWrap` |
| When a list row stacks | `NativeAdaptiveLayout.RowsStack` |
| Add Word: open, save, leave, and what each save added | `NewWordForm<TBrowser>` (Android), around a browser of its own |
| The counts on coming back to Study | `NativeDashboardPresenter.RefreshVocabularyAsync` |

- Two words added quickly after each other each get their message and refresh: `NewWordForm.SaveAsync` returns what that
  save added, whatever the form shows by then.
- Sam's "due now" number is the words that can be offered (`GetDueVocabCountAsync`, `VocabularyCountFacts.Due`), not the
  Review count, which has words in no resource too.
- Texts: `Study_Met`, `Study_Known`, `Study_Accuracy`, `Study_SummarySpoken`, `Study_SummarySpokenOne`,
  `Library_AddWord`.
- IDs: `native.study.summary` stays on the whole; new are `.summary.met`, `.summary.known`, `.summary.accuracy`,
  `native.library.quickadd.word` and `native.vocabulary.edit.leave` (Cancel, beside other columns).
- The web's `GetVocabSummaryAsync` is cached for five minutes. Adding a word must call
  `ProgressCacheService.InvalidateVocabSummary`, as the other changes of words do, or the header is late.

### Milestone 2 on Android

The same in Material 3, with the shared rules and texts above.

- **The page style** is the palette: `AndroidVisualTheme.Readable` is the theme's palette whose `Sp` is never under 17, and
  `AndroidThemeFonts.Readable` the typography for what Material draws itself (fields, menus, buttons). Study, the Library
  and the pages above them take both (`IsReadablePage`); Sam, Settings, the activities and the tab bar keep their sizes.
- **Add Word** is the shared `NewWordForm` on the existing word form, from Quick add and from a plus beside Vocabulary's
  search. A search that found nothing starts the word. On a wide window it is beside the list. Back with something filled
  in asks to add or discard it. What a word's page says now stays above its fields: in the scrolled list it was out of sight.
- The Library's rows have their counts, read again on each return to the list and after a sync. A failed read keeps the last.
- A Korean tile name goes to the next line between words only (`WholeWords`).
- **A crash is gone:** changing between moeum and any other theme ended the app. Compose cannot go from its own typography
  to a given one, so `AndroidThemeFonts.Typography` is never null now.

## Milestone 3: where a word came from

A word has the colour of where it came from: an open ring when it is met, a filled dot when it is Known.

| Source | Stored as | Taken from the type |
| --- | --- | --- |
| Dramas and videos | `drama` | Video |
| Reading | `reading` | Article, Book, Transcript |
| Textbook or class | `class` | |
| Podcasts and music | `audio` | Podcast, Audio |
| Another app | `app` | |
| Word list | `list` | Vocabulary List |
| Not sorted | null | Image, Conversation, Other, none, one not known |

These are all the types the forms, the imports and Sam write. A podcast imported from YouTube is a Video and so
a drama until the learner says otherwise.

### The rule

`WordSources` (`src/SentenceStudio.Shared/Services/WordSources.cs`), the only one:

1. The word's resources, without smart lists and without My Words.
2. A resource's source is what the learner chose, else what its type says.
3. The oldest resource with a source other than `list` wins. A date nobody gave (PostgreSQL's minus infinity)
   comes last, and the ID settles a tie. `list` counts when no other resource has a source: a list says where a
   word is kept more than where it was met. Otherwise the word is not sorted.

It is worked out each time and never stored on the word, so deleting a resource or sorting an older one can
change a word's colour.

### What is stored

One nullable column, `LearningResource.SourceKind`, only when the learner chose it. `docs/sync-contract.md`,
"Where a resource is from", has the sync. **The server is deployed before any app that sends it.**

A form sets `LearningResource.SourceKind`, and a save writes it, like every field of the form, only when it differs
from what the form loaded (`docs/sync-contract.md`, "A resource's form"). So a page opened before another device's
choice or harvest does not undo it.

### Where it shows

- **Resource form:** "Where is this from?", the six and "not set", which says what the type gives ("Dramas and
  videos, from its type"). Not on a smart list or My Words.
- **Resources:** a dot and the name under each title.
- **Vocabulary:** the ring or dot before each word. The source and the state are in the row's name for a screen
  reader. The line of small facts under the word starts with the source's short name ("Dramas"); a word that is
  not sorted says nothing there. Select mode has no ring, since its own check circles stand there.
- **A word's page:** the mark and the source in words.
- **Filter:** `source:reading`, and `source:unsorted` for the words without one, in the search and in the filter
  menu. Nothing is queried for a row: the list's one read of the words, resources and links has it all.
- **Sam** sets it when asked, in the create and edit proposals, and undo puts it back.

### Not as in the plan

- The plan has five kinds; `list` is the sixth, and comes second to all others.
- A new resource stores nothing until a kind is chosen, where the plan fills in the type's.
- The kind of word (word, phrase, sentence) keeps its icon in the row; the picture has the ring in its place.

## Milestone 4: shared

What the mountain in the Library is made of, without a screen. All of it is in
`src/SentenceStudio.Shared/Services/Progress/` and is the same on every client.

### How a client uses it

1. Read the words once when the Library opens, and again after a sync or a session:
   `IMountainWordStore.GetMountainWordsAsync(owner)`. A device answers with `DeviceMountainWordStore` (plain SQL), the
   web with `MountainWordRepository`. They are the words Study's header and the Vocabulary list count.
2. Order them: `Mountain.BySource(words)` or `Mountain.ByPractice(words)`. `Words[i]` is the word of dot `i`;
   `Sources` has each source's counts, from the bottom up, for the buttons.
3. Place them: `MountainLayout.For(mountain.Met, width, height, largestSpacing)`.
4. Draw `MountainDrawing.For(mountain, layout, dark, light)`: at most 28 layers, each of one colour
   (`layer.Source`: `NativeThemeColorTable.Sources(...).Of(source)`, `--ss-source-*`), ring or dot, opacity and line width.
   Android reads `layer.Circles` (x, y, radius); the iOS Canvas takes `CanvasCircles()` and `CanvasLayers(color)`; the
   web one `layer.SvgPath()` for each layer. Then draw `drawing.Raised` in the same way, in its order, over the rest and under the
   ring of the picked word; a layer with `IsPage` takes the page's colour. `CanvasCircles()` and `CanvasLayers(color, page)` have both.
   A client that keeps its own paths calls `MountainDrawing.RaisedOf(mountain, layout, dark, light)` for those layers alone. `light` is `MountainLight.Of(source)`, `.NotKnown` or `.These(ids)` (today's words).
5. Pick with `MountainLens.Pick(layout, lens, x, y)`, and open the lens with `MountainLens.For(layout, picked, width, height)`,
   which is null where the words can be touched as they are. Pass the open lens for a tap and null for a drag. Draw it with
   `lens.Draw(...)` at `lens.X`, `lens.Y`. `mountain.Step(picked, 1 or -1, light)` is next and previous.
6. Say it with `MountainText`: `Summary`, `Spoken(source)`, `Card(word, today, toLocal)` and the labels.

### Orders

- **By source:** the largest source at the bottom, not sorted always on top. Known words first in each, then by word ID.
- **By practice:** the word practiced last at the top; the never practiced at the bottom, the oldest lowest. A word is
  practiced when it has an attempt: a lookup also writes a date and is not practice. A date nobody recorded counts as
  the earliest.

### How it looks

A met word is a ring while the spacing is 4.5 or more, and under that a dot at 40%, in dark mode 55%, where a fainter one loses its
colour. What is not lit is at 20% when known and at 8% (dark 10%) when a met dot, so known and met stay apart both ways. With "Not known" lit
those words are at full strength, as rings or as dots, and the known ones dimmed. In the lens they are always rings and dots.

**A few named words** (`MountainLight.These`, today's words) cannot be found among thousands. Up to 60 of them, while the spacing is under 9,
are drawn a second time over the others, with a radius of 6: a ring or a dot by their state, at full strength, in their source's colour,
on a disc of the page's colour one point larger. Where two overlap the later one of the mountain lies over the earlier, and each leaves a part of the one
before it free. Those that do not touch share their layers, so a dozen words add a handful. One at the rim is moved in so far that it
is whole. The mountain under them, the other lights, the lens, picking and what is said are as before.

### The quizzes it starts

Both are the ordinary quiz on named words, outside the plan: `NativeQuizLaunchService.CreateChooseOwnAsync(owner, [], null,
focusVocabularyIds: ids)`, and on the web the quiz page with `FocusVocabularyIds` and nothing else. Their time is kept under a
row of its own, as for every quiz outside the plan. No plan item is made or changed.

**"Practice it"** (`MountainPractice.CanPractice`: not for a known word, nor for one without a meaning) is not settled, so
it starts the quiz as it is. What the learner gets, for a word never practiced and answered right each time:

- six rounds of one question: three times choosing the meaning, then three times typing;
- a summary with Continue after each of the six;
- a wrong answer means more rounds. Right answers from an earlier quiz count toward the three and three, but at least one answer is
  typed. A word practiced well already (half its score, or three right in a row) asks for one typed answer and is done.

**"Bring 10 old ones back up"** (`MountainPractice.OldOnes`) takes the ten words that are not known and were practiced longest
ago. Never practiced ones are not old ones. A word without a meaning is left out, because a launch that names one is
refused. No such words hides the button.

### Measured

On the Mac that builds it (Release for the device and the shared part, Debug for the server), with two resources for each
word and half of them practiced:

| | 4,500 words | 20,000 words |
| --- | --- | --- |
| Words on a device (SQLite) | 18 ms | 93 ms |
| Words on the server (PostgreSQL) | 74 ms | 278 ms |
| Order, layout and layers | 2 ms | 9 ms |
| A pick with its lens | 0.03 ms | 0.05 ms |
| All SVG paths | 0.27 MB | 1.2 MB |

The web does not send the paths: see "The mountain on the web".

### The mountain on the web

For the web and MAUI, in the shared Razor UI.

| What | Where |
| --- | --- |
| The mountain as it was left: words, view, what is lit, the picked word. One for each visit | `MountainBoard` |
| The drawing | `MountainPicture.razor`, `wwwroot/js/mountain.js` |
| Views, sources, the card, the quizzes | `YourMountain.razor` |
| Beside the list, or a card with a small picture | `/library` |
| The mountain alone | `/library/mountain` |
| The words that are not sorted | `/library/not-sorted` |

- **Sent once.** .NET places the words and sends two 32-bit numbers and one byte for each; the browser writes one path for each source and
  state from them. Lighting a source, light and dark mode and the lens change only a few numbers.
- **Picked in the browser**, so a drag does not wait for the connection: `mountain-picking.js` has the rule of `MountainLens`.
  `MountainPickingFixtureTests` writes down what the shared rule answers (`tests/fixtures/mountain/picking.json`) and fails when that
  changes, and `tests/js/mountain-picking.test.js` asks the browser's the same. CI does not run `tests/js`.
- A finger that goes sideways drags, and one that goes up or down scrolls the page. A tap beside the mountain picks none.
- It is one tab stop, a slider: the arrow keys go from word to word, Home and End to the ends, Escape closes the card. A word
  picked by hand or with the card's buttons is announced.
- The height is the window's and does not depend on what stands under it, so nothing moves when a card opens.
- The last picture stays while the words are read again, and after a failed read, which says so. Another learner's or
  language's is never shown.
- **Practice it** and **Bring 10 old ones back up** open `/vocab-quiz` with the words' IDs. On the test account both left the plan as it was: its
  steps, minutes and what was done were the same after them. The quiz's way out goes back to the mountain.
- A quiz on one word had one choice. With fewer than four named words the choices now come from all of the learner's words.
- **Not sorted**, when lit, has "Sort them": its resources, each with the six choices, and the words in no resource (or only in My
  Words), which are put in one together. A row stays in its place until the page is left.

On the Mac that builds it, in a browser without a graphics card and with the server in Debug:

| | 4,500 words | 20,000 words |
| --- | --- | --- |
| From the tap on Library to the picture, the first time | 211 ms | 1,320 ms |
| The next times | 91 to 105 ms | 96 to 123 ms |
| Sent for the mountain | 41 kB | 180 kB |
| Sent for the whole page | 66 kB | 204 kB |
| Sent to light a source | 3.5 kB | 3.6 kB |
| A move of a drag, in the browser | 0.1 ms | 0.2 ms |
| Time between two frames of a drag, half and 95 of 100 | 10, 27 ms | 11, 26 ms |

Not as in the plan: the sources have their short names on the buttons, and the full one for a screen reader and when lit.

## Milestone 4: iOS

The mountain in the Library, by source and by practice, for iPhone, iPad and Duo. Over time is under milestone 6.

### The place

- **A wide window** shows the mountain beside the Library's list when nothing else is open, so "Choose a place" and "Choose
  an item" are gone. "Your mountain" is the first row and is marked while the mountain shows. Any other place takes its room.
- **A phone** has a card over the list, with a small mountain and both counts. It opens a page; Back returns to the list.
- **Folding and turning:** what the learner was using stays. With the mountain in use (a pick, a light, the switch) the
  narrow window shows its page; otherwise the list. Opened again, it is beside the list. The picked word and the light stay.
- **Open word** is over the mountain and Back returns to it. **See the list** opens Vocabulary with the filter
  (`source:reading`, `source:unsorted`, `status:notknown`, new) and the language studied.
- **A quiz from the mountain** runs on the Study tab and comes back to the mountain, by Finish and by Back.
- Another language studied drops the picked word and the light and reads again. Another learning mode counts again.

### The page

- The mountain's height comes from the window alone: 0.8 of its width on a phone, 0.88 on a wide window but never so tall
  that what is under it starts below the window. What opens under it therefore never moves a dot.
- The number, "words met" and the known count stand in the corner beside the peak; over 1.2 times text they go above.
- Under it is one of: the source buttons with the hint and legend, By practice's text and buttons, or the picked word's
  card. A lit source says its counts and "See the list"; not sorted also has "Sort them". The lit button is filled with the
  text's colour, so the source's dot keeps its own.
- **The gesture:** a tap picks. A finger that moves at once scrolls the page. One that rests 0.18 seconds on the mountain picks,
  the lens follows it, and the page stands still until it lifts. In SwiftUI a drag on a view inside a scroll view stops every
  scroll that starts there, so the gesture is the page's (`Gesture(holdSeconds, ...)` and `ScrollDisabled`, new in the package).
- **A screen reader** finds one adjustable element that says the summary, and the picked word as its value; up and down are the next
  and the previous word. The source buttons say the whole name, both counts and whether they are lit.
- The dots and what follows a finger are two canvases; the dots are drawn again only for other words, size, light, theme or
  light and dark.
- Words are read off the main thread: on opening, after a sync, after a session and after a change in the Library. The last
  picture stays meanwhile.

### Sorting

"Sort them" opens a sheet: each resource behind the words not sorted, the largest first, with the six sources to choose from.
A choice takes effect at once and the row leaves. Under them is how many words are in no resource (or only in My Words or a
smart list), with "Put them in a resource" and "See the list". It puts all of them in one resource; for single words there is
the list.

### What Android and the web need

| Need | Use |
| --- | --- |
| Everything the page keeps and does | `MountainBrowser` (`SentenceStudio.Native/Features/WordMountain`), for Android as it is; the web has the same steps to follow |
| Behind the words not sorted | `MountainUnsorted.From(words)` |
| The link of many words at once on a device | `INativeResourceStore.AttachVocabularyAsync` |
| Every text | `MountainText`; new are `Met`, `Known`, `Legend`, `Hint`, `PracticeExplained`, `NotKnownCount`, `Sort...`, `WithoutResource`, `PutDone` |
| The list of the words not known | `status:notknown` (`SearchQueryParser.StatusNotKnown`). The web's Vocabulary page does not read it yet |

- IDs: `native.library.row.mountain`; `native.mountain.page`, `.view`, `.picture`, `.source.<kind>`, `.list`, `.sort`, `.bring-back`,
  `.not-known`, `.word` with `.previous`, `.next`, `.close`, `.practice`, `.open`; `native.mountain.sort.sheet`,
  `.sort.resource.<id>.source.<kind>`, `.sort.without.put.<resource>`, `.sort.without.list`, `.sort.done`.
- Keep the gesture rule: scrolling has to start on the mountain too.

### Measured

A Debug build on an iPhone simulator with 4,512 words, a three-second drag across the mountain, six times: 60 frames a second
(middle 16.7 ms, 95 of 100 within 16.7 to 28.7 ms), 4 to 11 of about 210 frames over 20 ms, the slowest 38 ms. The app's own work
for a move is 0.6 ms in the middle. Not measured on a phone.

### The room under the iPad's tab bar

After an activity on Study, the top of the Library and of Settings was under the tab bar until the app started again. It is older than
moeum: a build from before it loses the same 64 points, which only showed less, as the list there has a title of its own.

The cause is SwiftUI's. A `NavigationSplitView` in a tab does not get the room under the bar back once another tab hid the bar and
showed it again; a `NavigationStack` does. A bar made visible on the split view itself changes nothing, and a split view made again
while its tab is not shown has no room at all. `TabSplitProbe` in the SwiftUI package (`tests/SwiftUIPlainProbe`) shows each of these
without our library. So on a wide iPad window both split views are in a navigation stack with its bar hidden (`UnderTabBar`), and
nothing is taken away while an activity is open.

- In dark mode the iPad puts Study's two bar buttons under the tab bar and not beside it, so the page starts 64 points lower than
  in light. It did so with the first colours too.

## Milestone 4: Android

"Your mountain" is the first row of the Library and fills the place beside the list on a wide window. On a phone it is a
card with a small picture that opens a page.

| What | Where |
| --- | --- |
| The words, what is lit and picked, sorting | the shared `MountainBrowser` |
| The ways in and out; the steps of a screen reader | `AndroidMountainWay.cs` |
| The paths, the lens, the touch | `AndroidMountainPicture.cs` |
| Reading it, and what it opens | `AndroidSliceShell.Mountain.cs` |
| The page in Compose | `AndroidSliceShell.Mountain.Compose.cs` |

- **Drawing.** One path for each shared layer, kept until the words, the room or the theme change, and one image of them
  all, made again when what is lit changes. The ring and the lens are in a layer over it. A pick writes one state that only
  this layer and the card read, so the rest of the screen is not drawn again. Drawing the paths for each frame had one frame
  in ten at 34 ms or more with 4,501 words, and with the image 21 ms, though the Mac was busier in the first run.
- **Room.** The picture's size depends on the window, the text size and the number of sources, never on what is lit or
  picked, and what is under it keeps its height. So no dot moves under a finger.
- **Dragging.** Where the page scrolls (large text), only a drag that starts sideways picks, and one up or down scrolls.
  Elsewhere every drag picks. The facade's drag reports no position, so `AndroidPositionDrag` calls Compose's own detectors;
  they have a keep rule.
- **TalkBack.** One element with the shared summary, the picked word as its state, and a value that goes one lit word a step.
- **Not sorted** has "Sort them", as on iOS, with the six kinds as buttons on each resource.

Whether the page is in use is kept in `AndroidMountainWay`; what is on screen follows from that and the window.

| Way | On a phone | Beside the list |
| --- | --- | --- |
| The card in the list, or a touch beside it | The page | In use, so folding shows the page |
| Back | Sorting, then the page, closes | Sorting closes, else Study |
| Library tapped again | The list, also from a word or a list the mountain opened | The same; the mountain is beside it |
| Another place or Quick add in the list | Not from the page | That place; folding later shows no mountain. Add Word goes over the mountain |
| Folded, unfolded | The page when it was used, else the list | No page over the list: its rows work |
| A quiz ends, or cannot start | The page, as it was; the reason is on it | The same |
| A word is closed, saved or deleted | The page, with what was saved | The same |
| A word that is gone, or a list that could not be read | The page, with the reason (`MountainBrowser.WhyNotOpened`) | The same |
| Today's mountain on Study is tapped | The page, by source, with today's words lit; Back leads to the Library's list | The mountain beside the list, the same |
| "See the list" closed | The page | The same |
| A word of Sam's over a quiz from the mountain | Back to the quiz, then the page | The same |
| A word of Sam's over the page | Sam says to close the page first | Opens it; Back leads to the mountain |
| Another language or learner | Nothing of the last one shows | The same |

### For the next work on the mountain on Android

- State that changes often belongs in a `MutableState` read inside one `Composed` in a `Box`, as `_mountainPicks`, or only where something is
  drawn, as `_mountainFrames`. A `Publish` draws the whole screen.
- What moves by itself waits for `AndroidFrames.NextAsync`. Never dispose a frame callback: one that is removed while a frame is given out is still
  called, and the app ends.
- A composition starts again when a sibling before it goes (the sync notice over Study's header). What must outlive that is a field.
- A page's text is never under 17: use the palette it is given (`palette.Sp`).
- Ailoha does not see menus and sheets; find those with `uiautomator`. Two displays: give `screencap` the one that is on.
- A Release build takes HTTPS only. `docs/nativeaot-phase5.md` has the front for it.

**Measured** with 4,501 words, a Release build on the `SS_Fold` emulator, the last 120 frames of six drags across the mountain: the app's own
work is 2.3 ms a frame (95th percentile 3.8), drawing 0.6 (0.9), and a whole frame 17.2 (20.1), which is the emulator's 60 Hz.
No phone was measured.

## Milestone 5: shared

Today's mountain on Study, without a screen: `TodaysMountain.cs` and the room rules in `StudyMountainRoom.cs` beside the rest, which
`NativeAdaptiveLayout` hands to the native apps.

### How a client uses it

1. Say whose words: `TodaysSet.Guided(hasPlan, focusWordIds, dailyReviewDay, planResourceIds)` for Guided and Quick pass,
   `TodaysSet.SelfStudy(chosenResourceIds)` for Self study. `hasPlan` is false while the plan loads, when it failed and when
   there is none. Pass the focus words of every card, the completed ones too. An empty set draws nothing.
2. Read them: `ITodaysMountainStore.GetTodaysWordsAsync(owner, set, planDate)`, when the page opens, when the focus
   changes, and after a session or a sync.
3. Ask for the room: `StudyMountainUnderCards` where the cards stand in a column beside the activities,
   `StudyMountainBesideHeader` where they are stacked. Null is no mountain.
4. `TodaysMountain.For(words, width, height, filled)`, null with no words or no room. Draw
   `MountainDrawing.For(mountain.Mountain, mountain.Layout, dark)`, and what comes in as under "Practiced today". Under it `MountainText.Part(mountain)` when it is not null. Its name is `MountainText.SpokenToday`.
5. A tap opens the Library with `mountain.Light`.

### What it shows

- **Guided:** the plan's focus words and the Daily Review words of today: those coming back, the chosen one, the
  added ones. Not the spare candidates. With neither, the words of the plan's resources.
- **The word the day was planned with** stays when it becomes known before its review is begun, and fills in
  (`DailyReviewDay.PlannedWordId`). Nothing is stored for it: it is the first candidate that was not known as the day
  began, which today's stage changes say. The review itself then takes the next candidate, which joins when the session is
  begun. A planned word the learner swapped for another leaves.
- **Order:** by source, then word ID. A word that becomes known fills in where it stands.
- **Daily Review changes no word's score**, so its words never fill in by being reviewed. They do when a quiz or the learner
  makes them known.

### Practiced today (added after the plan, at the owner's wish)

A perfect plan quiz often makes no word known on that day, so the mountain looked as before it. A word practiced today has a mark.

- **Practiced today** is at least one answer on the learner's own day, right or wrong (`TodaysWords.PracticedToday`): from the quiz, Cloze,
  Matching, Word Association, Minimal Pairs and a quiz sentence, which all record their answers the same way and are in the read that says what was so as the
  day began, and from **Daily Review**, which keeps answers of its own (one more short read). A lookup, a recording and a sentence nobody graded are no answer.
- **The look:** a met word has a small dot in its ring, a third of it wide (0.36 of its radius). The rings of today's mountain are thinner than in the Library for
  it. Under a spacing of about 7 the dot would close the ring: the mark is then the ring at full strength, and the met words without it are at half.
  A known word stays as it is, practiced or not.
- **Coming in:** `Marking` has the marks this device has not shown yet, in the order of practice. They come in like `Filling`, one after another at the same pace, and
  before it. With Reduce Motion all are there at once.
- **Said:** "Today's words, 12 met, 8 practiced today, 1 known. Open your mountain." The eight include known ones. Without any it is left out.
- **In the Library**, while today's words are lit, the raised words have the same mark and the line says "12 words met, 8 practiced today, 3 known.".
  Where more than 60 are lit and all are dots there is no mark, since it would look like known. The lens shows the marks the mountain under it has. By source, by practice and Over time have none.

What a client does:

1. Draw `drawing.Marks` like the other layers, after `Layers` and before `Raised`. `CanvasCircles()` and `CanvasLayers(...)` have them.
2. While it moves, draw `At(0, 0)` and over it `Steps(dark)`: for each its place, source, radius and line, grown by `MountainFillPace(steps.Count)`. Then `mountain.Mountain`.
3. Keep `filled.With(mountain).ToStored()` when it is done, if either list had something. The stored text has a third part for the marks; an older one reads as having none.
4. Open the Library with `mountain.Light`, or `MountainLight.These(ids, practicedIds)`.

A client that does none of it shows no mark, except that its rings are thinner and, in a very small mountain, fainter.

### More words than fit

The dots get smaller down to 5 points apart. Past that it is the same part all day: the words practiced longest ago
as the day began, then the ones never practiced, each by word ID. "The day" is the learner's own (`IPlanDateContext`).

Nothing is stored for it. A word not practiced today still has the date it had this morning. For one practiced today,
its answers say when it was practiced last before the day began; a lookup is no answer. So practicing changes
neither the words nor their order. What can still change the part: a plan made again, a word added, a room of another
size (fewer or more of the same order), and a word from before answers were kept that is practiced today, which then
counts as never practiced.

### Filling in once

`Filling` has the words that became known today, by their stage changes, that this device has not shown yet. A change has
the time of the answer or mark, also one synced later, so a word learned offline yesterday does not fill in today. After it has
shown them, keep `filled.With(mountain).ToStored()` under `MountainFilled.PreferenceKey(owner)`: in the preferences
on a device, in the browser's own storage on the web, whose preferences are on the server. The text has its day in it and
reads as empty on another.

### Today's mountain on iOS

| What | Where |
| --- | --- |
| Whose words, and what was shown | the shared `StudyMountain`, followed in `AppController.StudyMountain.cs` |
| The room, the picture, what comes in | `StudyMountainComponent.cs` |
| The frames of the display | `FrameClock.cs` |
| A piece that is drawn again alone | `AppPart.cs` |

- **Room.** The parts of the page that decide it report their sizes, and only the mountain is drawn again for them. Under the cards it
  is the last thing in their column, whose height it fills to the end of the page or of the activities; the cards are measured without
  it. Beside the header it lies over the text's own row. With the Duo half folded on its side it is under the cards of that half.
- **Coming in.** The rings stand on one canvas; the marks and dots that grow are on another, the only thing drawn with a frame. It
  waits while Study is not looked at: in another tab or app, under a page, a sheet or Sam, or scrolled away. Then it goes on where it was,
  also when the words are the same ones (Control Center in the middle of it).
- **A tap** closes the lists left open in the Library. A form or an import there stays, with the lit mountain behind it.
- "See the list" under today's words is every word, as the list has no filter for them.
- IDs: `native.study.mountain`, `.part`; in the Library `native.mountain.show-all`.

### Today's mountain on the web

For the web and MAUI: `StudyMountain.razor`, drawn by `MountainPicture`, and `wwwroot/js/study-mountain.js`, which measures.

- The room is the shared rule's, now in `StudyMountainRoom` beside the rest, so that the web has it too; `NativeAdaptiveLayout`
  calls it. The browser only says how large things are.
- It stands over the board and not in it, so no card moves for it. Under the cards it goes down to the end of the page or of the
  activities, whichever comes first.
- Beside the header it has what the text leaves. Where one line is too long, as four-figure counts are in Korean, it is smaller and
  stands over that line, beside the language (`StudyMountainRoom.BesideHeader` with the text's lines). "65 of 808" is then beside it.
  A header lower than the least room, which a first day's two short lines are, has a low mountain beside all of it.
- Guided takes the focus words the plan was made with. The plan the web serves leaves out the ones that are known or no longer
  due by now, which are the ones that fill in: `TodaysPlan.DayFocusVocabularyIds` has them all.
- The marks of the words practiced today come in once in each browser, one after another, and then the words that became known fill in; with Reduce
  Motion all are there at once. Which ones were is kept in the browser's own storage, and in the preferences in the MAUI apps.
  `MountainPicture` sends the marks beside the raised words, and takes the mountain that comes in as `Coming`.
- When another set is asked for while they come in, the run ends there, and only what did come in is kept. A change of theme or of light and dark
  ends it too: all is then drawn as it is, and kept.
- The quiz of the day's plan was played to its end twice on the test account. After the first, six rounds, its ten words were at 75% and none was known.
  The second made them known, and all ten filled in on the way back to Study.
- With another plan of twenty words, eight were answered in its quiz. None became known, and the eight had their mark on the way back.
- A tap opens the Library, or the mountain's page on a phone, with these words lit and drawn larger (`MountainDrawing.RaisedOf`), and "Show all" lights the rest again. "See the
  list" there is the whole list, because the list has no filter for today's words.

### Today's mountain on Android

`AndroidSliceShell.StudyMountain.Compose.cs`, on the shared `StudyMountain` (`src/SentenceStudio.Native/Features/WordMountain/`), which
says whose words, reads them again with each change of Study's state and after a sync, and keeps what was shown. iOS can use it as it is.

- **Under the cards** the focus column is as high as the page, and the mountain gets what the cards leave in the same layout. So a card that
  opens has its room at once, and no card depends on the mountain. It stands level with the end of the page or of the activities.
- **Beside the header** its place follows from the size of each line of the text, a frame later than the text
  (`StudyMeasured`: the facade has no `onSizeChanged`, so the size is taken where the part is drawn). Half open and held like a book
  it is under the cards of its half, when there is room; on a tabletop, whose header has the summary in that place, there is none.
- **Coming in** waits until the page is looked at: not in the background, not under Sam, not while the page is scrolled past it. A sync that ends
  meanwhile does not start it again.
- **A tap** opens the Library past whatever was open in it. A new word that is being written asks first.

## Milestone 6: shared

The mountain over time, without a screen: `MountainHistory.cs` and `MountainTimeline.cs`.

### How a client uses it

1. Read once when "Over time" is opened: `IMountainHistoryStore.GetMountainHistoryAsync(owner)`.
2. `MountainTimeline.From(history, zone, nowUtc)`: null is not offered (the first and the last change are less than seven days apart).
   `zone` is the learner's (`IPlanDateContext.TimeZone`).
3. `timeline.In(width, height, largestSpacing)` once for a size, then `stage.At(week, dark)` for each frame: `ToCome` in the
   theme's line colour, `Words` as in the Library, `Changed` as rings of width `ChangedLine`, light in dark mode and dark in light.
   The iOS Canvas takes `CanvasCircles()` and `CanvasLayers(...)`.
4. `new MountainPlayback(timeline)`: `At(elapsed, speed)` is the week, and the moment while it rests there; `TimeOf(week, speed)`
   to play on from a place. Reduce Motion plays the same steps and moves nothing between them.
   A client that moves the week's changes takes `stage.PartsAt(week, dark)`: the same picture as what stands still and what grows.
5. `timeline.Weeks` is the graph, `timeline.Moments` its dots, `ToMoment(week, 1 or -1)` the two buttons. `MountainText.Caption`,
   `Month` and `SpokenWeek` say it.

### What the data can show

| | Taken from |
| --- | --- |
| Met | The earlier usable date of the word's own and its first practice. Without one it is there from the first week, and is not new in it |
| Known | The recorded stage changes; without any, when it was mastered, else when the learner declared it |
| Known before its first recorded change | Mastered or declared if that is earlier, else the week before the change. Practice again and Start over date the same field: that is no declaring |
| Known without any date | The last week |

The last week is always today's rule: a mode that was changed, a merge or a reset leaves no change behind. What only the
rule knows moves the counts of that week, and is not said to have happened in it. A word that turns and turns back
within a week has not changed. Changes of deleted and merged-away words are left out.

A week starts on the weekday of the learner's first day, in their time zone.

### The places

Every word has one place for the whole playback. The words stand in the order they were met (then by ID), and the
places of today's mountain in the order it grows: for a place in row r (the bottom is 0), u spacings from the middle, the smallest
mountain that holds it has 1 + r + 2|u| dots at its bottom. The places are sorted by that number, in one layer from the bottom
up, in one row the left one first (`MountainLayout.Growth`). So the words of any week are a mountain themselves, with the same middle.

### Moments

At most eight, in this order, and never two in a week (they share a caption): the first word; the first of each of the three
largest sources; the days with the most new words, from 50, at least four weeks apart; each thousand, the highest first; two quiet
times of four weeks or more, the longest first. A quiet time that lasts until today is shown the week before the last. "Nothing
lost" is said only when stage changes were recorded since before it began and none in it goes back.

### Playback

Half a minute for all weeks together, and two seconds at each moment; twice the speed halves both. A week takes at most three
seconds, so a history of less than eleven weeks is shorter. Otherwise two weeks would stand for a quarter of a minute each.

### Measured

Three years, two resources for each word, half of them practiced (device and shared part in Release, server in Debug):

| | 4,500 words | 20,000 words |
| --- | --- | --- |
| Today, 20 words: device / server | 2 / 7 ms | 8 / 5 ms |
| History: device / server | 25 / 38 ms | 77 / 95 ms |
| All 157 weeks | 3 ms | 8 ms |
| Places for a size | 0.3 ms | 1.2 ms |
| One frame, the largest | 0.6 ms | 1.3 ms |

### Over time on iOS

`MountainOverTime.cs`, by the shared `MountainPlayer`. IDs: `native.mountain.time.picture`, `.play`, `.previous`, `.next`, `.speed`, `.slider`,
`.caption.title`, `.caption.detail`, `.later`, `.failed`, `.retry`.

- **Drawing.** A week is two canvases (`MountainStage.PartsAt`): what stands still, made once for the week, and what changes in it, drawn
  with each frame while its words grow in. A week also writes the counts, the caption and the graph again. Each is an `AppPart`; the page,
  the list and the buttons are not drawn again while it plays.
- **Place.** The picture, its room and the largest dot are those of the other views, and the view before stays until the words' past is
  read. The caption has the height of the longest one there is at that width, so the graph never moves.
- **The graph** is drawn on the same canvas, which now joins points to a line or an area. A touch goes to a week at once; VoiceOver has
  one adjustable element. While it plays, VoiceOver hears the moments.
- **Widths.** From 500 points the player is in one row with the caption. On a closed Duo play is beside the caption and the other
  buttons are over the graph, so that all of it is in view. In large text the month and the buttons come first and the caption last, where its
  length moves nothing.
- **It stops** when another tab, view or page is opened, under Sam, when the app leaves the screen, and when the window or the hinge changes.

A Debug build on an iPhone simulator with 4,493 words in 157 weeks, played to its end:

| | 1x | 2x |
| --- | --- | --- |
| Length, with five moments | 40.0 s | 20.0 s |
| Between two frames, half and 95 of 100 | 16.7, 28.1 ms | 16.7, 28.0 ms |
| The app's work for a new week, half and 95 of 100 | 12.0, 16.6 ms | 10.7, 13.8 ms |
| The app's work for a frame within a week | 0.5, 0.7 ms | 0.5, 0.6 ms |

No phone was measured.

### Over time on the web

For the web and MAUI: `MountainFilm.cs` makes the data, `MountainOverTime.razor` is the frame, `wwwroot/js/mountain-time.js` plays it.

- **Sent once.** Each week is the difference between two pictures of the shared rule (`MountainStage.At`), with its captions
  and the time it comes on. The browser has no rule of its own, and nothing crosses the connection while it plays.
  `MountainOverTimeTests` compares every week with the shared picture and writes `tests/fixtures/mountain/film.json`, which
  `tests/js/mountain-film.test.js` plays forwards, backwards and by jumps.
- It is drawn on a canvas, since it changes several times a second. The words new in a week grow in; with Reduce Motion each week replaces the last.
- The view before stays until this one is drawn, and the mountain has the same place and size in all three, so nothing jumps.
  The date stands over the counts, as in the design. On a phone its month is short.
- It opens at today, which has today's counts, and plays from the first week. It stops when the page is hidden, another view is opened or a week
  is chosen.
- The graph is one tab stop, a slider: the arrow keys go by week, Home and End to the ends, the space bar plays and stops. Met is a line
  and known a filled area, each named over the graph; the moments are dots on the line.
- When it is not offered, a line under the mountain says from when.

On the Mac that builds it, in a browser without a graphics card and with the server in Debug, for three years:

| | 4,500 words | 20,000 words |
| --- | --- | --- |
| From the tap to the picture, the first time | 824 ms | 1,337 ms |
| The next times | 216 ms | 826 ms |
| Sent | 86 kB | 449 kB |
| Sent while it plays | 0 | 0 |
| Time between two frames while it plays, half and 95 of 100 | 11, 27 ms | 11, 26 ms |

### Over time on Android

The state is shared with iOS: `MountainBrowser.ShowOverTimeAsync`, `Player` (`MountainPlayer`: play, pause, moments, speed), and the rule
of the graph in `MountainGraph`. Android's part is `AndroidSliceShell.MountainOverTime.cs` and `.Compose.cs`, `AndroidMountainFilm.cs` (the picture and
the graph) and `AndroidFrames.cs`.

- **Drawing.** Each kind of dot is one call of the canvas with all its points and a round end; a ring is a dot with one of the page's colour on it. What
  stands still in a week is in a layer of its own, which Android keeps as a picture (its opacity is just under one for that), and only what grows in is
  drawn for each frame.
- **Place.** The picture has the place and size of the other two views. Where the counts stand over it (large text), today's keep their room under
  those of the week. The month is then over the caption, and the buttons are right under the picture, since the page scrolls.
- **It stops** when another view, tab or page is opened, Sam comes over it, the app goes to the background or the window changes, as by a fold.
- **With animations removed** it plays the same steps and nothing grows.
- **TalkBack** has one slider, whose step is a week, with "Week 34. 750 met, 118 known." as its state, and the buttons. A moment that comes on while it plays is not
  read out by itself: the facade has no live region.
- The view before stays until the history is read. When it is not offered, or could not be read, its line stands under that view's picture.

Three years and 4,500 words, a signed Release build (R8) on the `SS_Fold` emulator with the Mac's graphics card, unfolded, in milliseconds as half / 95 of 100 frames:

| | The app's own work | Drawing | The whole frame |
| --- | --- | --- | --- |
| Playing, 1x, the first ten seconds | 0.5 / 4.1 | 1.1 / 4.0 | 17.4 / 21.0 |
| Playing, 2x | 0.8 / 3.3 | 0.7 / 2.6 | 20.1 / 23.1 |
| Playing the last weeks, with the most words | 0.8 / 3.8 | 0.7 / 6.4 | 18.4 / 25.5 |
| A drag along the graph, a new week in each frame | 3.2 / 13.5 | 4.1 / 6.6 | 25.6 / 34.3 |
| A drag across the mountain, for comparison | 2.6 / 3.6 | 0.5 / 0.8 | 17.3 / 23.4 |

A frame of the emulator is 16.7. No phone was measured.

## Milestone 7: shared

The start and the tab introductions. All of it is in `src/SentenceStudio.Shared/Services/Starting/`. Every client has its pages (below), and nobody's
old onboarding is left. No schema change. **The server is deployed before an app that has it**,
as for every resource with a source.

### How a client uses the start

1. Resolve one `StartPresenter` (registered on all hosts) and draw `State`: `Step`, the two languages, `Words` with its
   groups, `Tapped`, `Problem`, `CanGoBack`. `Changed` says it moved. `StartText.Screen(state, text)` is every line and button,
   `StartText.Welcome`, `Languages`, `Count` and `Spoken` the rest.
2. Nobody signed in: `LoadAsync()`, also after a sign-out. Somebody signed in: `EnterAsync(owner, email, confirmed)` at every launch and after
   every sign-in, before Study is shown. Native heads pass `NativeAuthPresenter.AccountConfirmed`; the web passes the owner of the cookie.
3. Call what was tapped: `ChooseLearningAsync`, `ChooseExplainInAsync`, `StartAsync`, `ShowAccountAsync`, `ToggleAsync`, `FinishWordsAsync`,
   `SkipWordsAsync`, `BackAsync`, `AnswerAsync`, `RetryAsync`, `ContinueWithoutWordsAsync`. One that does not belong to the step does nothing.
4. At `Account` use the register and sign-in there are. Call `RegisteringAsync(email)` before registering and `NotRegisteredAsync()` when the
   server refuses; the name to register with is
   `StartDefaults.NameFor(null, email)`. "Check your email" leaves the step as it is.
5. At `Done` show Study. Native heads call `NativeAuthPresenter.CompleteStartAsync()` first.
6. The small mountain beside the words is a `StartMountain`, one for each visit of the screen: `Show(list, tapped, width, height)` gives each dot's
   place and source, and whether it falls in when it first appears. A word takes the next place, and no other dot moves. `StartPicture.For`
   is the mountain of the first screen.
   While `state.FollowsChoice` the app's texts are in `StartDefaults.InterfaceCulture(state.ExplainIn, deviceLanguage)`: set it in `Changed`, which
   comes before the titles are saved.

| Step | What ends it | Closed here, it opens |
| --- | --- | --- |
| Open | the two languages | here, with what was chosen |
| Words | "That's enough" or "Skip this". Not there without a list for the language | here, with the words tapped |
| Account | a sign-in | here |
| Checking | a confirmed sync, or the server's answer on the web. Offline: a problem with Retry | here |
| Question | yes or no | here |
| Saving | the commit. Failed: a problem with Retry, and the draft is kept | at Checking, and it is not saved twice |

### What is known of an account

Only a **new** account nobody has set up is filled by the start, and in doubt an account is not new (`StartAccount.IsUntouched`, read after
a confirmed sync). It is new when it was made on or after the day of the release (`StartDefaults.NewAccountsFrom`, **set it then**) and holds no trace
of a learner (`StartTraces`, one question for a device's database and the server's): no word, also none deleted; no resource but smart lists; no skill,
answer, plan, session, diary, conversation, photo or import; no level; and a profile as registering made it. Registering gives every profile
English and Korean, so languages alone say nothing. A new account goes to the onboarding on every client, also when its address was confirmed days
later; before, it went straight to Study.

| Account | What happens |
| --- | --- |
| New | The steps nobody has answered yet; then the words, the skill and the profile with the defaults |
| Any other, and words were tapped before signing in | "Add these 12 words to your mountain?", once. Nothing else of it changes |
| Any other with words, or whose start was finished | Study |
| Any other without a word | The word screen, when there is a list for its languages. It gets only what is tapped there, and nothing by itself |
| Not the address the draft was first used with | The question first, whatever it holds |
| Without one of its two languages | The first screen asks for the one it lacks (`AsksLearning`, `AsksExplainIn`) and saves nothing else of it |
| Not confirmed (offline) | Study unless it looks new or lacks a language, and the draft waits. Otherwise Checking |

The router and the start agree on who belongs there, so nobody is sent from Study back to it (`No_account_is_sent_from_Study_back_to_the_start`
goes through every kind of account). Once a sync shows that an account was set up elsewhere, its onboarding here is over.
What the start of this device has begun goes on until it is finished, also after the app was closed or an answer was lost, while the account has nothing but the
level and the skill it made (`StartTrace`): one used elsewhere since goes to Study, and gets no starter words.

The version before kept one thing of an onboarding left open, its marker (`onboarding_pending:<owner>`). Nothing answered is a new account to the start; what was
answered is the learner's own, and the account goes on as any other without a word (`An_onboarding_the_version_before_left_open_comes_through`).

A language is never saved unless somebody chose it: when the draft's is the account's other one, it is asked for, after the tapped words are saved.
`StartExistingAccountTests` runs the start for every kind of account with every kind of draft, on the web and on a device that then syncs, and compares every
row the account had.

### The draft

`StartDraft`: version, ID, two languages, tapped terms, which screens were answered, whether the words were agreed to, and a hash that tells
another account without naming anyone. It belongs to an account from the moment that account is known.
On a device it is in the preferences. On the web it is in the browser (`BrowserStartDraftStore`), where it outlives the page load
of a sign-in; read it from `OnAfterRenderAsync`, since there is no browser while prerendering. It is removed after the commit.

### What is saved

`IStartStore.SaveAsync` is one transaction: `DeviceStartStore` with its queued changes, `StartRepository` on the server.

- One resource for each place, type Vocabulary List, with its `SourceKind` and a title in the app's language then; the skill "Everyday Korean"
  when there is none in the language; `start.finished`.
- A new account also gets its profile: the name (the account's, else what stands before the @), the two languages, the app's language, 15 minutes, A1.
  Any other keeps its own, and gets no skill.
- IDs come from owner, draft and item (`SyncIds.StartResource`, `StartWord`, `StartSkill`), so saving twice, on a device, on the web or both, makes
  the same rows, and another owner gets others.
- A word the learner has (same term as the duplicate check compares it, same language) is linked. A deleted one comes back with its
  history, unless it was deleted after the start was saved. A device cannot know of a deleted word, so the server does it when the resource arrives (`docs/sync-contract.md`).
- **Nothing tapped by a new account:** the reviewed Korean pack, without AI, when things are explained in English. Otherwise the AI writes the words, as today; the
  account is set up before it is asked, and when it fails the learner can retry or go on.

### The language to explain in

It is the profile's native language. The app's language is the same when the app has it (English, Korean), and English otherwise. The old onboarding
always stores English. Until the account exists, the screens follow the choice, else the device.

### The words to tap

`StartWords` has 41 Korean words with English meanings. **Nobody has reviewed them** (`Reviewed: false`), so a shipped build skips the screen. Debug
shows it. A Release build with an app ID of its own shows it with `-p:ShowUnreviewedStartWords=true`; the build refuses that for the app IDs people
have and for the web app (`Directory.Build.targets`). Once reviewed, set `Reviewed` to true and nothing else.

### The first plan

Made on the device from the rows just saved: no AI, no sync. With 12 new words and 15 minutes it is

1. Vocabulary Quiz, 5 minutes, with all 12 words;
2. one longer step of 10 minutes: Cloze, Translation or Writing, which changes with the day.

There is no reading or listening, because word lists have no text and no sound. The quiz takes at most 15 new words and never less than 5 minutes,
so one word gives the same plan, and so do the 20 starter words. The pictures have three steps of 5 minutes.

### Tab introductions

`TabIntroductions.OpenAsync(profiles, owner)` gives the tabs whose card is still to be shown: read it after a sign-in and after a sync.
`Card(tab, text, mountain)` is the card, `GotItAsync` ends it. Kept in `LearnerSetting` for all languages (`intro.study`, `intro.library`, `intro.settings`,
`intro.sam`), so another device does not repeat it. An older server keeps a name it does not know, and an older app ignores it.

- Only for accounts made since `StartDefaults.NewAccountsFrom`.
- Settings' card is shown while both guesses stand. The Library's counts the words, and says "tapped" only when some were.

### Not as in the plan

- The phone's extra screen "Where have you met Korean?" is not a step: the words are grouped by place anyway.
- Emailed codes, Apple and Google belong to milestone 8.

## Milestone 7: the web and MAUI

`src/SentenceStudio.UI/Pages/StartPage.razor`, at `/start` and at `/onboarding`, where the router sends a new account. It replaces the old web
onboarding. Name, minutes and level are not asked any more; Profile and Settings have them.

- **Open to everybody.** Somebody who is not signed in gets `/start` from the front door (`/`) and the sign-in from any other address
  (`PostLoginRouteApplication.ForSignedOut`). The page has no navigation and no Sam around it.
- **Account.** `LoginPage` and `RegisterPage` themselves, with `Embedded` and the start as their return address, so there is one sign-in and one
  registration. The start's asks for no name. "Create one" on `/auth/login` leads to the start; `/auth/register` stays.
- **The page load of a sign-in** comes back to `/start`, which reads the draft from the browser and goes on. While prerendering it shows its first
  half without the questions.
- **After it** the learner's language is set (a cookie on the web) and What's New is not shown to somebody new.
- **The database away:** the start gives up after 20 seconds and offers Retry, where the server's own retries go on for minutes.
- **A phone** has the small mountain above "That's enough", in sight while the words scroll.
- With Reduce Motion no dot falls.

The introductions are `<TabIntro Tab="..." />`, a card in the page's flow: on Study under Self study, on Settings at the top, in Sam's panel above the
conversation, in the Library above its list, or above the mountain where that stands beside the list. `/library/mountain`, which Study opens on a phone,
has it only when the list has not shown it on that visit. On Study the card comes first: today's mountain takes only the room the
column has left (`study-mountain.js` measures it with the card in it), so it appears once the card is gone, unless both fit.

## Milestone 7: iOS

`Views/Account/`: `StartComponent` (the page), `AccountForms`, `StartButtons`, `StartPictures` (the two mountains); `App/AppController.Start.cs` and
`AppController.Introductions.cs`. The old onboarding, sign-in, register, recovery and sync-wait pages are gone.

- **The way in.** `AppController.FollowStartAsync` runs at the end of every action. Nobody signed in: `LoadAsync`. Somebody signed in, at a launch too:
  `EnterAsync`, and the tabs (`HasAuthenticatedShell`) open only when it is done and `CompleteStartAsync` agreed. They open in that learner's language.
  For most launches there is nothing to decide, and the launch picture stays until the tabs are there.
- **Waits.** The first sync of a sign-in, and a session that could not be renewed, are shown as the start's own "Reading your account" with "Try again".
  Without a known account "Sign in or create an account" is there as well.
- **Without a connection** the page somebody is on stays: the form with the reason while it signs in, the wait while it is tried again. When the start is done but the
  session cannot be confirmed (the last minute of its token), the tabs stay closed and "Try again" and "Sign out" are there; nothing repeats by itself.
  A session stays held through a wrong password on the form opened over the wait, so Back leads to "Try again" (`StartRules`). A reason stands on the form
  whenever a sign-in ends with nobody signed in, and goes when the form is left.
- **After a change of network** the kept connections lead nowhere, and a request on one waits for its whole time-out. `NativeConnections.Renew` has the next request
  open its own and cuts off none under way, so a large first sync keeps its time. iOS calls it when the app is active again and when the connectivity changes.
- **A tap is never dropped.** The start's actions do not wait for the app's other ones (`UseStart`); the presenter takes them one after the other.
- **Layout.** Side by side from the width and up to the text size at which Study has its two columns; the picture side is 46 of 100, and a half when a foldable
  is partly folded. Narrower it is one page that scrolls. The words' buttons stay in sight from 560 points of height, else they end the page.
- **The forms** ask for what they asked before, without the name, which Profile has. Large text on a rule. What went wrong stands over the button. The automation
  IDs of the fields and buttons are the old ones, except `native.register.display-name`, which is gone.
- **The small mountain** is drawn in one canvas of its own. Only it is drawn while a dot falls.
- **IDs:** `native.start.learning`, `.explain`, `.begin`, `.account`, `.word.<place>.<number>`, `.count`, `.enough`, `.skip`, `.back`, `.add`, `.do-not-add`,
  `.retry`, `.continue`, `.sign-out`, `.title`; `native.intro.<tab>` with `.got-it`.

What the old onboarding did, and where it is now:

| Before | Now |
| --- | --- |
| Welcome | The first screen |
| Native and target language | The first screen, filled in from the device |
| Name, with suggestions | What stands before the @; Profile |
| Minutes and level | 15 and A1; Languages, as Settings' introduction says |
| Starter words and the skill, or neither | The tapped words, else the starter words, and the skill. "Neither" is gone |
| A step for each thing being saved | "Starting your mountain", with "Try again" and, without starter words, "Go on" |
| An onboarding closed halfway | The draft, at each step; also one begun in the version before, for its account alone |
| A profile without a language to learn | The first screen asks for that one |
| Sign out | Wherever somebody is signed in |

The introductions: on Study under Self study, where today's mountain gets what the card leaves; first in the list of the Library on a phone, and above the mountain
where that stands beside the list; first in Settings' list; first in Sam's conversation, which then opens without the keyboard. The mountain that Study opens on a
phone has the Library's card only while the list has not shown it.

## Milestone 7: Android

`AndroidSliceShell.Start.cs` (what it does) and `.Start.Compose.cs` (the pages), `AndroidStartRules.cs`, `AndroidStartFall.cs`, `AndroidStartDrawing.cs` and
`AndroidSliceShell.Introductions.Compose.cs`. It replaces the old onboarding and the old sign-in page. Steps and texts are `StartPresenter`'s and
`StartText`'s.

- **Everybody passes it.** `HandleAuthAsync` gives each signed-in owner to `EnterAsync` and opens Study at `Done`. The launch look stays meanwhile, and ends
  sooner only for a step that asks somebody something (`AndroidStartRules.NeedsSomebody`), so a learner who has all goes straight to Study.
- **The sign-in comes first.** While the account is synced the page is the start's "Reading your account", with its Retry. A kept session that cannot be
  confirmed shows the sign-in with Retry and no other step, also while that is tried and after a refused password (`AndroidStartRules.HoldsSession`).
  It offers no other account meanwhile.
- **A token that cannot be renewed** at the end of the start (`CompleteStartAsync` is false and the state is still the learner's) is the offline page. Only the
  learner tries again, and can sign out.
- **Account.** Sign-in, registration and recovery are the forms there were, with their test tags. Registration asks for no name, so `native.auth.register.name` is gone.
- **Layout** is that of an activity's step (`NativeAdaptiveLayout.ActivityLayout`): two panes from 700 dp, on each side of a hinge that is half open, one column
  else and above 160% text. On a tabletop the forms are whole in the upper half. Under 560 dp the buttons scroll with the page.
- **The small mountain** is drawn from one fixed size, so a fold or a turn moves no dot. A word falls in once; with animations removed it is there at once.
- **On a phone** the first screen's colour goes up behind the clock, whose colour then follows the theme's text on it.
- **The words** show in Debug, and in a Release build with an app ID of its own and `-p:ShowUnreviewedStartWords=true`. MSBuild calls an Android app a
  Library, so `Directory.Build.targets` asks for `AndroidApplication` too, also where it refuses them in a shipped app.
- **Given up after 20 seconds** (`NativeStartConfirmation`): after airplane mode a request can wait for its whole time-out on a dead connection.
  Retry forgets that the server did not answer a moment ago (`TryAgain`).
- **Introductions** are read before Study is shown, so nothing moves for them. Sam's is the first row of the conversation and scrolls with it; the Library's is over
  its list on a phone and over the mountain beside it. What the start or "Got it" saves does not show "Sync is pending" unless that sync fails.
- **The address** of who is signed in (`IAuthService.UserName`) was the display name until the next launch, so a new account was asked about its own words.

### The connections on Android

Sign-in and sync go through .NET's own handler (`NativeConnections`). That is no change for Android: `IHttpClientFactory` takes it when no
other is named, as a probe on the emulator showed. The AI clients name `HttpClientHandler`, which is the platform's. Both were asked the same
things on `SS_Fold`, API 36:

| | .NET's | The platform's |
| --- | --- | --- |
| A certificate by a user-installed CA | Refused | Refused |
| The device's proxy | Ignored; used with `AndroidSystemProxy` | Used |
| Plain HTTP that the network security configuration forbids | Sent | Refused |
| The first request after airplane mode | No answer in 40 s; answered with `Renew()` | 10 ms: it drops its connections itself |

.NET's stays: it is the one sign-in and sync ran on before, and what it does with a request under way has the same tests as on iOS. With the platform's
all of that would have to be proven again for no gain that is left, now that what .NET's lacked is added:

- **Dead connections:** `AndroidNetworkWatch` calls `Renew()` when the default network is another one, or the same after it was lost
  (`AndroidNetworkChange`). It is registered from `OnCreate` to `OnDestroy`, and `OnResume` looks once itself. The same network is no change.
- **The proxy:** `AndroidSystemProxy` asks Android's `ProxySelector`, set as `HttpClient.DefaultProxy`. A VPN is under both.
- **Plain HTTP** is left to the build: Release takes no API address but HTTPS.

R8 has nothing to do with the choice, as the app uses both. Signing in right after airplane mode took a second, where it was 60. A sync that had waited eight seconds for its
answer while the device went from mobile data to Wi-Fi got it.

| The old onboarding | Now |
| --- | --- |
| Welcome, the two languages | The first screen |
| Name, and eight names by the AI | Not asked: what stands before the @. Profile has it |
| Minutes and level | 15 and A1. Settings' card says so; Languages has both |
| Starter words, or none | The tapped words, else the starter words, always. "Go on" only when the AI wrote none |
| Steps, Back, Sign out, "sync is pending" | Back and system Back, Sign out, the offline problem |
| Goes on after it was closed | The draft, at each step. One the old onboarding left half done is a new or an empty account to the start |
| Study without a target language sends the learner to it | The first screen with what is missing |

## The opened Duo, after the Captain's first look

What was seen on Duotopia, its cause and what stands there now on iOS. Android is below.

| Seen | Cause | Now |
| --- | --- | --- |
| The Library's list was gone, with no button for it | Three columns do not fit beside each other at 951 points, so the system put the list away; the mountain lay over the split view, inset by the list's width | A phone has the system's two columns, the list and the open page. The mountain is the page when nothing is open. Upright the list waits behind the system's button. An iPad keeps three columns |
| By practice and Over time did nothing | The hold that moves the lens was on the whole page, and a system segmented control gets no touch under such a gesture. An accessibility action still changed it, which is how it had been checked | The views stand over the page, outside the gesture |
| The start's words lay across the hinge | The halves were 46 and 54 of 100 of what the side controls leave | An `ArrangementView`, as in the activities. Its first share is measured, so that the halves meet in the middle of the window |
| Back was in the page | It was drawn by the app | A toolbar button; the system puts it in the rail |
| The tab bar's icons were filled | SwiftUI fills a symbol in a tab bar | The design's four pictures, `Tab.Image` in the SwiftUI package (0.2.1-local.20270101.2) |
| The app icon was the old one | It was planned for milestone 9 | The design's ten dots, measured on its sheet (`scripts/draw-icons.py`). Android has them too; the web and MAUI still have the old one |

Found on the way: on an iPhone that is not a Duo the Library's search field was under the tab bar. It is at the top there now.

**To check the open size without a Duo:** `xcrun devicectl device appResize start --device <iPhone simulator> --preferred-size 951x669` gives a running
app a display of that size, and `appResize set` folds and turns it. `simctl io <simulator> screenshot --display=4` takes its picture. It has
no side controls and no hinge. Use real touches (`ailoha ui tap --touch`), not activation.

### The design itself

The plan's pictures are exports of the Captain's design canvas ("moeum: app and website concept"), which holds more: the look
(colours, wordmark, icon, type), exact sizes, and rules the plan leaves out. Read there before drawing anything.

- **Name:** moeum in every text the learner sees, 모음 moeum as the wordmark. IDs, folders, the token issuer and the repository keep
  the old one.
- **Default theme:** moeum, for everybody who never chose one.
- **A wrong answer is not red in moeum:** the text's colour, a dashed line, a cross and its words (`AppColors.Wrong`; `palette.Wrong` on Android).
- **Type of the start:** 92 points for the headline on a Duo and 74 on a phone, tracking -0.04; 52 and 40 for a title.

Kept apart from the drawings on purpose: the system's tab bar, segmented control, list rows and navigation title; a second chip width where the ring has its
room, so that a tap moves nothing; an email form in place of Apple, Google and a code (milestone 8).

**Korean is Noto Sans KR** in every app, in moeum: five weights with every modern syllable and no Hanja, 2.8 MB each
(`scripts/subset-noto.sh`), behind Instrument Sans and Bricolage Grotesque. The Captain asked for it in place of the plan's choice.

### The design on the web and in MAUI

| What | Where |
| --- | --- |
| The four line icons, for every theme | `.ss-icon-mountain`, `-books`, `-gear`, `-chats` in `app.css`; `scripts/draw-icons.py` draws them |
| The wordmark | `.wordmark`, on the start and the sign-in pages |
| `favicon.png`, and MAUI's `appicon.svg`, `appiconfg.svg`, `splash.svg` | `scripts/draw-icons.py`. On Android the dots are drawn at 0.65, inside what a round launcher icon shows |
| A wrong answer | `--ss-wrong` and `--ss-wrong-fill`: every theme's danger colour but moeum's, which is the text's with a dashed line, a cross and "You wrote". `.text-wrong`, `.alert-answer-wrong`, `.btn-answer-wrong`, `.answer-sign` |
| The buttons of a step | `.practice-buttons .btn`, and `.activity-button` in the activities that do not have the shared screen. Capsules in moeum only |

The start's sizes and the 32 pixels between its groups are for every theme, as on iOS; Brick and the faces are moeum's.
On a phone "First, two quick answers" is only for a screen reader, as the design has no such line there. The three views of the mountain
were never blocked on the web: nothing around them holds a gesture.

### Korean words by level

`LevelWords` holds 881 words of level 1 and 1,928 of level 2 (`lib/content/levels/korean.tsv`), for whoever studied before. It is the
design's "TOPIK words" under another name, as the list is the National Institute of Korean Language's own and not the exam's.

- **Where:** first on the start's word screen, and in the Library's Quick add (`LevelAdding`). On iOS the latter is a sheet,
  on the web and in MAUI the page `/library/levels` (`LibraryLevels.razor`), which goes back to the Library and has it read again.
- **What it makes:** a Vocabulary List for each level, source "Word list", found again by its tag. Words the learner has are linked. A
  level is not offered twice; one whose list was deleted can be added again.
- **One spelling is one word** with all its meanings, as the start's words are matched by spelling everywhere.
- **IDs** are `lw:` and not the start's `sw:`, for which the server reads the learner's words once for each new one.
- **Sources,** named on the page, in each list's description and in the file: the words under KOGL Type 1, the meanings adapted from the
  same institute's dictionary under CC BY-SA 2.0 KR, which the file is under too. Read through and corrected by hand: a first meaning
  in the dictionary is often not the one a learner meets.
- **Measured** on a simulator: signed in with 882 words in 2.6 s, 1,928 more in under 5 s, all on the server. On the web with PostgreSQL on the
  same Mac, from the tap to the Library: 881 words in 0.2 s and 1,928 more in 0.4 s, where the save may take 20 s; a new account with 2,810 words
  was on Study after 2.5 s.
- **On the web** the small mountain with a level is one path for each source (`StartCrowd`), 50 kB for 2,810 words, sent again at each tap. Two tabs
  that add the same level make one list (`StartRepository`).

- **Measured** on a simulator: signed in with 882 words in 2.6 s, 1,928 more in under 5 s, all on the server.

### On Android

- **Korean.** Compose asks the next font of a family for another weight, never for a missing letter. `AndroidFaceFamily` gives it Android's own
  typefaces, one for each weight with Noto Sans KR of that weight as its fallback, through Compose's public `AndroidTypeface`. That has a name C#
  cannot implement, so it is a Java proxy, and R8 is told to keep it. The fonts are not compressed in the package, so they are read as needed.
- **The start** on an open foldable has its halves at the hinge, flat or half open (`AndroidStartRules.Halves`); turned, with the hinge across, it
  is 46 and 54 of 100 as on a tablet. Back is in Material's bar over the page. The clock is over both halves, so the orange starts under it. Lines
  of a Korean heading are further apart than the design's Latin ones, which would touch.
- **Headline on a phone:** 0.176 of the width, not 0.19. The font file has no narrower cut for large sizes, as the web's variable one has, and "The drama" is
  to fit one line.
- **Buttons** are capsules with a bold name of 17 in moeum (`ButtonShape`, `ButtonName`), and 48 high where the design has 56: what is typed needs the room over the keyboard.
- **The mountain's views** are Material's segmented buttons and had no gesture over them: each was reached with `adb shell input tap`, open and folded.
  Its number is 54 beside the list and 40 on a phone, with the month over it. Held as a book the Library's list goes up to the hinge.
- **Words by level** are a page in the place of the mountain, or over the list on a phone (`AndroidSliceShell.Levels.cs`).
- **The launcher icon** is the ten dots inside the circle of 66 dp that every mask shows, with a layer for themed icons.

## Waiting for an activity, and choosing what to read or watch

### Waiting

Every activity shows the page it will be on while its content is read or written, as Cloze did first: bars where the text will stand, a line that says what
is being done, and after eight seconds "This can take a little while." The design has no waiting state, so Cloze is the pattern.

- **iOS:** `ActivityWait` (the bars and the line) and `ActivityScreen.Waiting`, `WaitingChapter` and `WaitingPicture`. It runs while it is drawn: nothing starts or
  stops it. The spinner and its line come after a third of a second, so content that is there at once does not flash them. Without motion the bars stand still.
- **Android:** `WaitSaid`, `WaitBar`, `WaitBlock`, `WaitRow` and `WaitLines`, and the pages `ActivityWaiting` and `ActivityWaitingChapter`
  (`AndroidSliceShell.ActivityWait.Compose.cs`). The bars are Compose's own infinite transition, read only where they are drawn. `AndroidWaits` keeps when a wait
  began, as an unfolded phone composes the page anew. The line that it takes longer has its own room from the start, at every text size.
- A page that waits has to keep the widths of the page that follows. Before a pane is measured its share of the window is used, not the window.

### Choosing a resource

Reading and Video Watching need a resource. Outside a plan step they open with the first chosen one that works for them, and otherwise ask
(`ActivityResources`, `NativeResourceChooser`):

- **What is offered** is everything that works, newest first: for Reading, what has a text with sentences; for Video Watching, what has a YouTube link, whatever its type.
  From nine on there is a search field. Smart lists and other languages are left out.
- **Their tiles are always on.** Before, they were off in Self study with nothing chosen, and Reading under a plan with only word lists opened on "No transcript".
- **Sam** asks the same way when it opens one of them without a resource that works.
- **On Android** the picker is a sheet on Study, so Sam opens Study first when he was asked from another tab. With the search field the sheet keeps its height.

### When there is nothing to work with

An activity without anything to work with lets the learner bring it in on its empty page, and then starts with it. Nothing sends them to the Library.
`MaterialAdding` (shared) has the logic; a client gives it `IActivityMaterialSource` and draws the page.

| The activity needs | It offers |
| --- | --- |
| A text (Reading) | A field to paste one, or a YouTube link whose captions are read. They have to be in the language studied |
| A video (Video Watching) | A YouTube link. Captions in the language studied come along when there are any |
| Words (every other activity that takes the focus's content, Daily Review, Conjugation, Minimal Pairs) | Words by level where the language has them, otherwise the start's starter words; and a field with a word and its meaning on each line |

- Words are offered only to somebody who has none in the language studied. With words, an empty activity is empty for another reason and says it as before.
- A learner with no resource at all still sees Study's own start page, which has no activity tiles.
- **iOS:** `AppController.Material.cs` and `MaterialPage`. A page says `IsEmpty`, and the app draws this one in its place.
- **Web and MAUI:** `ActivityMaterialOffers` opens the offer when a page has found nothing to work with, and `MaterialPage.razor` draws it: on the
  activity's page, and in Study's dialog for Reading and Video Watching. `ActivityMaterialSource` is the same for both, over each host's own stores.
  What was added goes into the address in place of the entry (`ActivityAddress`); a plan step keeps its own. Time is counted, and a practice
  row begun, once there is something to do.
- New words cannot be in Daily Review on the day they are added, and Minimal Pairs still needs a pair to be made: both say so after the adding.
- **Android:** `AndroidSliceShell.Material.cs` has the steps and `AndroidSliceShell.Material.Compose.cs` the page; what reading or watching needs is asked in the
  picker's sheet. `FollowEmptyPage` runs with each publish and finds what is empty on the screen. What is typed is kept with the visit, so a fold or a turn of the
  phone keeps it; like the other fields, it is gone when the system ends the app. The field in use and its button are moved over the keyboard together.
  A page of the same kind that is opened while something is still being added waits for it and then goes on.

The name is written **moeum**, in lowercase, also at the start of a sentence. `validate-code-rules.py` finds any other spelling.

## The website

`src/SentenceStudio.Marketing` is the canvas's "Home page", drawn at 1280 and at 390 wide. Between them each size goes in a straight line from one to
the other (`--grow` in `site.css`). There is no Bootstrap and no script.

- **The mountains** are the design's own dots, as SVG in `wwwroot/images`, one file for a wide and one for a narrow page. They do not come from `MountainLayout`.
- **The app's picture** is the foldable from 1100 wide and the phone below. It is one image with a text: nothing in it can be used.
- **Bricolage Grotesque** is not the apps' file. That one has a single width of letters, and "The drama counts." would be 1244 wide in place of 1112. The site's
  `BricolageGrotesque-ExtraBold-opsz.woff2` has the optical sizes 12 to 96, as the design does. It is made with fonttools of `fonts/variable/BricolageGrotesque[opsz,wdth,wght].ttf`
  at the commit in `font-provenance.json` (SHA-256 `413e7357809ddd12fd80a96a8a396de0e401638d4acd3cb3e37532f0472ac682`): `fonttools varLib.instancer <ttf> wght=800 wdth=100`, then
  `fonttools ttLib.woff2 compress`.
- **Noto Sans KR** is there under two names: for Korean letters within other text, and for lines that are Korean, which take their height from it.
  Japanese and Chinese are drawn by the system's fonts.
- **Favicon:** `favicon.svg` of `scripts/draw-icons.py`, and `favicon.ico` of the web app's `favicon.png`.
