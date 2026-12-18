using System.Globalization;
using AndroidX.Compose;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The cards of the Languages page (docs/settings-by-language.md, "Native heads: quiz and
/// voice"): the Language row when the learner studies two or more languages, the settings of
/// All languages or of one language, and the voices. What they hold is the shared
/// <see cref="LanguageSettingsView"/> and <see cref="LanguageVoicesState"/>, as on iOS
/// (LanguageSettingsSections); each control saves as it changes.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const string LanguageSettingsId = "native.settings.language";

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
                LanguageScopeMenu("settings.language.scope", NativeLanguageSettingsAccess.Scope, view.Scopes,
                    view.ScopeSelection, enabled, palette),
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

        // The voice of the language shown; in All languages, the voice of the learner's own
        // language; both for a learner of one language. No row for a language without voices.
        var voices = new List<ComposableNode>();
        foreach (var row in LanguageVoices.Rows)
            AddVoice(voices, row, enabled, palette);
        if (voices.Count > 0)
        {
            AddStatus(voices, LearnerSettings.Voice);
            cards.Add(LanguageSettingsCard(palette, LanguageSettingsId + ".voices", [.. voices]));
        }
        return cards;
    }

    // A language's voice: its choices once they were read, a progress row until then.
    private void AddVoice(List<ComposableNode> rows, LanguageVoiceRow row, bool enabled,
        AndroidVisualPalette palette)
    {
        var language = row.Language;
        var title = row.Title(Localize);
        if (row.IsLoading)
            rows.Add(new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(NativeLanguageVoicesAccess.Loading(language))
                    .Semantics(semantics => semantics.ContentDescription($"{title}: {Localize("Common_Loading")}")),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                Body(title, palette, secondary: true),
            });
        else if (row.Choices(Localize) is { Count: > 0 } choices)
            rows.Add(MoreDropdown("settings.language.voice." + language, NativeLanguageVoicesAccess.Voice(language),
                title, choices.Select(choice => (choice.Value, choice.Title)).ToArray(), row.Selected,
                voice => SetLanguageVoice(language, voice), enabled, palette));
        if (row.ErrorKey is { } error)
            rows.Add(Caption(Localize(error), palette, NativeLanguageVoicesAccess.Error(language)));
    }

    /// <summary>
    /// The Language row of the Languages page and of the Quiz page: All languages, then each
    /// study language, as a menu, which shows every name whole at any text size.
    /// </summary>
    private ComposableNode LanguageScopeMenu(string key, string tag, IReadOnlyList<LanguageSettingsOption> scopes,
        string selection, bool enabled, AndroidVisualPalette palette) =>
        MoreDropdown(key, tag, Localize(LanguageSettingsView.ScopeMenuLabelKey),
            LanguageSettingsView.ScopeMenu(scopes, Localize).Select(scope => (scope.Value, scope.Title)).ToArray(),
            selection, SelectLanguageSettingsScope, enabled, palette);

    private ComposableNode LanguageSettingsChoice(string key, string id, LanguageSettingsChoice choice,
        bool enabled, AndroidVisualPalette palette, Action<string> changed) =>
        MoreDropdown(key, id, choice.Title,
            choice.Options.Select(option => (option.Value, option.Title)).ToArray(),
            choice.Selected, changed, enabled, palette);

    private void AddMarks(List<ComposableNode> rows, string id, LanguageSettingsChoice choice, bool enabled,
        AndroidVisualPalette palette) =>
        AddMarks(rows, id,
            new(choice.Name, choice.OnlyFor, choice.ResetTitle, choice.ResetAccessibilityText, choice.Note),
            enabled, palette, () => ResetLanguageSetting(choice.Name));

    /// <summary>
    /// Under the control <paramref name="id"/>: "Only for Korean" with its reset, or which
    /// languages hold their own value. The Quiz page draws its marks with it too.
    /// </summary>
    private static void AddMarks(List<ComposableNode> rows, string id, LanguageSettingsMark? mark, bool enabled,
        AndroidVisualPalette palette, Action resetSetting)
    {
        if (mark?.OnlyFor is { } onlyFor)
        {
            var own = Strong(onlyFor, palette);
            own.Modifier = Modifier.TestTag(NativeLanguageSettingsAccess.Own(id));
            var title = mark.ResetTitle ?? string.Empty;
            // The reset names its setting to TalkBack: several are on the page.
            var spoken = mark.ResetAccessibilityText ?? title;
            var reset = new OutlinedButton(resetSetting, enabled: enabled)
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
        if (mark?.Note is { } note)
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
