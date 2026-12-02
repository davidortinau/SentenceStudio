using Xunit.Sdk;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class SourceSliceTests
{
    private const string Sample = "class A\n{\n    void First() { one(); }\n    void Second() { two(); }\n}\n";

    [Fact]
    public void Between_GivesWhatTheIndexSliceGave()
    {
        var expected = Sample[Sample.IndexOf("void First(", StringComparison.Ordinal)
            ..Sample.IndexOf("void Second(", StringComparison.Ordinal)];

        Assert.Equal(expected, SourceSlice.Between(Sample, "void First(", "void Second("));
        Assert.Equal("void First() { one(); }\n    ", expected);
    }

    [Fact]
    public void From_And_Until_GiveWhatTheOpenEndedSlicesGave()
    {
        Assert.Equal(Sample[Sample.IndexOf("void Second(", StringComparison.Ordinal)..],
            SourceSlice.From(Sample, "void Second("));
        Assert.Equal(Sample[..Sample.IndexOf("void Second(", StringComparison.Ordinal)],
            SourceSlice.Until(Sample, "void Second("));
        // A marker of one character, where the slices used IndexOf(char).
        Assert.Equal(Sample[..Sample.IndexOf(';')], SourceSlice.Until(Sample, ";"));
    }

    [Fact]
    public void Between_AllowsAnEmptySliceWhenBothMarkersStartAtTheSamePlace()
    {
        Assert.Equal(string.Empty, SourceSlice.Between(Sample, "void First(", "void First() {"));
    }

    [Fact]
    public void AMissingStartMarker_FailsByNamingTheMarkerAndTheSource()
    {
        var browser = Sample;

        var failure = Assert.ThrowsAny<XunitException>(
            () => SourceSlice.Between(browser, "Task OpenWordAsync(", "void Second("));

        Assert.Contains("start marker \"Task OpenWordAsync(\"", failure.Message);
        Assert.Contains("was not found in 'browser'", failure.Message);
    }

    [Fact]
    public void AMissingEndMarker_FailsByNamingTheMarkerAndTheSource()
    {
        var browser = Sample;

        var failure = Assert.ThrowsAny<XunitException>(
            () => SourceSlice.Between(browser, "void First(", "Task<bool> OpenWordAsync("));

        Assert.Contains("end marker \"Task<bool> OpenWordAsync(\"", failure.Message);
        Assert.Contains("was not found in 'browser'", failure.Message);
        Assert.IsNotType<ArgumentOutOfRangeException>(failure);
    }

    [Fact]
    public void AnEndMarkerBeforeTheStartMarker_FailsByNamingBoth()
    {
        var failure = Assert.ThrowsAny<XunitException>(
            () => SourceSlice.Between(Sample, "void Second(", "void First("));

        Assert.Contains("end marker \"void First(\" comes before the start marker \"void Second(\"",
            failure.Message);
    }

    [Fact]
    public void From_And_Until_FailByNamingTheMissingMarker()
    {
        var from = Assert.ThrowsAny<XunitException>(() => SourceSlice.From(Sample, "void Third("));
        var until = Assert.ThrowsAny<XunitException>(() => SourceSlice.Until(Sample, "void Third("));

        Assert.Contains("start marker \"void Third(\" was not found in 'Sample'", from.Message);
        Assert.Contains("end marker \"void Third(\" was not found in 'Sample'", until.Message);
    }

    [Fact]
    public void FromTo_GivesWhatTheIndexVariablesGave_WithTheEndSearchedFromTheStart()
    {
        // "void " is also in the source before the start marker: the end is the one after it.
        var start = Sample.IndexOf("Second(", StringComparison.Ordinal);
        var end = Sample.IndexOf("}", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);

        Assert.Equal(Sample[start..end], SourceSlice.FromTo(Sample, "Second(", "}"));
        Assert.Equal("Second() { two(); ", SourceSlice.FromTo(Sample, "Second(", "}"));
        // Where the end is only after the start, it is what Between gives.
        Assert.Equal(SourceSlice.Between(Sample, "void First(", "void Second("),
            SourceSlice.FromTo(Sample, "void First(", "void Second("));
    }

    [Fact]
    public void FromTo_AMissingStartMarker_FailsByNamingTheMarkerAndTheSource()
    {
        var controller = Sample;

        // The index variables threw here: IndexOf(end, -1) is an ArgumentOutOfRangeException.
        var failure = Assert.ThrowsAny<XunitException>(
            () => SourceSlice.FromTo(controller, "Task BackFromQuizAsync()", "void Second("));

        Assert.Contains("start marker \"Task BackFromQuizAsync()\"", failure.Message);
        Assert.Contains("was not found in 'controller'", failure.Message);
    }

    [Fact]
    public void FromTo_AMissingEndMarker_FailsByNamingBothMarkersAndTheSource()
    {
        var controller = Sample;

        var failure = Assert.ThrowsAny<XunitException>(
            () => SourceSlice.FromTo(controller, "void First(", "Task RetryQuizAsync()"));

        Assert.Contains("end marker \"Task RetryQuizAsync()\" was not found after the start marker "
            + "\"void First(\" in 'controller'", failure.Message);
        Assert.Contains("renamed, moved or removed", failure.Message);
    }

    [Fact]
    public void FromTo_AnEndMarkerOnlyBeforeTheStartMarker_FailsBySayingTheCodeWasReordered()
    {
        var failure = Assert.ThrowsAny<XunitException>(
            () => SourceSlice.FromTo(Sample, "void Second(", "void First("));

        Assert.Contains("end marker \"void First(\" was not found after the start marker "
            + "\"void Second(\" in 'Sample'", failure.Message);
        Assert.Contains("only before the start marker", failure.Message);
    }

    [Fact]
    public void FromTo_FailsWhenBothMarkersStartAtTheSamePlace_AsTheIndexVariablesDid()
    {
        // The slices this replaces asserted end > start, so an empty slice was a failure.
        var failure = Assert.ThrowsAny<XunitException>(
            () => SourceSlice.FromTo(Sample, "void First(", "void First() {"));

        Assert.Contains("end marker \"void First() {\" begins where the start marker "
            + "\"void First(\" does in 'Sample'", failure.Message);
    }

    [Fact]
    public void AMarkerWithALineBreak_IsShownOnOneLine()
    {
        var failure = Assert.ThrowsAny<XunitException>(
            () => SourceSlice.From(Sample, "if (missing)\n    {"));

        Assert.Contains("\"if (missing)\\n    {\"", failure.Message);
    }
}
