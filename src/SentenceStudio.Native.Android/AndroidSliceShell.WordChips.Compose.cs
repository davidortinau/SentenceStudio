using AndroidX.Compose;
using ComposeButton = AndroidX.Compose.Button;

namespace SentenceStudio.Native.Android;

/// <summary>Words to tap (iOS WordChips): the ones to use, the tiles of a sentence, and the answers waiting to be checked.</summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>A word to tap. A used one is dimmed with a dashed line; one that can be removed has a cross.</summary>
    private sealed record WordChip(string Id, string Text, string Spoken, Action Action, bool Used = false, bool Removes = false);

    /// <summary>The words, on as many lines as they need.</summary>
    /// <param name="after">Stands behind the last word, where a line of its own would take room from the answer.</param>
    private ComposableNode WordChips(string id, IEnumerable<WordChip> chips, double sp, bool enabled, AndroidVisualPalette palette, ComposableNode? after = null)
    {
        var flow = new FlowRow { Modifier.FillMaxWidth().TestTag(id) };
        var size = Math.Min(ActivityDp(sp), sp * 1.6);
        foreach (var chip in chips)
            flow.Add(new Box { Modifier.Padding(end: 8, bottom: 8), Chip(chip, size, enabled, palette) });
        if (after is not null)
            flow.Add(after);
        return flow;
    }

    private ComposableNode Chip(WordChip chip, double size, bool enabled, AndroidVisualPalette palette) => new Composed(composer =>
    {
        var fill = chip.Used ? Color.Transparent : palette.Elevated;
        var ink = chip.Used ? palette.SecondaryText : palette.Text;
        var button = new ComposeButton(chip.Action, enabled: enabled)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                .DrawBehind(SquareBox(fill, palette.Border, 1, dashed: chip.Used, corner: 8))
                .TestTag(chip.Id)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(chip.Spoken);
                    if (!chip.Removes)
                        semantics.Selected(chip.Used);
                }),
            Shape = Shape.RoundedCorners(8),
            Colors = composer.ButtonColors(containerColor: Color.Transparent, contentColor: ink,
                disabledContainerColor: Color.Transparent, disabledContentColor: ink),
            ContentPadding = new PaddingValues(12, 4),
        };
        var row = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            ActivityFixed(chip.Id + ".text", chip.Text, size, ink, FontWeight.SemiBold),
        };
        if (chip.Removes)
            row.Add(new Icon(Icons.Default.Close, null) { Modifier = Modifier.Size(18), Tint = palette.SecondaryText });
        button.Add(row);
        return button;
    });
}
