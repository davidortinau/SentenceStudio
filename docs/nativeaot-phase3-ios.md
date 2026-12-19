# NativeAOT data plan, phase 3: the iOS app on the device data layer

Run on 2026-12-19, 10:55 AM to 11:28 AM CST, on branch `nativeaot-data-phase0`. Plan:
`docs/nativeaot-data-plan-2026-12.md`.

## Setup

- Isolated Aspire stack from this worktree, API at http://localhost:53235. The API was rebuilt through
  Aspire's rebuild command; `__EFMigrationsHistory` lists `20261220000000_AddSyncWordMerge`,
  `20261219220000_AddSyncHiddenRowAndFieldTime` and `20261219180000_AddSyncTombstone`.
- `scripts/ios-build.sh sim --api http://localhost:53235 -- -p:NativeDataLayer=Device`, Debug, all
  of its checks passed. Installed over the existing app (`com.simplyprofound.sentencestudio.native.debug`)
  on the Proof iPad (ECE41757-…) and the Measure iPad (6A513374-…), with no erase. Installed twice:
  first the initial build, then the build with the fixes below.
- Account: e2e@test.local, 3,010 words, the stack's seed data. The stack has no speech, and its AI is
  the "Stand-in reply" model.
- Ailoha was not listening. The app was driven with mobile-canvas, and screenshots were taken with
  `xcrun simctl io screenshot`. Screenshots are in `~/work/sstudio-nativeaot-2026-12/phase3/`
  (numbered files, plus named files for the later checks). The console logs are `proof-console*.log`
  and `measure-console.log` in the same folder.
- Sync check for each write: the device's `_sync_outbox` empties, the log shows
  `Device sync: pushed N (0 refused)`, and the row is on the server (a read-only psql query).

## Results

| Item | Result | Evidence |
|---|---|---|
| `SignIn` | Not checked | The app was already signed in. Signing out and back in needs a password typed, and mobile-canvas drops characters. Sign-in itself is unchanged by this phase; the owner database opened on first launch ("copied 16 tables …"). |
| `Onboarding` | Not checked | The account is already onboarded. Reaching onboarding needs a new account. |
| `Dashboard` | Pass | 01, 07, 52: 3,010 words, plan tiles, streak. |
| `TodaysPlan` | Pass | 07: the quiz step was marked done after the quiz. |
| `VocabularyQuiz` | Pass | 02–05: resumed at 4/9, answered to the end, `pushed 6 (0 refused)`. |
| `QuizSummary` | Pass | 06: 5 correct of 9. |
| `Resources` | Pass | 35: 31 resources. |
| `ResourceDetail` | Pass | 36. |
| `ResourceEdit` | Pass | 37: the description edit is on the server. |
| `Activity` (host) | Pass | Every activity below opened in it. |
| `VocabularyMatching` | Pass | 08–09: a miss recorded and pushed. The cards are all Korean with gaps between them; this is the existing hide-native layout, not a regression. |
| `Cloze` | Pass (unavailable state) | 17: the stand-in AI fails generation (`NativeClozeGenerationException`), and the page shows its proper error. |
| `Translation` | Pass (unavailable state) | 18: "No sentences returned from the translation service." |
| `NumberDrill` | Fail, fixed | 31–34, 55–56: "I was correct" was refused once the wrong answer had synced. Fixed in f60ccd98. After the fix, the correction synced and the server's `NumberAttempt.IsCorrect` is true. |
| `Writing` | Pass (loads) | 22: vocabulary loads. Grading needs AI. |
| `Reading` | Pass (empty state) | 15: "Resource has no transcript". No seed resource has one, so reading content was not checked. |
| `Shadowing` | Pass (empty state) | 27: "No sentences available". |
| `HowDoYouSay` | Pass (loads) | 19–20: speech is unavailable on the stack. Text input was not exercised. |
| `WordAssociation` | Pass (loads) | 21: 1 of 5. Grading needs AI. |
| `Conversation` | Pass (unavailable state) | 28–29: the stand-in reply is empty, so sending shows "Error getting response". Conversation history stays on the device by design. |
| `Diary` | Pass | 23–25: the entry `de:40c65b8a…` is on the server and on Measure. |
| `VideoWatching` | Pass (empty state) | 16: "No videos yet". |
| `Scene` | Pass (empty state) | 30. Adding from the gallery was not exercised; scene images stay on the device. |
| `MinimalPairs` | Pass after fix 2 | 10–14: the pair 주문하다 / 우유 is on the server and on Measure. Before fix 2 it waited in the outbox until the next sync trigger. |
| Library, Vocabulary list and word edit | Pass after fix 2 | 38–41: `vocabulary.update` synced. |
| Library, Skills | Pass after fix 2 | 53–54: the edit synced about 1 s after save (11:14:58 → 11:14:59 AM). |
| Library, Import Content | Pass | 42–51: "Phase3 Import" with one word link is on the server and on Measure. Quick Add is ignored while a library page is open; that is the existing `IsLibraryPageOpen` guard. |
| Settings, Profile | Pass | 57–58, profile-*: name and native-language saves reached the server. The test name was restored to "E2E Tester" and the native language to English. |
| Settings, Appearance, Languages, Quiz, Learning Mode | Pass (load, Korean) | settings-*-ko: each page renders in Korean. Quiz preferences save ("환경설정이 저장되었습니다"). The toggle tap did not register through mobile-canvas, so no value change was synced. |
| Restart persistence | Pass | 43: after terminating and relaunching, the plan step, streak and accuracy were kept, and the queued word update pushed. |
| Cross-device (Measure) | Pass | measure-launch: Measure pulled 44 rows. Its device database holds the diary entry, the minimal pair, "Phase3 Import", the corrected Number Drill answer and the profile name, with an empty outbox. |
| Korean locale | Pass | profile-korean, settings-*-ko: with the profile's native language set to Korean, the tabs, Settings and Profile render in Korean. The simulator's `-AppleLanguages (ko)` does not change the UI, because the culture comes from the profile (`ApplyLocaleFromProfile`). |
| Offline (API stopped through Aspire) | Pass | offline-*: Profile and Learning Mode, which are server calls, show "Cannot reach the server" and an error row. A Matching miss queued `vocabulary.attempt` and `row.upsert:DailyPlanCompletion` while the API was down. After the API started, the outbox drained ("pushed 2 (0 refused)", 11:27:58 AM). |

Counts over the 24 feature-map items (10 destinations, 14 activities):

- **21 pass**, 10 of them on an empty, unavailable or load-only state that the stack's missing AI,
  speech or data forced.
- **1 fail, fixed**: `NumberDrill`.
- **2 not checked**: `SignIn` and `Onboarding`.

The six extra checks all pass: Library, Settings, restart, cross-device, Korean and offline.
`MinimalPairs` and the Library edits needed fix 2 to sync promptly.

## Fixes

1. **f60ccd98, Number Drill: a correction after a sync still applies.**
   - **Cause:** once the wrong answer synced, the pull replaced the device's mastery row. The
     override then refused with "mastery row … changed since the attempt", and the screen said the
     correction could not be saved.
   - **Fix:** `DeviceNumberSessionService.OverrideAttemptAsync` now refolds the bucket from the
     device's own answers, as the server does when it applies `history.correct`.
   - **Test:** `A_correction_after_a_sync_replaced_the_mastery_row_still_applies_and_refolds`.
2. **bd436736, Device data: a write that queues a change schedules a sync.**
   - **Cause:** the EF repositories asked for a sync after their writes; the device stores did not.
     A minimal pair, diary entry, word edit or import waited in the outbox until an activity closed
     or the app restarted.
   - **Fix:** `DeviceDatabase.WriteAsync` raises `OutboxQueued` after a commit that grew
     `_sync_outbox`, outside the writer lock, and a failing listener is logged rather than failing
     the committed write. `DeviceDatabases` forwards the event with the owner's ID, and
     `DeviceSyncRegistration.CreateDatabases` wires it to `NativePendingWrites.MarkPending`.
     `NativeSyncMonitor` then syncs about 4 s later.
   - **Tests:** `DeviceOutboxQueuedTests` (3 tests).

Test runs after the fixes, each exit 0:

| Suite | Passed |
|---|---|
| `SentenceStudio.Native.Tests` | 2,317 |
| `SentenceStudio.Native.iOS.Tests` | 510 |
| `SentenceStudio.Native.Android.Tests` | 439 |
| `SentenceStudio.Sync.Simulation.Tests` (scratch PostgreSQL) | 51 |

## Gaps left for later

- The AI and speech screens (Cloze, Translation, Writing and WordAssociation grading, Conversation,
  HowDoYouSay speech) were checked only for their unavailable states. They need a run with the real
  model (standing approval: `real-ai-on-isolated-stack-authorized`).
- Reading needs a resource with a transcript.
- SignIn and Onboarding need a sign-out and sign-in and a new account. Ailoha's typing would make
  this practical.
- Android has not run on the device layer yet.
