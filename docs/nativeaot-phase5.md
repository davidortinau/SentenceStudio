# NativeAOT phase 5: simulator and emulator (2026-12-19)

Plan: `docs/nativeaot-data-plan-2026-12.md`. Baselines: `docs/nativeaot-phase0.md`. Nothing was installed
on Duotopia or any phone. Raw logs and warning lists are in `~/work/sstudio-nativeaot-2026-12/` (files
`phase5-*`).

## Result

- **iOS, NativeAOT device build:** the warnings went from 861 to 2. The app bundle went from 338 MB to
  240 MB. Cold start to Study is unchanged at 5.05 to 5.12 s. Sign-in survived the reinstall, a quiz
  answer synced, and Study loaded.
- **Android, NativeAOT device build (Release):** the warnings went from 577 to 0. The APK is 28.8 MB
  (39 MB in phase 0). Cold start to first frame is 199 to 216 ms, against 418 to 460 ms for the same
  build without NativeAOT.
- **EF Core is out of the reach of both device builds.** The EF registrations are compiled out of them,
  so NativeAOT keeps and analyses none of EF. The EF build (the default), MAUI, WebApp and Api are
  unchanged in behaviour.

## Warnings before and after, by source

| Build | EF Core | Scriban | Our code | Other | Total |
|---|---|---|---|---|---|
| iOS device build, start of phase 5 | 733 | 39 | 89 | 0 | 861 |
| iOS device build, now | 2 (see below) | 0 | 0 | 0 | 2 |
| Android device Release, first build | 559 | 0 | 8 | 10 (EF's helpers in System.*) | 577 |
| Android device Release, now | 0 | 0 | 0 | 0 | 0 |

Build command: `phase5-aot.sh` in that folder. It is the phase 0 command plus
`-p:NativeDataLayer=Device -p:TrimmerSingleWarn=false`.

### What removed them

- **EF (iOS and Android).** The causes were found in ILC's dependency graph (`-p:IlcGenerateDgmlFile=true`).
  Registering a type, a `?? new EfX()` fallback or a subclass of an EF class each kept EF code. The fixes:
  - `AddSentenceStudioNativeSlice` is now `AddSentenceStudioNativeSliceCore()` plus
    `AddEfNativeSliceData()` (`src/SentenceStudio.Native/NativeSliceRegistration.cs`). The device builds
    call only the core.
  - On iOS (`NativeServices.cs`, `#if DEVICE_DATA`) and Android (`AndroidServiceHost.cs` and
    `AndroidPlanServiceRegistrations.cs`, `DEVICE_ONLY` = `DEVICE_DATA && !DEBUG`), the head's EF
    registrations are compiled out of the device build. Android's Debug device build keeps the EF preview
    fixture.
  - Fallbacks became required registrations: `ActivityLogReader`, `NativeLibraryCounts` and
    `NativePlanLeaseFactory`, through the new `EfPlanLeaseSource`. `DeterministicPlanBuilder` has a
    constructor that takes its queries, so the device builds never reach `EfPlanBuildQueries`.
  - The device lookup and study-summary classes no longer subclass the EF ones. They implement
    `INativeLookupStore` and `INativeResourceStudySummaries`
    (`src/SentenceStudio.Native/Features/Lookups/INativeLookupStore.cs`).
  - New `DevicePlanCreation` (`Device/Plans/DevicePlanCreation.cs`) replaces the EF plan-creation adapter.
  - `AddSentenceStudioNativeQuizAdapters()` registers only the quiz adapters that read no database.
- **Scriban (39 lines on iOS).** `Template.Render(object)` imports the model by reflection.
  - New `PromptModel` (`src/SentenceStudio.Shared/Services/PromptModel.cs`) holds a `ScriptObject` built
    with no reflection. It renders through `Render(TemplateContext)`.
  - Nested values become Scriban objects and arrays: `PromptModel.Words(...)` for word lists, nested
    `PromptModel`s for history and scenarios. Any other object is refused with an exception, so nothing
    silently renders empty in a trimmed app.
  - It renders synchronously. Scriban's async renderer awaits values through `dynamic`, and that was the
    source of the remaining Scriban warnings. Prompts call no async functions.
  - 28 call sites changed, 16 of them in native activities. The shared ones are ContentImportService,
    TranscriptFormattingService, VideoImportPipelineService and LearningResourceRepository.
  - New test: `tests/SentenceStudio.UnitTests/Services/PromptModelTests.cs` covers scalars, nested
    models, word lists, history, null, and the refusal.
- **Our code, other sources:**
  - `StandInChatClient.WithType` no longer serializes a `JsonNode` by type.
  - `[MaxLength]` became `[StringLength]` on the string properties of `ConversationScenario` and
    `ExampleSentence`. `MaxLengthAttribute`'s constructor requires unreferenced code; the two attributes
    mean the same to EF on strings, so the column type is unchanged and no migration is needed.
  - Android preferences serialize through a source-generated `AndroidPreferenceJson`
    (`AndroidPlatformServices.cs`). The stored format, JSON text per key, is unchanged. An unlisted type
    is refused, not reflected over.

### The 2 remaining iOS warnings (EF Core, not suppressed)

`ApplicationDbContext.cs(18)` and `(20)`: IL2026 on `DbContext()` and `DbContext(DbContextOptions)`.

- They come from the trim analyzer compiling `SentenceStudio.Shared` for `net11.0-ios`, not from ILC.
  ILC finds no EF code reachable in the device app.
- `SentenceStudio.Shared` must keep EF on iOS for the MAUI app.

**Proposal:** give `ApplicationDbContext`'s constructors EF's own `[RequiresUnreferencedCode]` and
`[RequiresDynamicCode]`. That passes the requirement up honestly instead of hiding it. EF resolves the
context through DI, and there are 6 direct `new ApplicationDbContext(...)` calls (tests and design-time
factories), which would show the warning where they are. The alternative is to move EF out of the
shared library's mobile targets, which waits on the MAUI question in phase 3.

## iOS run (NativeAOT Proof iPad simulator, iOS 27.2, 2026-12-19 12:56 to 1:00 PM CST)

- **Setup.** The build was installed over the existing `native.preview` app on the session stack
  (port 53235) with `simctl install`, which kept the data container.
- **Sign-in.** The session was restored from the stored token with no sign-in screen. The device
  database applied schema script 002 and pulled 424 rows.
- **Study.** Study showed the plan, 16 activities and the "1 known of 3,012 words" summary
  (`phase5-study.png`).
- **Quiz.** The answer was "Device sync: pushed 3 (0 refused)" at 12:57 PM CST. Quiz audio reports
  `HttpRequestException` because the session stack has no speech service, as expected.
- **Cold start to Study, 3 runs** (`coldstart.sh`, `phase5-ios-coldstart.txt`): 5,120, 5,047 and
  5,084 ms. Phase 0 measured 5.02 to 5.08 s for NativeAOT and 6.1 s for today's build. The time is the
  same because most of it is before `Main` (about 2.1 s, the simulator's own launch) and in the sign-in
  sync round (about 1.2 s, phase 0's note).
- **Size.** The app bundle is 240 MB with a 243 MB unstripped executable. Phase 0 measured 338 MB and
  346 MB, and 983 MB for today's build.

## Android

The plan covers it: "Android follows iOS" (decision 4, `docs/nativeaot-data-plan-2026-12.md`). NativeAOT
works with the .NET 11 Android workload (`Microsoft.Android.Sdk` 37.2.31).

Build command:

```
dotnet build src/SentenceStudio.Native.Android -c Release -p:RuntimeIdentifier=android-arm64 \
  -p:NativeAot=true -p:_IsPublishing=true -p:MicrosoftAndroidXComposeEnableBaselineProfile=false \
  -p:NativeDataLayer=Device -p:ApplicationId=com.simplyprofound.sentencestudio.compose.aotcheck \
  -p:NativeAndroidApiUrl=https://aotcheck.invalid/
```

- **The build:** 0 IL or AOT warnings, about 1 to 1.5 minutes. The APK is 28.8 MB and holds one 60 MB
  `libSentenceStudio.Native.Android.so`. Phase 0 measured 39 MB and 85 MB with EF in.
- **The run:** on my own `SS_Fold` emulator (API 36, port 5560), under app ID `…compose.aotcheck`,
  1:06 to 1:10 PM CST.
- **Cold start, 3 runs each** (`am start -W`, TotalTime to first frame, the Sign In screen):

  | Build | Cold start | Signed APK |
  |---|---|---|
  | NativeAOT | 199, 216, 204 ms (first set: 356, 361, 234 ms) | 28.8 MB |
  | Same Release build without NativeAOT (app ID `…compose.jitcheck`) | 460, 442, 418 ms | 48.9 MB |

- **Not run on Android: sign-in, Study and a synced answer.** A Release build refuses an HTTP API
  (`AndroidServiceHost.GetApiUri`, "Native Release requires an HTTPS API URL"). The session stack serves
  only HTTP, and an emulator would not trust its development certificate. Doing it needs an HTTPS
  session stack with a certificate the emulator trusts, or a Debug NativeAOT build. A Debug build keeps
  the EF preview and Ailoha, so its times would not be representative.

## Tests and builds (2026-12-19, about 1:15 PM CST)

| Run | Exit code | Result |
|---|---|---|
| Native.Tests | 0 | 2,318 passed |
| Native.iOS.Tests | 0 | 510 passed |
| Native.Android.Tests | 0 | 442 passed |
| UnitTests | 0 | 2,722 passed, 1 skipped (before the 2 PromptModel tests, which pass) |
| Sync.Simulation.Tests (scratch PostgreSQL) | 0 | 51 passed |
| Builds: MAUI iOS (`net11.0-ios`), WebApp, Api, native iOS on the EF layer, native Android on the EF layer, native Android device layer Debug | 0 each | 0 errors |

The test changes follow the new seams:
- interfaces for lookups and study summaries;
- the EF sources registered where a test builds its own provider (`NativeActivityLogTests`,
  `StudyDeviceHarness`);
- `AndroidAuthCompositionTests` reads the new `#if` structure, and checks that the Release device build
  uses the slice core.

## Left for later

- **YouTube import on the device builds.** `NativeYouTubeImport` resolves `UserProfileRepository` and
  `LearningResourceRepository` from the container
  (`src/SentenceStudio.Native/Adapters/NativeYouTubeImport.cs:57`, `:143`). The device builds no longer
  register those EF repositories, so YouTube import would fail there. It has no device-layer twin yet.
  Looking a type up in the container does not keep its code, so NativeAOT gives no warning for this. A
  `DeviceYouTubeImport` over the device stores is the fix, together with a composition test that
  resolves every `INative*` service on the device build.
- **Android on the session stack.** Sign-in, Study and a synced answer need an HTTPS session API that
  the emulator trusts (see Android above).

- **The EF build's registration split.** `AddEfNativeSliceData` holds what the slice registered for EF
  before. Native heads without `NativeDataLayer=Device` behave as before.
- **Phones.** Device numbers (cold start on Duotopia and the Pixel 8) need the Captain's go for an
  install.
