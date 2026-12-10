using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Tests;

public sealed class SettingsFeedbackPlacementTests
{
    [Theory]
    [InlineData("Settings_ModalityRequired", "Modalities")]
    [InlineData("Settings_PreferencesSaved", "Save")]
    [InlineData("NativeCommon_SaveFailed", "Top")]
    public void FeedbackIsPlacedWhereTheChangedControlIs(string key, string placeName)
    {
        var place = Enum.Parse<SettingsFeedbackPlace>(placeName);
        Assert.Equal(place, SettingsFeedbackPlacement.For(key));
        Assert.True(SettingsFeedbackPlacement.IsAt(key, place));
    }

    [Fact]
    public void NoFeedbackIsAtNoPlace()
    {
        foreach (var place in Enum.GetValues<SettingsFeedbackPlace>())
            Assert.False(SettingsFeedbackPlacement.IsAt(null, place));
    }
}
