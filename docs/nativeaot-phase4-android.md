# NativeAOT data plan, phase 4: the Android app on the device data layer

Run on 2026-12-19, 11:35 AM to 12:20 PM CST, on branch `nativeaot-data-phase0`. Plan:
`docs/nativeaot-data-plan-2026-12.md`. iOS was phase 3 (`docs/nativeaot-phase3-ios.md`).

## Setup

- **Build blocker (XA4245).** The Debug build's Ailoha binding defaulted `AilohaArtifactsDir` to a
  Copilot session folder from the Mac the agent was first built on, which Lilliput has no copy of
  (`docs/native-review-backlog.md`, "Android Debug build needs the Ailoha AARs").
  `scripts/session-android.sh` already passes `/Users/Shared/sstudio-tools/ailoha-android-compose`.
  `AilohaBinding/Ailoha.Android.Binding.csproj` now defaults to that shared folder when it exists, so
  a plain `dotnet build` works too. No machine configuration was changed.
- **The device build.** `-p:NativeDataLayer=Device` defines `DEVICE_DATA` in the Android head, as in
  the iOS head. `AndroidServiceHost` then registers no EF owner database, no CoreSync and no
  CoreSync readiness. It registers the iOS head's device stores and device sync through
  `AndroidDeviceDataRegistrations.AddDeviceData`. The Debug preview keeps its EF fixture. The
  Android shell reads profiles, skills, progress and stream history through the store interfaces,
  which the EF build still registers through `AddEfStores`.
- **Built with** `NativeDataLayer=Device scripts/session-android.sh build emulator` (MSBuild reads
  the property from the environment). It was installed on this user's `SessionPhone` emulator as
  `com.simplyprofound.sentencestudio.compose.session` and pointed at the isolated stack
  (http://10.0.2.2:53235).
- **Account:** e2e@test.local, the same account as phase 3.
- **Driving the app:** `uiautomator dump` resource IDs and `adb shell input`. The helper scripts and
  numbered screenshots are in `~/work/sstudio-nativeaot-2026-12/phase4/`.
- **Sync checks:** each write's `Device sync: pushed N (0 refused)` log line. The cross-device check
  read the Proof iPad's device database.

## Results

| Item | Result | Evidence |
|---|---|---|
| `SignIn` | Pass | `session-android.sh emulator signin` signed in through the app. The owner database was created ("applied schema script … 001, 002") and the first pull brought 7,022 rows. |
| `Onboarding` | Not checked | The account is already onboarded; this needs a new account. |
| `Dashboard` | Pass | 01: the plan from the iPad, 3,011 words, 1 Known (토다토, marked on the iPad), Number Drill "Counting 1/2 correct" (the iPad's correction). |
| `TodaysPlan` | Pass | 60–61: 1 / 3 activities, and the Writing card opens Writing. |
| `VocabularyQuiz` | Pass after fix 1 | 03–04: answered, and Resume after a relaunch. Before fix 1 the answers waited in the outbox. Speech is unavailable on the stack, so the audio row shows "Cannot reach the server", as on iOS. |
| `QuizSummary` | Pass | 59: 2 correct of 10. The last answers pushed 3 changes (0 refused). |
| `Resources` | Pass | 43: 32 resources, including the iPad's "Phase3 Import". |
| `ResourceDetail` / `ResourceEdit` | Pass | 44–45: the iPad's "Edited in phase 3" description shows; the Android addition pushed and reached the iPad. |
| `Activity` (host) | Pass | Every activity below opened in it, from Choose My Own. |
| `VocabularyMatching` | Pass | 11: words from the chosen resource. With no resource chosen it says "No vocabulary available for matching", which is the existing rule on both data layers (`NativeMatchingPresenter.LoadWordsAsync`). |
| `Cloze` | Pass (unavailable state) | 22: the stand-in AI returns no sentences, and the page shows its error. |
| `Translation` | Pass (unavailable state) | 23: "No sentences returned from the translation service." |
| `Writing` | Pass (loads) | 24, 61. Grading needs AI. |
| `Reading` | Pass (empty state) | 25: "Resource has no transcript." |
| `Shadowing` | Pass (empty state) | 27: "No sentences available for shadowing." |
| `HowDoYouSay` | Pass (loads) | 28. Speech is unavailable on the stack. |
| `WordAssociation` | Pass (loads) | 29. Grading needs AI. |
| `Conversation` | Pass | 30: the stand-in reply shows. History stays on the device, as on iOS. |
| `Diary` | Pass | 32–33: the iPad's entry for today opened (5 words). The Android edit saved and pushed 2 s later, and the iPad's database has "… android edit". |
| `VideoWatching` | Not opened | Not in the Choose My Own grid on Android; it is reached from a video resource. iOS checked its empty state. |
| `Scene` | Pass (empty state) | 31: "No scene images found." |
| `NumberDrill` | Pass | 34–37: contexts from the device seed. A wrong answer pushed; "I was correct" after that sync counted ("1 correct") and pushed with 0 refused, which is the case f60ccd98 fixed on iOS. |
| `MinimalPairs` | Pass | 38–41: the iPad's pair 주문하다 / 우유 shows. A session trial was answered and pushed. |
| Library, Vocabulary and word edit | Pass | 46–48: "apple" changed to "apple fruit", pushed, and on the iPad. |
| Library, Skills | Pass | 49–50: the description edit pushed and is on the iPad. |
| Library, Import Content | Pass | 51–54: "Phase4 Android Import" pushed and is on the iPad. |
| Recent lookups | Pass (empty state) | 62. |
| Settings and Profile, Korean | Pass | 55–57: Settings and Profile render in Korean, and the profile save says "프로필이 저장되었습니다" and pushed. The test name and English were restored. |
| Restart persistence | Pass | After reinstalling over the app, the quiz offered Resume and the queued answers pushed ("pushed 5 (0 refused)", 11:39 AM). |
| Cross-device (iPad) | Pass | Relaunched on the Proof iPad, its device database has the Android diary edit, resource description, word, import and skill, with an empty outbox (58). |
| Offline | Not checked | The sync client is shared code, and iOS checked it in phase 3. |
| EF build still runs | Pass | 63: the default (EF and CoreSync) build reached Study on the emulator after these changes. |
| Pixel 8 | Blocked | `scripts/session-android.sh phone start` refused: the relay takes only files owned by the `lemuel` account ("… is not a file of lemuel's"), and this session runs as `davidortinau`. The script forbids going around the relay, so the phone was given back unused. |

Counts over the 24 feature-map items (10 destinations, 14 activities):

- **20 pass.** 9 of them are on an empty, unavailable or load-only state that the stack's missing
  AI, speech or data forced. `VocabularyQuiz` passed only after fix 1.
- **2 not checked:** `Onboarding` and `VideoWatching`.
- **Blocked:** the Pixel 8 journey.

## Fixes

1. **The Android shell starts the sync monitor.** On the device data layer nothing else pushes what
   the device queues. A quiz answer waited in the outbox (5 changes) until a restart or Settings'
   Sync now. iOS creates `NativeSyncMonitor` at start (`AppController.StartSyncMonitor`); Android
   created it only for Sync now. `InitializeNormalAsync` now resolves it before restoring the session,
   in both builds, as iOS does. Check: `The_shell_starts_the_sync_monitor_before_restoring_the_session`.
   After the fix a quiz answer pushed about 4 s later.
2. **"Sync is pending. Check your connection" stayed after a sync.** Android shows the caption
   whenever the Study state's `HasPendingSync` is set. That flag was read when Study loaded and was
   never updated after the sync confirmed. iOS shows the caption only in its PendingSync phase.
   `NativeDashboardPresenter.RefreshPendingSync` follows the pending writes, and the Android shell
   calls it when the monitor reports. Test: `DashboardPendingCaptionFollowsThePendingWritesWithoutAReload`.
3. **Two EF services on the device build.** The new composition test found Android's scoped
   `IPlanService` (EF `PlanService`) and the concrete `VocabularyProgressService` still registered on
   the device build; iOS registers neither. Both are now EF-only. Test:
   `AndroidDeviceDataCompositionTests` resolves every registration with the EF repositories set to
   throw.

## Checks

| Check | Result |
|---|---|
| `SentenceStudio.Native.Tests` | 2,318 passed, exit 0 |
| `SentenceStudio.Native.iOS.Tests` | 510 passed, exit 0 |
| `SentenceStudio.Native.Android.Tests` | 442 passed, exit 0 |
| `SentenceStudio.Sync.Simulation.Tests` (scratch PostgreSQL) | 51 passed, exit 0 |
| Android head, Debug, EF and `NativeDataLayer=Device` | both build, exit 0 |
| iOS head, `NativeDataLayer=Device`, simulator | builds, exit 0 |

No test run reported a crashed or aborted host. Four Android source-contract tests read the host's
text; they now expect the device switches (`AddCommon(services, efStores: !deviceData)`,
`AddStudySettings(services, deviceData)`, CoreSync inside `if (!deviceData)`). What they check is
unchanged.

## Gaps left for later

- **The first pull on the emulator took 22.5 s for 7,022 rows; iOS took 1.2 s.** Not reproduced on
  the committed build (see "First pull, measured again" below). Measure it on the Pixel 8 before
  phase 5.
- **Pixel 8:** a journey needs the relay to accept this user's build, or the Captain's go for a
  direct install of the session app on the dev phone.
- `Onboarding`, `VideoWatching`, offline, and the AI and speech screens with a real model, as in
  phase 3.
- The emulator now holds the EF build (the last install). Its device-layer data stays in the
  app's `files/device/` folder.

## First pull, measured again (2026-12-19, 12:29–12:31 PM CST)

The 22.5 s first pull did not come back on the committed build (d29333a4 plus a log line). The
sync client now logs each pull page with rows: rows, fetch time and apply time. Three fresh first
pulls of 7,080 rows on `SessionPhone` against the isolated stack, with the app's data cleared
(`pm clear` on the session app) and signed in through `session-android.sh emulator signin`:

| Run | Emulator | Whole sync | Pages (1,000 rows each): fetch / apply |
|---|---|---|---|
| 1 | warm | 1,101 ms | 578/36 first, then 20–62 / 20–57 ms |
| 2 | warm | 1,074 ms | (page lines not kept) |
| 3 | cold boot (`emulator down`, `up`) | 1,362 ms | 50–174 / 34–145 ms |

Applying 1,000 rows takes 20–145 ms, the same order as iOS (1.2 s for 6,988 rows). The app showed
its signed-in screen 4 s after `signin` began. The earlier 22.5 s came from a build made during
phase 4 before its fixes (the device build then still registered EF services, cc8d1be7); with no
log of that run the cause is not proven. No timing test was added: a wall-clock bound would be
flaky on CI hosts; the per-page log line is the guard.
