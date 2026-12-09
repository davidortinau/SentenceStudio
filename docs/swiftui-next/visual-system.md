# Released iOS visual system and its Next mapping

Source of truth: the released old-bridge iOS head. Every path is under `src/`.
Goal: each Next screen is restyled toward the released screen in the same
theme, mode and font scale. The pairs in `parity/` record progress and every
difference found. Parity is decided as in
`README.md`, "Parity decision rules".

## 1. Appearance selection

| Item | Values | Source |
|---|---|---|
| Stored preference | `AppAppearance` (theme id, mode, font scale), owner-gated save through `SettingsCoordinator.SaveAppearance` | `SentenceStudio.Native.iOS/Styling/SourceUiAppearance.cs:29`, `Features/Settings/SettingsAppearanceSave.cs:11` |
| Default | `seoul-pop`, `Dark`, scale 1.0 | `SentenceStudio.Contracts/Theme/ThemeCatalog.cs:26,29`, `AppearanceSelection.cs:35,87` |
| Mode | System, Light, Dark -> `preferredColorScheme` on the app root | `SentenceStudio.Native.iOS/App/ApplicationScene.cs:83,94-100` |
| Font scale | 0.85 to 1.5, snapped; multiplies every type role and the dynamic type scale | `AppearanceSelection.cs:29,32`, `Styling/SourceUiStyle.cs:38` |
| Change | Restyles the whole app at runtime (`RefreshTypography` walks the tree; scene re-roots colours) and persists | `Styling/SourceUiStyle.cs:68-84`, `App/ApplicationScene.cs:142` |

## 2. Themes (10)

`ThemeModeBehavior`: *follows* = separate light and dark palettes; *fixed* = the Bootswatch
palette stays the same in both modes (`Contracts/Theme/ThemeModeBehavior.cs:27-36`).

| Theme | Kind | Light primary / accent / page | Dark primary / accent / page | Behavior | Font |
|---|---|---|---|---|---|
| seoul-pop (default) | custom | #1E4DFF / #FF6A3D / #F7F8FF | #6B8CFF / #FF7A4D / #060913 | follows | system |
| ocean | custom | #0891B2 / #14B8A6 / #F0FDFA | #22D3EE / #5EEAD4 / #0C1821 | follows | system |
| forest | custom | #059669 / #FBBF24 / #F0FDF4 | #34D399 / #FDE047 / #0F1C13 | follows | system |
| sunset | custom | #EA580C / #F472B6 / #FFF7ED | #FB923C / #FBA7D8 / #1C1310 | follows | system |
| monochrome | custom | #374151 / #1F2937 / #FFFFFF | #D1D5DB / #F3F4F6 / #0A0A0A | follows | system |
| flatly | Bootswatch | #2C3E50 / #18BC9C / #FFFFFF | same / #212529 page | fixed | Lato |
| sketchy | Bootswatch | #333333 / #868E96 / #FFFFFF | same / #212529 page | fixed | Neucha body, CabinSketch headings |
| slate | Bootswatch | #3A3F44 / #7A8288 / #272B30 | same | fixed | system |
| vapor | Bootswatch | #6F42C1 / #EA39B8 / #1A0933 | same / #170229 page | fixed | Lato |
| brite | Bootswatch | #A2E436 / #FF7518 / #FFFFFF | same / #212529 page | fixed | system |

Source: `Contracts/Theme/ThemeCatalog.cs:34-104`.

Role colours for each theme and mode (text, secondary/tertiary text, secondary surface, card
surface, border, elevated surface, on-primary, success/danger/info/warning alert fill, text and
border) come from `SentenceStudio.Native/Features/Settings/NativeThemeColorTable.cs:49-200`,
which is tested against the web CSS. Example, seoul-pop dark: text #F8FAFF, secondary #C6D0E7,
tertiary #93A3C7, secondary surface #0C1222, card #121B33, border #263457, elevated #1A2545
(`NativeThemeColorTable.cs:111-112`).

Theme-specific Bootstrap tokens (`Styling/SourceUiAppearance.cs`):
- Radius: 6 (default), 25 (sketchy), 2.4 (vapor) - `:224-229`. Small button radius 4/15/0.8 - `:135-140`.
- Primary button fill, border, foreground, disabled fill/border; border width 2 for brite and sketchy - `:70-122`.
- Secondary button fill - `:169-177`. Danger #E13B30, danger button #B3261E on white - `:192-196`.
- Button group per-corner radii, sketchy ellipse corners - `:151-168`.

## 3. Fonts

| Theme | Regular | Bold (weight >= 600) | Headings / strong | Source |
|---|---|---|---|---|
| flatly, vapor | Lato-Regular | Lato-Bold | same | `SourceUiAppearance.cs:231-241` |
| sketchy | Neucha | Neucha | CabinSketch-Regular / CabinSketch-Bold | `SourceUiAppearance.cs:237-239` |
| others | system | system | system | |

A named face is drawn at its own weight (400 or 700), not the role weight (`:243-257`).
Fonts are bundled and registered with `UIAppFonts` (`SentenceStudio.Native.iOS/Info.plist:19-27`,
csproj `BundleResource Resources/Fonts/*.ttf`).

Type roles (size x font scale, weight, line height) - `Styling/SourceUiTypography.cs:45-77`:
LargeTitle 28/34 700, Title1 24/28 500, Title2 22 600, Title3 20 600, Body1 17 400,
Body1Strong 17 600, Body1Bold 17 700, Body2 15 400, Body2Strong 15 600, Small 14 400,
ListTitle 16 600, Caption1 13 400, Caption2 12 400, Button 14 400, Input 16 400,
FormLabel 16 400, Brand/StatNumber viewport-based 700, Badge 16/12 700.

## 4. Layout and surfaces

- Spacing: phone gutter 12, page gap 12, section gap 20, form gap 16, item gap 8, card inset 16,
  large card inset 24, minimum touch height 44 - `Styling/SourceUiLayout.cs:7-19`.
- Page: text colour, page background, tint = primary - `Styling/SourceUiStyle.cs:86-90`.
- Grouped Form and List: page colour behind the list, card surface on rows (list row surface =
  page for themed lists) - `SourceUiStyle.cs:105-113`.
- Card: card or elevated surface, radius 16, elevated shadow #000 15/0.15/4 - `:115-127`.
- Bordered card: row surface, border colour, 1 pt - `:129-136`.
- Alert/message: theme alert fill, text, border, Bootstrap radius, padding 16 (8 compact) - `:144-157`.
- Docked bar: page gutter, page background - `:96-103`.
- Input: padding 8/12, page background fill, Bootstrap radius, border - `:529-541`.
- Composer: height 40 - `:551-590`.

## 5. Navigation and tab bar

- Tabs: Study (`graduationcap`), Library (`books.vertical`), Settings (`gearshape`), and Sam
  (`bubble.left.and.bubble.right.fill`) in the trailing search-role slot, hidden when Sam is not
  offered - `App/ApplicationScene.cs:303-318`.
- Style `tabBarOnly`; on iPhone the bar minimizes on scroll down - `:318-322`.
- Some pages hide the tab bar (resource form, skill delete) - `:437,554,732-752`.
- Selected tab tint = theme primary (tint from the root page).

## 6. Mapping to Next (0.2.0-next.20261204.4)

| Released role | Next .4 | Status |
|---|---|---|
| Mode -> colour scheme | `Theme.ColorScheme` | present |
| Tint = primary | `Theme.TintLight/Dark` | present |
| Text colour | `Theme.ForegroundLight/Dark`, `StyledText.ColorLight/Dark` | present |
| Page background behind a Stack/VStack | `Theme.BackgroundLight/Dark` | present (not under Form/List, see R1) |
| Type roles x scale, Lato/Neucha/CabinSketch | `StyledText.Size/Weight/LineHeight/FontName` | present for text only (R2) |
| Locale | `Theme.Locale` | present |
| Form/List page colour and row surface | none | R1 |
| Font family and scale on controls (Toggle, Picker, TextField, Button, Section header, nav title) | none | R2 |
| Card, bordered card, alert, input surface | none | R3 |
| Bootstrap buttons (fill, border, radius, padding, disabled) | `Button.Style/Role/Tint` | partial (R4) |
| Theme swatch circle | none | R5 |
| Swatch grid | none | R6 (LazyVGrid) |
| Sam tab role/hidden, minimize on scroll, tab bar hidden | none | R7 |
| Symbol colour and fixed size | none | R8 |

## 7. Runtime requests (exact)

- **R1 Grouped container colours.** On `Form`, `List` and `Section`: `BackgroundLight/Dark`
  (applies `.scrollContentBackground(.hidden)` + `.background`) and `RowBackgroundLight/Dark`
  (applies `.listRowBackground`). Released: `SourceUiStyle.cs:105-113` (`WithNativeListColors`).
- **R2 Environment font.** On `Theme`: `FontName`, `BoldFontName`, `HeadingFontName`,
  `HeadingBoldFontName` and `FontScale` (0.85-1.5) injected with `.environment(\.font, ...)` so
  every control label, field, section header and navigation title uses the theme face at
  `role size x scale`. Released: `SourceUiAppearance.cs:231-257`, `SourceUiStyle.cs:40-80,529-541`.
- **R3 Surface container.** A `Surface` (or modifier properties on `VStack`/`HStack`):
  padding (top, leading, bottom, trailing), fill light/dark, corner radius, border light/dark and
  width, optional shadow (colour, radius, opacity, y), flexible width and alignment.
  Released: `SourceUiStyle.cs:96-157,529-541`.
- **R4 Bootstrap button styling.** Beyond .5 style/role/tint: fill, border colour and width,
  foreground (each light/dark, with disabled variants), corner radius (per corner for groups),
  padding, minimum height, full width. Released: `SourceUiStyle.cs:430-515`,
  `SourceUiAppearance.cs:70-177`.
- **R5 Circle shape** with fill light/dark and diameter. Released:
  `Features/Settings/AppearanceSettingsView.cs:27-28`.
- **R6 LazyVGrid** with column count and spacing. Released: `AppearanceSettingsView.cs:21`.
- **R7 Tab bar behaviour.** `Tab.Role = "search"`, `Tab.Hidden`, `Tabs.MinimizeBehavior =
  "onScrollDown"`, and a page-level tab bar hidden flag. Released:
  `App/ApplicationScene.cs:303-322,437,554`.
- **R8 Symbol styling.** `Symbol.ColorLight/Dark` and `Symbol.Size`. Released:
  `SourceUiStyle.cs:224,254,581`.
- **R9 Text field and editor colours.** Placeholder colour and multi-line editor min height.
  Released: `Styling/NativeForm.cs` `Editor` (`WithPlaceholderColor`), `SourceUiStyle.cs:529-541`.

Font registration needs no runtime work: the app bundles and registers the faces; `StyledText`
uses `Font.custom` (verified in the runtime source `Views.g.swift` `NXTStyledTextView`).
