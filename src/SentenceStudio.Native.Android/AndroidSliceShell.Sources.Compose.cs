using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Android;

// Where a word came from (WordSources), in the Library's lists and forms.
internal sealed partial class AndroidSliceShell
{
    private const int WordMarkSize = 14;
    private const int SourceTextSize = 17;

    /// <summary>A word: an open ring when it is met, a filled dot when it is Known. It grows with the text beside it.</summary>
    private ComposableNode WordMark(Color color, bool known, string? tag = null, int side = WordMarkSize)
    {
        var size = side * Math.Max(1, WindowFontScale);
        var modifier = Modifier.Size(new Dp(size));
        if (tag is not null)
            modifier = modifier.TestTag(tag);
        return new Box
        {
            known ? modifier.Background(color, Shape.Circle()) : modifier.Border(new Dp(size * 0.21f), color, Shape.Circle()),
        };
    }

    /// <summary>
    /// A word in the colour of its source. A resource has the dot. The row around it says both in its name.
    /// </summary>
    private ComposableNode SourceMark(string? source, bool known, AndroidVisualPalette palette, int side = WordMarkSize) =>
        WordMark(Color.FromHex(palette.Sources.Of(source)), known, side: side);

    private static ComposableNode SourceName(string name, AndroidVisualPalette palette, string tag)
    {
        var text = Body(name, palette, secondary: true, modifier: Modifier.TestTag(tag));
        text.FontSize = new Sp(SourceTextSize);
        return text;
    }

    /// <summary>The word page's line: where the word came from, with its mark.</summary>
    private ComposableNode VocabularySourceRow(NativeVocabularyEntry word, AndroidVisualPalette palette)
    {
        var label = Localize("WordSource_Label");
        var source = Localize(WordSources.TextKey(word.Source));
        return new Column(Arrangement.SpacedBy(2))
        {
            Modifier.FillMaxWidth().TestTag("native.vocabulary.edit.source")
                .Semantics(semantics => semantics.ContentDescription($"{label}: {source}, {Localize(VocabularyStatusKey(word))}")),
            SourceName(label, palette, "native.vocabulary.edit.source.label"),
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                SourceMark(word.Source, word.IsKnown, palette),
                SourceName(source, palette, "native.vocabulary.edit.source.name"),
            },
        };
    }

    /// <summary>"Where is this from?": six kinds, or not set, which names what the type says.</summary>
    private ComposableNode ResourceSourceSelect(AndroidResourcesCoordinator resources,
        AndroidResourceFormState state, bool disabled, AndroidVisualPalette palette)
    {
        var notSet = WordSources.NotSetText(state.MediaType, Localize);
        string Name(string source) => source.Length == 0 ? notSet : Localize(WordSources.TextKey(source));
        return ResourceSelect(resources, ResourceMenu.FormSource, NativeResourceField.SourceKind,
            Localize("WordSource_Question"), WordSources.Known(state.SourceKind) ?? string.Empty,
            [string.Empty, .. WordSources.All], "native.resources.form.source", disabled, readOnlyDisplay: false,
            palette, Name);
    }
}
