using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

// Whatever Sam can name, a native head can open, with nothing chosen.
public sealed class SamOpensActivitiesTests
{
    private const string Owner = NativeSliceFixture.UserA;

    public static TheoryData<CoachActivityKind> Activities() => [.. Enum.GetValues<CoachActivityKind>().Where(kind => kind != CoachActivityKind.Unknown)];

    [Theory]
    [MemberData(nameof(Activities))]
    public async Task EveryActivitySamNamesOpens(CoachActivityKind kind)
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(Owner);
        fixture.Activate(Owner);
        using var scope = fixture.Scope();
        var services = scope.ServiceProvider;
        var route = CoachActivityRoutes.Route(kind)!;

        if (kind == CoachActivityKind.VocabularyQuiz)
        {
            Assert.NotNull(await services.GetRequiredService<NativeQuizLaunchService>().CreateChooseOwnAsync(Owner, [], null));
            return;
        }
        if (ActivityResources.Asks(route))
        {
            var choice = await services.GetRequiredService<NativeResourceChooser>().ChooseAsync(Owner, route, []);
            Assert.NotNull(choice);
            Assert.Null(choice.Launch);
            return;
        }
        var selection = new NativeQuizLaunch(Owner, DateOnly.FromDateTime(DateTime.Today), string.Empty, [], null, []);
        var launch = await services.GetRequiredService<NativeActivityLaunchService>().FromSamAsync(selection, route);
        Assert.Equal((route, Owner), (launch?.Route, launch?.UserId));
    }

    [Fact]
    public async Task NothingOpensForSomebodyWhoIsNotSignedIn()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(Owner);
        fixture.Activate(NativeSliceFixture.UserB);
        using var scope = fixture.Scope();
        var selection = new NativeQuizLaunch(Owner, DateOnly.FromDateTime(DateTime.Today), string.Empty, [], null, []);
        Assert.Null(await scope.ServiceProvider.GetRequiredService<NativeActivityLaunchService>().FromSamAsync(selection, NativeActivityCatalog.FlashcardPreview));
    }
}
