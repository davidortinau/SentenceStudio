using System.Globalization;
using AndroidX.Compose;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Settings by language (docs/settings-by-language.md), the cards at the top of the Settings
/// list: the scope picker when the learner studies two or more languages, then the settings of
/// All languages or of one language. What they hold is the shared
/// <see cref="LanguageSettingsView"/>, as on iOS (LanguageSettingsSections); each control saves
/// as it changes.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const string LanguageSettingsId = "native.settings.language";

    // A segmented row holds at most this many scopes; more study languages than that, or
    // labels the row would cut, choose the scope from a menu.
    private const int LanguageScopeSegmentLimit = 4;

    private IReadOnlyList<ComposableNode> LanguageSettingsCards(AndroidVisualPalette palette)
    {
        var state = LanguageSettings;
        switch (state.Phase)
        {
            case LanguageSettingsPhase.Closed:
                return [];
            case LanguageSettingsPhase.Loading:
                return [LanguageSettingsCard(palette, LanguageSettingsId + ".loading",
                    new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
                    {
                        Modifier.FillMaxWidth().TestTag(NativeLanguageSettingsAccess.Status),
                        new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                        Body(Localize("Common_Loading"), palette, secondary: true),
                    })];
            case LanguageSettingsPhase.LoadError:
                return [LanguageSettingsCard(palette, LanguageSettingsId + ".unavailable",
                    StatusAlert(Localize(LanguageSettingsCoordinator.LoadFailedKey), palette, error: true,
                        automationId: NativeLanguageSettingsAccess.Status),
                    Action(Localize(NativeText.Retry), NativeLanguageSettingsAccess.Retry,
                        () => Publish(OpenLanguageSettings), enabled: true, primary: false))];
        }
        if (state.Overview is not { } overview)
            return [];

        var view = LanguageSettingsView.From(overview, state.Scope, Localize);
        var enabled = LanguageSettingsEnabled;
        var cards = new List<ComposableNode>();
        if (view.Scopes.Count > 0)
            cards.Add(LanguageSettingsCard(palette, LanguageSettingsId + ".scope.group",
                LanguageScopePicker(view, enabled, palette),
                Caption(view.ScopeHint ?? string.Empty, palette, NativeLanguageSettingsAccess.ScopeHint)));

        // Under the control of the setting it is about: a change that is at the server, or one
        // that was not stored (the control shows what is stored).
        void AddStatus(List<ComposableNode> rows, string setting)
        {
            if (state.SavingAtServer == setting)
                rows.Add(new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
                {
                    Modifier.FillMaxWidth().TestTag(NativeLanguageSettingsAccess.Status),
                    new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                    Body(Localize(LanguageSettingsCoordinator.SavingKey), palette, secondary: true),
                });
            else if (state.ErrorKey is { } key && state.ErrorSetting == setting)
                rows.Add(StatusAlert(Localize(key), palette, error: true,
                    automationId: NativeLanguageSettingsAccess.Status));
        }

        // The app language: a choice of two, or the one language it can be with the reason.
        void AddAppLanguage(List<ComposableNode> rows)
        {
            const string id = NativeLanguageSettingsAccess.AppLanguage;
            if (view.AppLanguage is { } choice)
            {
                rows.Add(LanguageSettingsChoice("settings.language.app-language", id, choice, enabled, palette,
                    SetLanguageAppLanguage));
                AddMarks(rows, id, choice, enabled, palette);
            }
            else
            {
                var title = Localize("LanguageSettings_AppLanguage");
                var shown = view.AppLanguageFixed ?? string.Empty;
                rows.Add(new Column(Arrangement.SpacedBy(4))
                {
                    Modifier.FillMaxWidth(),
                    Caption(title, palette),
                    Body(shown, palette, modifier: Modifier.TestTag(NativeLanguageSettingsAccess.AppLanguageFixed)
                        .Semantics(semantics => semantics.ContentDescription($"{title}: {shown}"))),
                });
            }
            AddStatus(rows, LearnerSettings.DisplayLanguage);
            if (view.AppLanguageNotTranslated is { } reason)
                rows.Add(Caption(reason, palette, NativeLanguageSettingsAccess.AppLanguageNotTranslated));
            if (view.AppLanguageFooter is { } footer)
                rows.Add(Caption(footer, palette, NativeLanguageSettingsAccess.AppLanguageFooter));
        }

        if (view.Language is null)
        {
            if (view.EachLanguage.Count > 0)
            {
                var each = new List<ComposableNode>
                {
                    ProfileHeading(Localize(LanguageSettingsView.EachLanguageKey), palette),
                };
                foreach (var row in view.EachLanguage)
                    each.Add(LanguageSettingsLanguageRow(row, enabled, palette));
                each.Add(Caption(Localize(LanguageSettingsView.EachLanguageFooterKey), palette,
                    NativeLanguageSettingsAccess.EachLanguageFooter));
                cards.Add(LanguageSettingsCard(palette, NativeLanguageSettingsAccess.EachLanguage, [.. each]));
            }
        }
        else
        {
            var language = new List<ComposableNode>
            {
                ProfileHeading(view.LanguageTitle ?? string.Empty, palette),
            };
            foreach (var level in new[]
                     {
                         (Key: "settings.language.level.current", Id: NativeLanguageSettingsAccess.CurrentLevel,
                             Choice: view.CurrentLevel!),
                         (Key: "settings.language.level.goal", Id: NativeLanguageSettingsAccess.GoalLevel,
                             Choice: view.GoalLevel!),
                     })
            {
                var name = level.Choice.Name;
                language.Add(LanguageSettingsChoice(level.Key, level.Id, level.Choice, enabled, palette,
                    value => SetLanguageLevel(name, value)));
                AddStatus(language, name);
            }
            AddAppLanguage(language);
            cards.Add(LanguageSettingsCard(palette, LanguageSettingsId + ".levels", [.. language]));
        }

        var study = new List<ComposableNode>
        {
            ProfileHeading(Localize(LanguageSettingsView.StudyKey), palette),
            LanguageSettingsChoice("settings.language.session-length", NativeLanguageSettingsAccess.SessionLength,
                view.SessionLength, enabled, palette, value =>
                {
                    if (LearnerSettings.ParseMinutes(value) is { } minutes)
                        SetLanguageSessionMinutes(minutes);
                }),
        };
        AddMarks(study, NativeLanguageSettingsAccess.SessionLength, view.SessionLength, enabled, palette);
        AddStatus(study, LearnerSettings.SessionMinutes);
        if (view.Language is null)
            AddAppLanguage(study);
        cards.Add(LanguageSettingsCard(palette, LanguageSettingsId + ".study", [.. study]));
        return cards;
    }

    /// <summary>
    /// The scope: a segmented row named by the label above it, or a menu when the row would
    /// cut a label (many languages, a narrow list, large text).
    /// </summary>
    private ComposableNode LanguageScopePicker(LanguageSettingsView view, bool enabled, AndroidVisualPalette palette)
    {
        var options = view.Scopes.Select(scope => (scope.Value, scope.Title)).ToArray();
        var rowWidth = SettingsListWidthDp - 2 * (AndroidVisualTheme.PagePadding + AndroidVisualTheme.CardPadding);
        if (options.Length > LanguageScopeSegmentLimit
            || !NativeAdaptiveLayout.SegmentLabelsFit(rowWidth, WindowFontScale,
                [.. options.Select(option => option.Title)]))
            return MoreDropdown("settings.language.scope", NativeLanguageSettingsAccess.Scope,
                Localize(LanguageSettingsView.ScopeLabelKey), options, view.ScopeSelection,
                SelectLanguageSettingsScope, enabled, palette);
        return new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth(),
            Caption(Localize(LanguageSettingsView.ScopeLabelKey), palette),
            MoreSegments(NativeLanguageSettingsAccess.Scope, options, view.ScopeSelection,
                SelectLanguageSettingsScope, enabled, segmentTag: LanguageScopeTag),
        };
    }

    /// <summary>A segment's tag: "native.settings.language.scope.all", "...scope.korean".</summary>
    private static string LanguageScopeTag(string scope) =>
        NativeLanguageSettingsAccess.Scope + "."
        + (scope.Length == 0 ? "all" : scope.Trim().ToLowerInvariant().Replace(' ', '-'));

    private ComposableNode LanguageSettingsChoice(string key, string id, LanguageSettingsChoice choice,
        bool enabled, AndroidVisualPalette palette, Action<string> changed) =>
        MoreDropdown(key, id, choice.Title,
            choice.Options.Select(option => (option.Value, option.Title)).ToArray(),
            choice.Selected, changed, enabled, palette);

    // Under a setting: "Only for Korean" with its reset, or which languages hold their own value.
    private void AddMarks(List<ComposableNode> rows, string id, LanguageSettingsChoice choice, bool enabled,
        AndroidVisualPalette palette)
    {
        if (choice.OnlyFor is { } onlyFor)
        {
            var own = Strong(onlyFor, palette);
            own.Modifier = Modifier.TestTag(NativeLanguageSettingsAccess.Own(id));
            var title = choice.ResetTitle ?? string.Empty;
            var spoken = choice.ResetAccessibilityText ?? title;
            var name = choice.Name;
            var reset = new OutlinedButton(() => ResetLanguageSetting(name), enabled: enabled)
            {
                Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                    .TestTag(NativeLanguageSettingsAccess.Reset(id))
                    .Semantics(semantics => semantics.ContentDescription(spoken)),
                Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
            };
            reset.Add(new Text(title));
            rows.Add(own);
            rows.Add(reset);
        }
        if (choice.Note is { } note)
            rows.Add(Caption(note, palette, NativeLanguageSettingsAccess.Note(id)));
    }

    /// <summary>A study language with its current level; the row shows that language's settings.</summary>
    private ComposableNode LanguageSettingsLanguageRow(LanguageSettingsLanguageRow row, bool enabled,
        AndroidVisualPalette palette)
    {
        var language = row.Language;
        var label = string.Format(CultureInfo.CurrentCulture, "{0}, {1}", row.Title, row.Level);
        var button = new OutlinedButton(() => SelectLanguageSettingsScope(language), enabled: enabled)
        {
            Modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag(NativeLanguageSettingsAccess.LanguageRow(language))
                .Semantics(semantics => semantics.ContentDescription(label)),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
        };
        button.Add(new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            Body(row.Title, palette, modifier: Modifier.Weight(1f)),
            Body(row.Level, palette, secondary: true),
            new Icon(Icons.AutoMirrored.Default.KeyboardArrowRight, null)
            {
                Modifier = Modifier.Size(20),
                Tint = palette.SecondaryText,
            },
        });
        return button;
    }

    /// <summary>A card of the Settings list (no bottom padding: the list spaces its cards).</summary>
    private static ComposableNode LanguageSettingsCard(AndroidVisualPalette palette, string tag,
        params ComposableNode[] children)
    {
        var content = new Column(Arrangement.SpacedBy(8))
        {
            Modifier = Modifier.FillMaxWidth().Padding(AndroidVisualTheme.CardPadding),
        };
        foreach (var child in children)
            content.Add(child);
        var card = new Surface
        {
            Modifier = Modifier.FillMaxWidth().TestTag(tag),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card,
        };
        card.Add(content);
        return card;
    }
}
