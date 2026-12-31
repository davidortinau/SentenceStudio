using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>Writing, Translation, Word Association and Describe a Scene in the screen the activities share.</summary>
public sealed class NativeSentenceActivitiesContractTests
{
    [Theory]
    [InlineData("WritingComponent", "NativeWritingAccess.Input")]
    [InlineData("TranslationComponent", "NativeTranslationAccess.Answer")]
    [InlineData("WordAssociationComponent", "NativeWordAssociationAccess.Input")]
    [InlineData("SceneComponent", "NativeSceneAccess.Input")]
    public void EveryAnswer_IsTypedOnTheLargeLine_WhichWraps(string component, string id)
    {
        var page = Source($"{component}.cs");
        Assert.Contains($"_line = new(host, {id}, ", page);
        Assert.Matches(@"_line\.Draw\([^;]*wraps: true, enabled: !state\.IsGrading", page);
        // The keyboard comes with a new line, and again when a grade that failed gives the line back.
        Assert.Matches(@"_line\.FocusFor\(state is \{ IsWriting: true, IsGrading: false", page);
        // At large text the line stays over the keyboard.
        Assert.Contains($"_screen.Typing({id}, ", page);
        Assert.DoesNotContain("new TextField(", page);
    }

    [Theory]
    [InlineData("WritingComponent")]
    [InlineData("TranslationComponent")]
    [InlineData("WordAssociationComponent")]
    [InlineData("SceneComponent")]
    public void TypingALetter_DoesNotDrawTheScreen(string component)
    {
        // A redraw on each key would replace a syllable that is being composed.
        var typed = Source($"{component}.cs");
        typed = typed[typed.IndexOf("private bool Typed(string text)", StringComparison.Ordinal)..];
        typed = typed[..typed.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.DoesNotContain("Publish()", typed);
        Assert.DoesNotContain("return true", typed);
    }

    [Theory]
    [InlineData("WritingComponent")]
    [InlineData("TranslationComponent")]
    [InlineData("SceneComponent")]
    public void TheFeedbackAndTheFinish_AreTheSharedOnes_AndAreSpoken(string component)
    {
        var page = Source($"{component}.cs");
        Assert.Contains("parts.Feedback(", page);
        Assert.Contains("parts.Finish(", page);
        Assert.Contains("announcement: said.Spoken", page);
    }

    [Fact]
    public void ThePicture_IsNeverDescribed_NorCropped()
    {
        var scene = Source("SceneComponent.cs");
        Assert.Contains("Label = _text[\"Scene_PictureToDescribe\"]", scene);
        Assert.DoesNotContain("ContentMode = \"fill\"", scene + Source("SceneComponent.Gallery.cs"));
    }

    [Theory]
    [InlineData("TranslationComponent")]
    [InlineData("WordAssociationComponent")]
    public void ThereAreNoArrows(string component) => Assert.DoesNotMatch(@"Previous|chevron\.(left|right)", Source($"{component}.cs"));

    private static string Folder => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS/Views/Activities"));

    private static string Source(string name) => File.ReadAllText(Path.Combine(Folder, name));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
