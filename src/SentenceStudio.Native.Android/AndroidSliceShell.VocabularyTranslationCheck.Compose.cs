using AndroidX.Compose;
using SentenceStudio.Native.Features.Vocabulary;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The word editor's Check Translation (issue 507, as iOS in issue 495): the button, its
/// progress, the result in words, the AI's reason and Use Suggested Translation. Every rule and
/// every sentence is the shared VocabularyBrowser's; this only draws it.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>The rows under the Native Language Term field in the Vocabulary Terms card.</summary>
    private IEnumerable<ComposableNode> VocabularyTranslationCheckRows(VocabularyBrowser vocabulary,
        VocabularyBrowserEdit state, AndroidVisualPalette palette)
    {
        var result = state.TranslationCheck ?? VocabularyTranslationCheckState.Empty;
        var label = Localize(result.Checking
            ? "VocabWordEdit_CheckingTranslation" : "VocabWordEdit_CheckTranslation");
        var check = new OutlinedButton(() => RunMoreOnUi(vocabulary.CheckTranslationAsync),
            enabled: state.CanCheckTranslation)
        {
            Modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag("native.vocabulary.edit.translation.check")
                // One accessible name: the spinner and the text would otherwise both be read.
                .Semantics(semantics => semantics.ContentDescription(label)),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
        };
        var content = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically);
        if (result.Checking)
            content.Add(new CircularProgressIndicator { Modifier = Modifier.Size(16) });
        content.Add(new Text(label));
        check.Add(content);
        yield return check;
        if (result.Message(Localize) is not { } message)
            yield break;
        yield return StatusAlert(message, palette, error: result.IsError,
            automationId: "native.vocabulary.edit.translation.result");
        if (result.Explanation is { } explanation)
            yield return Caption(explanation, palette, "native.vocabulary.edit.translation.explanation");
        if (result.Outcome == VocabularyTranslationCheckOutcome.Suggestion)
            yield return Action(Localize("VocabWordEdit_UseSuggestedTranslation"),
                "native.vocabulary.edit.translation.use", vocabulary.UseSuggestedTranslation,
                state.CanUseSuggestedTranslation, primary: false);
    }
}
