using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using ResourceAddPage = SentenceStudio.WebUI.Pages.ResourceAdd;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// The Add Resource form starts on the language the learner studies (issue 833), so a Spanish
/// learner's new resource and its words are not filed under English by default.
/// </summary>
public sealed class ResourceAddLanguageTests
{
    [Theory]
    [InlineData("Spanish", "Spanish")]
    [InlineData("Korean", "Korean")]
    [InlineData("french", "French")]
    [InlineData("", "English")]
    [InlineData("Klingon", "English")]
    public async Task Form_StartsOnTheLearnersTargetLanguage(string targetLanguage, string expected)
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<IAppState, AppState>();
        });
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles
                .Where(p => p.Id == ActivityPageFixture.OwnerA)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.TargetLanguage, targetLanguage));
        }

        var (_, page) = await fixture.Renderer.RenderAsync<ResourceAddPage>();

        Members.Get<LearningResource>(page, "resource").Language.Should().Be(expected);
    }
}
