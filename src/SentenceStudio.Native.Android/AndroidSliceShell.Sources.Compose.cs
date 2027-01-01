using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Android;

// Where a word came from (WordSources), in the Library's lists and forms.
internal sealed partial class AndroidSliceShell
{
    private const int SourceMarkSize = 14;
    private const int SourceTextSize = 17;

    /// <summary>
    /// A word in the colour of its source: an open ring when it is met, a filled dot when it is Known. A
    /// resource has the dot. The row around it says both in its name.
    /// </summary>
    private static ComposableNode SourceMark(string? source, bool known, AndroidVisualPalette palette)
    {
        var color = Color.FromHex(palette.Sources.Of(source));
        var modifier = Modifier.Size(SourceMarkSize);
        return new Box
        {
            known ? modifier.Background(color, Shape.Circle()) : modifier.Border(3, color, Shape.Circle()),
        };
    }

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
