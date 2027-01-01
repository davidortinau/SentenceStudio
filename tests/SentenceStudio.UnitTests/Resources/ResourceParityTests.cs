using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using FluentAssertions;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Resources;

/// <summary>
/// Repo-wide localization parity for <c>AppResources</c>. Deliberately not scoped to one feature:
/// a missing translation or a mismatched placeholder is the same defect wherever it appears.
/// </summary>
/// <remarks>
/// <para>
/// Two of these checks run against a recorded baseline rather than at zero. When this test was
/// written the neutral file already had 62 keys with no Korean translation and 25 keys carrying
/// emoji, all of it predating the test and belonging to features outside its author's lane.
/// Asserting zero would have meant either failing the build on day one or deleting the test.
/// </para>
/// <para>
/// The baselines are therefore <b>ceilings, not permissions</b>: the assertions are subset
/// checks, so any NEW untranslated key or NEW emoji fails immediately, while paying down the
/// existing debt keeps the test green. Entries may be pruned from the baselines as they are
/// fixed; a stale entry is harmless but should not be left forever.
/// </para>
/// <para>
/// Everything else — keys present only in Korean, placeholder agreement, empty values — is held
/// at zero, because there is currently no debt there and none should be introduced.
/// </para>
/// <para>
/// A third baseline, the keys nothing read on 2026-11-30 (issue 409), is too long to sit here:
/// it is the file <c>UnreadResourceKeys.txt</c> beside this class. It is a ceiling like the
/// other two.
/// </para>
/// </remarks>
public class ResourceParityTests
{
    private static readonly CultureInfo Neutral = CultureInfo.InvariantCulture;
    private static readonly CultureInfo Korean = new("ko");

    private static readonly Regex PlaceholderPattern = new(@"\{(\d+)\}", RegexOptions.Compiled);

    /// <summary>
    /// Emoji, dingbats and variation selectors. The project rule is Bootstrap Icons only.
    /// </summary>
    private static readonly Regex EmojiPattern =
        new(@"[\uD800-\uDBFF][\uDC00-\uDFFF]|[\u2600-\u27BF\uFE0F]", RegexOptions.Compiled);

    /// <summary>
    /// Keys with no Korean translation when this test was introduced (2026-08-15). Ceiling only.
    /// Issue 407 removed 55 of the 62 with their keys: nothing read them.
    /// </summary>
    private static readonly HashSet<string> KnownUntranslated = new(StringComparer.Ordinal)
    {
        "Error", "ImportVocabulary", "PlanItemVocabReviewDesc", "PlanItemVocabReviewTitle",
        "PlanMinutesLabel", "PlanSummary_Freeform", "VocabularyQuiz"
    };

    /// <summary>
    /// Keys carrying emoji when this test was introduced (2026-08-15). Ceiling only. Issue 407
    /// removed all 25 with their keys: nothing read them. No key may carry emoji now.
    /// </summary>
    private static readonly HashSet<string> KnownEmoji = new(StringComparer.Ordinal);

    // ---------------------------------------------------------------- parity

    [Fact]
    public void NoNewKeyIsLeftUntranslated()
    {
        var untranslated = Strings(Neutral).Keys
            .Except(Strings(Korean).Keys, StringComparer.Ordinal)
            .Except(KnownUntranslated, StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        untranslated.Should().BeEmpty(
            "every new string must ship translated; add the Korean value rather than the key to the baseline");
    }

    [Fact]
    public void NoKeyExistsOnlyInKorean()
    {
        // A Korean-only key is always a mistake: a rename or deletion that missed one file.
        var orphaned = Strings(Korean).Keys
            .Except(Strings(Neutral).Keys, StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        orphaned.Should().BeEmpty();
    }

    [Fact]
    public void PlaceholdersAgreeAcrossCultures()
    {
        var english = Strings(Neutral);
        var korean = Strings(Korean);

        var mismatched = english
            .Where(pair => korean.ContainsKey(pair.Key))
            .Where(pair => !Placeholders(pair.Value).SetEquals(Placeholders(korean[pair.Key])))
            .Select(pair => pair.Key)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        // Korean reorders arguments freely, so the SET of indices is what must match. A missing
        // or extra index is a FormatException the moment that string renders.
        mismatched.Should().BeEmpty();
    }

    [Fact]
    public void PlaceholderIndicesAreContiguousFromZero()
    {
        foreach (var culture in new[] { Neutral, Korean })
        {
            var broken = Strings(culture)
                .Where(pair => Placeholders(pair.Value).Count > 0)
                .Where(pair => !Placeholders(pair.Value).SetEquals(
                    Enumerable.Range(0, Placeholders(pair.Value).Count).ToHashSet()))
                .Select(pair => pair.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            broken.Should().BeEmpty($"a skipped format argument throws at runtime in '{culture.Name}'");
        }
    }

    [Fact]
    public void NoValueIsEmpty()
    {
        foreach (var culture in new[] { Neutral, Korean })
        {
            var blank = Strings(culture)
                .Where(pair => string.IsNullOrWhiteSpace(pair.Value))
                .Select(pair => pair.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            blank.Should().BeEmpty($"a blank value renders as empty UI in '{culture.Name}'");
        }
    }

    [Fact]
    public void NoNewStringUsesEmoji()
    {
        var offenders = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var culture in new[] { Neutral, Korean })
        {
            foreach (var pair in Strings(culture))
            {
                if (EmojiPattern.IsMatch(pair.Value) && !KnownEmoji.Contains(pair.Key))
                {
                    offenders.Add(pair.Key);
                }
            }
        }

        offenders.Should().BeEmpty("iconography is Bootstrap Icons only; use bi-* instead of an emoji");
    }

    // ---------------------------------------------------------------- readers

    /// <summary>
    /// Lookups that build a key from a fixed prefix and an enum's member, and so read keys no
    /// source names whole. Each can build exactly prefix + member, and no other key: a plain
    /// prefix would excuse every unread key that happens to start the same way
    /// (<c>VocabWordEdit_FamiliarNote</c> is not <c>VocabWordEdit_</c> + a <see cref="LearningStatus"/>).
    /// A new lookup of this kind is added here, with where it is.
    /// </summary>
    private static readonly (string Prefix, Type Members)[] KeysBuiltFromAnEnum =
    {
        // SamView.cs and AndroidSamProjection.cs: "Coach_AnswerBlock_" + block.Kind
        ("Coach_AnswerBlock_", typeof(CoachAnswerBlockKind)),
        // SamView.cs and AndroidSliceShell.Sam.Compose.cs, each of the next five
        ("Coach_Limitation_", typeof(CoachLimitationCode)),
        ("Coach_Route_", typeof(CoachRouteName)),
        ("Coach_RouteEffect_", typeof(CoachRouteSideEffect)),
        ("Coach_Alternative_", typeof(CoachAlternativeCode)),
        ("Coach_Hint_", typeof(CoachHintKind)),
        // Vocabulary.razor and VocabularyDuplicates.cs: $"Vocabulary_DuplicateDifference{difference}"
        ("Vocabulary_DuplicateDifference", typeof(VocabularyDuplicateDifference)),
        // VocabularyWordEdit.razor: $"VocabWordEdit_{currentLearningStatus}"
        ("VocabWordEdit_", typeof(LearningStatus)),
        // DailyReviewText.cs, each of the next four: "DailyReview_Stage" + stage, and so on
        ("DailyReview_Stage", typeof(SentenceStudio.Services.DailyReview.DailyReviewStage)),
        ("DailyReview_Form", typeof(SentenceStudio.Services.DailyReview.KoreanForm)),
        ("DailyReview_Change", typeof(SentenceStudio.Services.DailyReview.KoreanStemClass)),
    };

    /// <summary>
    /// Lookups that build a key from a string or a number, where no type lists the values.
    /// </summary>
    private static readonly Regex[] KeysBuiltFromAValue =
    {
        // ImportContent.razor: $"Import_PreviewDuplicate_{row.DuplicateReason}", a string
        new(@"^Import_PreviewDuplicate_\w+$", RegexOptions.Compiled),
        // ProgressService.cs and PlanEndpoints.cs: $"Activity_{activityType}", a stored name;
        // CoachActivityLaunchDto.cs: "Activity_" + activity
        new(@"^Activity_\w+$", RegexOptions.Compiled),
        // AndroidSliceShell.YouTubeImport.Compose.cs: $"ChannelDetail_Every{hours}Hours"
        new(@"^ChannelDetail_Every\d+Hours$", RegexOptions.Compiled),
        // DailyReviewText.Count: the counted text's key + "One"
        new(@"^(DailyReview|Conjugation)_\w+One$", RegexOptions.Compiled),
        // The same count in SentenceText, WritingText, TranslationText, SceneText, AssociationText and StudyBoardRules.GuidedWords
        new(@"^(Study_WordsInReview|Study_NewWords|Study_NewAndReviewWords|Sentence_WereRight|Writing_YouWrote|Translation_StartTitle|Translation_NewSentences|Translation_SameAgain|Translation_ToLearnFrom|Scene_DescribedIn|WordAssoc_Check|WordAssoc_Points|WordAssoc_BestEver|WordAssoc_BestWeekPoints|WordAssoc_Sentences|WordAssoc_MoreWords)One$", RegexOptions.Compiled),
    };

    /// <summary>Whatever stands between two double quotes on one line, whichever pair they are.</summary>
    private static readonly Regex QuotedPattern = new("(?<=\")[^\"\r\n]+(?=\")", RegexOptions.Compiled);

    /// <summary>
    /// A key whose last reader is deleted stays in both files, translated and reviewed for
    /// nothing; 634 of 2,774 had collected by 2026-11-30 (issue 409). A key has a reader when a
    /// source file under <c>src</c> names it between double quotes, or a listed lookup can build
    /// it. The keys unread on that day are the baseline file; like the other baselines it is a
    /// ceiling, so a new unread key fails and removing an old one keeps this green.
    /// </summary>
    /// <remarks>
    /// What it cannot see: a key quoted only in a comment or in dead code counts as read, and so
    /// does a key that is an everyday word (<c>Error</c>, <c>Save</c>) wherever any source quotes
    /// that word. A key read only by a test counts as unread, because a test is not a screen.
    /// </remarks>
    [Fact]
    public void NoNewKeyIsLeftWithoutAReader()
    {
        var sources = SourceFiles().ToList();
        sources.Should().NotBeEmpty("the test reads the source under src from the repository root");
        sources.Should().NotContain(path => path.EndsWith("AppResources.Designer.cs", StringComparison.Ordinal),
            "the generated accessors quote every key and would make each one look read");

        var unread = UnreadKeys(Strings(Neutral).Keys, sources.Select(File.ReadAllText))
            .Except(KnownUnread(), StringComparer.Ordinal)
            .ToList();

        unread.Should().BeEmpty(
            "no file under src names these keys between double quotes and no lookup listed in "
            + "KeysBuiltFromAnEnum or KeysBuiltFromAValue can build them. Read the key from a screen, or "
            + "remove it from both .resx files; if a lookup builds it at run time, list that lookup. "
            + "Do not add it to UnreadResourceKeys.txt");
    }

    [Fact]
    public void AKeyIsReadByAQuotedLiteralOrAListedLookupAndByNothingElse()
    {
        string[] keys =
        [
            "Quoted", "QuotedInRazor", "BareWord", "PartOfAnother",
            "VocabWordEdit_Familiar", "VocabWordEdit_FamiliarNote",
            "Coach_Limitation_Unknown", "Coach_Limitation_NotAMember",
            "ChannelDetail_Every6Hours", "ChannelDetail_EveryDay", "Activity_Anything"
        ];
        string[] sources =
        [
            "var title = text(\"Quoted\") + BareWord; // PartOfAnother",
            "<span title=\"@Localize[\"QuotedInRazor\"]\">@Localize[\"PartOfAnotherKey\"]</span>"
        ];

        UnreadKeys(keys, sources).Should().Equal(
            "BareWord", "ChannelDetail_EveryDay", "Coach_Limitation_NotAMember", "PartOfAnother",
            "VocabWordEdit_FamiliarNote");
    }

    /// <summary>The keys no source quotes and no listed lookup can build, in ordinal order.</summary>
    private static List<string> UnreadKeys(IEnumerable<string> keys, IEnumerable<string> sources)
    {
        var unread = new HashSet<string>(keys, StringComparer.Ordinal);

        unread.ExceptWith(KeysBuiltFromAnEnum.SelectMany(
            lookup => Enum.GetNames(lookup.Members).Select(member => lookup.Prefix + member)));
        unread.RemoveWhere(key => KeysBuiltFromAValue.Any(pattern => pattern.IsMatch(key)));

        foreach (var source in sources)
        {
            foreach (Match quoted in QuotedPattern.Matches(source))
            {
                unread.Remove(quoted.Value);
            }
        }

        return unread.OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The C# and Razor files under <c>src</c>, without build output and without
    /// <c>Resources/Strings</c>, where the generated accessors quote every key.
    /// </summary>
    private static IEnumerable<string> SourceFiles()
    {
        var pending = new Stack<string>();
        pending.Push(Path.Combine(RepositoryRoot, "src"));

        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            if (directory.EndsWith(Path.Combine("Resources", "Strings"), StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (Path.GetFileName(child) is not ("bin" or "obj" or "node_modules"))
                {
                    pending.Push(child);
                }
            }

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if (Path.GetExtension(file) is ".cs" or ".razor" or ".cshtml")
                {
                    yield return file;
                }
            }
        }
    }

    /// <summary>
    /// Keys nothing read when this test was introduced (2026-11-30), one to a line. Ceiling only.
    /// </summary>
    private static HashSet<string> KnownUnread() => File
        .ReadLines(Path.Combine(
            RepositoryRoot, "tests", "SentenceStudio.UnitTests", "Resources", "UnreadResourceKeys.txt"))
        .Where(line => line.Length > 0 && !line.StartsWith('#'))
        .ToHashSet(StringComparer.Ordinal);

    // ---------------------------------------------------------------- removed keys

    /// <summary>
    /// Keys that lost their last reader when the MauiReactor pages went and were removed for
    /// issue 342. The screens read <c>VocabQuiz_Mastered</c> and
    /// <c>Settings_AutoAdvanceDurationLabel</c>; nothing replaced the other two. Each of these was
    /// once defined twice (issue 296), so a merge can bring one back: a key nothing reads is
    /// translated and reviewed for nothing.
    /// </summary>
    [Theory]
    [InlineData("Mastered")]
    [InlineData("AutoAdvanceDuration")]
    [InlineData("ScenarioCreated")]
    [InlineData("ExportData")]
    public void RemovedUnreadKeyIsNotShipped(string key)
    {
        Strings(Neutral).Keys.Should().NotContain(key, "nothing reads it by that name");
        Strings(Korean).Keys.Should().NotContain(key, "a key removed from the neutral file leaves the Korean file too");

        ResourcesType.GetProperty(key, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Should().BeNull("the generated accessor goes with the key");
    }

    // ---------------------------------------------------------------- plumbing

    /// <summary>
    /// AppResources is internal to SentenceStudio.Shared, so the ResourceManager is reached by
    /// reflection rather than by widening its visibility for a test.
    /// </summary>
    private static Type ResourcesType => typeof(LocalizationManager).Assembly
        .GetType("SentenceStudio.Resources.Strings.AppResources", throwOnError: true)!;

    private static string RepositoryRoot
    {
        get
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

    private static ResourceManager ResourceManager
    {
        get
        {
            var property = ResourcesType.GetProperty("ResourceManager",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;

            return (ResourceManager)property.GetValue(null)!;
        }
    }

    private static Dictionary<string, string> Strings(CultureInfo culture)
    {
        // tryParents: false so a key present only in the neutral file cannot masquerade as
        // translated — which is precisely what a parity test has to catch.
        var set = ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        set.Should().NotBeNull($"the resource set for '{culture.Name}' must ship");

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in set!)
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                result[key] = value;
            }
        }

        return result;
    }

    private static HashSet<int> Placeholders(string value) => PlaceholderPattern
        .Matches(value)
        .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
        .ToHashSet();
}
