using System.Runtime.CompilerServices;
using System.Xml.Linq;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeSwiftUIDashboardContractTests
{

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void NativeDashboardCardsAndNumberSectionsHaveLocalizedCopy(string resource)
    {
        var strings = XDocument.Load(Path.GetFullPath(Path.Combine(HeadPath,
            "../SentenceStudio.Shared/Resources/Strings", resource)));
        var keys = strings.Descendants("data").Select(data =>
            data.Attribute("name")?.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var key in new[]
        {
            "NativeDashboard_QuickStartDescription",
            "NativeDashboard_NumbersMastery",
            "NativeDashboard_NumbersEmptyTitle",
            "NativeDashboard_NumbersEmptyDescription",
            "NativeDashboard_NumbersDue",
            "NativeDashboard_NumbersCorrect",
            "NativeResources_SetTargetLanguage",
            "NativeDashboard_VocabUnavailable",
            "Dashboard_PreviewPlanVocabulary"
        })
            Assert.Contains(key, keys);
    }

    [Fact]
    public void ChooseOwnActivityCataloguePreservesOriginalOrder()
    {
        Assert.Equal(
        [
            "conversation", "scene", "translation", "cloze", "writing", "diary",
            "reading", "vocab-quiz", "vocab-matching", "shadowing",
            "how-do-you-say", "minimal-pairs", "word-association", "numberdrill"
        ], NativeDashboardPresenter.ChooseOwnActivities.Select(activity =>
            activity.Route).ToArray());
    }

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string Source(string name) => File.ReadAllText(Path.Combine(
        HeadPath, name));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
