using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

// Reading and Video Watching outside a plan step: what was chosen when it works, or else a choice of all that does.
public sealed class NativeResourceChooserTests
{
    private const string A = NativeSliceFixture.UserA;
    private const string B = NativeSliceFixture.UserB;
    private const string Video = NativeActivityCatalog.VideoWatching;
    private const string Reading = NativeActivityCatalog.Reading;
    private const string YouTube = "https://www.youtube.com/watch?v=abcdefghijk";

    private static async Task AddAsync(NativeSliceFixture fixture, string owner, string id, int day,
        string? url = null, string mediaType = "Video", string? transcript = null, string language = "Korean", bool smart = false)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.LearningResources.Add(new LearningResource
        {
            Id = id, UserProfileId = owner, Language = language, MediaType = mediaType, MediaUrl = url, Transcript = transcript,
            Title = id, IsSmartResource = smart, CreatedAt = new DateTime(2026, 12, day, 10, 0, 0, DateTimeKind.Utc),
        });
        await db.SaveChangesAsync();
    }

    private static NativeResourceChooser Chooser(NativeSliceFixture fixture) =>
        fixture.Scope().ServiceProvider.GetRequiredService<NativeResourceChooser>();

    [Fact]
    public async Task AChosenVideoStartsAtOnceAndOtherwiseEverythingThePlayerCanOpenIsOffered()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        for (var day = 1; day <= 12; day++)
            await AddAsync(fixture, A, $"video-{day:00}", day, YouTube);
        await AddAsync(fixture, A, "no-url", 20);
        await AddAsync(fixture, A, "not-youtube", 21, "https://example.invalid/clip.mp4");
        await AddAsync(fixture, A, "a-podcast", 22, YouTube, "Podcast");
        await AddAsync(fixture, A, "german", 23, YouTube, language: "German");
        await AddAsync(fixture, B, "someone-elses", 24, YouTube);
        fixture.Activate(A);

        var chosen = await Chooser(fixture).ChooseAsync(A, Video, [fixture.ResourceId(A), "video-01"]);
        Assert.Equal(Video, chosen!.Launch!.Route);
        Assert.Equal(["video-01"], chosen.Launch.ResourceIds.ToArray());
        Assert.Null(chosen.Launch.PlanItemId);

        // Nothing chosen works (another learner's does not count): all that does, whatever its type, newest first.
        var offered = await Chooser(fixture).ChooseAsync(A, Video, [fixture.ResourceId(A), "someone-elses"]);
        Assert.Null(offered!.Launch);
        Assert.Equal(["a-podcast", .. Enumerable.Range(1, 12).Reverse().Select(day => $"video-{day:00}")], offered.Offered.Select(option => option.ResourceId));
    }

    [Fact]
    public async Task ReadingOffersWhatHasATextAndStartsWithTheFirstChosenOneThatHas()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        await AddAsync(fixture, A, "article", 15, mediaType: "Article", transcript: "안녕하세요. 저는 학생이에요.");
        await AddAsync(fixture, A, "video-with-text", 16, YouTube, transcript: "오늘은 날씨가 좋아요.");
        await AddAsync(fixture, A, "video-without", 17, YouTube);
        await AddAsync(fixture, A, "blank", 18, transcript: "  \n ");
        await AddAsync(fixture, A, "smart", 19, transcript: "오늘은 날씨가 좋아요.", smart: true);
        await AddAsync(fixture, B, "theirs", 20, transcript: "오늘은 날씨가 좋아요.");
        fixture.Activate(A);

        var offered = await Chooser(fixture).ChooseAsync(A, Reading, ["video-without"]);
        Assert.Null(offered!.Launch);
        var ids = offered.Offered.Select(option => option.ResourceId).ToArray();
        Assert.Equal(["video-with-text", "article"], ids.Where(id => id != fixture.ResourceId(A)));

        var chosen = await Chooser(fixture).ChooseAsync(A, Reading, ["video-without", "article"]);
        Assert.Equal((Reading, "article"), (chosen!.Launch!.Route, chosen.Launch.TimerResourceId));
    }

    [Theory]
    [InlineData(Video)]
    [InlineData(Reading)]
    public async Task APickMustBeTheOwnersAndWorkForTheActivity(string route)
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        await AddAsync(fixture, A, "mine", 1, YouTube, transcript: "오늘은 날씨가 좋아요.");
        await AddAsync(fixture, A, "empty", 2);
        await AddAsync(fixture, B, "theirs", 3, YouTube, transcript: "오늘은 날씨가 좋아요.");
        fixture.Activate(A);

        Assert.Equal(route, (await Chooser(fixture).FromPickAsync(A, route, "mine"))!.Route);
        Assert.Null(await Chooser(fixture).FromPickAsync(A, route, "theirs"));
        Assert.Null(await Chooser(fixture).FromPickAsync(A, route, "empty"));
        // Not the active owner: nothing is offered or opened.
        Assert.Null(await Chooser(fixture).ChooseAsync(B, route, []));
        Assert.Null(await Chooser(fixture).FromPickAsync(B, route, "theirs"));
        // Every other activity opens its own way.
        Assert.Null(await Chooser(fixture).ChooseAsync(A, NativeActivityCatalog.Cloze, []));
    }

    [Fact]
    public void TheSearchKeepsTitlesWithEveryWordOfIt()
    {
        ActivityResourceOption[] all = [new("1", "Kitchen vlog", default), new("2", "서울 여행 브이로그", default), new("3", "Kitchen tools", default)];
        Assert.Equal(["1"], ActivityResources.Found([.. all], " VLOG kit").Select(option => option.ResourceId));
        Assert.Equal(["2"], ActivityResources.Found([.. all], "여행").Select(option => option.ResourceId));
        Assert.Equal(3, ActivityResources.Found([.. all], " ").Length);
    }

    [Fact]
    public void LanguagesOfferOnlySupportedOnesInTheAppsOrderWithTheCurrentOneIncluded()
    {
        Assert.Equal(["Korean", "Spanish", "Japanese"],
            NativeStudyBoard.Languages("Japanese", "korean, Klingon", ["Spanish", "", "Japanese"]).ToArray());
        Assert.Equal(["Korean"], NativeStudyBoard.Languages("Korean", null, []).ToArray());
        Assert.Empty(NativeStudyBoard.Languages(null, null, []));
    }
}
