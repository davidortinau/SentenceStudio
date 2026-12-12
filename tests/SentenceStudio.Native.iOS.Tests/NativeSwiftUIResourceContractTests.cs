using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.Tests;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeSwiftUIResourceContractTests
{

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void ResourceFormsFiltersActionsAndErrorsHaveLocalizedCopy(string locale)
    {
        var values = XDocument.Load(Path.Combine(StringsPath, locale))
            .Descendants("data").ToArray();
        foreach (var key in new[]
        {
            "Resources_Title", "Resources_AllTypes", "Resources_AllLanguages",
            "Resources_SearchPlaceholder", "Resources_GridView", "Resources_ListView",
            "Resources_AddResource", "Resources_AddFirstResource",
            "Resources_CreateStarter", "Resources_CreatingStarter",
            "ResourceAdd_Title", "ResourceAdd_BasicInfo", "ResourceAdd_MediaContent",
            "ResourceAdd_DescriptionPlaceholder",
            "ResourceAdd_TranscriptPlaceholder",
            "ResourceAdd_TranslationPlaceholder",
            "ResourceAdd_VocabPlaceholder", "ResourceEdit_VocabPlaceholder",
            "ResourceAdd_ImportVocabulary", "ResourceAdd_ChooseFile",
            "ResourceAdd_TitleRequired", "ResourceEdit_Title", "ResourceEdit_Description",
            "ResourceEdit_Tags", "ResourceEdit_MediaType", "ResourceEdit_Language",
            "ResourceEdit_MediaUrl", "ResourceEdit_Transcript", "ResourceEdit_Translation",
            "ResourceEdit_VocabularySection", "ResourceEdit_QuickAddLabel",
            "ResourceEdit_ChooseFile", "ResourceEdit_GenerateFromTranscript",
            "ResourceEdit_DeleteMessage", "ResourceEdit_AutoUpdated",
            "NativeResources_Empty", "NativeResources_NoMatches",
            "NativeResources_LoadError", "NativeResources_SaveError",
            "NativeResources_SaveRefused", "NativeResources_SavedReloadError",
            "NativeResources_Conflict", "NativeResources_ConflictTitle",
            "NativeResources_KeepEditing", "NativeResources_ReloadDiscard",
            "NativeResources_ReloadError", "NativeResources_SaveInvalid",
            "NativeResources_SyncUnconfirmed", "NativeResources_SyncConfirmed",
            "NativeResources_TypeFilter", "NativeResources_LanguageFilter",
            "NativeResources_FileTooLarge", "NativeResources_FileReadError",
            "NativeResources_UnsupportedFile",
            "NativeResources_SetTargetLanguage",
            "NativeResources_SaveLanguageBeforeQuickAdd",
            "VocabWordEdit_Unknown", "Vocabulary_FilterTypeWord",
            "Vocabulary_FilterTypePhrase", "Vocabulary_FilterTypeSentence",
            "NativeResources_LexicalIdiom",
        })
            Assert.True(values.Any(data =>
                data.Attribute("name")?.Value == key
                && !string.IsNullOrWhiteSpace(data.Element("value")?.Value)),
                $"{locale} lacks copy for {key}");
    }

    [Theory]
    [InlineData("More")]
    [InlineData("Yes")]
    [InlineData("No")]
    public void NativeText_ResolvesIdenticalEnglishTranslation(string key) =>
        Assert.Equal(key, NativeLocalizedText.Get(key,
            CultureInfo.GetCultureInfo("en-US")));

    [Fact]
    public void NativeText_UsesSharedCultureFallbackAndRejectsAbsentKeys()
    {
        var korean = XDocument.Load(Path.Combine(
            StringsPath, "AppResources.ko.resx"));
        var expected = korean.Descendants("data")
            .Single(item => item.Attribute("name")?.Value == "More")
            .Element("value")!.Value;
        Assert.Equal(expected,
            NativeLocalizedText.Get("More", CultureInfo.GetCultureInfo("ko-KR")));
        Assert.Equal("More",
            NativeLocalizedText.Get("More", CultureInfo.GetCultureInfo("fr-FR")));
        var missing = Assert.Throws<InvalidOperationException>(() =>
            NativeLocalizedText.Get("NativeIosMissingKeyRegression",
                CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("Missing shared localization resource: NativeIosMissingKeyRegression",
            missing.Message);
    }

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void PendingAndFailedSyncCopyStayTruthfulInBothLocales(string locale)
    {
        var strings = XDocument.Load(Path.Combine(StringsPath, locale))
            .Descendants("data").ToArray();
        string Text(string key) => Assert.Single(strings,
            item => item.Attribute("name")?.Value == key).Element("value")!.Value;
        var pending = $"{Text("NativeResources_Sync")}: {Text("DebugHealth_Pending")}";
        Assert.DoesNotContain(Text("DebugHealth_CoreSync"), pending);
        var error = Text("NativeResources_SyncUnconfirmed");
        Assert.Equal($"{pending}\n{error}",
            NativeResourceSyncStatus.Describe(NativeResourceSyncPhase.Pending,
                "NativeResources_SyncUnconfirmed", Text));
        Assert.Equal(pending, NativeResourceSyncStatus.Describe(
            NativeResourceSyncPhase.Pending, null, Text));
        Assert.Equal(Text("NativeResources_SyncConfirmed"),
            NativeResourceSyncStatus.Describe(
                NativeResourceSyncPhase.Confirmed, null, Text));
        Assert.Equal(error, NativeResourceSyncStatus.Describe(
            NativeResourceSyncPhase.Unconfirmed, "NativeResources_SyncUnconfirmed",
            Text));
    }

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string StringsPath => Path.GetFullPath(Path.Combine(
        HeadPath, "../SentenceStudio.Shared/Resources/Strings"));

    private static string Source(string relative) => File.ReadAllText(
        Path.Combine(HeadPath, relative));

    private static string NativeSource(string name) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(HeadPath,
            "../SentenceStudio.Native", name)));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
