# Native review backlog

Review findings recorded instead of fixed during a review loop (correctness items are fixed;
these wait for a later pass). One line each: where, then the point.

## Word editor and every editor's Save (iOS and Android, review of 2026-11-10)

- `src/SentenceStudio.Native.Android/AndroidSliceShell.VocabularyExamples.Compose.cs` (`ExampleField`) and `AndroidSliceShell.Vocabulary.Compose.cs` (`WordField`): each keystroke redraws the whole editor twice, once through `RenderMoreNow()` and once through the browser's `Changed` (`OnMoreChanged` posts a publish). The immediate redraw keeps IME composition; the posted one could be skipped for `DraftText` and `ExampleText` changes.
- `src/SentenceStudio.Native.Android/AndroidSliceShell.VocabularyExamples.Compose.cs` (`ExampleBadge`): repeats `ImportBadge` (`AndroidSliceShell.ImportContent.Compose.cs`) with a border and no content description; one badge helper would serve both.

## Vocabulary wide layout (iOS, review of the `vocabulary-wide-layout` working tree, 2026-11-09)

- **Done (`parity-android-5`):** `src/SentenceStudio.Native.Android/AndroidSliceShell.Vocabulary.Compose.cs:241`: Android still shows the earlier wide controls and filter grid, has no filter-column toggle, and its phone sheet has no sort. The shared browser already has the sheet sort (`SetSheetSort`) and the remembered column flag (`ToggleFilterPanel`); the Compose screen needs the same layout (departures 61-65).
- **Done (`parity-android-5`, Recent lookups and Filters are icons):** `src/SentenceStudio.Native.Android/AndroidSliceShell.Vocabulary.Compose.cs`: on a 1080 px phone (API 36 emulator, 2026-12-18) the app bar title breaks mid-word ("Vocabul / ary") beside Recent lookups, More and Filters; the wide-layout change above should give the title the room first.
- `src/SentenceStudio.Native/Features/Vocabulary/VocabularyBrowser.cs:709`: in the phone sheet, Clear All Filters commits at once (as before) while sort waits for Apply, and Clear All leaves the sort alone. Decide whether Clear All should also reset sort, or wait for Apply like the other choices.
- `src/SentenceStudio.Native.iOS/Features/Vocabulary/VocabularyListUpdate.cs:1`: Vocabulary has its own in-place update (outline compare, region moves, toolbar copy) while Resources has `SameToolbarActions`/`UpdateResourceViewModeButton` in `ApplicationScene`; one keyed in-place update in the scene's `Replace` would serve every searchable page.
- `src/SentenceStudio.Native.iOS/App/ApplicationScene.cs:1062`: `Find(root, id)` is copied in `ApplicationScene` and `ActivityLogView`; one shared helper would keep them consistent.
- `src/SentenceStudio.Native.iOS/Features/Vocabulary/VocabularyListView.cs`: the active-filter chips row is rebuilt on each update, so its sideways scroll returns to the start when a chip changes (the counts row keeps its place).
- `src/SentenceStudio.Native.iOS/Features/Vocabulary/VocabularyListView.cs` (`Chips`): as before (and as the web), a chip shows the raw token ("status: learning", English in Korean too) and two chips of one type ("tag:a tag:b") share the ID `native.vocabulary.chip.tag`; give each a localized label and a distinct ID.
- `src/SentenceStudio.Native.iOS/App/ApplicationScene.Vocabulary.cs`: showing or hiding the filter column changes the page outline, so the page is mounted again and the results and column scroll return to the top; keeping the column mounted (or restoring the offset) would keep the place.
- `src/SentenceStudio.Native.iOS/Features/Vocabulary/VocabularyListView.cs` (`FilterFields`): each keystroke rebuilds the filter column, re-deriving the tag, lemma and language lists from the whole catalog (the earlier wide grid and the phone sheet did the same); cache the option lists per catalog load and keep the column when only the search text changed.
- **Done (`parity-android-5`, `parity-android-6`):** Vocabulary automation IDs. Android's old `native.vocabulary.view` segments and `native.vocabulary.wide.controls`/`.wide.filters` went with its new Vocabulary layout; it now uses `native.vocabulary.filters.open` as iOS does, plus `native.vocabulary.view.toggle` and `native.vocabulary.filters.panel` for its grid/list toggle and wide filter column, which iOS's List page does not have.
- `src/SentenceStudio.Native.iOS/Features/Vocabulary/VocabularyListUpdate.cs`: the filter column's pickers are rebuilt on every list redraw (a keystroke, a sync, a page width change), so a Menu picker open at that moment closes.
- `src/SentenceStudio.Native.iOS/Styling/LayoutMetrics.cs`: `DesktopWidth` replaces 768 in the Vocabulary page, `PageGutter` and the scene's breakpoint check; `ResourceColumns`, `VocabularyWordEditView` and `NativeAdaptiveLayout` still spell 768.

## Import Content (iOS, review of 4e1921a9..29d1fe54, 2026-11-06)

- `src/SentenceStudio.Native/Features/Import/ImportContentCoordinator.cs:736`: after a commit the target-resource list is read right away (one more redraw and a database read the result page does not show); it could be read lazily when Import more returns to the wizard.
- `src/SentenceStudio.Native.iOS/Features/Import/ImportContentView.cs:62`: `Page` detaches the previous draw's rows grid as a side effect of drawing; that move belongs to the scene, which owns the drawn nodes.
- `src/SentenceStudio.Native/Features/Import/ImportServiceText.cs:50`: the service's English is mapped back to keys with literals and regexes, which break silently when the service text changes; the service should return codes and arguments (B74).
- `src/SentenceStudio.Native.iOS/App/ApplicationScene.Import.cs:53`: `_importDrawn.Clear()` before the first draw is redundant (`ImportContentView.Page` clears it).

## Vocabulary Quiz autoplay and launch (review of `48c97189..4e1921a9`, 2026-11-06)

- **9. Off-main-thread work and Android parity of Back while loading.** `src/SentenceStudio.Native.iOS/App/ApplicationController.Quiz.cs:612` (StartQuizAsync), `src/SentenceStudio.Native.Android/AndroidSliceShell.cs:356`. Moving database work off the main thread at one call site was the wrong altitude. That Task.Run is reverted: iOS has a UIKitSynchronizationContext, and the presenter is not thread-safe. If quiz database work must leave the UI thread, do it in the presenter or data layer for every command (Open, Retry, Resume, Start fresh, Next). Android also has no queued Back while the quiz loads; decide whether it should match iOS.
- **10. Autoplay request workflow copied in both heads.** `src/SentenceStudio.Native.Android/AndroidSliceShell.Quiz.cs:74` and `src/SentenceStudio.Native.iOS/App/ApplicationController.Quiz.cs:292`. Prompt-shown dedupe, one request per turn, the linked token and its compare-and-clear are repeated in both heads (AGENTS.md: no platform copies of workflows). A presenter-owned `PromptShown(turnId)` that keeps the request's cancellation would remove both copies.
- **11. Android timing logs bypass ILogger.** `src/SentenceStudio.Native.Android/AndroidSliceShell.cs:360` and `src/SentenceStudio.Native.Android/AndroidSliceShell.Quiz.cs:81` use `Android.Util.Log.Info` instead of the head's `ILogger` pipeline (AndroidServiceHost), so the "quiz opening" and "prompt on screen" lines skip the logging configuration the presenter's "autoplay started/finished" lines go through.
- **13. Effect keys from identity hashes are not unique.** `src/SentenceStudio.Native.Android/AndroidEffectKey.cs:32`. `RuntimeHelpers.GetHashCode` can repeat for two live instances, so "a new instance restarts the effect" is not guaranteed (a photo render report or viewer focus could be skipped). A per-instance sequence number or reference tracking would be exact.
- **14. Effect keys allocate on every quiz recomposition.** `src/SentenceStudio.Native.Android/AndroidSliceShell.Quiz.Compose.cs:34,50`. `AndroidEffectKey.Of` runs twice per recomposition (each keystroke in the answer field): a params array, a boxed bool, escaped strings and a join, even when the key is unchanged. Typed overloads or a cached key would avoid it.

## Vocabulary Quiz "Use in a sentence" on web and MAUI (review of `935c17d7`, B70, 2026-11-06)

- **8. One shared VocabQuiz page factory for tests.** `tests/SentenceStudio.UI.Tests/Activities/VocabQuizSentenceShortcutTests.cs:230` (`AddQuizServices`, a leasing timer), `tests/SentenceStudio.UI.Tests/Activities/WordAudioCacheTests.cs` (`CreatePage`), `tests/SentenceStudio.UI.Tests/Audio/QuizAudioPersistenceTests.cs` (`CreateQuiz`) and `tests/SentenceStudio.UI.Tests/Activities/VocabQuizResumedSummaryTests.cs` (`ResumeSummaryAsync`) each wire the quiz page their own way. One harness factory that registers the quiz's services and opens it on seeded words would keep them in step.
- **10. Fallbacks for a word with no target term.** `src/SentenceStudio.UI/Pages/VocabQuiz.razor:1985` (`GetSentenceShortcutInstruction` falls back to an empty string) and `:1988` (`GetSentenceShortcutPlaceholder` falls back to the hard-coded English "the word"); the native card does the same (`src/SentenceStudio.Native.iOS/Features/Quiz/QuizSentenceView.cs:62`). They disagree, and "the word" is not localized. A word without a target term should not reach the shortcut; decide one rule and use a localized string if a fallback stays.

## Vocabulary Quiz prompt audio on web and MAUI (review of `947cd99e`, B70, 2026-11-06)

- `src/SentenceStudio.UI/Pages/VocabQuiz.razor:2907`: the `ObjectDisposedException` catch in `CancelPromptPlayback` is dead (the finally clears `_promptPlayback` before it disposes that source, so a disposed source is never cancelled), and `_audioDisposed ||` at `:2826`, `:2852` and `:2857` is redundant (every path that sets it also cancels `_audioLifetime`, which the playback token is linked to).
- `tests/SentenceStudio.UI.Tests/Activities/VocabQuizSentenceShortcutTests.cs:518` (`OpenQuizAsync` word seeding) and `:602` (`LeasingTimer`): the seeding and the timer fake are repeated in `tests/SentenceStudio.UI.Tests/Activities/VocabQuizResumedSummaryTests.cs` and `tests/SentenceStudio.UI.Tests/Audio/QuizAudioPersistenceTests.cs`; they belong with the one quiz page factory of item 8 above.
- `tests/SentenceStudio.UI.Tests/Activities/VocabQuizSentenceShortcutTests.cs:525`: when setup after `ActivityPageHarness.CreateAsync` throws (seeding, render, or the wait for the first turn), the harness is never disposed, so its SQLite connection, renderer and temp AppData directory leak for the rest of the run.
- `src/SentenceStudio.UI/Pages/VocabQuiz.razor:2018`: the placeholder still falls back to the hard-coded English "the word" (item 10 above; not fixed here).
- `src/SentenceStudio.UI/Pages/VocabQuiz.razor:2096` and `:2178` (seen while fixing, not in the review): sentence grading failures log the learner's sentence and target word (the second at Error); like the audio log, they should log the failure type only.
- `src/SentenceStudio.UI/Pages/VocabQuiz.razor:3051` (seen on the branch WebApp, not in the review): leaving the quiz by navigation after a browser clip played logs "Could not stop browser quiz audio" with a `JSDisconnectedException` from `DisposeAsync`, because the circuit is already gone; the browser page and its audio are gone too, so it is a Warning for nothing.

## Vocabulary word ownership (one runtime rule, `b88a4dd4`, 2026-11-06)

Resolved by B81-B84 (owner-only words, 2026-11-06): the Coach remove-word orphan case (a word recorded to no one is no longer found by the Coach), save/upload stamping (removed), `AvailableTo` (owned-only), `GetResourcesForVocabularyWordAsync` (the learner's resources only) and `SaveWordAsync` writing to a word recorded to no one (refused). Still open:

- `src/SentenceStudio.Shared/Migrations/20261104162953_AddSyncDeletionLog.cs` (`sync_deletion_by_word`): the deletion log still names a deleted ownerless word's owner from its links and progress, to choose which devices receive the delete. It decides delivery, not permission; a later migration could make it recorded-only.
- `src/SentenceStudio.Api/Sync/NativeSyncStoreBindings.cs:148`: the check that a store's earlier headerless history names only this owner sees fewer owners (words are no longer inferred); the other tables still name them.
- Production data (2026-11-05 dump): 213 ownerless words are linked only from 2 resources that have no owner and 28 only by a deleted account's progress; they are now hidden from everyone (rows kept). Deciding whose the 2 resources are (the Captain's call, like the audio rows) would let the backfill record the 213. The 96 shared words are recorded to the Captain by `scripts/record-shared-vocabulary-words.sql` before the hiding change ships (runbook "Ownerless shared words and withheld rows").
- Devices: a device's local copy of a word keeps whatever owner it last downloaded. Words the server recorded at the 2026-11-05 deploy reach every device whose anchor predates that stamping; a word an older build uploads without an owner is touched back by the server. A word the device holds with no owner that the server never re-sends (it did not change since the device's anchor) stays hidden on that device until the server row changes; nothing is deleted.

## Owner-only words (B81-B84, 2026-11-06): cleanup and altitude

- `src/SentenceStudio.Shared/Data/VocabularyEncodingRepository.cs`, `src/SentenceStudio.Shared/Data/VocabularyLearningContextRepository.cs`, `src/SentenceStudio.Shared/Repositories/MinimalPairSessionRepository.cs`, `src/SentenceStudio.Shared/Services/VocabularyFilterService.cs`: registered or present but with no callers; their word reads are unscoped (no owner at all). Delete them, or scope them, before anything calls them. `VocabularyEncodingRepository.SaveAsync` would now be refused by the save guard for a new word (no owner).
- `src/SentenceStudio.Shared/Data/VocabularyProgressRepository.cs` (`GetByWordIdsAsync`): still returns every learner's rows for the IDs (its callers filter afterwards); a scoped overload exists (`GetByWordIdsForUserAsync`).
- `src/SentenceStudio.Shared/Services/ContentImportService.cs` (Update mode "shared word" detection) still decides a sentence's owner by its resource and still clones a word other learners' rows use; under the owner-only rule the reuse pool is the learner's own words, so the clone path is only reachable for legacy shared rows. Simplify with the import-hardening work.
- `src/SentenceStudio.UI/Pages/Vocabulary.razor:833` reads `w.ExampleSentences?.Count`, which the list query never loads, so the encoding label always counts 0 sentences (pre-existing).
- `src/SentenceStudio.UI/Pages/ResourceAdd.razor`: a refused creation shows the status code (`Invalid`, `AlreadyExists`) inside the localized "Failed to save" text; a specific localized message per status would be better.
- `src/SentenceStudio.Native/Adapters/NativeOwnerStoreWriteGuard`: still exempts `VocabularyWord` (the save guard now covers new words; updates keep their stored owner).
- `src/SentenceStudio.Native.iOS/App/ApplicationController.Quiz.cs:~1010`: a Debug-only preview read of words is unscoped.
- `src/SentenceStudio.Shared/Data/ExampleSentenceRepository.cs` (`CreateFromReadingIfNewAsync(string)`): loads the word by ID with no owner check, so a sentence could be recorded to the learner on a word they cannot see (it would stay hidden with the word). Scope it with the import-hardening work, which owns this file.
- `src/SentenceStudio.Shared/Services/SmartResourceService.cs`: the struggling, phrases and sentences selections read progress through `VocabularyProgressRepository.ListAsync()`, which uses the device's active learner, then filter by the learner passed in; on a host where those differ (the web) they come back empty. Pre-existing; pass the learner through.
- Smart resources were created twice for a new learner on the isolated E2E stack (2026-11-06: two "New Words Practice", "Struggling Words", "Phrases" and "Sentences" for e2e@test.local after its first web sign-in); the initialization looks racy. Pre-existing, not caused by the owner rule.
- `tests/SentenceStudio.UnitTests/AppOperations/ApplicationOperationConcurrencyTests.ConcurrentConfirmationUse_ConsumesExactlyOnce` failed once in a full run and passed three times alone (timing flake, unrelated).
- `SyncRowOwners.GetStoredWordOwnersAsync` is a named pass-through to `DirectOwnersAsync` (review finding 14); kept as the one name for "a word's recorded owner".

### Seen fixing the review of `bf701c42` (B85, 2026-11-06)

- `src/SentenceStudio.Native/Adapters/NativeResourceStore.VocabularyBrowser.cs` (`HasConstituentLinks`, the save's type-change check): any part link counts, a hidden part's included, so the native editor refuses a type change ("This word has constituent links") on a word whose parts it shows none of. Safe (nothing is deleted), but the message is confusing there.
- Plans and the quiz pools disagree on unlinked words: `GetDueVocabularyAsync` and `GetDueVocabCountAsync` take only words one of the learner's resources links (the Brot guard B85 now relies on), while the all-words quiz and the Vocabulary page show every word of theirs. A due word the learner unlinked from every resource is never in Today's Plan. Decide whether the plan should follow the owner-only rule too.
- `ContentImportService.CommitImportAsync` and `VideoImportPipelineService.CreateLearningResourceAsync` reuse only the learner's words that one of their resources links, so importing a term the learner already has outside every resource creates a duplicate word.
- Sam's write receipts are English except the new kept-word reply of remove-word (`Coach_VocabularyRemoval_*`, by the learner's `DisplayLanguage`); the rest (and the removal preview, which still says "Remove ... from your vocabulary" before the delete decides) are English only, as before.

## Import Content example sentences and retries (review of be58487f..548b9a61, 2026-11-06)

- `src/SentenceStudio.Shared/Services/ImportExampleSentencePolicy.cs`: a comma list of target-language words (`사과, 바나나, 포도`) can still be kept as an example; it shows no meaning, but it is not a sentence. The prompts ask for no example there.
- `src/SentenceStudio.Shared/Services/KoreanPredicateMatcher.cs`: honorific replacement verbs (드시다 for 먹다, 주무시다 for 자다, 계시다 for 있다) and a stem written without a space after the word before it (잘먹었어요) are not found, so those rows keep no example. `TranscriptSentenceHarvestService` still has its own plain-substring copy of the word check.
- `src/SentenceStudio.Shared/Services/KoreanPredicateMatcher.cs` (B72 third review): on an exact stem match any ending's first syllable counts as an ending, so 보고서 (report) is found for 보다, 가게 and 가지 (shop, eggplant) for 가다, and 돼지 (pig) for 되다. The cheap-looking rule (the rest of the word is a known ending, then particles) needs an ending grammar: tense and honorific combinations (셨겠어요), auxiliaries written as one word (먹어봤어요, 해주세요) and -고서, a real ending, so 보고서 cannot be told from 먹고서 without a dictionary. Truly ambiguous words (가게, 가지) would stay accepted either way.
- Web run 2026-11-06: the AI returned no `exampleSentenceTranslation` for imported examples (the structured-output schema comes from the running API build); recheck after the API deploy, and if still empty, decide whether a missing translation should be filled by the translation step.
- B76 lists the other hand-rolled execution-strategy transactions (`LearningResourceRepository.DeleteVocabularyWordAsync`, `PlanService.ExecuteRevisionUnitAsync`, `VocabularyPartOfSpeechBackfillService.CommitBatchAsync`, the app-operation store and maintenance); none has a `verifySucceeded` check except `DeleteResourceAsync`. Not migrated.
- Resolved by B82 and the owner-only merge (2026-11-06): `ContentImportService.CommitImportAsync` (`existingUserWords`) and `VideoImportPipelineService.CreateLearningResourceAsync` (now inside `RetryableTransaction`) reuse only words recorded to the learner; any other term becomes a new word recorded to them.
- `tests/SentenceStudio.UnitTests/Abstractions/AuthTokenStoreTests.cs` (`Logging_NeverIncludesTokenValuesOrLengths`): fails in a checkout whose path contains the token length digits (this worktree, `...b36d`), because the log text includes the path.

## YouTube channels and import history (iOS, review of `548b9a61..527c6a50`, 2026-11-06)

- **API timestamps are host-local.** `src/SentenceStudio.Api/Program.cs:76` (also WebApp and Workers) sets `Npgsql.EnableLegacyTimestampBehavior`, so `timestamp with time zone` values are read back as host-local `DateTime` (Kind Local) and model JSON carries the host's offset (for example `MonitoredChannel.LastCheckedAt` from `/api/channels`). It predates this branch and stays out of scope; the import history now converts to UTC (`VideoImportResponse`) and the native client compares instants, but every other endpoint still returns host-local times.
- **A second retry starts a second pipeline.** `src/SentenceStudio.Api/ImportEndpoints.cs` (`RetryImport`) and `VideoImportPipelineService.RetryImportAsync` take an in-progress import as stuck from its `CreatedAt`, which a retry does not change, so a just-retried import can be retried again at once and two pipelines run on the row. Kept as the source has it; the native history now hides Retry for a row it retried until the row fails or is stuck counting from the retry.

## Conversation voice mode (iOS, review of `d8df0599..c55822d8`, 2026-11-06)

- **The API fetches a token and builds a realtime client for every secret.** `src/SentenceStudio.Api/RealtimeEndpoints.cs` (`RealtimeClientSecretIssuer.MintAsync`) calls `DefaultAzureCredential.GetTokenAsync` and constructs a new `OpenAI.Realtime.RealtimeClient` per request, outside the resilient `openai` HttpClient that the chat clients use. In Azure the managed identity caches its token; locally `AzureCliCredential` runs `az` each time (about 1-2 s per voice start), and a transient Foundry 5xx is not retried (the learner gets "Voice could not start" and can tap again; the failed attempt no longer counts against the 10-per-5-minutes budget).
- **Starting the audio holds the presenter lock.** `NativeConversationPresenter.StartVoiceAsync` awaits `INativeVoiceAudio.StartAsync` inside the gate, so Back waits for the audio session to activate (a few hundred ms). Moving it outside needs one more generation check.
- **Keyboard after Return.** The SwiftUI bridge has no focus control or `submitLabel`, so the keyboard closes after each sent message (Messages keeps it open) and Return shows the plain return key, not "send". Both need small `Microsoft.SwiftUI` additions (`.focused`, `.submitLabel(.send)`).
- **Android has no voice yet.** The shared presenter offers voice only when the head registers `INativeVoiceAudio`; Android has none yet (AudioRecord/AudioTrack with the echo canceller; the Captain approved it on 2026-11-07). Its composer follows iOS since 2026-11-07 (no Send button).

Review of the voice pace and read-aloud change (2026-11-06; correctness findings fixed in the same commit):

- **The pace log reads the whole session.** `ConversationVoiceSession.LogPace` writes the `session.updated` model to JSON and parses it to read speed and silence. It runs once per pace change and never logs content, but the typed `RealtimeServerUpdateSessionUpdated.Session` properties would avoid the copy (it includes the instructions with the learner's recent turns).
- **Three copies of the checked menu row.** `ConversationScreen` builds a menu row with a checkmark, the selected state and an id in `ScenarioMenu`, `LanguageMenu` and `PaceMenu`; one `CheckedMenuItem(label, active, id, action)` helper would keep them alike.
- **A pace change racing End.** `SetPaceAsync` is skipped once the session is disposing, but a send already on the socket when End runs can fail and log a warning. Harmless; noted only.

## Conversation composer (Android, 2026-11-07)

- **iOS has no composer automation ID.** Android tags the Messages-style composer row
  `native.conversation.composer` (`NativeConversationAccess.Composer`); the iOS `ConversationScreen`
  composer has no identifier. Add `.WithAccessibilityIdentifier(NativeConversationAccess.Composer)`
  there so both heads expose the same IDs. The unused `native.conversation.send` ID was removed.
- **Scenario fallback on iOS.** `ConversationScreen.ScenarioMenu` uses `ActiveScenarioId ?? Scenarios[0].Id`,
  so an id that is no longer in the list shows no check and an empty name. Android now falls back to
  the first scenario, as the source picker did.

## Import Content (Android, review 2026-11-07)

- **Every keystroke rebuilds the preview rows.** `AndroidSliceShell.ImportContent.Compose.cs` reads
  `ImportContentCoordinator.State` on each draw, which copies every preview row, and rebuilds the
  lazy list's items; iOS keeps its drawn rows until `RowsVersion` changes. A Compose equivalent
  needs per-row text state (a cached row with an old `Target` would reset the field), so it waits
  until a long preview shows typing lag.
- **Two dropdown helpers.** `ImportChoice` repeats `MoreDropdown` (`AndroidSliceShell.Settings.Compose.cs`)
  with its own `_importMenu`, without `MoreDropdown`'s one-line ellipsis for long option labels.
- **Shell logging.** The Android shell logs with `Android.Util.Log` (the More screens, Import
  Content), not `ILogger<T>` templates, so these lines do not reach structured logs.

## YouTube import (Android, review 2026-11-07)

- **Taps draw twice.** `YouTubeEdit` and `ChannelEdit` call `RenderMoreNow` after coordinator calls
  that already raise `Changed`; only the bound text inputs (link, channel URL, transcript) need it.
- **Two button factories.** `YouTubeBusyAction` repeats `Action` (`AndroidSliceShell.Visual.cs`) plus a
  spinner; an optional `busy` on `Action` would cover both.
- **Badge colors.** The info badge `#0DCAF0` and the black and white badge text are literals in the
  Import Content and YouTube badges; palette tokens (Info, OnWarning) would keep them in one place.
- **Channel form language list.** Rebuilt from `Constants.Languages` on each draw (each URL keystroke).
- The refused-open and failure logs use `Android.Util.Log` (see the Import Content note above).

## Conversation voice (Android, review 2026-11-07)

- **An audio underrun ends the partner's turn early (iOS too).** Playback idle fires as soon as the
  queued partner audio has played; on a slow network the queue can empty mid-turn, so the
  microphone reopens after the quiet tail while the partner is still speaking. Both heads follow
  the same rule (`AndroidVoiceAudio.Playback`, iOS `NativeVoiceAudio.OnBufferPlayed`); a short grace
  before idle, or idle on the session's response-done event, would fix both.
- **A dead AudioTrack is not rebuilt.** After an audio route or server change every write fails;
  Android logs it once and the partner stays silent until voice is restarted.
- **No live region.** The Compose binding has no live-region semantics, so TalkBack does not
  announce the voice status changes (Connecting, speaking, Listening) on its own.
- **Invisible untinted icons.** An `Icon` without `Tint` inside a TextButton, OutlinedButton or
  DropdownMenuItem draws invisibly in this binding (fixed on Conversation, Import Content and
  YouTube). Still untinted: `AndroidSliceShell.Scene.Compose.cs` (Delete, Add) and
  `AndroidSliceShell.NumberDrill.Compose.cs` (PlayArrow).


## Tab shell trial (Android, 2026-11-07)

- The floating Sam button code (`AndroidSliceShell.Sam.Entry.cs`, `RenderSamFab`, the floating
  room helpers and `AndroidSamProjection.FloatingScreen`) is unreachable while the trial runs
  (`EntryPlacement` never returns `Floating`), as iOS kept `SamFloatingEntry.cs`. Delete it if the
  Captain keeps the tab shell; the scroll observer still runs on every screen until then.
- `AndroidRoutePolicy.TopLevelDestinations` still lists Dashboard and Resources (the destinations
  that can show the tab bar); the tabs themselves are `ShellTab`. Rename or fold it in when the
  trial ends.
- The Library re-reads the resource list on every visit (`EnterLibrary`). iOS reads only when
  stale (sync generation); bring the same freshness check to `AndroidResourcesCoordinator` if the
  read shows up in a profile.
- `NativeAccess.ResourcesTab` is no longer used by Android (Study keeps `DashboardTab`); remove it
  once no client uses it.
- Process: two Android contract tests (`AndroidPackagingTests.ClosingAResourceOpenedFromTheDashboardReloadsTheDashboard`,
  `AndroidResourceVocabularyImportTests.DocumentPickerIsTheOnlyNewActivityResultAndAcceptsTextAndCsvOnly`)
  and one assertion in `AndroidAppearanceModeTests` were failing since `098ce438` and `8c2eeeb3`
  because the Android test project was not run before those commits; fixed with this change. Run
  `tests/SentenceStudio.Native.Android.Tests` before every Android commit.
- Review (2026-11-07): the tab, profile-row and Sam-slot code logs with `Android.Util.Log` and
  interpolated strings like the rest of the Android shell, not `ILogger<T>` templates; move the
  shell's logging over in one pass. A failed profile-row read logs and shows "Profile" without
  languages (as iOS does); consider a visible note if it is ever seen.

## Icon, splash and launch look (Android, review 2026-11-07)

- The splash theme items are written in both `values/styles.xml` and `values-night/styles.xml`;
  a shared parent style would keep them in one place.
- A start that fails before the auth presenter exists (`AndroidServiceHost.InitializeAsync`, for
  example the migration preflight) ends the launch look on Sign In, whose actions then fail with
  "Authentication has not initialized"; it needs a retry path (unchanged behavior, now visible).
- The launch color is in `values/colors.xml` and in `AndroidSliceShell.Launch.cs`
  (`AndroidLaunchContractTests` keeps them equal); read the resource instead if the binding gains a
  color resource helper.
- A transparent monochrome glyph of the logo would give Android 13+ a themed icon (and MAUI's
  Android icon the same fix).
- `LaunchLogoDp` (188) was measured on one API 36 emulator; check it on a phone with another
  density.

## Sam feedback filing (2026-11-07 review, deferred)

- `CoachFeedbackHandler` maps every non-`web` screen platform to `FeedbackPlatform.Native`, so
  MAUI reports (`maui-ios`, `maui-android`) are counted with the native heads. Matches the
  existing Feedback page (`BlazorHostKind.IsWebViewHost` maps MAUI to Native); a `Maui` value
  needs a contract change across clients.
- The feedback card, receipt and refusal text in `CoachFeedbackHandler` is English only, like the
  other Sam write handlers. Localize write-card text as one change (Korean included).
- Web/MAUI capture a screen snapshot (JS interop, 250 ms budget) for every typed Sam message,
  though only feedback uses it. Consider capturing without blocking the request.

## Sam as app assistant (branch `sam-general-assistant`, 2026-11-08 review, deferred)

- `IncludePlanContext` (`CoachSessionService`, turn request) is decided from the current message
  and the open suggestion only. A plan follow-up that does not name the plan ("20 minutes" after
  Sam asked how long) gets no plan constraints in its context. This does not change any outcome:
  a plan write from text is already refused unless the same message names the plan
  (`ClassifyPlanRouting`, `ReducePlanPolicyMismatchAsync`). If live testing shows Sam needs the
  constraints for such follow-ups, carry a "last turn was about the plan" fact on the session.
- `list_user_vocabularies` with a `status` filter classifies term-free rows in memory, because
  `VocabularyProgress.IsKnown` has no SQL form; the dashboard's own count does the same. Every
  other filter combination counts and pages in the database.
- The text query in `SearchUndueWordsAsync` and `SearchOwnedWordsAsync` passes `%` and `_` in the
  learner's words to `LIKE` unescaped (pre-existing; the new tag filter is escaped).
- Example-sentence card text (`CoachExampleSentenceHandlers`) is English only, like the other Sam
  write handlers; localize write-card text as one change.
- `get_vocabulary_example_sentences` reuses scope definition `TrackedVocabularyDetail`; a code of
  its own would need a client evidence wire change and en/ko strings.

## Library browse pages (iOS, 2026-11-10)

- Android parity for departures 69-71 (plain "+" on Resources, Skills and Vocabulary; the
  add-word form; the Resources sort and filter sheet/column) is not built yet; the shared
  presenter and browser already hold the rules (`NativeResourcePresenter.ListOptions.cs`,
  `VocabularyBrowser.OpenNewWordAsync`).
- `SourceUiStyle.ResourceViewModeButton` and `UpdateResourceViewModeButton` have no iOS caller
  now that the grid/list switch is a toolbar icon; their style contract tests still pin them.
  Remove them with those tests in one change.
- `NativeResourceStore.CreateOwnedVocabularyAsync` repeats `SaveOwnedVocabularyAsync`'s owned
  resource, smart-resource and scope-stamp checks (only the duplicate check is shared). Move them
  into one helper so edit and create cannot drift.

## Library split view list column (iOS, 2026-11-12)

- The phone filter sheets are unreachable now that a narrow page uses the toolbar filter menu:
  `VocabularyListView.PhoneFilterSheet`, `LearningResourcesView.FilterSheet`, their sheet slots,
  `UpdateResourceFilters`, the `OpenFilters`/`OpenPhoneFilters` actions, and the sheet content
  `ApplicationScene.Vocabulary.cs` builds on every mount. Remove them, with the contract tests
  that pin them, in one change (the shared draft logic stays for web/MAUI/Android parity).
- `BrowserPage.FilterSubmenu` repeats the option list and selection mapping of the filter-column
  `BrowserPage.FilterMenu(prefix, type, ...)`, and the toolbar `FilterMenu` overload shares that
  name. Pull the options and index into one helper and rename the toolbar menu.
- On Vocabulary, typing a filter token whose value the catalog lacks (`tag:f`) appends that value
  to its submenu, which changes the toolbar outline once and remounts the page at that keystroke.
- Switching to another resource beside the list closes the form and opens the next (the detail
  page pops and pushes, the columns redraw twice). Swapping the form's content in place, as
  Vocabulary's OpenWordAsync does, would avoid the flicker.
- On the iPhone Duo's outer screen the bottom-bar search item lands in the side toolbar rail and
  collapses with other items into a "…" overflow (Add moved there too). Confirm on the phone and
  decide whether narrow-and-tall layouts keep the system placement.

## Vocabulary native list review (2026-11-12, branch `library-split-view`)

- `VocabularyBrowser.ConfirmListDeleteAsync` repeats most of `VocabularyWordCleanup.ConfirmDeleteAsync` (store call, DeletedSuccess and SyncUnconfirmed feedback, error mapping, reload and rescan). Move the shared outcome handling onto `VocabularyWordCleanup` so the two can't drift apart.
- The deferred-dismiss workaround (SwiftUI reports a confirmation dialog's dismissal before its action runs) exists twice: `VocabularyCoordinator.CancelListDeleteLater` and `LearningResourcesCoordinator.CancelListDelete`. Both are wired to the Cancel button and to `onDismissed`, so one Cancel queues two no-op cancels. Use one helper beside `BrowserPage`.
- `NativeVocabularyListContractTests` and `NativeLibraryNotesStyleContractTests` match exact source text, including whitespace. Replace them with SwiftUIViews tests that render the page and check the List, SwipeRow and dialog nodes.
- Observed on the iPad simulator, 2026-11-12: after a Vocabulary delete (from the list or the editor), the Study dashboard's "Total words" stays at the old count until the dashboard reloads. Library changes don't refresh the dashboard stats.
- The Library sidebar's Vocabulary count (`VocabularyBrowser.KnownWordCount`) updates only when the list is read or a word is swiped away. An import, Add Word from another screen, or a sync pull leaves it stale until Vocabulary opens again (review 2026-11-12). Read the count when the Library list appears, or refresh it from the sync-complete signal Resources uses.
- The phone filter sheet (`VocabularyListView.PhoneFilterSheet`) still lists every value as picker options. It can't open on iOS today (the Filters button only shows on the wide layout, where it toggles the filter column). Remove it, or switch its long filters to the chooser, before anything can open it again.

## Skills list (iOS, review of the swipe Archive/Delete change, 2026-11-13)

- **Dialog dismissal order is worked around three times.** SwiftUI can report a confirmation dialog's dismissal before its chosen action runs, so every list delete defers its cancel to the next main-loop turn (`LearningResourcesCoordinator.CancelListDelete`, `VocabularyCoordinator.CancelListDeleteLater`, `ApplicationController.CancelSkillListDeleteLater`). Fix it once in the bridge (`Microsoft.SwiftUI` `ConfirmationDialog(onDismissed)` firing after the action) and remove the three copies.
- **The archive reads every skill.** `SkillsCoordinator.ReloadAsync` asks `SkillProfileRepository.ListAsync(includeArchived: true)` and keeps the archived rows in memory; an archived-only query would let the database filter. Skill counts are small today (tens).
- **Library counts after a background sync.** The Skills, Vocabulary and Minimal Pairs counts (`ApplicationController.LibraryCounts.cs`) re-read when Library shows after a sync brought rows, when a section closes, or after a Skills change; a sync that lands while the Library list stays on screen updates them only on the next of those, as the Resources count does. A sync-applied event from `NativeSyncDownloads` would let both follow at once.

## Toolbar labels and the Skill editor toolbar (iOS, review 2026-11-13)

- **Android Skill editor parity.** Partly closed (branch `parity-android-2`): the editor has Archive (or Restore) beside Delete, and the list has search, the archive view and card menus (B82). Still different from iOS: Archive and Delete stay in the editor's More menu, because the Compose binding's core icon set has no archive icon (Material's `Icons.Outlined.Archive` is in the extended set).
- **Remaining icon-only buttons.** Departure 83 made the toolbar icons titled Labels (browse pages, full screen, Sam, Study's history/regenerate/refresh, Activity Log, Matching's New Game, the Skill editor). In-page icon buttons (Sam panel header, quiz and activity close/previous/next, Reading, Scene gallery) still use an image with an accessibility label; convert any that sit in a toolbar.
- **Two label paths in the in-place update.** `BrowserPageUpdate.CopyButtonState`/`CopyMenuState` still copy the button's own AccessibilityLabel, which the browse toolbar no longer sets (its title is the child Label's Text). Drop the dead path once no browse toolbar item uses an accessibility label.
- **Long-press labels: settled.** iOS shows the large content viewer only at the accessibility text sizes; at normal size neither tabs nor toolbar icons show a label (Notes too). The Captain dropped the request 2026-11-13; toolbar items keep `accessibilityShowsLargeContentViewer()` (bridge preview.61).
- **Tests failing before the Vocabulary/Resources no-match fix (2026-11-13, Lilliput)**: SwiftUIViews "Word editor: each card is a titled Section; Find Duplicates is the terms' last row" and "Word editor: resources show only the word's own, each removable, and Add to Resource offers the rest" (assertions); iOS contract tests `NativeStylingContractTests.SourceButtons_KeepNativeHitAndDisabledVisuals_WithARealTransparentOutline` (5 `WithButtonBorderWidth(` expected, 6 found) and `NativeSamContractTests.SamPresentationUsesOnlyTheSwiftUIFacade` (a UIKit name in a Sam file). None of their files are in that change. The four stale Vocabulary SwiftUIViews cases below were updated to the native List in that change. On Lilliput the SwiftUIViews project restores only through a mirror config (its own NuGet.Config names api.nuget.org, unreachable there).
- **Browse pages can still be mounted anew while typing (review of the 2026-11-13 no-match fix; these paths predate it)**: (a) the outline includes the toolbar filter menu's items, so the first load (empty catalog, then 4,466 words) or a sync that adds a tag, lemma, resource, type or language changes it, and typing during that moment loses Korean composition (`BrowserPageUpdate.Outline`; menus would need their items swapped in place); (b) a wide Vocabulary or Resources page while it reloads is `SingleColumnWithTopSearch`, another outline than the wide layout, so a sync mid-typing remounts the wide search row; (c) `BrowserPage.NativeList` gets no `WithScrollDismissesKeyboard(Interactively)` because the bridge applies it to Scroll nodes only (`ScrollNodeView` in the shim): a bridge change. Smaller: the wide list mode's header row (counts and filter chips, default-style buttons) is a List row, also with no matches; a spinner row swapped into a mounted List may show blank on a reused cell (unverified); the Resources empty block (two buttons, 48-point padding) is narrower as a List row in the split view's list column; with a load error and no matches two Resources rows carry `native.resources.status`; the viewport pass repeats a `Kind: not "list"` guard where a helper could pad the column.
- **Resource form word rows: settled (departure 84).** The form builds the first 100 words and Load More adds the next 100 in place, as Vocabulary does.
- **Quick add: settled (departure 84).** The hand-drawn dropdown is gone; Add vocabulary opens a sheet with the system search field and result rows. Hardware arrow-key highlighting went with it (the system list handles keyboard focus its own way).
- **Remove a word: no visible confirmation in place.** The in-place removal (keeps the scroll position) shows no "removed" status; with a status or error already showing, it redraws and shows it as before.
- **Delete dialog workaround, editors (2026-11-13 forms review).** `ApplicationScene.SystemDeleteDialog` (Skill, word and import-word editors) and the Resource form's inline `ConfirmationDialog` with `LearningResourcesCoordinator.DeleteDialogClosed` both defer a dismiss-cancel by one main-queue turn; the coordinator also checks `_disposed`, the helper does not. Build the Resource form's dialog with `SystemDeleteDialog` and keep the disposal check in one place (with the list copies above).
- **Child swap loop twice (2026-11-13 forms review).** `VocabularyCoordinator.RefillSection` hand-writes the remove-dispose-move loop that `ApplicationScene.ReplaceContainerChildren` has. Move the helper into `Styling` and call it from both.
- **Profile delete alert's Delete looks enabled.** A SwiftUI alert button cannot be disabled, so the unavailable account Delete draws as a normal button; it only closes the alert. Consider an alert with OK only and the unavailable reason as its message.
- **Profile save result position (2026-11-13 Profile review).** The Save result is the Form's first row (as on the Skill and Resource forms), so after scrolling down to the preferences and saving, "Profile saved" or a failure can be off screen; each state change also rebuilds the Form with `Replace`, which can move the scroll position. Options: update the status row in place and announce it, or show a failure as an alert.
- **Profile automation IDs differ by head.** Neither head has a session length or level on Profile: they are Settings by language (`native.settings.language.session-length`, `native.settings.language.level.current`, departure 97), with the same IDs on both. Android Compose still has the old card IDs on Profile (`native.profile.personal`, `native.profile.languages`) and tags what iOS does not: each segment of the scope picker (`native.settings.language.scope.all`, `.scope.korean`) and each menu choice (`<control>.option.{n}`). Cross-head journeys must use the per-head IDs for those.
- **A native Profile save sends the name and both languages from the device's copy (review of the settings-by-language branch).** `ProfileCoordinator.SaveAsync` always sends `Name`, `NativeLanguage` and `TargetLanguage`, and `ProfileDraft.FromProfile` fills an empty language with English or Korean. A device that has not yet downloaded a rename made on the web puts the old name back when the learner switches the study language in the Study header (a Profile save). The study settings no longer travel this way; the fix for these three is the same shape: `PUT /api/v1/profile/me` leaves an absent name or language as stored, and the form sends only what it changed.
- **Settings by language on Android (review of the settings-by-language branch).** `MoreSegments` (`AndroidSliceShell.Settings.Compose.cs`) dims a row that takes no tap; the Compose binding's `SegmentedButton` has no enabled state and `SemanticsScope` no disabled marker. **Partly closed (branch `parity-android-6`):** a disabled row is now one TalkBack node, the chosen value with the state "Unavailable" (`NativeCommon_Unavailable`), its segments' actions and tags cleared (`ClearAndSetSemantics` on a wrapper that keeps the row's tag), so TalkBack no longer offers them. Still for the binding, so TalkBack says its own "disabled" and each segment stays reachable: `SegmentedButton(selected, onClick, enabled)` passing `enabled` to `SingleChoiceSegmentedButtonRowScope.SegmentedButton` (today `ComposeBridges.SingleChoiceSegmentedButton` leaves it at its default, and likewise the multi-choice bridge), and `SemanticsScope.Disabled()` calling `SemanticsPropertiesKt.disabled`. The scope picker's choices are tagged `native.settings.language.scope.all` / `.scope.<language>` as segments and `scope.option.<n>` as a menu (a 393 dp phone, larger text), so a journey must handle both; `LanguageScopeTag` repeats the `LanguageRow` rule and belongs in `NativeLanguageSettingsAccess`. `LanguageSettingsCards` reads the coordinator's state while drawing, and a stale owner found by that read raises `Changed` on the UI thread mid-draw (not seen happening). The first Settings visit draws one frame without the cards, because `OpenAsync` starts on the pool. The fixed app language is read twice by TalkBack (its caption, then "title: value"). The contract tests do not pin the Sync now re-read, Retry or the five-choice segment limit.
- **Settings by language on iOS, found while building it.** The section notes ("A level is always set for one language.") are caption rows inside the section because the bridge's `Section` has no footer. A change for all languages with the API unreachable takes about 18 seconds to fail (the profile request's own time), with the saving row shown meanwhile.
- **Switches do not flip under synthesized simulator taps: settled, tooling (2026-11-13).** Settings and Import switches kept `value: 1` after mobile-canvas and XCTest taps, and so did a stock iOS switch (Settings app > Accessibility > Display & Text Size > Show Borders) with the same tap. It is the simulator tap on iOS 26 switches, not the app. Verify switches by hand or on a device.
- **Settings Form rebuild on every projection change (2026-11-13 Settings review).** `UpdateSettings` swaps every Section of the Form for new nodes (as it swapped the old scroll content), so each row gets a new identity: the scroll offset can move and a slider dragged during a rebuild is replaced mid-gesture. Edit the changed rows in place instead (the word editor's `RefillSection` pattern), and check whether this is behind the switch defect above.
- **Sam settings automation IDs: closed (branch `parity-android-6`).** iOS now names its Sections (`native.sam.settings.coach`, `native.sam.memory`) and has one segmented `native.sam.memory.tabs`. Android follows: no `native.sam.settings` wrapper, `native.sam.memory` for the memory card, `native.sam.memory.tabs` on the tab row with `.tabs.active`/`.tabs.candidates` on its tabs, and the iOS caption IDs (`native.sam.settings.description`, `.delete.caption`, `native.sam.memory.explainer.body`/`.settings`, `.forgetall.caption`). `AndroidSamContractTests` checks the names on both heads and that the dropped ones are gone.
- **Import and YouTube Form redraws (2026-11-13 Import review).** `TrySwapFormSections` (ApplicationScene.cs) moves the next draw's Sections into the mounted Form, so every row gets a new identity; an async redraw while a preview row field has focus closes the keyboard. Create Pair has the same swap: selecting a word while Search A has focus closes the keyboard (the skill form keeps focus with `FindFocusedInput`/`FocusRequested`; the swap does not). Reuse the unchanged Sections themselves (the reused preview rows already keep their nodes), and fold its move loop into `ReplaceContainerChildren`.
- **Import automation IDs: closed (branch `parity-android-6`).** iOS today has `.chooser`, `.harvest`, `.rows` and `.results` again (Sections take IDs) and still no `.source`, `.format`, `.preview.card`, `.target`, `.dedup`, `.stats` or `.warnings`. Android dropped those card IDs, renamed `.stats` to `.results`, put the two target choices in one `native.import.content.target.mode` group (its radios `.target.mode.new`/`.existing`) and numbers each warning `native.import.content.warning.{n}`. `AndroidImportAutomationIdsContractTests` reads both heads.
- **Import language and resource pickers keep a refused pick on screen.** `ImportContentCoordinator.SetTargetLanguage`/`SetNativeLanguage`/`SetSelectedResource` return void, so a pick they refuse (an edit lock) still shows. Same as before the Form; give them a bool and use NativeForm.Choice's restore.
- **YouTube Import review leftovers (2026-11-13).** The tabs Picker's accessible name is the first tab's title ("My Channels"), not a name for the control; `YouTubeImportView.ContentId` is dead because `NativeForm.Page` sets the Form's ID to the screen ID; the `TrySwap*Scroll` wrappers still say "Scroll" though they swap Form Sections. The per-tab IDs `native.import.youtube.tab.channels`/`.single`/`.history` became one `native.import.youtube.tabs`; Android has that control and names its buttons `native.import.youtube.tabs.{channels,single,history}` (branch `parity-android-6`). The channel page still redraws whole (`Replace`) on every version change, so switching a discovered video on sends the Form back to the top; swap its Sections and carry Save's state across.
- **Library placeholder on phone Back (2026-11-13).** On iPhone, Back from YouTube Import (and other non-place Library pages) shows "Choose a place in your library" for one step before the Library list. Not yet compared with HEAD before the navigation fix; check `SceneNavigation.OnCompactColumnChanged` with `_startsInDetail`.
- **Simulator taps dropped (tooling, 2026-11-13).** On the iPhone 67C531A4 simulator, mobile-canvas `tap`, `long_press` and a 1 pt `swipe` on the tab bar did nothing, and See All ignored repeated taps, while the Study segmented control took a tap at the same moment; `ui_dump` returns an empty tree and no Ailoha agent listens on 9233. Create Pair search typing and selecting a second word could not be checked through it.
- **Import title error (2026-11-13).** The empty-title error clears in place once the title has text, but does not return if the title is emptied again until the next Import attempt, and the hidden row keeps the 4 pt spacing under the field.
- **Collapsed split Back closing two pages (2026-11-13 review).** `SceneNavigation.OnCompactColumnChanged` now closes only the top page for a page that started in the detail column. The review found that if one Back raises both `OnDetailRoutesChanged` and the Content column change, YouTube Import would close as well. On the iPhone simulator, Back from the channel page returned to YouTube Import, so this has not been seen; keep a regression test in mind if it recurs.
- **Create Account secure fields and Strong Password AutoFill (2026-11-13).** With two SecureFields iOS treats Create Account as a new-password form and offers "Use Strong Password?"; while that sheet is up, synthetic typing on the simulator ended with both fields holding only the last character. Typing with the fields shown (plain text) works. Add a bridge `textContentType` (.newPassword / .password / .username / .emailAddress) and check the real keyboard on a device; the email fields also want the email keyboard and no autocapitalization.
- **iPhone simulator taps (tooling, 2026-11-13).** On iPhone 18 Pro Max simulators (iOS 27.0, also a freshly created one) mobile-canvas taps did not focus text fields or switch the bottom tab bar, while content buttons worked; the same build on iPad Pro 11-inch simulators took every tap and keystroke. Phone-only checks need another driver (Ailoha, which is not running here, or a device).
- **Account pages review leftovers (2026-11-13).** Password rule rows announce only the rule text, not met / not met / not yet checked (needs localized state words in every language); `SignInView.SecretField` duplicates `NativeForm.Field(secure: true)` and `Header`/`Submit`/`SubmitRow` belong in `NativeForm`; the 3-argument `SignInView.Page` shares its name with the Sign In builder; `BootstrapLoginButton`, `SetBootstrapLoginAvailability` and `AuthOuterInset` have no production callers but contract tests still pin them; the rewritten Sign In contract assertions (`"NativeAccess.Email,"`) are weak; the account Forms run full width on iPad landscape and macOS (no readable-width cap).
- **Minimal Pairs list tests read source text (review, 2026-11-13).** `NativeMinimalPairsListContractTests` (and the Skills, Resources and Vocabulary contract tests before it) assert on `MinimalPairsScreen.cs` and the scene's source, so a rename or reformat fails them while an outline mismatch that remounts the search field on every keystroke would pass. A test that renders two real list pages and runs `BrowserPageUpdate.MinimalPairs.TryUpdateInPlace` on them would cover the focus guarantee itself; it needs a way to build `MinimalPairsScreen` without a running scene.
- **Word editor view tests stale (2026-11-14).** Two SwiftUI view tests fail on the current source: "Word editor: each card is a titled Section; Find Duplicates is the terms' last row" (`native.vocabulary.edit.lemma` now sits in a `labeledContent`, not directly in the Encoding Section) and "Word editor: resources show only the word's own, each removable, and Add to Resource offers the rest". `VocabularyWordEditView.cs` last changed in 25e8c831 (the native form pattern); the tests were not updated with it. Run: `tests/SentenceStudio.Native.SwiftUIViews.Tests` app, 27 passed, 2 failed.
- **Android Debug build needs the Ailoha AARs (tooling, 2026-11-14).** `AilohaBinding/Ailoha.Android.Binding.csproj` defaults `AilohaArtifactsDir` to a Copilot session folder on the old Mac (`~/.copilot/session-state/588e0b81-.../android-compose-proof/vendor`), which Lilliput lacks, so a Debug build fails with XA4245 (POM not found). Release (no Ailoha) compiles. Build the Android agent from `~/work/ailoha/android` and pass `-p:AilohaArtifactsDir=`, or move the default to a stable path. Done on Lilliput 2026-11-15: agent built from `origin/fix/android-compose-action-dispatch` (JDK 21, Gradle 8.13) into `~/work/ailoha-artifacts/android-compose` (with hand-written POMs and a mirror-only `NuGet.Lilliput.config`); build with `-p:AilohaArtifactsDir=$HOME/work/ailoha-artifacts/android-compose -p:RestoreConfigFile=$HOME/work/ailoha-artifacts/android-compose/NuGet.Lilliput.config`. The agent reads the tree, but `ailoha android ui tap/fill` fail ("success": false, no reason); drive the emulator with `uiautomator dump` resource-ids (the shell sets testTagsAsResourceId) and `adb shell input`.
- **iPad: Recent lookups beside the list strands an opened word (2026-11-14).** With Recent lookups in the detail column, tapping a word in the Vocabulary list opens the editor in the shared state but the scene does not push it (it pushes only at path count 1). The duplicate page closes itself for an opened word; Recent lookups should do the same, and opening Recent lookups is refused while the duplicate page is open (and the reverse).
- **Vocabulary API guard tests on Lilliput (tooling, 2026-11-14).** `CoreSyncProviderPackageTests` (`Api_resolves_the_reviewed_caller_owned_provider`, `Exact_provider_and_stable_base_map_to_their_reviewed_sources`) fail on Lilliput: they expect the nuget.org source and its package hash, and Lilliput restores through the packagefeedproxy mirror. Not a code change; run them where nuget.org is reachable.
- **Sync trigger is fire-and-forget across the shared repositories (review, 2026-11-14).** `_syncService?.TriggerSyncAsync().ConfigureAwait(false)` discards the task in about 40 places in `src/SentenceStudio.Shared/Data` (the duplicate merge and Merge all included), so a trigger that faults is never logged. The data is already committed when it runs; one helper that awaits or observes the task and logs a fault would cover every caller.
- **Orphaned duplicate-manager strings (review, 2026-11-14).** The new duplicate page no longer uses `NativeVocabulary_DuplicatesCombinedNote`, `NativeVocabulary_DuplicatesEditBeforeMerge`, `NativeVocabulary_DuplicatesEditRecord`, `NativeVocabulary_DuplicatesMergeKeepRecommended`, `NativeVocabulary_DuplicatesKeeperNote`, `NativeVocabulary_DuplicatesBlockedFallback`, `NativeVocabulary_DuplicatesMergeUnavailable(Help)`, `NativeVocabulary_DuplicatesShowing`, `Vocabulary_DuplicatesNoMergeNeeded`, `Vocabulary_DuplicatesRecommendedKeeper` and the `Vocabulary_DuplicatesAutoMerge*` keys. Check each with a grep over `src` (web, MAUI, both heads), then remove them from the en and ko resx and the Designer together.
- **A device merge leaves the old copy on the server when a Minimal Pairs answer used it (sync, found 2026-11-14 live test).** On the SS iPad simulator (Test Sailor, local stack) "Merge all" re-pointed one answer and three pairs from the old 책 and 가다 copies to the kept ones and deleted the old copies. The server applied the answer and pair updates but kept both word deletes: `NativeOwnerSyncProvider.OwnDeletesAsync` runs `VocabularyWordDependents.AnswersStillUseAsync` against the stored answer, and an upload's deletes are applied before its updates, so the answer still named the old word (ON DELETE RESTRICT). The server keeps two empty copies (no links, progress or sentences) that the device no longer has; the web then shows them as safe duplicates again. Not new with the duplicate page (any device merge of a word with answers). Fix idea: in `OwnDeletesAsync`, let an answer that the same upload rewrites to other words not block, and apply those word deletes after the upload's writes. Needs the Captain's go (sync order) and tests in `MauiOwnerCheckedSyncPostgresTests`/`OwnerCheckedDeletesPostgresTests`.
- **Vocabulary list title truncates (iPad split view, 2026-11-14).** With Clean Up Duplicates the list column's toolbar holds four buttons, and the title shows "Vocabul..." beside them (screenshot `dup-live/02-vocabulary.png`). Consider moving Recent lookups and Clean Up Duplicates into one overflow menu.
- **Duplicate scan reads every word in full (review, 2026-11-14).** `LearningResourceRepository.ScanDuplicateGroupsAsync` loads every owned `VocabularyWord` with all columns, then runs the shared-reference queries, on each page load, Show more, single merge and Merge all (4,466 words on Duotopia). Project `(Id, TargetLanguageTerm)` first and load full rows only for the candidate groups.
- **Encoding badge rule now unused (review, 2026-11-14).** The duplicate pages no longer show encoding badges, so `VocabularyEncodingBadge`, `VocabularyEncodingTone` and `VocabularyWordCommands.EncodingTone` (`VocabularyDuplicates.cs`) are used only by `VocabularyWordCleanupTests`; `VocabularyDuplicatePanel.IsFocused` only by tests; `NativeVocabularyDuplicateGroup.CanMergeAutomatically` by no UI (it now means `Risk == Safe`). Remove them with their tests, or show encoding again if the Captain wants it.
- **Two iOS contract tests fail on the 11-13 sources (2026-11-14).** `NativeStylingContractTests.SourceButtons_KeepNativeHitAndDisabledVisuals_WithARealTransparentOutline` counts 6 `WithButtonBorderWidth(` in `SourceUiStyle.cs` (expects 5; the file last changed in 5759c08f/b77a6759, the account and onboarding Forms), and `NativeSamContractTests.SamPresentationUsesOnlyTheSwiftUIFacade` finds `UIKit.UITraitCollection` in `ApplicationController.Sam.cs` (11e6c972). Neither file changed with the duplicate page; check whether the code or the tests are right.
- **Same-word sets recompute every field (review, 2026-11-14).** `VocabularyDuplicatePolicy.SameWordSets` calls `Differences` on each set plus the candidate, normalizing every member's fields again for every copy (quadratic per group, on every scan). Groups are small (2-6 copies), so this is cheap today; precompute each copy's keys once if scans get slow.
- **Merge all's count ignores the page's choices (2026-11-14).** "Merge N Copies" shows the scan's count; copies the learner left out or groups they skipped are not merged (`leaveOut`), but the button still counts them, and after such a Merge all it stays offered. Subtract the left-out merges on the page, or have the scan take `leaveOut`.
- **Floating tab bar over the detail column's title after an editor closes (iPad, 2026-11-14).** Back from a word editor (which hides the tab bar) to the duplicate page left the page's navigation bar at the top, under the floating tab bar, so "Clean Up Duplicates" was partly covered (`dup-live/13-back.png`); before the editor it sat below the tab bar (`10-choice.png`). Likely the same for list -> editor -> Back; check `WithTabBarHidden` transitions in the split view.
- **Duplicate scan reads progress for every candidate (review, 2026-11-14).** The keeper order now needs each copy's mastery, so every scan (page, Show more, rescan, Merge all) runs one more IN-list query over all candidate IDs. Fold it into the shared-reference reads or scan once per page session if scans get slow on 4,466 words.
- **Duplicate page choice rules live per client (review, 2026-11-14).** The keeper and left-out transitions (Keep This re-includes a copy; leaving a copy out drops it as keeper; a merged group's choices clear) are written in the native finder and in `Vocabulary.razor` separately and differ slightly (the web drops a keeper under any term). Move them into `VocabularyDuplicatePolicy` as pure functions; also rename iOS `WithEdit` (it now adds Keep This) and reuse the page's scan in Merge all instead of scanning again.
- **Word languages are not normalized when written (review, 2026-11-14).** Duotopia holds "Unknown" (140 words), "Korean (auto-generated)" (272), "Korean (loanword from English)" and others; exact `Language ==` filters (resource search, native stores, the word editor) miss them, and four separate cleaners exist (TranscriptFormattingService.CleanLanguageString, MediaImport, ResourceEdit, now `VocabularyDuplicatePolicy.IsUnknownLanguage`). One shared normalizer at write time and an owner-scoped repair (Captain's go) would fix the cause.

- **AI duplicate batches run one at a time, with no cancel (review of the AI duplicate branch, 2026-11-14).** `VocabularyDuplicateResolver.ResolveAsync` sends the fast-tier batches one after another, then the reasoning-tier ones, and the pages pass no cancellation. Measured on Duotopia's 37 groups it takes 50 to 90 seconds; a first pass over hundreds of groups could take many minutes behind a spinner. Run the independent batches with bounded parallelism (a SemaphoreSlim of 2 or 3) and give the page a Cancel that cancels the run (merges already made stay, as the code already allows).
- **The duplicate dry run needs a migrated database copy (same review).** `tools/duplicate-ai-dryrun` opens the copy read-only, and the scan now reads `VocabularyDuplicateDecision`, so a copy from an app older than `20261114203658` fails with "no such table". Take the copy after the app with the migration has run, or teach the tool to work on a migrated scratch copy (the net10.0 tool cannot run the SQLite migrations, which are compiled only for the device targets).
- **Resource aggregates count Known by score alone (known words work, 2026-11-14).** `VocabularyProgressRepository.GetResourceProgressAggregationAsync`, `GetMultipleResourceProgressAggregationsAsync` and `GetOverallProgressAggregationAsync` fill `ResourceProgressAggregation.KnownCount` with their own thresholds (0.85 with production, or 0.8), not `VocabularyKnownRule`. Nothing reads `KnownCount` today; remove the field or move it onto the rule (with the learner's mode) before something does.
- **iOS select mode is not the system List selection (known words work, 2026-11-14).** The Vocabulary list's select mode draws its own selection circle on each row because the SwiftUI bridge has no List selection binding or edit mode. Add both to the bridge and use them.
- **Native bulk delete calls the store once per word (review, 2026-11-14).** `VocabularyBrowser.ConfirmBulkDeleteAsync` loops `DeleteOwnedVocabularyAsync` from the presenter (a scope, an ownership query, a transaction and a sync mark each time), with the list locked for the whole run; Select All on 4,466 words would take a long time and a backgrounded app leaves a partial delete with no message. One store method over `LearningResourceRepository.BulkDeleteVocabularyWordsAsync` would count the same outcomes and mark sync once.
- **Three copies of the store's owner/stamp/mark-pending wrapper (same review).** `ApplyLearnerActionAsync`, `BulkEditAsync` and the delete path each repeat it, and the two bulk edit methods take a cancellation token they do not use.
- **Older SQLite migrations' Down may not run (2026-11-14).** Seven hand-written SQLite migrations from `AddQuizDemonstrationCounters` on call `migrationBuilder.DropColumn` in `Down` after a hand-written predecessor with no Designer model; EF's SQLite generator refused exactly that for `AddUserProfileLearningMode` (now a direct `DROP COLUMN`). Not run to confirm; devices only migrate up.

## 2026-11-15, Settings split view (branch settings-split-view)

- `ApplicationScene.Settings.cs` repeats part of `LibrarySplitNavigation` (placeholder swaps,
  compact Back closing the page, re-showing the detail column when Back is blocked). If a third
  split view appears, extract the shared part.
- `ApplicationController.RenderSettings` still starts the Learning mode save as
  `_ = learningMode.SetAsync(mode)` (moved, not new). `LearningModeSetting` reports its own
  errors, but the Task is not observed; route it through a single-flight owner per
  `.squad/skills/single-flight-async/SKILL.md`.
- Logout (now the last row of Profile) signs out without asking while Profile has unsaved
  edits.
- `ReleaseNotesService.GetAllNotesAsync` skips a notes file it cannot read in an empty catch,
  so a broken file looks like "no notes" on every client and nothing is logged. Give the service
  a logger and report the failure.

## Stale iOS source-contract tests (2026-11-15)

- **Five `SentenceStudio.Native.iOS.Tests` fail on `main` (`46f6ec14`).** `NativeStylingContractTests.SourceButtons_KeepNativeHitAndDisabledVisuals_WithARealTransparentOutline` (expects 5 `WithButtonBorderWidth(` uses, finds 6) and `SourcePhoneDashboard_UsesGridTilesAndPaddedCards`; `NativeVocabularyListContractTests.CancelWaitsForDeleteAndStudyUsesTheWordsResources` and `LongListsNeverBuildEveryRowOrMenuItem`; `NativeSamContractTests.SamPresentationUsesOnlyTheSwiftUIFacade` (`ApplicationController.Sam.cs` reads the theme and device model through UIKit for the feedback report: device facts, not UI, so narrow the test rather than the code). They read source text that later work changed; update each to the current source.


## Admin portal phase 0 (review 2026-11-15, branch `admin-portal`)

Correctness findings from `/code-review xhigh` were fixed on the branch. These are the cleanup
findings, and one fault found in code the branch did not change.

- **Sign-in loses failed attempts made in parallel (existing code, not changed).**
  `AuthEndpoints.Login` and `ServerAuthService.SignInAsync` check the password and then call
  `UserManager.AccessFailedAsync` without reading its result. A burst of simultaneous wrong
  passwords collides on the account's concurrency stamp, one write wins, and the burst counts as
  one failure toward lockout (#89). The API route also has a per-address rate limit; web sign-in
  runs in the circuit and has none. The admin password check counts each attempt atomically
  before looking at it (`src/SentenceStudio.Api/Admin/AdminPasswordCheck.cs`); the two sign-in
  paths could share it.
- **The UTC timestamp pin is now in four places.** `PinTimestampsToUtc` and its converter are the
  same code in `AdminDbContext`, `FeedbackDbContext`, `CoachDbContext` and
  `ApplicationOperationModelConfiguration`. One shared `ModelBuilder` extension would do.
- **Every learner's page load asks the API whether to draw the Admin link.** One small request
  per circuit (`GET /api/admin/access`). The web app could first check the role row itself and
  ask the API only for role holders. Left as it is so the API stays the only place that decides.
- **The operator page keeps its own copy of "Page not found".**
  `Components/Pages/Operator/SamOpportunities.razor` does not use the new shared
  `NotFoundContent`. Phase 1 replaces that page with the inbox.

From the second review (2026-11-15, of the commits made after the first one). Its correctness
findings were fixed; these two are about code the branch did not change:

- **The API token step in front of every web request cannot be cancelled.**
  `AuthenticatedHttpMessageHandler.SendAsync` (`src/SentenceStudio.AppLib/Services/`) awaits
  `GetAccessTokenAsync(scopes)` with no cancellation token, and on the web that is a database
  read in `ServerAuthService`. A caller's timeout or cancellation (the admin client's 15
  seconds, a navigation) does not interrupt it; a stalled web database holds the request until
  Npgsql's own timeouts. Fixing it means a token parameter on the shared auth interface, which
  the MAUI heads implement too.
- **An attempt caught by a lock that lands mid-burst is counted and then taken back.**
  `AdminPasswordCheck` refuses a locked account before writing anything, but an attempt counted
  just before another attempt of the same burst earns the lock still removes itself afterwards,
  which is why the removal has to stop at zero. One conditional statement (count only `WHERE
  "LockoutEnd" IS NULL OR "LockoutEnd" <= now`, zero rows meaning locked or no account) would
  replace the look-then-count pair and leave nothing to take back. It needs the comparison to
  translate on the SQLite test provider as well as PostgreSQL. (Fourth and fifth reviews,
  2026-11-15.)
- **A password that needs rehashing, checked twice at once, can earn a proof that is not
  honoured.** `UserManager.CheckPasswordAsync` rehashes an old-format password, rotates the
  security stamp in memory and saves, ignoring the result. The admin check's count now changes
  the concurrency stamp, so a second attempt counted between the account read and that save
  makes the save fail, and the proof is bound to a stamp that was never stored: the page says
  confirmed and the next dangerous request asks again. No account needs a rehash today; a
  future increase of Identity's default iteration count would make every account need one
  once. Binding the proof to the stamp as stored after the check would close it. (Fifth
  review, reproduced on the SQLite test host.)
- **`RepositoryRoot()` is copied across `SentenceStudio.UI.Tests`.** The same walk up from the
  output folder is in `Feedback/FeedbackApiClientTests.cs`, `Feedback/FeedbackFailureCopyTests.cs`
  and variants under `Layout/`, `Coach/` and `Audio/`; some end in `root!.FullName` and fail
  with a bare null reference when the tests run from outside the repository. One shared helper
  that throws "repository root not found" would serve all of them.

## Admin portal phases 3 and 4 (review 2026-11-15, branch `admin-ai-usage`)

Correctness findings from `/code-review high` were fixed on the branch. These are the rest.

- **One learner's sync health takes about 65 database round trips.** `AdminSyncHealthReader`
  runs a COUNT and a separate MAX per table, then one cursor query per device. One aggregate per
  table and one `IN` over the cursor ids would cut it to about half.
- **The reader repeats helpers that exist.** `AsUtc` is a fifth copy of the UTC normaliser
  (`LatestCopyUploadMerge.Utc`, `ImportEndpoints.Utc`, `VocabularyProgressConcurrentMerge.Utc`);
  `ConnectionLease` repeats `Database.OpenConnectionAsync` and `CloseConnectionAsync`; the
  profile-and-account name merge is written three times.
- **"What is deployed" shows the synced schema's migrations only.** The API also migrates the
  Sam, feedback and admin audit schemas under their own history tables. A deploy where one of
  those fell behind still reads "0 pending". The page says what it covers; listing all four
  would close it.
- **The words section cannot be reconciled with a backfill run.** It counts by
  `VocabularyWord.UserProfileId`; `VocabularyPartOfSpeechBackfillService.QueryCandidatesAsync`
  picks words through progress rows and resource links. Counting with the backfill's own query
  would show its real queue.
- **A retried import is "stuck" at once, for the pipeline too.** `VideoImport` has no time later
  than `CreatedAt` until it ends, and `RetryImportAsync` keeps it, so both the admin page and
  `CleanupStaleImportsAsync` treat an import retried a moment ago as past the 10 minutes. Telling
  them apart needs a retry time on the row, which is a schema change.
- **The Workers host deletes every failed import when it starts** (`Worker.cs`, about line 49),
  so the failed-imports list only ever holds failures since the last Workers restart. Existing
  behaviour, not changed; it also deletes rows a learner might want to retry.
- **Plan generation throws when a plan has no primary resource** (existing code, found by the
  running check). `LlmPlanGenerationService.GeneratePlanAsync` logs
  `planSkeleton.PrimaryResource.Title` (`LlmPlanGenerationService.cs`, about line 67) without
  checking it. A learner whose words are linked to no resource gets a skeleton with no primary
  resource: the web dashboard logs "Plan generation failed" with a null reference and falls back
  to the basic plan. Seen on the isolated stack with hand-seeded words.


## Admin portal phase 1 (reviews 2026-11-16, branch `admin-feedback-inbox`)

Correctness findings from `/code-review high`, the security review and the two reviews of the
fix commits were fixed on the branch. These are what was left.

- **The old operator service and its switch are dead code.**
  `src/SentenceStudio.Api/Coach/Opportunities/CoachOpportunityOperatorService.cs` (about 950
  lines, able to decrypt a learner's messages for their owner), `Endpoints/CoachOpportunityOperatorContracts.cs`,
  `CoachOpportunityMarkdown.cs`, `CoachOpportunityLimits.EvidenceRevealAcknowledgement`, the
  `Coach:Opportunities:OperatorSurface` option and the validator rule that fails startup when it
  is on outside Development. No route calls the service and no host registers it any more; the
  admin inbox (`Admin/AdminReportsService.cs`) replaced it. It stays only because these tests
  read the ledger through it: `CoachOpportunityOperatorSurfaceTests`,
  `CoachOpportunityOwnerIsolationTests`, `CoachResponseReportOperatorSurfaceTests`,
  `CoachResponseReportAttributionTests`, `CoachNoticeReportServiceTests`,
  `CoachOpportunityPostgresTests`, `CoachOpportunityContractSerializationTests`, and the two
  rollout test files. Delete the service, the option and the `OperatorSurface` keys in both
  `appsettings` files, and move what those tests still prove about the recorder and the report
  service onto `AdminReportsService` or direct reads.
- **Two copies of two small rules.** `AdminReportsService` reads a flagged exchange and applies
  the status transition rule itself, as the old service does (`ResolveAsync`, `ReviewAsync`).
  The transition rule is the shared `CoachOpportunityReviewTransitions`; the message read is
  duplicated until the old service goes.
- **A `triage`-only token gets the report row back** from the triage route without holding
  `reports`. Ids and codes only, and it needs a report id it could not have listed.
- **`tests/SentenceStudio.WebApp.Tests/Infrastructure/StubOperatorApi.cs` and
  `OperatorWebAppFactory.cs` keep the operator name.** They now stand in for the API in general.
- **`AdminApiFactory.SeedFlaggedAnswerAsync` writes the ledger row itself.** The real path
  (`CoachResponseReportService` and the recorder's upsert) was driven only in the running check.
  A test that files a flag through the service inside the admin host would pin that the two
  agree.
- **A flag stamped just before a triage and written just after it is not shown as needing
  attention.** The recorder takes a flag's time before it sends its upsert
  (`CoachOpportunityRecorder.WriteAsync`), and "needs attention" compares that time with the
  triage's. The triage's own write is conditional on the flag count, which closes every case but
  this one, a few milliseconds wide on one host. The fix is to store the flag count a triage saw
  (one integer column on `CoachOpportunity`, which needs the Captain's approval) and compare
  counts instead of times.

## Sam's clarification cap and new plan (reviews 2026-11-16, branch `feedback/issue-227`)

All nine items recorded here on 2026-11-16 were fixed on the same branch on 2026-11-17, at the
Captain's request:

- A refused vocabulary review was recorded as a reply. The turn is now recorded after its set
  passes the due-word check, and every answer-leak refusal is recorded as refused
  (`CoachVocabularySetVerticalSliceTests`).
- Two completed no-change exits skipped the recorder; both go through it now
  (`CoachSessionStateTransitionTests.AControlChangeThatChangesNothing_IsRecordedAsAReply`).
- "Choose one option." showed with nothing to choose. The limit card now needs an open offer;
  without one a question is a question and a withheld one leaves the learner ready to type
  (web `CoachStateMachine`, native `NativeSamPresenter.FromTurn`).
- A new learner who talked to Sam lost the Welcome screen: the app's smart lists counted as
  their resources. They no longer do, on the web dashboard and the native one.
- Smart lists were created more than once: seeding is now one at a time per learner, in a
  process and across app instances on PostgreSQL (`SmartResourceSeedingPostgresTests`; twelve
  seeds at once made 60 lists before the fix). A MAUI app seeding its own database before its
  first sync could still add a second set; lists now get one ID per learner and type
  (`SyncIds.SmartResource`), and the server folds copies already stored into one when it sets
  up the lists (Captain, 2026-11-16: one set per learner). See `docs/sync-all-tables-plan.md`,
  "Smart resources". Review cleanup not done: the fold's four reference moves are separate
  loops (`LearningResourceRepository.MergeSmartResourceCopiesAsync`); a table that names a
  resource added later has to be added there by hand.
- Undo of an older Sam change after a new plan: snapshots now carry the plan row's id; such an
  undo is refused as a plan changed elsewhere and Undo is not offered for it.
- A new plan accepted on another device is noticed when this client learns of it: its card
  refreshed or accepted, or the conversation's history read again.
- `propose_plan_regeneration` is tested through the real ledger on PostgreSQL
  (`CoachPlanRegenerationLedgerPostgresTests`).
- `RegenerateTodayAsync` runs the generator read-only on a device's SQLite database.

## Sam reads the current screen (review 2026-11-17, branch `feat/sam-screen-context`)

- The 18 Razor pages that describe themselves to Sam spell out
  `SentenceStudio.WebUI.Services.CoachScreenDescription.Item(SentenceStudio.Contracts.Coach.CoachClientScreenItemKinds...)`
  in full, and the item factory exists twice (`CoachScreenDescription.Item` in
  `src/SentenceStudio.UI/Services/CoachScreenSubject.cs` and `NativeSamScreen.Item` in
  `src/SentenceStudio.Native/Sam/NativeSamScreen.cs`). Cleanup: `@using` lines in `_Imports.razor`
  and one factory on `CoachClientScreenItem` in Contracts for both clients.
- Native Reading sends the tapped word without an id (`NativeReadingWordPanel` has none); web
  Reading sends `selectedVocabWord?.Id`. Sam can still find the word by its label.

## Reading redesign (iOS, review of the `reading-redesign` working tree, 2026-12-16)

- `src/SentenceStudio.Native.iOS/Views/Activities/ReadingComponent.cs` (the sheet's `Dismissed`): the text behind the word sheet takes taps, so a word tapped while the sheet is being swiped away could be closed by that swipe's report when it arrives. Not reproduced in two tries on the iPhone Duo simulator (the tapped word stayed open). If it is seen, the report needs to say which presentation it ends.
- `src/SentenceStudio.Native.iOS/Views/Activities/ReadingComponent.cs` (`Reader`): when the window crosses 700 points during a visit (a fold, a rotation) the passage moves between the column and the arrangement; whether it keeps its scroll position was not checked.
- `src/SentenceStudio.AppLib/Services/TimestampedAudioManager.cs` (`LoadAudioAsync`): audio with no character times throws an index error, which Reading shows as its audio error. A message that says the audio has no timings would be clearer.

## Sam plan builder (review 2026-11-17, branch `feat/sam-plan-builder`)

- `PlanService.ApplyCoachConstraintsAsync` loads the plan row and today's completions, then
  `PreviewCoreAsync` reads them again through `TodaysContentAsync`: two extra reads per apply.
  Cleanup: pass the kept words and resource into the preview.

## Sam default duration (review 2026-11-17, branch `feat/sam-default-duration`)

- Plan writes made through the write ledger (`CoachPreferenceChangeHandler`'s resize, and the
  existing `CoachPlanRegenerationHandler`) skip the conversation's coach revision pipeline:
  - no `CoachPlanRevision` row;
  - the session's `ActiveConstraints` keep the old minutes and any exclusions;
  - no `ValidateOwnedPreviewAsync` check, although the planner reads owner-scoped data only.

  A later turn ("a bit shorter") reasons from the old minutes. Fix: give ledger handlers the
  conversation, or reconcile the session's constraints with today's plan version at turn start.
- `CoachWritePlanEffect.ReplacedPlan` reloads Today's Plan after every setting change, including
  one that did not resize the plan. The extra reload is harmless; carry a "plan revised" flag on
  the operation if another setting is approved.
- The risk class of `propose_preference_change` is written in two places: `CoachToolRegistry`
  and `CoachPreferenceChangeHandler.RiskClass`. `CoachWriteToolSurfaceTests` pins both.

## Sam topic focus (review 2026-11-17, branch `feat/sam-topic-focus`)

- **Tag splitting exists three times:** `LearnerTopicQueries`,
  `VocabularyFocusResolver.SplitTags` and `ResourceCatalogTool.SplitTags`. Cleanup: one shared
  splitter.
- **A topic turn loads every tagged word twice:** once for the catalog's `WordTags`, once for
  matching. For the Captain's 4,466 words this is still one query each. Cleanup: cache per request.
- **`ApplicationOperationConcurrencyTests.ConcurrentConfirmationUse_ConsumesExactlyOnce`** failed
  once in a full unit run. It passed three times alone.

## Translate blocks (review 2026-11-19, branch `feedback/issue-233`)

- **A resource's language "Unknown" is still read as a language outside Translate:**
  `ShadowingService`, `StorytellerService`, `TeacherService` and `NativeShadowingContent` use
  `resource.Language ?? profile language`. Translate now checks
  `VocabularyDuplicatePolicy.IsUnknownLanguage` at its two sites. Cleanup: one shared "language of
  this resource, else the profile's" helper for all six, which should also cover a profile whose
  target language is blank.
- **The web and MAUI Translate field always reads "Translate to Korean":** `Translation.razor`
  never assigns `targetLanguage`. The native heads show the language the sentences are made in.
- **`GetTranslations.scriban-txt` and `TranslationDto.TranslationVocabulary`** still say the list
  is for the blocks. It now feeds vocabulary scoring and the no-spaces fallback only.
- **Blocks in a language with capital letters** show which word starts the sentence, and
  **Japanese and Chinese** need a word segmenter (`docs/translate-blocks-learning-value-gate.md`).

## Vocabulary Matching completion centered (review 2026-11-19, branch `feedback/issue-234`)

- **Translation's headings have the fault issue #234 reported.** `TranslationScreen.cs`: the intro
  heading (`bookmark.fill` and the intro title) and the summary heading (`checkmark.rectangle.stack`
  and "Session complete") are bare `Views.HStack` rows in a stack whose card takes the full width,
  so they sit at the leading edge while the card and the buttons are centered. The source
  (`Translation.razor`) centers both. Fix: give each its own centered frame, as
  `VocabularyMatchingCompleteView` does for its line and button, and draw it in the view tests.
  Not seen on a device. **Ask first:** on Vocabulary Matching the Captain then chose the heading
  at the leading edge and only the content under it centered (pull request 238), so these two
  headings may be where he wants them.
- **The heading symbols the Captain may read as emoji.** He had the yellow `trophy.fill` beside
  the iOS Matching heading removed (pull request 238): it read as an emoji. Not changed, as he
  spoke of that screen: Android's Matching completion has a star in the warning colour beside
  the same heading (`AndroidSliceShell.Matching.Compose.cs`), the web page and the MAUI apps show
  `bi-trophy-fill` in the heading's colour (`VocabMatching.razor`), the iOS Word Association
  summary has an uncoloured `trophy` (`WordAssociationScreen.cs`, source `bi-trophy`), and the two
  Translation headings above have `bookmark.fill` and `checkmark.rectangle.stack`.
- **The stats in the summary cards are leading-aligned** (the number over its label). Seen drawn
  on Vocabulary Matching; Cloze, Word Association and Translation build the stat the same way. The
  source centers each number over its label (`text-center`) and spreads the pairs
  (`justify-content-around`).
- **The completion block starts at the top of the page;** the source centers it vertically
  (`justify-content-center flex-grow-1`).
- **"Center this row" exists per screen in two forms:** a centered frame on the view (Word
  Association, Writing, the Matching completion view) and an `HStack` wrapper with the frame
  (`TranslationScreen.Centered`). Cleanup: one helper on `SourceUiStyle`.
- **`VocabularyMatchingCompleteView.Stat` builds its accessibility label by joining the label and
  an unformatted number;** the status row in `VocabularyMatchingScreen` uses
  `string.Format(CultureInfo.CurrentCulture, ...)`. Moved as it was.
- **Tests failing on `main` (`f0ccec10`, Lilliput) that are not in the notes above.** View tests:
  "Word editor: Reference Sentences have Generate, the add row, suggestions and sentences core
  first" and "Vocabulary wide: a fixed filter column, sort first, beside the results" (with the two
  Word editor cases already listed: 27 passed, 4 failed before this branch). iOS tests:
  `NativeVocabularyRouteTests.DelayedCatalogCompletion_ReprojectsMountedPhoneChoicesWithoutResettingDraft`
  (with the five already listed: 473 passed, 6 failed).

## SwiftUI's font weight warning in the iOS app's own output (issue 402, read 2026-11-30)

Nothing to fix: the native iOS app does not print "Unable to update Font Descriptor's weight" in
the sketchy or the flatly theme. Follow-up to issue 337 (pull request 373), which found the line
in the view test program only.

- **What ran.** The Debug app at `01fc3cb1` on the session simulator (iPad Pro 11-inch (M5),
  iOS 27.2, build 24B8117) against a session stack, signed in as the empty test account, dark
  mode, text size 100%, English. The installed bundle has the six files under `Fonts/` and all
  six in `UIAppFonts`.
- **Sketchy.** Settings (Appearance, About, Profile), Library, the Sam panel and the new-user
  Study page were opened. Seen in the screenshots: body text, buttons, chips and inputs in
  Neucha, the Study page's headings ("Start Your Language Journey", "Quick Start", "Create Your
  Own") in Cabin Sketch. The warning: 0 lines on the app's standard output, 0 on its standard
  error, 0 in the simulator's log.
- **Flatly.** The same screens, texts in Lato. 0 lines in all three places.
- **Where the line goes.** SwiftUI prints it on the process's standard output and nowhere else.
  `xcrun simctl spawn <UDID> log show --predicate 'eventMessage CONTAINS "Font Descriptor"'`
  finds nothing even when it is printed, so that command alone proves nothing. Read the output
  instead: `xcrun simctl launch --terminate-running-process --stdout=/tmp/x/app.out
  --stderr=/tmp/x/app.err <UDID> com.simplyprofound.sentencestudio.native.debug` writes them
  under the simulator's own data folder
  (`~/Library/Developer/CoreSimulator/Devices/<UDID>/data/tmp/x/`).
- **The control.** With `UIAppFonts` taken out of the installed copy's `Info.plist` (nothing
  else changed) and the app started again, opening Appearance and choosing sketchy printed the
  line 35 times on standard output, for Lato-Regular (18), Neucha (8), Lato-Bold (4),
  CabinSketch-Bold (3) and CabinSketch-Regular (2), at weights 0.0, 0.23, 0.3 and 0.4, and the
  simulator's log still had none. With the file put back and the app started again in sketchy:
  0 lines. So the line means a named font is not registered, as pull request 373 concluded.
- **Not seen.** A link button (`SourceUiStyle.TextLinkButton`) is drawn only under a reply of
  Sam's, which the session stack cannot produce; the view test case "Fonts: a themed text is
  drawn in the font its theme names, without SwiftUI's weight warning (issue 337)" draws one
  with the fonts registered. Vapor, light mode, other text sizes, Korean, a phone and a
  Release build were not run.
- **Another line, not this one.** CoreText logged "Client requested name ".SFCompact", it will
  get TimesNewRomanPSMT" in the app's process twice, each time as a text field took focus and
  the keyboard came up. Nothing in the app or the bridge names that font. Who asks is not known.

## App log file and message block (review 2026-11-30, branch `fix/study-interrupted-load`)

Fixed from this review: the system log destination was removed (lines carry learner data), the
log folder is excluded from backups, a failed write can no longer throw into its caller and is
tried again a minute later with the gap written into the file, the two message blocks that are
rows of a native list have no row surface behind them, and the quiz error is the compact block.

Recorded, not done:

- **Android has neither: closed (branch `parity-android-6`).** Android keeps the same file
  (`AndroidAppLog`, the shared `NativeFileLogProvider`, under `no_backup/Logs/SentenceStudio`;
  `docs/native-app-log.md`), and `StatusAlert` and the activity banners draw the themed block
  (`MessageBlock`: the theme's alert fill, text and border from `NativeThemeColorTable`, the
  kind's icon, read by TalkBack as "kind: text"). `StatusAlert` maps error, success and
  otherwise Info; no caller says Warning yet, where iOS uses it for some notices.
  `AndroidLogProvider` still appends `exception.Message` to logcat.
- **No drawn test of the block.** `NativeInlineMessageContractTests` matches source text. A
  draw-and-measure case in `SentenceStudio.Native.SwiftUIViews.Tests` (like the quiz notice's)
  would catch a block that renders wrongly.
- **The red-text allow-list is by file.** New red failure text in a file that is on the list
  (`FlashcardScreen`, `ClozeScreen`, `MinimalPairsScreen`, `ConversationScreen`, `SamView`)
  passes, and so does text coloured with `WithForegroundColor(appearance.Danger...)`.
- **Study can show three blocks at once** when one load fails (plan, vocabulary, numbers). One
  block for the page would say it once.
- **Ids on a container.** A converted id now names the block (icon and text), so a UI test
  that asks for a static text with that id would not find the failed state. None does today.
- **Sam's cards** keep their small red failure lines (`SamView`, issue 249's presentation).
- **Ids in the log.** The app's own lines include the profile id and user id
  (`IdentityAuthService`, `VocabularyProgressService`, `UserProfileRepository`,
  `NumberSessionService`), the first 200 characters of an AI reply (`AiGatewayClient`) and the
  term asked about in a voice session. Acceptable while the file stays on the device; a reason
  not to attach it to feedback as it is.

## Vocabulary Review card carries no skill (review 2026-11-30, branch `fix/vocab-review-no-skill`)

The review found no defect. Two things it noted, left as they are:

- **The day the change arrives, with a Sam plan revision.** `PlanService.ApplyCoachConstraintsCoreAsync`
  keeps a row that is completed or has minutes and drops a projected item only when its id
  matches a kept one. A Vocabulary Review finished under the old id (which included a skill)
  is kept, and the revised plan adds a review under the new id: two review cards that day, one
  done and one not. Nothing is lost, and it lasts one day.
- **A client still on the old planner.** The planner is shared code and takes effect per build.
  If the web (before an API deploy) or an installed MAUI app makes the day's plan first, the
  synced row carries the old skill, and the native quiz refuses it until the plan is
  regenerated on an updated client.
- **A plan made before the change** keeps its stored card until it is regenerated: the native
  head makes a plan only when the day has none.

## A page the app closes waits for the running action (review 2026-11-30, branch `fix/quiz-done-pop`)

The review found the resource form's pop unguarded and reachable (Sam starting a quiz or an
activity over a resource opened from Study); fixed in the same branch. Left as they are:

- **The activity's child page** (`ApplicationScene.Activities.cs`, the pop of the Diary or
  Minimal Pairs child) has no wait and lets its reference go before the pop. No path was found
  that closes it while an action runs: those screens start outside the busy gate and their own
  exit buttons are on the list page the child covers.
- **Sam's stack** (`ApplicationScene.Sam.cs`, three pops): back navigation is never disabled
  on that stack.
- **Which change began it is not known.** Every Done on the quiz summary failed on the build of
  2026-11-30 (reproduced on a simulator); the pieces involved (the stack's refusal, Study's
  progress, the quiz's return) each date from early November or before.
- **No test draws it.** The proof is the pure rule, the source contract and one simulator
  round; nothing runs a quiz to Done against a real stack in a test.

## CoreSync removal (phase 6, branch `phase6`, `docs/nativeaot-phase6.md`)

- **Fixed (phase 6 follow-ups):** the admin sync pages read sync v2's records (`AdminSyncRecordsReader`): devices and their pushes from "SyncAppliedChange", the learner's counter from "SyncOwnerVersion", the newest "SyncChange" entries.
- **Admin sync pages: last pull and refusals are not recorded.** A pull names no device and leaves no row; a refused change is rolled back and only logged. To show them: send the device id on pulls (`SyncPullRequest`) and keep a `"SyncDevicePull"(OwnerId, DeviceId, LastPullAt, Position)` row per device, upserted after a pull; and a `"SyncRefusedChange"(ChangeId, OwnerId, DeviceId, Kind, Reason, RefusedAt)` row written outside the rolled-back push transaction, trimmed by age. Both are PostgreSQL migrations and a contract change for every client, so they wait for the Captain's approval.
- **Fixed (phase 6 follow-ups), not run:** the startup-fence fault harness no longer has a "coresync" phase or a CoreSync takeover checkpoint. No startup step writes unconditionally any more, so B's first write in the Coach, Feedback and DevSeed scenarios is the selected writer's own gate and the takeover is recorded there (`docs/startup-fence-postgres-fault-test.md`). Its next run still needs the Captain's approval.
- **Fixed (phase 6 follow-ups):** the known-word outcomes CoreSync's `VocabularyProgressConcurrentMerge` kept are now tested through sync v2 (`tests/SentenceStudio.Sync.Simulation.Tests/KnownWordMarkSyncTests.cs`). A miss elsewhere and a stale Known copy already behaved as before. Two rules differed and were fixed: a synced mark was applied at its arrival, so an older offline mark arriving last undid a later one (now timed by the change's `at`, the later stands, as CoreSync's merge decided by `UserDeclaredAt`); an answer made before a Practice again elsewhere raised the reopened score (now it counts, and the reset still sets the score).
- **Fixed (phase 6 follow-ups):** MAUI iOS: a reinstalled app restored its session from the JWT the keychain kept but had no active learner, so it skipped the sync and routed to onboarding. `IdentityAuthService.SignInAsync()` now refreshes when the device has no active learner, so the learner comes from the server's answer as at sign-in and the first sync starts; the native heads use the same service. Tests: `IdentityAuthServiceRestoreTests`, `NativeAuthReadinessBootstrapTests.ReinstallWithKeptKeychainSession_ResolvesTheLearnerFromTheServerAndSyncs`; run in `docs/nativeaot-phase6.md` (Follow-ups).

## Follow-ups closed in the 2026-12-02 prune

The feedback check's queue of follow-ups was growing faster than it was worked (262 filed and 99 worked
between 2026-11-25 and 2026-12-02), so the 126 that waited were read against the bar that now decides
what is filed (docs/admin-feedback-check.md, "The bar"). 53 stayed open, labelled `follow-up:<kind>`.
The 65 below were closed as housekeeping, not done; reopening one puts it back in the queue.

- #486 A report from the native app says which commit the app was built from
- #487 The script tests' git fixtures commit with an identity that is not an email address
- #488 scripts/ios-phone.sh names the commit the app was built from when it describes the app, not the checkout's HEAD
- #491 Writing on iOS: a view test draws the vocabulary row and shows the shuffle button is there to tap
- #531 Quiz (iOS): the fresh-words summary is run in the app and what it shows is recorded
- #533 SwiftUI bridge: a named font is drawn in the face its name picks, whatever weight is passed with it
- #534 Sketchy on iOS: body text at weight 700 is known to be drawn as the web app draws it, or is changed to be
- #535 iOS font contract test: every font file in Resources/Fonts is in the provenance list and UIAppFonts, so none ships unlis
- #536 View test program runs only the cases named on its command line
- #539 The session simulator script can show the app's standard output, where SwiftUI prints its warnings
- #540 Profile and the Settings page titles on iOS are drawn in the theme's font in sketchy, flatly and vapor, or it is written
- #541 It is known who asks CoreText for the font ".SFCompact" in the iOS app, and the app does not if it is the app
- #552 Quiz (native): a plan card with a word left out is tested to its end
- #554 session-bridge.sh where: names the branch that holds the pinned bridge version when that version has no tag yet
- #556 Plan freshness: the tests run ProgressService, not a copy of its rule written in the test
- #558 Time zone capture: a capture that fails is logged, not swallowed
- #563 Word edit page (web): its encoding strength label is shown by a rendered test, in Korean and in English
- #565 Native lists read the encoding label's key from the one shared mapping, not from three copies
- #566 The unread-key baseline lists only keys that are still in AppResources.resx and still unread, and a stale line fails a t
- #567 One test, with one rule, says whether a resource key has a reader
- #568 The resource key Write, which nothing reads, is removed from both AppResources files
- #571 DeterministicPlanBuilder builds without its 23 nullable warnings
- #572 The rest of SentenceStudio.Shared builds without nullable warnings
- #573 SentenceStudio.Shared builds without CS0618: each use of an obsolete column is moved or marked as meant
- #574 View tests: the issue 277 case is seen to fail with the import badge's and the date's fixed size really taken out of the
- #575 View tests: one case can be run alone by name
- #576 Coach write tests: a test pins what a proposal is told, and what the audit records, when it keeps losing its slot
- #599 Resource keys with no prefix that a source names but never reads are removed from both AppResources files
- #600 ResourceParityTests: the untranslated baseline is empty, so a key with no Korean value fails
- #601 The localize agent's instructions name the resource files and the lookup the code has now
- #602 YouTube pages: a view test measures Retry itself after the open page's width crosses 768 points
- #603 View tests: the issue 354 and issue 421 cases measure Retry through one helper
- #604 scripts/session-sim.sh rotate turns the session's simulator, so a fix session can cross 768 points with a page open
- #605 Secrets template, README, handoff and Settings model no longer ask for a Syncfusion key or a HuggingFace token that noth
- #607 The four scenario conversation templates are rendered in a test with a scenario, from the files the app ships
- #612 SentenceStudio.AppLib builds with no warnings of its own (19 left after the nullable ones)
- #613 TeacherService, StorytellerService and ClozureService lose the members nothing calls
- #622 Web quiz: the page splits sentences with the shared rule, not its own copy
- #623 Quiz on iOS: it is known from a run whether an update closes the sentence editor's keyboard without issue 444's fix
- #624 Quiz on iOS: a sentence editor drawn again for a real change keeps the keyboard, shown by a run and pinned by tests
- #625 Quiz on iOS: a contract test pins the sentence editor's part in keeping the mounted page
- #626 View tests: the row test learns whether a row paints a surface from a bridge getter, not the private field _native
- #627 Library list and import word page: a view test shows the mounted page takes a new app text size as one built fresh
- #628 Native iOS: a Release build on a simulator is shown sending its warnings to a local listener, offline and after
- #632 Native iOS: a failed API call's line in Application Insights can be matched to the server's record of the request
- #633 Word editor (native iOS): Card builds its Section itself, without the CardWithHeaderAction helper nothing else calls
- #636 The fourteen resource keys that only a test reads are removed with their test lines, or get a reader
- #638 View tests: the activity rows that fit are taken from the real screens, and Cloze, Scene and How do you say are compiled
- #642 Admin portal: a page shows the counts Sam's ledger keeps about its own turns
- #643 Admin counts: the ledger rows the server recorded for one-by-one review are counted too
- #644 Admin report tests: the older cases write no addresses either
- #646 Message layers over a page: a toast or banner showing while the width crosses 768 points takes the new page gutter
- #651 CoreSyncProviderPackageTests passes in a worktree whose src/NuGet.config is the machine's own copy
- #652 SentenceStudio.Api builds without the eight warnings from its own code
- #654 View tests: Number Drill's Another round and Done are drawn where they go one under the other
- #655 View tests: the buttons the Writing, Word Association, Translation and Minimal Pairs summaries end with are taken from t
- #657 iOS forms: decide whether a Form's buttons follow the app's text size, and make them if they should
- #659 iOS contract tests: an order check on source markers fails by naming the marker that is missing or out of order
- #660 iOS contract tests: the two private Method helpers become one shared helper that names the signature
- #661 Android contract tests: a slice through index variables fails by naming the marker that moved
- #662 Web, API and unit tests: a slice through index variables fails by naming the marker that moved
- #663 View tests: the quiz correction at the system's accessibility text sizes and the two-button rows of issue 363 are drawn
- #664 The view test program runs only the cases whose names are asked for, so one case can be checked in seconds
- #665 A session can compile the Android head's C# on Lilliput, so a call that does not compile fails before the push
- #666 Android outside Sam: no row of titled buttons that share a width in equal parts wraps a title at 320 dp at the largest t

Eight more were closed as the same task as one that stays open:

- #510 is #610: The 12 SentenceStudio.Native.Tests that fail on main pass (a term stored with white space is shown without it)
- #606 is #653: MessagePack, Microsoft.OpenApi, the OpenTelemetry exporter and System.Security.Cryptography.Pkcs and Xml are on versions
- #611 is #653: MessagePack, Microsoft.OpenApi, the OpenTelemetry exporter and System.Security.Cryptography.Pkcs and Xml are on versions
- #618 is #616: iOS contract tests: Coordinator_IsTheSharedBrowserWithStoreWorkOffTheMainThread passes again, or says what changed
- #620 is #648: Web quiz: a sentence that could not be graded says so on its row, not "Needs another try" with 0% scores
- #621 is #650: Web quiz: the sentence card's summary line and score line are in the learner's language
- #647 is #616: iOS contract tests: Coordinator_IsTheSharedBrowserWithStoreWorkOffTheMainThread passes again, or says what changed
- #658 is #616: iOS contract tests: Coordinator_IsTheSharedBrowserWithStoreWorkOffTheMainThread passes again, or says what changed
