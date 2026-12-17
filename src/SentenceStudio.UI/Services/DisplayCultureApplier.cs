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
        var info = new CultureInfo(culture);
        localize.SetCulture(info);
        if (BlazorHostKind.IsWebHost(navigation.BaseUri))
        {
            navigation.NavigateTo(
                $"/account-action/SetCulture?culture={Uri.EscapeDataString(culture)}&returnUrl={Uri.EscapeDataString(returnUrl)}",
                forceLoad: true);
            return true;
        }
        // MAUI Blazor Hybrid: the process-wide culture, for every surface outside Blazor too.
        SentenceStudio.LocalizationManager.Instance.SetCulture(info);
        return false;
    }
}
