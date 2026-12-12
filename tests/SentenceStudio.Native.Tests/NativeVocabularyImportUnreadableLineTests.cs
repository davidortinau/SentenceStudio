using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

// Issue 608: a pasted line that is not two terms (a target term, a comma, to eat, a comma, to have)
// was left out without a word, so the import said it had skipped nothing.
public sealed class NativeVocabularyImportUnreadableLineTests
{
    private const string ThreeLines = "하늘,sky\n먹다,to eat,to have\n바다,sea";

    [Fact]
    public async Task ImportToExistingResource_CountsAnUnreadableLineAsSkipped()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var presenter = fixture.Resources;
        await presenter.OpenAsync(fixture.ResourceId(NativeSliceFixture.UserA));

        var result = await presenter.ImportVocabularyFromTextAsync(ThreeLines, "comma");

        Assert.Equal(NativeResourceMutationResult.Success, result.Result);
        Assert.Equal(2, result.Added);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(1, presenter.Detail.LastImport!.Skipped);
    }

    [Fact]
    public async Task ImportOfOnlyUnreadableLines_IsInvalidAndSaysHowManyWereLeftOut()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var presenter = fixture.Resources;
        await presenter.OpenAsync(fixture.ResourceId(NativeSliceFixture.UserA));

        var result = await presenter.ImportVocabularyFromTextAsync("먹다,to eat,to have\n먹다", "comma");

        Assert.Equal(NativeResourceMutationResult.Invalid, result.Result);
        Assert.Equal(0, result.Added);
        Assert.Equal(2, result.Skipped);
    }

    [Fact]
    public async Task StageForNewResource_CountsAnUnreadableLineAsSkipped()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var presenter = fixture.Resources;
        presenter.BeginCreate();

        var result = presenter.StageVocabularyFromText(ThreeLines, "comma");

        Assert.Equal(NativeResourceMutationResult.Success, result.Result);
        Assert.Equal(2, result.Added);
        Assert.Equal(1, result.Skipped);
    }
}
