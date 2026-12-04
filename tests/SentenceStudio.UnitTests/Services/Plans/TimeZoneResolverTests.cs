using FluentAssertions;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.UnitTests.Services.Plans;

public class TimeZoneResolverTests
{
    [Theory]
    [InlineData("America")]
    [InlineData("Asia")]
    [InlineData("Etc")]
    [InlineData("Not/AZone")]
    public void AnIdThatIsNotAZone_FallsBackToUtc_WithoutThrowing(string id)
    {
        var matched = TimeZoneResolver.TryResolve(id, out var resolved);

        matched.Should().BeFalse();
        resolved.Should().Be(TimeZoneInfo.Utc);
    }

    [Fact]
    public void AnIanaZone_Resolves()
    {
        TimeZoneResolver.TryResolve("America/Chicago", out var resolved).Should().BeTrue();
        resolved.BaseUtcOffset.Should().Be(TimeSpan.FromHours(-6));
    }
}
