using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// Where an answer is typed: one line of large text on a rule, never squares. The room decides the size,
/// never how long the right answer is, and it stays: iOS does not resize a field that is being typed in.
/// </summary>
/// <param name="text">What is in the field now.</param>
/// <param name="changed">Takes the new text; true when the screen has to be drawn again for it.</param>
internal sealed class TypingLine(ActivityHost host, string id, Func<string> text, Func<string, bool> changed, Action submit)
{
    private const double SyllablesOnALine = 6.5;
    private const long RepeatedReturnMs = 600;
    private long _sentAt = -RepeatedReturnMs;
    private bool _focused;
    private string? _focusedFor;

    /// <summary>The field takes the keyboard once when it appears, and again when <paramref name="field"/> changes. Null: there is no field.</summary>
    internal void FocusFor(string? field)
    {
        if (field == _focusedFor)
            return;
        _focusedFor = field;
        _focused = field is not null;
    }

    /// <param name="wraps">A sentence goes on to the next line; a word shrinks to stay on its own.</param>
    internal Element Draw(string label, string speech, bool wraps, bool enabled, double size, double width, AppStyle style)
    {
        var points = Math.Min(size * Math.Min(style.TextScale, NativeAdaptiveLayout.ActivitySideBySideMaxTextScale), wraps ? double.PositiveInfinity : width / SyllablesOnALine);
        return new VStack(id + ".line")
        {
            Spacing = 4,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                new TextField(id)
                {
                    AccessibilityText = label,
                    Multiline = wraps,
                    IsEnabled = enabled,
                    Value = text(),
                    SpeechLanguage = speech,
                    Focused = _focused,
                    FocusChanged = focused =>
                    {
                        if (_focused == focused)
                            return;
                        _focused = focused;
                        host.Publish();
                    },
                    // The keyboard stays up from a missed answer into typing the right one.
                    SubmitBehavior = "keep",
                    Submitted = _ => submit(),
                    Changed = Typed,
                }.Font(style.SizedFont(points, 600)).AutocorrectionDisabled().Frame(minHeight: points * 1.3),
                new VStack(id + ".rule") { Children = [] }
                    .Frame(maxWidth: double.PositiveInfinity, minHeight: 2, maxHeight: 2).Background(AppColors.PrimaryText.ToColor()),
            ],
        };
    }

    private void Typed(string typed)
    {
        var before = text();
        // A sentence wraps, and in a field that wraps Return types a line break: it sends the answer, as elsewhere.
        var sends = typed.EndsWith('\n') && typed[..^1] == before;
        if (typed.Contains('\n'))
            typed = typed.ReplaceLineEndings(" ").TrimEnd();
        // The field reports the line break again while it is taken out, and then its text without it:
        // neither is an edit, and one press sends once.
        if (typed == before && (!sends || Environment.TickCount64 - _sentAt < RepeatedReturnMs))
            return;
        if (sends)
            _sentAt = Environment.TickCount64;
        var redraws = changed(typed);
        // Check turns on with the first letter; the other letters need no redraw.
        if (sends || redraws || string.IsNullOrWhiteSpace(before) != string.IsNullOrWhiteSpace(typed))
            host.Publish();
        if (sends)
            submit();
    }
}
