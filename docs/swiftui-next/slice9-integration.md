# Slice 9 — full-route integration pass (iOS, Microsoft.SwiftUI Next)

> Evidence images are not kept in the repository. Image paths in this file
> (for example `parity/...png`) are relative to
> `docs/swiftui-next/` in the session evidence archive
> (`files/evidence/repo-png-archive/` of Copilot session `964121a6`).
> Paths that start with `files/evidence/` are in the same session.

Status: **progress — not accepted.** Only the Captain can accept parity or release.

- Date: 2026-12-05 (St. Louis time, morning).
- Branch: `davidortinau-voice-quiz-swiftui-next`. Base: `0fb0797b`.
- Runtime: `Microsoft.SwiftUI.Next` 0.2.0-next.20261204.17.
- Simulator: iPhone `B6FA1D06-2D62-4B69-ACA7-56C4DE01145D`, iOS 26. The API is the isolated Aspire API at `http://localhost:50689`.
- Screenshots: `slice9/` (session evidence archive).

This pass looks for integration defects. It does not measure pixel parity.

## 1. No mixed runtime

| Check | Evidence |
|---|---|
| PackageReference | The csproj has one SwiftUI reference: `Microsoft.SwiftUI.Next` 0.2.0-next.20261204.17. `obj/project.assets.json` resolves only that version. |
| Compile items | The csproj removes `App/**`, `Features/**` (except two LearningResources state files) and the old Styling/Platform files. 95 compile items remain. None is from the old bridge. |
| `using` directives | The only SwiftUI namespaces are `Microsoft.SwiftUI.Next` and `Microsoft.SwiftUI.Next.Elements`. |
| App-authored UIKit | The compiled `Next/` code and the other compiled files use no UIKit type. Two comments mention UIKit: `NextResourcesBrowser.cs:15` and `NativeScenePhotoNormalizer.cs:11`. |
| Built `.app` | It has `Microsoft.SwiftUI.Next.dll` (0.2.0-next.20261204.17+9927c4e7…) and `Frameworks/MicrosoftSwiftUINext.framework`. It has no `Microsoft.SwiftUI.dll` and no `MicrosoftSwiftUIShim.framework`. `scripts/ios-sim.sh` also reports "SwiftUI Next runtime matches the package" and "no old SwiftUI runtime". |

Result: no mixed runtime was found.

## 2. Route completeness

Sources: `NativeDestination` (`src/SentenceStudio.Native/NativeSliceContracts.cs:13`), the `NativeSettingsPage` pages, the `Open*` methods in the old `App/ApplicationController.*` partials, and the `Open*` methods in `Next/NextApplicationController.*`. Each row was opened on the phone simulator. The log filter (`Exception` or `NEXT_RENDER_ERROR`) was empty after each group.

| Route (old bridge / feature map) | Next entry | Opens | Log clean | Screenshot |
|---|---|---|---|---|
| SignIn / Register / Recovery | `OpenSignIn`, `OpenRegister`, `OpenRecovery` | yes | yes | o04 (sign-in flow) |
| Onboarding | Onboarding destination | yes (new account) | yes | o01 |
| Dashboard (Study tab) | `Dashboard` | yes | yes | r01 |
| Choose-own resource selector | `OpenChooseOwnSelector` | yes | yes | r02 |
| Choose-own skill selector | `OpenChooseOwnSelector` | yes | yes | r03 |
| Today's Plan | `TodaysPlan`, `OpenPlanCard` | yes | yes | r04 |
| Activity Log | `OpenActivityLog` | yes | yes | r05 |
| Vocabulary Quiz (+ Learning Details, photo) | `VocabularyQuiz`, `OpenQuizDetails`, `OpenQuizPhoto` | yes | yes | r11-vocab-quiz, p07 |
| Conversation | `Activity` | yes | yes | r10 |
| Describe a Scene | `Activity` | yes | yes | r11-scene |
| Translate | `Activity` | yes (shows the "no sentences" error; see open items) | yes | r11-translation |
| Cloze | `Activity` | yes | yes | r11-cloze |
| Writing | `Activity` | yes | yes | r11-writing |
| Diary | `Activity` | yes | yes | r11-diary |
| Reading | `Activity` | yes ("Resource has no transcript." for the vocabulary-only resource) | yes | r11-reading |
| Shadowing | `Activity` | yes | yes (see open items) | r11-shadowing |
| How Do You Say | `Activity` | yes | yes | r11-how-do-you-say |
| Number Drill | `Activity` | yes | yes | r11-numberdrill |
| Vocabulary Matching | `Activity` | yes | yes | r11-vocab-matching |
| Word Association | `Activity` | yes | yes | r11-word-association |
| Minimal Pairs activity | `Activity`, `OpenMinimalPairs` | yes | yes | r11-minimal-pairs |
| Video Watching | `Activity` (plan only) | not reached: the isolated plan generator gives only Vocabulary Review and Cloze, so no video plan item. Route is wired (`Next/NextApplicationController.Activities.cs:44-70`); earlier pairs in parity "Slice 4 pairs" | — | — |
| Flashcard Preview | `OpenFlashcardPreview` | reached from Study Insight "Preview plan vocabulary"; pair in parity "Flashcard Preview pairs" (progress — not accepted) | — | — |
| Library tab | `OpenLibraryPage` | yes | yes | r20 |
| Resources / Resource detail | `OpenResources`, `OpenResource` | yes | yes | r2x-library-resources, r21 |
| Vocabulary / word / duplicates / recent lookups | `OpenVocabulary`, `OpenVocabularyWord`, `OpenVocabularyDuplicates`, `OpenRecentLookups` | yes | yes | r2x-library-vocabulary, r2y-* |
| Skills | `OpenSkills`, `OpenSkillCreate`, `OpenSkillEdit` | yes | yes | r2x-library-skills, r2z-quickadd-skill |
| Minimal Pairs (library) | `OpenMinimalPairs` | yes | yes | r2x-library-minimal-pairs, r2z-quickadd-minimal-pair |
| Quick add: resource, import content, YouTube import | `OpenResourceCreate`, `OpenImportContent`, `OpenYouTubeImport` | yes | yes | r2z-quickadd-* |
| Settings tab | `OpenSettingsPage` | yes | yes | r30 |
| Profile, Appearance, Voice & Quiz, Learning Mode, Coach, About | `OpenProfile`, `OpenAppearance`, `OpenVoiceQuiz`, `OpenLearningMode`, `OpenSamSettings`, `OpenAbout` | yes | yes | r3x-settings-* |
| What's New | `OpenWhatsNew` | yes | yes | r3y-whats-new |
| Sam tab | `OpenSamFromTab` | yes (alert: 쌤 is not available on this account) | yes | r40 |
| Sam Notices bell, page and toast | old `OpenNoticesFromToast` | ported (progress — not accepted); bell and page not reached on the isolated API (Sam `NotOffered`); pairs in parity "Sam Notices pairs" | — | — |

Missing route at this pass: Sam Notices. It is now ported in a later commit (`README.md` "Sam Notices"; progress — not accepted).

## 3. Restart and persistence

Method: change the data, then `xcrun simctl terminate` and `xcrun simctl launch`.

| Item | Change | After relaunch |
|---|---|---|
| Theme | changed theme and app mode | kept (p01, p04) |
| Voice & Quiz | changed a toggle and saved (p02, p03) | kept (p05). Then set back to the original values: Direction Mixed, autoplay on, mnemonics on, text on, audio off, photo off, 5 s. |
| Vocabulary | added a throwaway test word (ASCII text) | kept (p06). Then deleted. |
| In-progress quiz | answered 1 of 10 | resume kept 2/10, 1 correct, and the same prompt "to rest". The choice order was shuffled again (p07). |

Result: no lost persistence.

## 4. Data ownership

- `native-ios-tests` profile: **644/644 passed**.
- Native owner subset (`FullyQualifiedName~Owner|~Isolation|~Profile|~AccountRoutes|~ActivityLog`, which includes `NativeSettingsOwnerTests`): **89/89 passed**.
- `tests/SentenceStudio.UnitTests` owner tests: **blocked**. NuGet restore fails with `NU1301` (401 Unauthorized) on internal dnceng feeds (CoreSync, the 11.0.100-rc.2 feed). `--no-restore` also fails because the assets file holds the errors. This needs feed credentials.
- Device switch:
  - Signed out of Jayne.
  - The Kaylee test account (`.squad/test-accounts.md`) did not exist on the isolated API, so I registered it there through Register. Onboarding: English native, 15 min, A2, "Skip -- I'll set up my own". The throwaway display name is "Kaylee TestKaylee".
  - Kaylee saw the new-user dashboard, an empty Practice Log, no resources, no vocabulary, no skill profiles, no minimal pairs, and her own email on Profile (o01–o03).
  - Signed out and signed in as Jayne again. The dashboard shows "Welcome, Jayne Test!", Learning Resources (1), and Sentence Studio Starter Vocabulary (o04). Voice & Quiz values are unchanged.

Result: no owner leak was found. No owner regression test was needed.

## 5. Locale (Korean)

- **In-app Display Language is not applied.** Profile > Display Language = Korean saved ("Profile saved"), but the UI stayed English. `ProfileCoordinator.cs:240-242` and `Next/SettingsPagesComponents.cs:145-150` only store the value. No code in Native, Native.iOS or Native.Android calls `LocalizationManager.SetCulture` or `LocaleProfileApplication.ApplyLocaleFromProfile`. The old bridge (`App/ApplicationController.Profile.cs:71`) has the same gap. This is a cross-port item, not a small slice 9 fix. The value is set back to English.
- **Device-locale probe:** launched with `-AppleLanguages "(ko)" -AppleLocale ko_KR` (launch arguments only; no simulator setting changed). The UI was Korean:
  - Study, Library, Settings, Sam tabs (k01–k04). The Sam alert is Korean.
  - Translate, Writing, Cloze (k05–k07).
  - A UI-dump scan for labels with Latin text and no Hangul found only user data ("Jayne Test", "Sentence Studio Starter Vocabulary") and the app name. No untranslated UI string and no clipped string was found.
- Then relaunched without the arguments. The UI is English again.
- Limit: Korean text input was not tested, because `mobile_device_type_text` cannot type Hangul.

## 6. Accessibility smoke (accessibility-large)

- Original content size: `large`. Set to `accessibility-large`, then set back to `large`.
- Text wraps and no clipped text was seen (a01–a04). The tab bar does not scale (iOS standard).
- **Defect fixed:** Library and Settings navigation rows, and the Settings profile row, had labels made only of SF-symbol names ("Closed Book, Forward", "Contact Photo, Forward", "Format, Forward", "Volume High, Forward", …). The title was not in the label. `NavRow` and the profile row now set `AccessibilityText`. After the fix the dump shows "Resources, 2", "Vocabulary, 100", "Skills, 4", "Minimal Pairs, 0", "Jayne Test, English → Korean", "Appearance", "Voice & Quiz", "Learning Mode", "Sam, your learning coach", "About".
- Open items (no label or no identifier):
  - `native.dashboard.chooseown.skill.selected`: no label (empty text when no skill is selected).
  - `native.settings.mode` (System/Light/Dark segmented control): no label.
  - `native.settings.quiz.direction`: empty label.
  - `native.profile.name`: no label. `native.vocabulary.edit.native`: empty label.
  - Toolbar buttons (Study calendar and refresh, Profile Save, Vocabulary Add/Save/delete, Study history) and the tab-bar items do not show in the dump, or show with no identifier.
  - The Practice Log header and the Conversation/Matching back buttons have no identifier.
  - The Practice Log empty icon is labeled "Calendar With An Exclamation Mark Badge". It should be hidden or have a text label.
  - The Sam tab label is "쌤" in the English UI.

## 7. Themes

- Settings > Appearance: all 10 themes (Seoul Pop, Ocean, Forest, Sunset, Monochrome, Flatly, Sketchy, Slate, Vapor, Brite) in app mode Light and Dark.
- Each tap succeeded. The log filter (`Exception` or `NEXT_RENDER_ERROR`) was empty.
- Screenshots: `t-light-*`, `t-dark-*` (a subset: seoul-pop, monochrome, vapor, brite) and `t-end-seoul-pop-dark`.
- Open item: Vapor in Light mode has a dark-purple page background with dark navigation-title and status-bar text (low contrast, t-light-vapor). Compare with the source theme before you change it.
- End state: Seoul Pop, Dark.

## 8. Release NativeAOT

Command (run once):

```
dotnet build src/SentenceStudio.Native.iOS/SentenceStudio.Native.iOS.csproj -f net11.0-ios -c Release -r iossimulator-arm64 -p:PublishAot=true -p:_IsPublishing=true -v q -nologo
```

Result: **fails.** First error:

```
Microsoft.NET.Sdk.FrameworkReferenceResolution.targets(121,5): error NETSDK1203: Ahead-of-time compilation is not supported for the target runtime identifier 'iossimulator-arm64'. [src/SentenceStudio.Native/SentenceStudio.Native.csproj]
```

The same error occurs for `SentenceStudio.Contracts`, `SentenceStudio.AppLib`, `SentenceStudio.ServiceDefaults` and `SentenceStudio.Application`. The global `PublishAot`/`RuntimeIdentifier` goes to the referenced projects. Another agent owns this blocker; I did not investigate it. No Release build was installed.

## Fixes in this pass

- `0f5fbe96` — Label Library and Settings navigation rows for VoiceOver (`Next/NextAppComponent.cs`). Code review: no findings. `native-ios-tests`: 644/644.

## Open items

1. In-app Display Language is not applied to the UI culture (all native heads and the old bridge). Large.
2. Sam Notices bell, page and toast: ported later (progress — not accepted). Open: bell badge, toast tap and toast offset (runtime gaps).
3. Release NativeAOT fails with NETSDK1203 on the project references (owned by another agent).
4. `tests/SentenceStudio.UnitTests` and other test projects cannot restore (`NU1301` 401 on internal feeds). The owner tests there did not run.
5. Accessibility label and identifier gaps in section 6.
6. Vapor Light low contrast (section 7).
7. Translate shows "No sentences returned from the translation service." in English and Korean on the isolated stack. The cause (AI service on the isolated API, or the app) was not examined.
8. Shadowing showed `native.shadowing.error` after Back (a -999 cancel).
9. Video Watching (plan only) is not reached on the isolated service: the plan has no video item. Flashcard Preview is reached (pair in parity README).
10. Korean text input was not tested (tool limit).
11. Test data: a mistaken tap on regenerate-plan changed Jayne's plan (3/7 to 1/3). The Kaylee account was registered on the isolated API only.
