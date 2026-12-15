using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

// The Study screen's Video Watching tile outside a plan step (Study dashboard redesign, 2026-12-15).
public sealed class NativeVideoChooserTests
{
    private const string A = NativeSliceFixture.UserA;
    private const string B = NativeSliceFixture.UserB;

    private static async Task AddVideoAsync(NativeSliceFixture fixture, string owner, string id, int day,
        string? url = "https://www.youtube.com/watch?v=abcdefghijk", string mediaType = "Video")
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.LearningResources.Add(new LearningResource
        {
            Id = id,
            UserProfileId = owner,
            Language = "Korean",
            MediaType = mediaType,
            MediaUrl = url,
            Title = id,
            CreatedAt = new DateTime(2026, 12, day, 10, 0, 0, DateTimeKind.Utc),
        });
        await db.SaveChangesAsync();
    }

    private static NativeVideoChooser Chooser(NativeSliceFixture fixture) =>
        fixture.Scope().ServiceProvider.GetRequiredService<NativeVideoChooser>();

    [Fact]
    public async Task AChosenVideoStartsAtOnceAndOtherwiseTheOwnersRecentVideosAreOffered()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        await AddVideoAsync(fixture, A, "older", 1);
        await AddVideoAsync(fixture, A, "newer", 9);
        await AddVideoAsync(fixture, A, "no-url", 10, url: null);
        await AddVideoAsync(fixture, A, "not-youtube", 11, url: "https://example.invalid/clip.mp4");
        await AddVideoAsync(fixture, A, "a-podcast", 12, mediaType: "Podcast");
        await AddVideoAsync(fixture, B, "someone-elses", 13);
        fixture.Activate(A);

        var chosen = await Chooser(fixture).ChooseAsync(A, [fixture.ResourceId(A), "older"]);
        Assert.NotNull(chosen?.Launch);
        Assert.Equal(NativeActivityCatalog.VideoWatching, chosen!.Launch!.Route);
        Assert.Equal(["older"], chosen.Launch.ResourceIds.ToArray());
        Assert.Null(chosen.Launch.PlanItemId);

        // No video among the focus's resources (another learner's does not count): the picker
        // lists the owner's playable videos, newest added first.
        var offered = await Chooser(fixture).ChooseAsync(A, [fixture.ResourceId(A), "someone-elses"]);
        Assert.Null(offered?.Launch);
        Assert.Equal(["newer", "older"], offered!.Recent.Select(video => video.ResourceId));
    }

    [Fact]
    public async Task APickedVideoMustBeTheOwnersPlayableVideo()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        await AddVideoAsync(fixture, A, "mine", 1);
        await AddVideoAsync(fixture, B, "theirs", 2);
        fixture.Activate(A);

        Assert.NotNull(await Chooser(fixture).FromVideoAsync(A, "mine"));
        Assert.Null(await Chooser(fixture).FromVideoAsync(A, "theirs"));
        Assert.Null(await Chooser(fixture).FromVideoAsync(A, fixture.ResourceId(A)));
        // Not the active owner: nothing is offered or opened.
        Assert.Null(await Chooser(fixture).ChooseAsync(B, []));
        Assert.Null(await Chooser(fixture).FromVideoAsync(B, "theirs"));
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
