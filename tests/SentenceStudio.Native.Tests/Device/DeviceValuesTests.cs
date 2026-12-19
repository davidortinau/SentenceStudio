using SentenceStudio.DeviceData;

namespace SentenceStudio.Native.Tests.Device;

/// <summary>
/// Times the server sends as PostgreSQL's -infinity and infinity (production has words whose
/// CreatedAt is -infinity). Duotopia's Vocabulary list failed to load on one such row
/// (2026-12-19).
/// </summary>
public class DeviceValuesTests
{
    [Fact]
    public void Infinity_from_the_server_is_stored_as_the_earliest_and_latest_time()
    {
        Assert.Equal(DeviceValues.Time(DateTime.MinValue), DeviceValues.NormalizeTime("-infinity"));
        Assert.Equal(DeviceValues.Time(DateTime.MaxValue), DeviceValues.NormalizeTime("infinity"));
        Assert.Null(DeviceValues.NormalizeTime("not a time"));
    }

    [Fact]
    public void A_row_already_stored_as_infinity_reads_as_the_earliest_and_latest_time()
    {
        Assert.Equal(DateTime.MinValue, DeviceValues.ParseTime("-infinity"));
        Assert.Equal(DateTime.MaxValue, DeviceValues.ParseTime("infinity"));
        Assert.Equal(DateTimeKind.Utc, DeviceValues.ParseTime("-infinity").Kind);
    }

    [Fact]
    public void Stored_infinity_still_sorts_before_and_after_real_times()
    {
        var real = DeviceValues.Time(new DateTime(2026, 12, 19, 22, 0, 0, DateTimeKind.Utc));
        Assert.True(string.CompareOrdinal(DeviceValues.NormalizeTime("-infinity"), real) < 0);
        Assert.True(string.CompareOrdinal(DeviceValues.NormalizeTime("infinity"), real) > 0);
    }
}
