using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Text.Input;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The line every answer is typed on (iOS TypingLine). It binds a Compose TextFieldValue state, so typing
/// (including Korean composition) never goes through a presenter publish.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const double SyllablesOnALine = 6.5;

    /// <summary>
    /// Where the answer is typed: one line of large text on a rule, never squares. The room decides the
    /// size, never how long the right answer is; a sentence goes on to the next line. Only this scope and
    /// what follows the draft read the text, so a letter redraws nothing else. It takes the keyboard when
    /// it appears, and again when the right answer has to be typed.
    /// </summary>
    /// <param name="field">Which answer the field holds. Another one is another field, with its own <paramref name="draft"/>.</param>
    /// <param name="again">The right answer is typed again: another field, with its own keyboard connection.</param>
    /// <param name="changed">Runs after the text changed.</param>
    /// <param name="keyboard">The field takes the keyboard by itself; without it, as beside word tiles, only when it is tapped.</param>
    private ComposableNode TypingLine(string id, string label, string? field, MutableState<TextFieldValue> draft, bool wraps, bool again,
        bool enabled, double dp, Action changed, Action submit, AndroidVisualPalette palette, bool keyboard = true)
    {
        var input = new Composed(composer =>
        {
            var focus = composer.Remember(() => new FocusRequester());
            var typed = draft.Value.Text ?? string.Empty;
            composer.Effect(AndroidEffectKey.Of(id + ".draft", field, typed), _ =>
            {
                changed();
                return Task.CompletedTask;
            });
            // Grading turns the field off; a sentence sent back afterwards is typed on.
            composer.Effect(AndroidEffectKey.Of(id + ".focus", field, enabled), _ =>
            {
                if (enabled && keyboard)
                    RequestFocusQuietly(focus);
                return Task.CompletedTask;
            });
            var options = KeyboardOptionsCompanion.Default;
            return new BasicTextField(draft.Value, value => TypeOnLine(draft, value, submit), enabled: enabled, singleLine: !wraps)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: (float)(dp * 1.3)).FocusRequester(focus).TestTag(id)
                    .Semantics(semantics => semantics.ContentDescription(label)),
                TextStyle = new TextStyle
                {
                    Color = palette.Text, FontSize = ActivitySp(dp), LineHeight = ActivitySp(dp * 1.3), LetterSpacing = new Sp(0), FontWeight = FontWeight.SemiBold,
                },
                CursorBrush = Brush.SolidColor(palette.PrimaryText),
                KeyboardOptions = options.Copy(
                    options.Capitalization, Java.Lang.Boolean.False,
                    AndroidX.Compose.KeyboardType.Text,
                    AndroidX.Compose.ImeAction.Done,
                    options.PlatformImeOptions, options.ShowKeyboardOnFocus,
                    options.HintLocales),
                KeyboardActions = KeyboardActionsHelper.Create(onDone: submit),
            };
        });
        var line = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().TestTag(id + ".line"),
            input,
            new Box { Modifier.FillMaxWidth().Height(2).Background(palette.PrimaryText).TestTag(id + ".rule") },
        };
        // Another container makes it another field, with its own keyboard connection: for the retyped answer,
        // and beside word tiles, where a field that had the keyboard would keep it.
        return again || !keyboard ? new Column { Modifier.FillMaxWidth(), line } : new Box { Modifier.FillMaxWidth(), line };
    }

    /// <summary>
    /// The line with what is asked over it. The caption goes when the keyboard leaves little room; its place
    /// stays, so the field is still the same one and keeps the keyboard that came for it.
    /// </summary>
    private ComposableNode LabelledLine(string id, string label, ComposableNode line, bool bare, AndroidVisualPalette palette) => new Column
    {
        Modifier.FillMaxWidth(),
        new Box { bare ? new Box() : new Box { Modifier.Padding(bottom: 8), ActivitySmall(id + ".label", label, palette) } },
        line,
    };

    /// <summary>
    /// What the keyboard did to <paramref name="draft"/>. A sentence wraps, and in a field that wraps
    /// a hardware Return types a line break: it sends the answer, as elsewhere.
    /// </summary>
    private static void TypeOnLine(MutableState<TextFieldValue> draft, TextFieldValue value, Action submit)
    {
        var text = value.Text ?? string.Empty;
        if (!text.Contains('\n'))
        {
            draft.Value = value;
            return;
        }
        var before = draft.Value.Text ?? string.Empty;
        if (text.Length == before.Length + 1 && text.Replace("\n", string.Empty, StringComparison.Ordinal) == before)
            submit();
        else
            draft.Value = TypedOnLine(text.ReplaceLineEndings(" ").TrimEnd());
    }

    /// <summary>Text that is typed on: the cursor stands after it.</summary>
    private static TextFieldValue TypedOnLine(string text) => ComposeExtensions.NewTextFieldValue(text, text.Length);

    /// <summary>
    /// What is typed on a line, and what its presenter was last given of it. Only a text the presenter
    /// changed by itself, as a tapped word does, replaces the field. One that is merely behind does not:
    /// that would take away the syllable that is being composed.
    /// </summary>
    private sealed class LineDraft
    {
        private string _given = string.Empty;

        internal MutableState<TextFieldValue> Field { get; } = new(TypedOnLine(string.Empty));

        internal string Text => Field.Value.Text ?? string.Empty;

        /// <summary>The text, for the presenter.</summary>
        internal string Give() => _given = Text;

        internal void Follow(string presented)
        {
            if (string.Equals(presented, _given, StringComparison.Ordinal))
                return;
            _given = presented;
            if (!string.Equals(presented, Text, StringComparison.Ordinal))
                Field.Value = TypedOnLine(presented);
        }

        internal void Clear()
        {
            _given = string.Empty;
            Field.Value = TypedOnLine(string.Empty);
        }
    }
}
