using System.Collections.Immutable;
using Microsoft.SwiftUI;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.Styling;

/// <summary>
/// The message presentations. In an activity (Captain, 2026-11-02): an error or
/// warning is an inline banner that stays until the learner's next action; a
/// success or info message is a transient toast over the page. On any screen
/// (Captain, 2026-11-30): a message that stands where content would be, such as a
/// load that failed, is the same block and never plain coloured text. Each shows a
/// kind icon whose accessibility label names the kind, so meaning never relies
/// on color alone, on the theme's alert surface for that kind.
/// </summary>
internal static class SourceUiMessages
{
    internal static string KindLabel(NativeMessageKind kind, Func<string, string> text) => text(kind switch
    {
        NativeMessageKind.Success => "Common_Success",
        NativeMessageKind.Info => "NativeMessage_Information",
        NativeMessageKind.Warning => "NativeMessage_Warning",
        _ => "Common_Error"
    });

    private static string Symbol(NativeMessageKind kind) => kind switch
    {
        NativeMessageKind.Success => "checkmark.circle.fill",
        NativeMessageKind.Info => "info.circle.fill",
        NativeMessageKind.Warning => "exclamationmark.triangle.fill",
        _ => "xmark.octagon.fill"
    };

    private static SwiftView Row(SourceUiStyle style, NativeMessage message, Func<string, string> text) =>
        Row(style, message.Kind, message.Format(text), text, compact: true, message.Kind);

    /// <summary>
    /// The icon and the text, both in the alert's own text colour for
    /// <paramref name="surface"/> (the kind whose alert the row is drawn on).
    /// </summary>
    private static SwiftView Row(SourceUiStyle style, NativeMessageKind kind, string message,
        Func<string, string> text, bool compact, NativeMessageKind surface)
    {
        var color = style.AlertColors(surface).Text;
        var icon = Views.Image(Symbol(kind))
            .WithForegroundColor(color.Light, color.Dark)
            .WithAccessibilityLabel(KindLabel(kind, text));
        var label = style.Text(Views.Text(message),
                compact ? SourceTextRole.Body2 : SourceTextRole.Body1)
            .WithForegroundColor(color.Light, color.Dark)
            .WithFlexibleWidth();
        var row = Views.HStack(icon, label);
        row.Spacing = compact ? 8 : 12;
        return row;
    }

    /// <summary>
    /// A message that stands on a screen where its content would be, or beside it: a load
    /// that failed, an action that did not work, a caution. The kind's icon and the text on
    /// the theme's alert surface for that kind. What the learner can do about it (Retry, Go
    /// back) is the screen's own button, placed after it.
    /// </summary>
    /// <param name="compact">For a message among other content (a form, a card): smaller text and less padding.</param>
    internal static SwiftView InlineMessage(this SourceUiStyle style, NativeMessageKind kind,
        string message, Func<string, string> text, bool compact = false) =>
        style.Alert(Row(style, kind, message, text, compact, kind), kind, compact);

    /// <summary>
    /// The line a screen shows in place of its content when it has nothing to show: an empty
    /// screen says so in plain secondary text (nothing is wrong), a failure is the error block.
    /// </summary>
    internal static SwiftView EmptyOrError(this SourceUiStyle style, bool empty, string message,
        Func<string, string> text, bool compact = false) => empty
        ? style.Text(Views.Text(message), SourceTextRole.Body1, SourceTextTone.Secondary)
        : style.InlineMessage(NativeMessageKind.Error, message, text, compact);

    /// <summary>One banner row, on the alert surface of its kind (an error or a warning).</summary>
    internal static SwiftView MessageBanner(this SourceUiStyle style, NativeMessage message,
        Func<string, string> text, string automationId) =>
        style.Alert(Row(style, message, text), message.Kind, compact: true)
            .WithAccessibilityIdentifier(automationId);

    /// <summary>
    /// The banners among <paramref name="messages"/> (errors and warnings) in a
    /// "native.message.banner" group, each row keeping the activity's own ID, with
    /// an optional dismiss button. Null when there is nothing to show; toasts are
    /// never drawn inline.
    /// </summary>
    internal static SwiftView? MessageBanners(this SourceUiStyle style,
        ImmutableArray<NativeMessage> messages, Func<string, string> text,
        Func<int, string> rowId, Action? dismiss = null, string? dismissId = null,
        string? dismissLabel = null)
    {
        var banners = NativeMessages.Banners(messages);
        if (banners.IsEmpty)
            return null;
        var rows = new SwiftView[banners.Length];
        for (var index = 0; index < banners.Length; index++)
            rows[index] = style.MessageBanner(banners[index], text, rowId(index));
        var stack = Views.VStack(rows).WithFlexibleWidth();
        stack.Spacing = 6;
        if (dismiss is null)
            return stack.WithAccessibilityIdentifier(NativeMessageAccess.Banner);
        var close = Views.Button(Views.Image("xmark"), dismiss)
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithAccessibilityLabel(dismissLabel ?? text("Common_Close"))
            .WithAccessibilityIdentifier(dismissId ?? $"{NativeMessageAccess.Banner}.dismiss");
        var group = Views.HStack(stack, close).WithAccessibilityIdentifier(NativeMessageAccess.Banner);
        group.Spacing = 8;
        return group;
    }

    internal static SwiftView? MessageBanners(this SourceUiStyle style, NativeMessage? message,
        Func<string, string> text, string rowId) =>
        style.MessageBanners(NativeMessages.Banners(message), text, _ => rowId);

    /// <summary>
    /// The transient toast: kind icon, text and a close button on an elevated
    /// alert surface, announced to VoiceOver when it appears (source
    /// ToastContainer: icon, text, close).
    /// </summary>
    internal static SwiftView MessageToast(this SourceUiStyle style, NativeMessage message,
        Func<string, string> text, Action dismiss, Action? open = null)
    {
        var body = message.Format(text);
        var close = Views.Button(Views.Image("xmark"), dismiss)
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithAccessibilityLabel(text("Common_Close"))
            .WithAccessibilityIdentifier(NativeMessageAccess.ToastDismiss);
        // With somewhere to go (a notice's toast opens the notifications), the icon and text
        // are one plain button beside the close button, never a button inside a button.
        // A toast is a success or a piece of information; any other kind is drawn as information.
        var surfaceKind = message.Kind == NativeMessageKind.Success
            ? NativeMessageKind.Success : NativeMessageKind.Info;
        var line = Row(style, message.Kind, body, text, compact: true, surfaceKind);
        var content = open is null
            ? line
            : Views.Button(line, open)
                .WithButtonStyle(SwiftButtonStyle.Plain)
                .WithAccessibilityIdentifier(NativeMessageAccess.ToastOpen);
        var row = Views.HStack(content, close);
        row.Spacing = 8;
        var surface = style.Alert(row, surfaceKind, compact: true);
        return surface.WithShadow("#000000", "#000000", 12, 0.18, 4)
            .WithAccessibilityAnnouncement($"{KindLabel(message.Kind, text)}: {body}")
            .WithAccessibilityIdentifier(NativeMessageAccess.Toast);
    }
}
