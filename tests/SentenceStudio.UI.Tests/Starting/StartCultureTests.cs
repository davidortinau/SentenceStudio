using System.Globalization;
using Microsoft.AspNetCore.Components;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.UI.Tests.Starting;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessCulture
{
    public const string Name = "The process's culture";
}

/// <summary>
/// In a MAUI app the titles the start saves come from the process's texts, so these follow the language chosen on the
/// page; on the web, where many people share the process, they must not.
/// </summary>
[Collection(ProcessCulture.Name)]
public sealed class StartCultureTests : IDisposable
{
    private readonly (CultureInfo?, CultureInfo?, CultureInfo, CultureInfo) _before = (CultureInfo.DefaultThreadCurrentCulture,
        CultureInfo.DefaultThreadCurrentUICulture, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);

    public StartCultureTests() => SentenceStudio.LocalizationManager.Instance.SetCulture(new("en"));

    public void Dispose()
    {
        SentenceStudio.LocalizationManager.Instance.SetCulture(new("en"));
        (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = _before;
    }

    [Theory]
    [InlineData("app://0.0.0.1/", "드라마에서 만난 단어")]
    [InlineData("https://0.0.0.0/", "드라마에서 만난 단어")]
    [InlineData("https://localhost:5001/", "Words from dramas")]
    public void The_processs_texts_follow_the_choice_only_in_an_app_of_ones_own(string host, string title)
    {
        var localize = new BlazorLocalizationService();
        new DisplayCultureApplier(localize, new At(host)).Show("ko");
        localize["Start_WordsFromDramas"].Should().Be("드라마에서 만난 단어");
        SentenceStudio.LocalizationManager.Instance.GetString("Start_WordsFromDramas").Should().Be(title);
    }

    private sealed class At : NavigationManager
    {
        public At(string host) => Initialize(host, host);
    }
}
