using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Features.Activities;

/// <summary>
/// The host's fallback when an activity's OpenAsync throws outside the screen (the screen
/// never leaves its loading state): the unexpected-error text and Go Back, for every activity.
/// </summary>
internal static class ActivityOpenFailureView
{
    internal static SwiftView Render(SourceUiStyle style, Func<string, string> text, Action goBack)
    {
        var gutter = SourceUiLayout.PageGutter(style.ViewportWidth);
        var content = Microsoft.SwiftUI.SwiftUI.VStack(
                style.Text(Microsoft.SwiftUI.SwiftUI.Text(text(NativeText.UnexpectedError)),
                        SourceTextRole.Body1, SourceTextTone.Danger)
                    .WithAccessibilityIdentifier("native.activity.open-failed.message"),
                style.SecondaryButton(text("Common_GoBack"), goBack)
                    .WithAccessibilityIdentifier("native.activity.open-failed.go-back"))
            .WithPadding(16, gutter, 16, gutter)
            .WithFlexibleWidth();
        content.Spacing = SourceUiLayout.PageGap;
        return style.Page(Microsoft.SwiftUI.SwiftUI.Scroll(content)
            .WithAccessibilityIdentifier("native.activity.open-failed"));
    }
}

internal static class ActivityScreens
{
    /// <summary>One line per implemented activity route (NativeActivityCatalog).</summary>
    internal static IActivityScreen? Create(string route, ActivityScreenHost host) => route switch
    {
        NativeActivityCatalog.VocabularyMatching => new VocabularyMatchingScreen(host),
        NativeActivityCatalog.Cloze => new ClozeScreen(host),
        NativeActivityCatalog.Translation => new TranslationScreen(host),
        NativeActivityCatalog.NumberDrill => new NumberDrillScreen(host),
        NativeActivityCatalog.Writing => new WritingScreen(host),
        NativeActivityCatalog.Reading => new ReadingScreen(host),
        NativeActivityCatalog.Shadowing => new ShadowingScreen(host),
        NativeActivityCatalog.HowDoYouSay => new HowDoYouSayScreen(host),
        NativeActivityCatalog.WordAssociation => new WordAssociationScreen(host),
        NativeActivityCatalog.Conversation => new ConversationScreen(host),
        NativeActivityCatalog.Diary => new DiaryScreen(host),
        NativeActivityCatalog.VideoWatching => new VideoWatchingScreen(host),
        NativeActivityCatalog.FlashcardPreview => new FlashcardScreen(host),
        NativeActivityCatalog.Scene => new SceneScreen(host),
        NativeActivityCatalog.MinimalPairs => new MinimalPairsScreen(host),
        _ => null
    };
}
