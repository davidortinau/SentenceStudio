using SentenceStudio.Services.DailyReview;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Resources;

/// <summary>
/// A key whose name has a prefix (<c>Vocabulary_</c>, <c>Coach_</c>) is in <c>AppResources</c>
/// only while some source names it or a listed lookup builds it.
/// </summary>
/// <remarks>
/// <para>
/// Issue 408 removed the 232 such keys that had neither. Most were left by pages that are gone
/// (the export entry points, the old word editor's labels).
/// </para>
/// <para>
/// Unlike a key with no prefix, one of these can be read through a key the code puts together,
/// so being named is not the only way to be read. <see cref="BuiltKeys"/> lists every key such a
/// lookup can produce and no source writes out. A new lookup of that kind adds its keys there.
/// </para>
/// <para>
/// Being named is weaker than being read: a source that names a key in a comment keeps it. The
/// test only catches a key that nothing under <c>src</c> names at all.
/// </para>
/// </remarks>
public class ResourcePrefixedUnreadKeyTests
{
    private static readonly string[] SourceExtensions =
        [".cs", ".razor", ".cshtml", ".xaml", ".json", ".js", ".html", ".kt", ".swift"];

    private static readonly string[] SkippedDirectories = ["bin", "obj", "node_modules"];

    // The characters a key is made of, between two quotes of either kind. The quotes are looked
    // at and not consumed, so a stray apostrophe before a literal cannot take its opening quote.
    private static readonly Regex QuotedName =
        new("""(?<=["'])[A-Za-z0-9_ .]{1,120}(?=["'])""", RegexOptions.Compiled);

    /// <summary>
    /// Keys that no source under <c>src</c> names and that only a test reads: each is in a list
    /// of keys some test requires the resource files to hold. A ceiling, as the baselines in
    /// <see cref="ResourceParityTests"/> are: take a name out when the key gets a reader or goes
    /// with its test line, and add none.
    /// </summary>
    private static readonly HashSet<string> ReadOnlyByATest = new(StringComparer.Ordinal)
    {
        // tests/SentenceStudio.UI.Tests/Coach/CoachIdentityResourceTests.cs and
        // tests/SentenceStudio.UnitTests/Resources/CoachDualPurposeCopyTests.cs
        "Coach_Title", "Coach_TitleShort", "Coach_CoachTab", "Coach_Open", "Coach_ComposerLabel",
        "Coach_ConversationLabel",
        // tests/SentenceStudio.UI.Tests/Coach/SamWriteResourceTests.cs
        "Coach_WriteProposalLabel", "Coach_WriteReceiptLabel",
        // tests/SentenceStudio.Native.iOS.Tests/NativeSwiftUIResourceContractTests.cs
        "NativeResources_Empty", "NativeResources_NoMatches", "NativeResources_SaveRefused",
        // tests/SentenceStudio.Native.Tests/NativeResourceSourceWorkflowTests.cs
        "NativeDashboard_ActivityNotAvailable",
        // tests/SentenceStudio.Native.iOS.Tests/NativeActivityLogTests.cs
        "NativeActivityLog_FilterEmpty",
        // tests/SentenceStudio.UI.Tests/Coach/CoachLimitationWiringContractTests.cs, by its value:
        // the acceptance cases and docs/w7-learning-value-gate.md quote it as shipped copy.
        "Coach_Limitation_ExportSurfaceHeading",
    };

    [Fact]
    public void A_key_with_a_prefix_is_named_by_some_source_or_built_by_a_listed_lookup()
    {
        var root = RepositoryRoot();
        var strings = Path.Combine(root, "src", "SentenceStudio.Shared", "Resources", "Strings");

        var keys = XDocument.Load(Path.Combine(strings, "AppResources.resx")).Root!
            .Elements("data")
            .Select(data => data.Attribute("name")?.Value)
            .Where(name => name is not null && name.Contains('_'))
            .Select(name => name!)
            .ToHashSet(StringComparer.Ordinal);

        keys.Should().NotBeEmpty("the file holds keys with a prefix, such as Vocabulary_Add");

        var unread = new HashSet<string>(keys, StringComparer.Ordinal);
        unread.ExceptWith(BuiltKeys());
        unread.ExceptWith(ReadOnlyByATest);

        foreach (var file in SourceFiles(Path.Combine(root, "src"), strings))
        {
            foreach (Match literal in QuotedName.Matches(File.ReadAllText(file)))
            {
                unread.Remove(literal.Value);
            }

            if (unread.Count == 0)
            {
                break;
            }
        }

        unread.OrderBy(key => key, StringComparer.Ordinal).Should().BeEmpty(
            "no source under src names these keys and no listed lookup builds them: remove each "
            + "from AppResources.resx and AppResources.ko.resx, name it where it is read, or add "
            + "the lookup that builds it to BuiltKeys");
    }

    /// <summary>
    /// The keys a lookup builds from a closed set of values and no source writes out, with the
    /// lookup that reads each.
    /// </summary>
    private static IEnumerable<string> BuiltKeys()
    {
        // Localize[$"Vocabulary_DuplicateDifference{difference}"] in
        // src/SentenceStudio.UI/Pages/Vocabulary.razor, and text(...) of the same key in
        // src/SentenceStudio.Native/Features/Vocabulary/VocabularyDuplicates.cs.
        foreach (var difference in Enum.GetNames<VocabularyDuplicateDifference>())
        {
            yield return $"Vocabulary_DuplicateDifference{difference}";
        }

        // Localize[$"VocabWordEdit_{currentLearningStatus}"] in
        // src/SentenceStudio.UI/Pages/VocabularyWordEdit.razor.
        foreach (var status in Enum.GetNames<LearningStatus>())
        {
            yield return $"VocabWordEdit_{status}";
        }

        // DailyReviewText in src/SentenceStudio.Shared/Services/DailyReview: a stage, a form and a
        // stem change by name, and Count, which adds "One" to a counted text's key.
        foreach (var (prefix, members) in new[]
                 {
                     ("DailyReview_Stage", Enum.GetNames<DailyReviewStage>()), ("DailyReview_Form", Enum.GetNames<KoreanForm>()),
                     ("DailyReview_Change", Enum.GetNames<KoreanStemClass>()),
                 })
            foreach (var member in members)
                yield return prefix + member;
        foreach (var counted in new[]
                 {
                     "ComingBack", "FinishBody", "GuidedReturning", "GuidedReturningAndPick", "GuidedTomorrow", "Missed", "PickWhy", "QuickTitle", "Start",
                     "StartReturning", "StartOnlyReturning", "LeftReturning", "MissedTimes", "Practiced", "AllThisTime",
                 })
            yield return $"DailyReview_{counted}One";

        // The same Count, called by the texts in src/SentenceStudio.Shared/Services/Sentences and WordAssociation.
        foreach (var counted in new[]
                 {
                     "Sentence_WereRight", "Writing_YouWrote", "Translation_StartTitle", "Translation_NewSentences", "Translation_SameAgain", "Translation_ToLearnFrom", "Scene_DescribedIn",
                     "Study_WordsInReview", "Study_NewWords", "Study_NewAndReviewWords",
                     "WordAssoc_Check", "WordAssoc_Points", "WordAssoc_BestEver", "WordAssoc_BestWeekPoints", "WordAssoc_Sentences", "WordAssoc_MoreWords",
                 })
            yield return counted + "One";
        yield return "Conjugation_FinishBodyOne";

        // "Coach_Alternative_" + alternative in src/SentenceStudio.Native.iOS/Features/Sam/SamView.cs
        // and src/SentenceStudio.Native.Android/AndroidSliceShell.Sam.Compose.cs. Every client
        // leaves out ExportBeforeRemoving before the lookup; the key stays because
        // CoachLimitationContractTests requires one for each member the contract can carry.
        foreach (var alternative in Enum.GetNames<CoachAlternativeCode>())
        {
            yield return $"Coach_Alternative_{alternative}";
        }

        // One per definition the API can name, required by CoachEvidenceLocalizationTests in
        // tests/SentenceStudio.UI.Tests. CoachEvidenceLocalizer.Summary writes them out, except
        // ClientReportedScreen: no evidence card carries it to the web.
        foreach (var definition in Enum.GetNames<CoachDefinitionCode>())
        {
            yield return $"Coach_EvidenceDefinition_{definition}";
        }
    }

    private static IEnumerable<string> SourceFiles(string directory, string resourceDirectory)
    {
        if (string.Equals(directory, resourceDirectory, StringComparison.Ordinal))
        {
            // The .resx files and the generated accessors name every key.
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (SourceExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (SkippedDirectories.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in SourceFiles(child, resourceDirectory))
            {
                yield return file;
            }
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !Directory.Exists(Path.Combine(directory.FullName, "src", "SentenceStudio.Shared")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the test runs from inside the repository");

        return directory!.FullName;
    }
}
