using FluentAssertions;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.UnitTests.Services.Progress;

public sealed class StudyTimeOfferTests
{
    private static readonly DateOnly Today = new(2030, 3, 10);

    [Fact]
    public void OnceADay_AndNotForTwoWeeksAfterANo()
    {
        new StudyTimeOffer().MayShow(Today).Should().BeTrue();
        new StudyTimeOffer(ShownOn: Today).MayShow(Today).Should().BeFalse();
        new StudyTimeOffer(ShownOn: Today).MayShow(Today.AddDays(1)).Should().BeTrue("closing it is a no and is kept as one; shown alone is not");
        var kept = new StudyTimeOffer(Today, Today);
        kept.MayShow(Today.AddDays(13)).Should().BeFalse();
        kept.MayShow(Today.AddDays(14)).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("x,y")]
    public void WhatCannotBeReadIsNoOfferYet(string? stored) => StudyTimeOffer.Read(stored).Should().Be(new StudyTimeOffer());

    [Fact]
    public void ItReadsBackWhatItWrote()
    {
        StudyTimeOffer.Read(new StudyTimeOffer(Today, null).ToString()).Should().Be(new StudyTimeOffer(Today));
        StudyTimeOffer.Read(new StudyTimeOffer(Today, Today).ToString()).Should().Be(new StudyTimeOffer(Today, Today));
    }
}
