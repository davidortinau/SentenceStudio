using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Study page's language heading and its switch (docs/settings-by-language.md, "Native
/// heads: quiz and voice"; iOS StudyBoardComponent.Language and SwitchStudyLanguage): the
/// languages studied, the current one marked, then "Add a language". Either choice is a profile
/// save, which applies that language's quiz and voice settings, and Study is read again.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const string StudyLanguageId = "native.study.language";
    private const string StudyLanguageMenuKey = "study.language";

    /// <summary>The switch has something to offer: another language studied, or one to add.</summary>
    private bool OffersStudyLanguageSwitch =>
        !_preview && Dashboard.TargetLanguage is { Length: > 0 }
        && (Dashboard.StudyLanguages.Length > 1 || !Dashboard.AddableLanguages.IsDefaultOrEmpty);

    /// <summary>
    /// The language being studied as a heading; with another language to switch to or to add
    /// it opens a menu. Before the language is read, and in the Debug preview, the page's name.
    /// </summary>
    private ComposableNode StudyLanguageHeading(AndroidVisualPalette palette, int size)
    {
        var state = Dashboard;
        if (_preview || state.TargetLanguage is not { Length: > 0 } current)
            return Heading(Localize("Dashboard_Title"), palette, size,
                Modifier.Semantics(semantics => semantics.Heading()));
        var name = LanguageName(current);
        if (!OffersStudyLanguageSwitch)
            return Heading(name, palette, size,
                Modifier.TestTag(StudyLanguageId).Semantics(semantics => semantics.Heading()));

        var spoken = $"{name}, {Localize("Study_SwitchLanguage")}";
        var anchor = new TextButton(() => ToggleMoreMenu(StudyLanguageMenuKey), enabled: !Busy.Value)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag(StudyLanguageId + ".menu")
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(spoken);
                    semantics.StateDescription(name);
                    semantics.Heading();
                }),
            // The heading lines up with the text under it.
            ContentPadding = new PaddingValues(0, 4),
        };
        anchor.Add(new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically)
        {
            Heading(name, palette, size, Modifier.TestTag(StudyLanguageId)),
            new Icon(Icons.Default.ArrowDropDown, null) { Modifier = Modifier.Size(24), Tint = palette.Text },
        });

        var menu = new DropdownMenu(expanded: _moreMenu == StudyLanguageMenuKey, onDismissRequest: CloseMoreMenu)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(StudyLanguageId + ".picker")),
        };
        foreach (var language in state.StudyLanguages)
        {
            var title = LanguageName(language);
            var studied = string.Equals(language, current, StringComparison.OrdinalIgnoreCase);
            menu.Add(new DropdownMenuItem(text: new Text(title), onClick: () =>
            {
                CloseMoreMenu();
                SwitchStudyLanguage(language);
            })
            {
                Modifier = Modifier.TestTag($"{StudyLanguageId}.option.{StudyLanguageTag(language)}")
                    .Semantics(semantics =>
                    {
                        semantics.ContentDescription(title);
                        semantics.Selected(studied);
                    }),
                // Not color alone: the language being studied carries a check.
                TrailingIcon = studied
                    ? new Icon(Icons.Default.Check, null) { Modifier = Modifier.Size(20), Tint = palette.Text }
                    : null,
            });
        }
        // A language the learner does not study yet: choosing one makes it the language being
        // studied, the same way as the choices above.
        if (!state.AddableLanguages.IsDefaultOrEmpty)
        {
            menu.Add(new HorizontalDivider { Color = palette.Border });
            menu.Add(new DropdownMenuItem(text: new Text(Localize(NativeStudyStart.AddLanguageKey))
            {
                Color = palette.SecondaryText,
                FontSize = palette.Sp(13),
                FontWeight = FontWeight.SemiBold,
            }, onClick: static () => { })
            {
                Enabled = false,
                Modifier = Modifier.TestTag(StudyLanguageId + ".add")
                    .Semantics(semantics => semantics.Heading()),
            });
            foreach (var language in state.AddableLanguages)
            {
                var title = LanguageName(language);
                menu.Add(new DropdownMenuItem(text: new Text(title), onClick: () =>
                {
                    CloseMoreMenu();
                    SwitchStudyLanguage(language);
                })
                {
                    Modifier = Modifier.TestTag($"{StudyLanguageId}.add.{StudyLanguageTag(language)}")
                        .Semantics(semantics => semantics.ContentDescription(title)),
                    LeadingIcon = new Icon(Icons.Default.Add, null) { Modifier = Modifier.Size(20), Tint = palette.Text },
                });
            }
        }
        return new Box { anchor, menu };
    }

    /// <summary>A language as part of a tag: "native.study.language.add.german".</summary>
    private static string StudyLanguageTag(string language) =>
        language.Trim().ToLowerInvariant().Replace(' ', '-');

    /// <summary>
    /// Makes <paramref name="language"/> the language being studied through the profile save
    /// (the server first, then this device, which also applies the language's quiz and voice
    /// settings), then reads Study again. The language is one the switch offers: one the
    /// learner studies, or one under "Add a language". A save that did not take leaves the
    /// stored language and says so over Study.
    /// </summary>
    private void SwitchStudyLanguage(string language)
    {
        if (_scope is null || _preview || Busy.Value || _dashboard is not { } dashboard
            || string.Equals(Dashboard.TargetLanguage, language, StringComparison.OrdinalIgnoreCase)
            || !Dashboard.OffersLanguage(language))
            return;
        var provider = _scope.ServiceProvider;
        var scope = provider.GetRequiredService<DeviceUserScopeProvider>();
        if (MoreOwner() is not { } owner || !scope.TryGetUserProfileId(out var active)
            || !string.Equals(owner, active, StringComparison.Ordinal))
        {
            global::Android.Util.Log.Warn("SentenceStudio.Native",
                "Study language switch refused an absent or untrusted owner.");
            return;
        }
        Execute(async cancellationToken =>
        {
            // Off the UI thread: the save reads the profile, waits for the server and writes.
            var saved = await Task.Run(async () =>
            {
                using var profile = new ProfileCoordinator(
                    provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileWriteStore>(), scope,
                    provider.GetRequiredService<ILogger<ProfileCoordinator>>(),
                    provider.GetRequiredService<DeviceStudySettings>(),
                    provider.GetRequiredService<INativeProfileRemoteStore>());
                return await profile.OpenAsync(owner, cancellationToken)
                    && profile.SetTargetLanguage(language)
                    && await profile.SaveAsync(cancellationToken);
            }, cancellationToken);
            if (!saved)
            {
                ShowError(Localize("Study_LanguageUnavailable"));
                return;
            }
            await FollowStudyLanguageOnProfilePageAsync(language, cancellationToken);
            await RefreshProfileSummaryAsync();
            if (ReferenceEquals(dashboard, _dashboard) && HasDashboardOwner(owner))
                await dashboard.LoadAsync(cancellationToken);
        });
    }

    /// <summary>
    /// A Profile page left open holds the language that was studied when it was read, and its
    /// Save sends it. It reads the profile again; with edits not saved yet it keeps them and
    /// takes the language now studied, so their save does not put the earlier one back.
    /// </summary>
    private async Task FollowStudyLanguageOnProfilePageAsync(string language, CancellationToken cancellationToken)
    {
        if (_profile is not { IsOpen: true } open)
            return;
        if (open.HasUnsavedChanges)
            open.SetTargetLanguage(language);
        else
            await Task.Run(() => open.ReloadAsync(cancellationToken), cancellationToken);
    }
}
