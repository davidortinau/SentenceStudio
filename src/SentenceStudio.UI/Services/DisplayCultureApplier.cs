using System.Globalization;
using Microsoft.AspNetCore.Components;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// Makes a culture the app's language from a page: this circuit at once, and on from here by the
/// host's own means.
/// </summary>
public sealed class DisplayCultureApplier(BlazorLocalizationService localize, NavigationManager navigation)
{
    /// <summary>
    /// Applies <paramref name="culture"/>. True when the page is being left: a Blazor Server
    /// circuit cannot write the culture cookie over its socket, so the web host goes through
    /// the account endpoint that writes it and comes back to <paramref name="returnUrl"/>.
    /// </summary>
    public bool Apply(string culture, string returnUrl)
    {
        Show(culture);
        if (BlazorHostKind.IsWebHost(navigation.BaseUri))
        {
            navigation.NavigateTo(
                $"/account-action/SetCulture?culture={Uri.EscapeDataString(culture)}&returnUrl={Uri.EscapeDataString(returnUrl)}",
                forceLoad: true);
            return true;
        }
        return false;
    }

    /// <summary>
    /// After a sign-in in a MAUI app: the learner's own language, where the page still has that of whoever was signed in
    /// before. On the web the cookie says it.
    /// </summary>
    public async Task ShowLearnersAsync(SentenceStudio.Data.Stores.IUserProfileStore profiles, string? owner)
    {
        if (!BlazorHostKind.IsWebHost(navigation.BaseUri) && !string.IsNullOrWhiteSpace(owner)
            && await profiles.GetLanguageSettingsAsync(owner) is { } settings)
            Show(settings.InterfaceCulture);
    }

    /// <summary>
    /// Shows <paramref name="culture"/> without leaving the page or keeping it: this circuit, and in a MAUI app the
    /// process, whose texts outside Blazor (a title being saved) are in it too.
    /// </summary>
    public void Show(string culture)
    {
        var info = new CultureInfo(culture);
        if (localize.Culture.Name != info.Name)
            localize.SetCulture(info);
        if (!BlazorHostKind.IsWebHost(navigation.BaseUri))
            SentenceStudio.LocalizationManager.Instance.SetCulture(info);
    }
}
