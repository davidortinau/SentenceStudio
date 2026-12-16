using System.Reflection;
using System.Text.RegularExpressions;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 860 (from issue 782): the Compose Voice and Quiz settings carry the Hide reference
/// sentence translations switch, and the word editor draws a Show translation button in place of
/// a hidden translation. The Compose code needs the Android workload to run, so these read the
/// head's source the way its other contract tests do.
/// </summary>
public sealed class AndroidHiddenReferenceTranslationsContractTests
{
    [Fact]
    public void QuizSettingsDrawTheHideReferenceTranslationsSwitchThatEditsTheDraft()
    {
        var settings = Source("AndroidSliceShell.Settings.Compose.cs");
        var row = Regex.Match(settings,
            @"SettingSwitch\(Localize\(""Settings_HideReferenceTranslations""\),\s*""native\.settings\.quiz\.hide-reference-translations"",\s*quiz\.HideReferenceTranslations,\s*value => EditQuizSettings\(draft => draft with \{ HideReferenceTranslations = value \}\)");
        Assert.True(row.Success);
    }

    [Fact]
    public void AHiddenTranslationDrawsAShowButtonThatRevealsIt()
    {
        var examples = Source("AndroidSliceShell.VocabularyExamples.Compose.cs");
        Assert.Contains("examples.IsTranslationHidden(sentence.Id)", examples);
        Assert.Contains("Localize(\"RefSentences_ShowTranslation\")", examples);
        Assert.Contains("vocabulary.RevealTranslation(sentenceId)", examples);
        Assert.Contains("$\"{id}.show-translation\"", examples);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidHiddenReferenceTranslationsContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
