# iOS head: where the code is

The native iOS app is `src/SentenceStudio.Native.iOS/`. It draws with the
`Microsoft.SwiftUI` package (`lib/swiftui/`). The migration name "Next" appears nowhere in
the app's or the package's folders, namespaces or types.

## Folders

| Folder | Namespace | What is in it |
| --- | --- | --- |
| `App/` | `SentenceStudio.Native.iOS.App` | `AppController` (the app's state and actions, one partial file per area), `AppRootComponent` (tabs, navigation stacks, sheets), the page state the Library keeps (`AppResourcesBrowser`, `AppVocabularyBrowser`), and the rules they share: `SplitLayout`, `ActivityPages`, `DismissReason`, `Announcer` (`NoticeRules` moved to `src/SentenceStudio.Native/Notices/` when Android took the notices) |
| `Views/Account/` | `…Views.Account` | The start, which somebody who is not signed in sees and every sign-in goes through: languages, words, and the sign-in, register and recovery forms, the waits (`docs/moeum.md`, milestone 7) |
| `Views/Dashboard/` | `…Views.Dashboard` | The Study tab's dashboard, statistics, Choose My Own, the activity log |
| `Views/Activities/` | `…Views.Activities` | One component per learning activity, and the pieces they share: `ActivityParts`, and for the redesigned ones `ActivityScreen`, `TypingLine`, `AnswerParts` and `WordSquares` (`docs/activities-redesign.md`) |
| `Views/Library/` | `…Views.Library` | Resources, vocabulary, skills, recent lookups, import |
| `Views/Settings/` | `…Views.Settings` | Profile, appearance, voice and quiz, Sam settings, about |
| `Views/Sam/` | `…Views.Sam` | Sam's panel and the notices |
| `Controls/` | `…Controls` | The app's own building blocks, used by any view: `AppBox`, `Surface`, `ActionButton`, `AppSymbol`, `AppToast`, `AppFlowLayout` and the rest |
| `Styling/` | `…Styling` | `AppStyle` (text, buttons, cards and inputs in the theme), `ThemeAppearance` (the selected theme's values), `Typography`, `LayoutMetrics` |
| `Platform/` | `…Platform` | Services with no UI: audio, keychain, preferences, telemetry, clipboard |

`Program.cs` starts the app and `NativeServices.cs` registers its services.
`GlobalUsings.Head.cs` imports every namespace above into every file of this project, so a
file moves between folders without a `using` to add or remove. A head file that the test
project links (`tests/SentenceStudio.Native.iOS.Tests/…csproj`) is compiled there without
those imports and keeps the `using` lines it needs.

State, rules and text that do not need a platform UI type belong in the shared project,
`src/SentenceStudio.Native/`, where the Android head reads them too.

## Where a new file goes

- A screen, or a part of one screen: `Views/<area>/`, named `<Thing>Component.cs`.
- A piece two or more areas draw: `Controls/`.
- A colour, size, face or spacing value: `Styling/`.
- State or an action of the app: a partial of `AppController` in `App/`, named
  `AppController.<Area>.cs`.
- Anything with no UI: `Platform/`, or the shared project if Android needs it too.

Three things are not yet where these rules put them: `AppFormPage` is in
`Views/Settings/SettingsPagesComponents.cs` though the root component uses it; the
Minimal Pairs list and create pages are in `Views/Activities/MinimalPairsComponents.cs` beside
the session though the Library opens them; `LearningResourceViewState` and
`LearningResourceInputSelection` are state kept in `Views/Library/`.

## Names

- A name says what the thing is. It never carries the label of a migration, a library or a
  work slice: no `Next`, `Source`, `New`, `Old`, `Slice` or version number in a folder, file,
  namespace, type or test name.
- `App` prefixes the app's own version of a general thing (`AppStyle`, `AppController`,
  `AppTextTone`, `AppVocabularyBrowser`); a thing that is already specific has no prefix
  (`QuizComponent`, `SplitLayout`, `NoticeRules`).
- A test file is named for what it checks (`NativeSplitLayoutTests`,
  `NativeAccountSettingsContractTests`).

## Names before the rename

Older pull requests, issues and `docs/swiftui-next/` use the names from before the rename.
The views were in one folder, `Next/`, in namespace `SentenceStudio.Native.iOS.Next`.

| Before | Now |
| --- | --- |
| `NextApplicationController` | `AppController` |
| `NextAppComponent` | `AppRootComponent` |
| `NextStyle`, `NextTextTone`, `NextButtonRole`, `NextFormPage` | `AppStyle`, `AppTextTone`, `AppButtonRole`, `AppFormPage` |
| `NextActivityParts`, `NextNotices` | `ActivityParts`, `NoticesParts` |
| `NextActivities`, `NextActivityHost`, `INextActivity`, `INextChildPageActivity` | `ActivityPages`, `ActivityHost`, `IActivityPage`, `IActivityWithChildPage` |
| `NextResourcesBrowser`, `NextVocabularyBrowser` | `AppResourcesBrowser`, `AppVocabularyBrowser` |
| `NextSplitLayout`, `NextNoticeRules`, `NextNoticesOnSamOpen`, `NextAnnouncer` | `SplitLayout`, `NoticeRules`, `NoticesOnSamOpen`, `Announcer` |
| `NextPresentation`, `NextAccountEntry`, `NextSamSlotPhase` | `DismissReason`, `AccountEntryPage`, `SamSlotPhase` |
| `SourceUiAppearance`, `SourceUiLayout`, `SourceUiTypography` | `ThemeAppearance`, `LayoutMetrics`, `Typography` |
| `SourceColorPair`, `SourceCssPalette`, `SourceTextRole`, `SourceTextMetrics` | `ColorPair`, `ModePalette`, `TextRole`, `TextMetrics` |
| `SourceButtonCornerRadii`, `SourceButtonGroupClass`, `SourceButtonGroupPosition` | `ButtonCornerRadii`, `ButtonGroupClass`, `ButtonGroupPosition` |
| the bundled file `NextLaunchLogo.png` | `AppLaunchLogo.png` |
| build output `bin/Next/` | `bin/` |

Test classes in `tests/SentenceStudio.Native.iOS.Tests/`:

| Before | Now |
| --- | --- |
| `NativeNextSlice1FixContractTests` | `NativeAccountSettingsContractTests` |
| `NativeNextSlice8BContractTests` | `NativeStudyLibraryNavigationContractTests` |
| `NativeNextSlice8B3ContractTests` | `NativeChooseOwnActivitiesContractTests` |
| `NativeNextNoticeRulesTests`, `NativeNextSplitLayoutTests` | `NativeNoticeRulesTests`, `NativeSplitLayoutTests` |
| `NextSamContractTests`, `NativeProfileSliceTests` | `NativeSamViewContractTests`, `NativeProfileTests` |
| `SourceUiAppearanceTests` | `ThemeAppearanceTests` |
| `NativeSourceFontContractTests`, `NativeSourceStylingContractTests` | `NativeFontContractTests`, `NativeStylingContractTests` |

Comments in the views that begin "Source …" name the released app the screen was copied from
(its old `SourceUiStyle` and view files, removed with the old runtime); they record where a
value came from, not a type that exists.
