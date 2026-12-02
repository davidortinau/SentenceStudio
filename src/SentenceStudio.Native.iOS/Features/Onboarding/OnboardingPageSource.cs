using System.Collections.Immutable;

using Microsoft.SwiftUI;

using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Features.Onboarding;

/// <summary>What the scene does with the mounted onboarding page on an update.</summary>
internal enum OnboardingPageUpdate
{
    /// <summary>A new page is mounted.</summary>
    Replace,

    /// <summary>The next page would draw the same: the mounted one stays as it is.</summary>
    Keep,

    /// <summary>Only the suggested names differ: their rows change, the rest stays.</summary>
    Suggestions,

    /// <summary>
    /// Only the name differs from what the mounted field shows (a suggested name was chosen):
    /// the mounted field takes it, the rest stays.
    /// </summary>
    Name,
}

/// <summary>
/// What an onboarding page is drawn from. The scene keeps it for the mounted page (issue 446,
/// as <c>QuizPageSource</c> does for the quiz, issue 431): a new page is a new name field, so
/// mounting one while the learner is typing a name takes the field away and gives its focus to
/// the new one, and the keyboard closes and opens again. The suggested names arrive while the
/// learner types; that update changes their rows in the mounted page, and one that would draw
/// the same page changes nothing.
/// </summary>
internal sealed record OnboardingPageSource(
    SourceUiStyle Style,
    double ViewportWidth,
    SwiftDynamicTypeSize DynamicType,
    string Culture,
    int Step,
    NativeOnboardingDraft Draft,
    string? ErrorKey,
    bool PendingSync,
    bool Busy,
    int ContentStepsDone,
    bool CreatingStarter,
    bool NamesLoading,
    ImmutableArray<string> Names)
{
    /// <summary>
    /// <see cref="OnboardingPageUpdate.Replace"/> unless the learner is in the mounted page's
    /// name field and <paramref name="next"/> would draw that same page around it. The typed
    /// name is read from the mounted field and not from what the page was built with (typing
    /// on the name step does not draw the page again). A name that is not the field's text was
    /// chosen from the suggestions: the mounted field takes it. Anything else that differs
    /// (another step, a notice, a busy action, a theme or a size) is a new page.
    /// </summary>
    internal static OnboardingPageUpdate UpdateFor(
        OnboardingPageSource? mounted, OnboardingPageSource next, SwiftView? focusedInput)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (mounted is null
            || focusedInput is not
            {
                Kind: "textField", IsEnabled: true, FocusRequested: true,
                AccessibilityIdentifier: OnboardingView.NameFieldId,
            }
            || next.Step != OnboardingView.NameStep
            || !ReferenceEquals(mounted.Style, next.Style)
            || mounted with
            {
                Draft = mounted.Draft with { Name = next.Draft.Name },
                NamesLoading = next.NamesLoading,
                Names = next.Names,
            } != next)
            return OnboardingPageUpdate.Replace;
        var sameSuggestions = mounted.NamesLoading == next.NamesLoading
            && SameNames(mounted.Names, next.Names);
        // The names and the name at once has no caller; a new page is always right.
        if (!string.Equals(focusedInput.Text, next.Draft.Name, StringComparison.Ordinal))
            return sameSuggestions ? OnboardingPageUpdate.Name : OnboardingPageUpdate.Replace;
        return sameSuggestions ? OnboardingPageUpdate.Keep : OnboardingPageUpdate.Suggestions;
    }

    private static bool SameNames(ImmutableArray<string> one, ImmutableArray<string> other) =>
        one.IsDefaultOrEmpty
            ? other.IsDefaultOrEmpty
            : !other.IsDefaultOrEmpty && one.SequenceEqual(other, StringComparer.Ordinal);
}
