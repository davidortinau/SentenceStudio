using System.Runtime.CompilerServices;
using SentenceStudio.Common;
using SentenceStudio.Native.iOS.Features.LearningResources;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeResourcePickerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RequiredFormPicker_OffersOnlyCatalogValuesAndSendsRealSelection(bool mediaType)
    {
        var catalog = mediaType ? Constants.MediaTypes : Constants.Languages;
        var picker = new ResourceRequiredPicker(null, catalog);

        Assert.Equal(catalog, picker.Options.ToArray());
        Assert.Equal(0, picker.SelectedIndex);
        Assert.All(picker.Options, value => Assert.False(string.IsNullOrWhiteSpace(value)));

        string? selected = null;
        picker.Select(0, value => selected = value);
        Assert.Equal(catalog[0], selected);
        picker.Select(catalog.Length - 1, value => selected = value);
        Assert.Equal(catalog[^1], selected);
    }

    [Fact]
    public void RequiredFormPicker_LeavesUnchangedCatalogValueAlone()
    {
        var picker = new ResourceRequiredPicker("Korean", Constants.Languages);
        Assert.Equal("Korean", picker.Options[picker.SelectedIndex]);

        picker.Select(picker.SelectedIndex, _ =>
            throw new InvalidOperationException("Unchanged selections must not dirty a draft."));

        string? changed = null;
        picker.Select(0, value => changed = value);
        Assert.Equal(Constants.Languages[0], changed);
    }

    [Theory]
    [InlineData("Other")]
    [InlineData("Existing learner language")]
    public void RequiredFormPicker_RetainsReadableOutOfCatalogValueUntilChanged(string existing)
    {
        var picker = new ResourceRequiredPicker(existing, Constants.Languages);
        Assert.Equal(existing, picker.Options[picker.SelectedIndex]);
        Assert.Equal(Constants.Languages.Length + 1, picker.Options.Count);
        Assert.All(picker.Options, value => Assert.False(string.IsNullOrWhiteSpace(value)));

        picker.Select(picker.SelectedIndex, _ =>
            throw new InvalidOperationException("Existing values must survive without rewriting."));

        string? changed = null;
        picker.Select(1, value => changed = value);
        Assert.Equal(Constants.Languages[0], changed);
    }

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
