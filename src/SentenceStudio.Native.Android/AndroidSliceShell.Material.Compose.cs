using System.Globalization;
using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Text.Input;
using SentenceStudio.Native;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Android;

/// <summary>The empty page of an activity (iOS MaterialPage): what it needs is brought in right there, and it goes on with it.</summary>
internal sealed partial class AndroidSliceShell
{
    private const string MaterialKey = "native.material";
    private const int MaterialGap = 14, MaterialEdge = 8;
    private static readonly ActivityScreenIds MaterialScreen = new(MaterialKey, MaterialKey + ".content", MaterialKey + ".action");

    private ComposableNode RenderMaterial(EmptyPage page, ComposableNode header, AndroidVisualPalette palette) =>
        RenderActivityScreen(MaterialScreen, header, _ => new(room => new([MaterialBody(page, room, palette)], [], []), null, []), types: true,
            MaterialKey, palette, page.Scroll);

    /// <summary>In the place of the rows of what to read or watch, when there is none.</summary>
    private ComposableNode MaterialSheet(EmptyPage page, AndroidVisualPalette palette) => new Composed(composer =>
    {
        const string key = StudyPrefix + ".resource";
        var close = new IconButton(DismissResourcePicker)
        {
            Modifier = Modifier.TestTag(key + ".cancel").Semantics(semantics => semantics.ContentDescription(Localize("Common_Cancel"))),
        };
        close.Add(new Icon(Icons.Default.Close, null) { Modifier = Modifier.Size(24), Tint = palette.Text });
        var sheet = new ModalBottomSheet(DismissResourcePicker, composer.Remember(() => new SheetStateHolder(skipPartiallyExpanded: true)))
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(key + ".screen")),
        };
        // On a phone on its side the keyboard leaves little: its handle would take the button's place.
        if (NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale))
            sheet.DragHandle = new Spacer(Modifier.Height(8));
        var header = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().Padding(start: AndroidVisualTheme.PagePadding, top: 0, end: 4, bottom: 0),
            new Box { Modifier.Weight(1f), Heading(Localize(ActivityTitleKey(page.Route)), palette, 20, Modifier.Semantics(semantics => semantics.Heading())) },
            close,
        };
        sheet.Add(new BoxWithConstraints(room => new Column
        {
            Modifier.FillMaxSize(),
            // As an activity's bar: over the keyboard of a phone on its side it gives its room to the field.
            new Box { Modifier.FillMaxWidth(), NativeAdaptiveLayout.ActivityHidesBar(room.MaxHeight.Value, types: true) ? new Box() : header },
            ActivityPane(MaterialKey + ".content", pane => new([MaterialBody(page, pane, palette)], [], []), [], Modifier.FillMaxWidth().Weight(1f), page.Scroll,
                (int)NativeAdaptiveLayout.ActivityColumnWidth, vertical: MaterialEdge),
        })
        {
            Modifier = Modifier.FillMaxWidth().FillMaxHeight(0.94f).ImePadding(),
        });
        return sheet;
    });

    /// <summary>
    /// What it needs, and the ways to bring it in. A field and its button are one part: the one in use is moved over the keyboard.
    /// </summary>
    private ComposableNode MaterialBody(EmptyPage page, ActivityRoom room, AndroidVisualPalette palette) => new Composed(composer =>
    {
        var parts = page.Adding is { } adding ? MaterialParts(page, adding, room, palette) : [];
        var body = new Column(Arrangement.SpacedBy(MaterialGap)) { Modifier.FillMaxWidth() };
        for (var part = 0; part < parts.Count; part++)
        {
            var column = new Column(Arrangement.SpacedBy(MaterialGap)) { StudyMeasured(Modifier.FillMaxWidth(), $"{MaterialKey}.{part}") };
            foreach (var item in parts[part])
                column.Add(item);
            body.Add(column);
        }
        composer.Effect(AndroidEffectKey.Of(MaterialKey + ".field", page, page.Field.Value, Math.Round(room.Height)), async cancellationToken =>
        {
            if (page.Field.Value is not (>= 0 and var field))
                return;
            // Each step of the keyboard's way up is another height; what was measured last is drawn by then.
            await Task.Delay(80, cancellationToken);
            var top = MaterialEdge + Enumerable.Range(0, field).Sum(part => StudyHeightOf($"{MaterialKey}.{part}") + MaterialGap);
            if (AndroidMaterialRules.ScrollTo(top, StudyHeightOf($"{MaterialKey}.{field}") + MaterialEdge, page.Scroll.Value / WindowDensity, room.Height) is { } place)
                await page.Scroll.AnimateScrollToAsync((int)Math.Round(place * WindowDensity), cancellationToken);
        });
        // Why nothing was added stands at the top.
        composer.Effect(AndroidEffectKey.Of(MaterialKey + ".failed", page, page.Failures), cancellationToken =>
            page.Failures > 0 ? page.Scroll.AnimateScrollToAsync(0, cancellationToken) : Task.CompletedTask);
        return body;
    });

    private List<List<ComposableNode>> MaterialParts(EmptyPage page, MaterialAdding adding, ActivityRoom room, AndroidVisualPalette palette)
    {
        var (name, about) = adding.Material switch
        {
            ActivityMaterial.Text => ("Material_TextTitle", "Material_TextBody"),
            ActivityMaterial.Video => ("Material_VideoTitle", "Material_VideoBody"),
            _ => ("Material_WordsTitle", "Material_WordsBody"),
        };
        List<ComposableNode> head =
        [
            StartLarge(Localize(name), 32, room.Width, palette.Text, palette, MaterialKey + ".title"),
            StartWords(Localize(about), AndroidVisualTheme.ReadableText, palette.SecondaryText, null, FontWeight.Normal, MaterialKey + ".body"),
        ];
        if (page.ErrorKey is { } error)
            head.Add(MessageBlock(Localize(error), NativeMessageKind.Error, palette, MaterialKey + ".error", compact: true));
        var isIdle = !IsAddingMaterial;
        switch (adding.Material)
        {
            case ActivityMaterial.Text:
                return
                [
                    head,
                    [Written("Material_TextField", 7, 1), Leads(".add", "Material_TextAdd", page.Written, (made, token) => made.AddTextAsync(token))],
                    [Or("Material_OrCaptions")],
                    [Link(3), Second(".captions", "Material_CaptionsAdd", page.Link, (made, token) => made.AddVideoAsync(token))],
                ];
            case ActivityMaterial.Video:
                return [head, [Link(1), Leads(".watch", "Material_VideoAdd", page.Link, (made, token) => made.AddVideoAsync(token))]];
        }
        if (adding.Levels is { } levels)
        {
            for (var level = 1; level <= levels.Levels; level++)
            {
                var own = level;
                head.Add(LevelChoice(MaterialKey, own, levels.Count(own), levels.Level == own, levels.IsAdded(own) ? null : () => PickMaterialLevel(page, own), isSmall: true, palette));
            }
            head.Add(LeadsWith(".levels", string.Format(CultureInfo.CurrentCulture, Localize("Levels_Add"), Number(levels.Count(levels.Level))), null,
                (made, token) => made.AddLevelsAsync(token)));
            head.Add(StartWords(Localize(LevelWords.SourceTextKey), AndroidVisualTheme.ReadableText, palette.SecondaryText, null, FontWeight.Normal, MaterialKey + ".source"));
        }
        else if (adding.OffersStarter)
            head.Add(Leads(".starter", "Material_Starter", null, (made, token) => made.AddStarterAsync(token)));
        else
            return [head, [Written("Material_WordsField", 6, 1), Leads(".words", "Material_WordsAdd", page.Written, (made, token) => made.AddWordsAsync(token))]];
        return
        [
            head,
            [Or("Material_OwnWords")],
            [Written("Material_WordsField", 4, 2), Second(".words", "Material_WordsAdd", page.Written, (made, token) => made.AddWordsAsync(token))],
        ];

        ComposableNode Written(string label, int lines, int part)
        {
            var shown = AndroidMaterialRules.Lines(lines, room.Height, WindowFontScale);
            return new OutlinedTextField(page.Written, enabled: isIdle, singleLine: false, minLines: shown, maxLines: shown)
            {
                Modifier = Field(".written", label, part),
                Label = new Text(Localize(label)),
            };
        }

        ComposableNode Link(int part)
        {
            var options = KeyboardOptionsCompanion.Default;
            return new OutlinedTextField(page.Link, enabled: isIdle, singleLine: true)
            {
                Modifier = Field(".link", "Material_Link", part),
                Label = new Text(Localize("Material_Link")),
                Placeholder = new Text("https://www.youtube.com/watch?v=..."),
                KeyboardOptions = options.Copy(options.Capitalization, Java.Lang.Boolean.False, AndroidX.Compose.KeyboardType.Uri, AndroidX.Compose.ImeAction.Done,
                    options.PlatformImeOptions, options.ShowKeyboardOnFocus, options.HintLocales),
                KeyboardActions = KeyboardActionsHelper.Create(onDone: () =>
                {
                    if (HasText(page.Link))
                        AddMaterial((made, token) => made.AddVideoAsync(token));
                }),
            };
        }

        Modifier Field(string id, string label, int part) => Modifier.FillMaxWidth().TestTag(MaterialKey + id)
            .OnFocusChanged(focus =>
            {
                if (focus.IsFocused)
                    page.Field.Value = part;
                else if (page.Field.Value == part)
                    page.Field.Value = -1;
            })
            .Semantics(semantics => semantics.ContentDescription(Localize(label)));

        ComposableNode Or(string key)
        {
            var or = StartWords(Localize(key), 18, palette.Text, null, FontWeight.Bold, MaterialKey + ".or", heading: true);
            return new Box { Modifier.FillMaxWidth().Padding(top: MaterialGap), or };
        }

        ComposableNode Leads(string id, string key, MutableState<TextFieldValue>? typed, Func<MaterialAdding, CancellationToken, Task<IReadOnlyList<string>?>> add) =>
            LeadsWith(id, Localize(key), typed, add);

        // The button that leads on gives its place to the spinner while something is added. Only the button follows what is typed.
        ComposableNode LeadsWith(string id, string label, MutableState<TextFieldValue>? typed, Func<MaterialAdding, CancellationToken, Task<IReadOnlyList<string>?>> add) => isIdle
            ? new Composed(_ => StartLeading(label, MaterialKey + id, () => AddMaterial(add), typed is null || HasText(typed), palette))
            : new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().HeightIn(min: 56).TestTag(MaterialKey + ".adding"),
                new CircularProgressIndicator { Modifier = Modifier.Size(24).ClearAndSetSemantics(string.Empty) },
                StartWords(Localize("Material_Adding"), AndroidVisualTheme.ReadableText, palette.Text, null, FontWeight.SemiBold, MaterialKey + ".adding.text"),
            };

        ComposableNode Second(string id, string key, MutableState<TextFieldValue> typed, Func<MaterialAdding, CancellationToken, Task<IReadOnlyList<string>?>> add) =>
            new Composed(_ => Action(Localize(key), MaterialKey + id, () => AddMaterial(add), isIdle && HasText(typed), primary: false));

        static bool HasText(MutableState<TextFieldValue> typed) => !string.IsNullOrWhiteSpace(typed.Value.Text);
    }
}
