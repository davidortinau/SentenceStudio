using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Settings;

/// <summary>
/// Settings by language (docs/settings-by-language.md), the sections at the top of the Settings
/// list: the scope picker when the learner studies two or more languages, then the settings of
/// All languages or of one language. What they hold is the shared
/// <see cref="LanguageSettingsView"/>; each control saves as it changes.
/// </summary>
internal static class LanguageSettingsSections
{
    private const string Id = "native.settings.language";

    internal static Element[] Build(AppController controller)
    {
        var text = AppController.Text;
        var style = controller.Style;
        var state = controller.LanguageSettings;
        switch (state.Phase)
        {
            case LanguageSettingsPhase.Closed:
                return [];
            case LanguageSettingsPhase.Loading:
                return [new Section(Id + ".loading.section")
                {
                    Children = [new Progress(NativeLanguageSettingsAccess.Status)
                    {
                        Title = string.Empty, AccessibilityText = text("Common_Loading"),
                    }],
                }];
            case LanguageSettingsPhase.LoadError:
                return [new Section(Id + ".unavailable.section")
                {
                    Children =
                    [
                        style.InlineMessage(NativeLanguageSettingsAccess.Status,
                            text(LanguageSettingsCoordinator.LoadFailedKey), NativeMessageKind.Error, text, compact: true),
                        new ActionButton(NativeLanguageSettingsAccess.Retry)
                        {
                            Title = text(NativeText.Retry),
                            Action = controller.RetryLanguageSettings,
                        },
                    ],
                }];
        }
        if (state.Overview is not { } overview)
            return [];

        var view = LanguageSettingsView.From(overview, state.Scope, text);
        // Off while a change is being stored, and while another action runs (a profile save
        // sends the same columns).
        var enabled = !state.IsSaving && !controller.IsBusy;
        var sections = new List<Element>();
        if (view.Scopes.Count > 0)
            sections.Add(new Section(Id + ".scope.section")
            {
                Children = [new Surface(Id + ".scope.group")
                {
                    Spacing = LayoutMetrics.ItemGap,
                    FlexibleWidth = true,
                    Children =
                    [
                        new Picker(NativeLanguageSettingsAccess.Scope)
                        {
                            SystemFont = true,
                            Title = text(LanguageSettingsView.ScopeLabelKey),
                            // The segmented style hides the title; the segments are named by it.
                            AccessibilityText = text(LanguageSettingsView.ScopeLabelKey),
                            Style = "segmented",
                            IsEnabled = enabled,
                            Options = Options(view.Scopes),
                            Selection = view.ScopeSelection,
                            Changed = controller.SelectLanguageSettingsScope,
                        },
                        style.Text(NativeLanguageSettingsAccess.ScopeHint, view.ScopeHint ?? string.Empty,
                            TextRole.Caption1, AppTextTone.Secondary),
                    ],
                }],
            });

        // Above the section of the setting it is about: a change that is at the server, or one
        // that was not stored (its control shows what is stored). The inline message has no row
        // behind it, so it is a section of its own.
        void AddStatus(params string[] settings)
        {
            if (state.SavingAtServer is { } saving && settings.Contains(saving))
                sections.Add(new Section(Id + ".saving.section")
                {
                    Children = [new Progress(NativeLanguageSettingsAccess.Status)
                    {
                        Title = string.Empty, AccessibilityText = text(LanguageSettingsCoordinator.SavingKey),
                    }],
                });
            else if (state.ErrorKey is { } key && state.ErrorSetting is { } failed && settings.Contains(failed))
                sections.Add(new Section(Id + ".failed.section")
                {
                    Children = [style.InlineMessage(NativeLanguageSettingsAccess.Status, text(key),
                        NativeMessageKind.Error, text, compact: true)],
                });
        }

        if (view.Language is null)
        {
            if (view.EachLanguage.Count > 0)
                sections.Add(new Section(Id + ".each.section")
                {
                    HeaderColorLight = AppColors.Text.Light,
                    HeaderColorDark = AppColors.Text.Dark,
                    Title = text(LanguageSettingsView.EachLanguageKey),
                    Children =
                    [
                        .. view.EachLanguage.Select(row => LanguageRow(controller, row, enabled)),
                        style.Text(NativeLanguageSettingsAccess.EachLanguageFooter,
                            text(LanguageSettingsView.EachLanguageFooterKey), TextRole.Caption1, AppTextTone.Secondary),
                    ],
                });
        }
        else
        {
            var language = new List<Element>();
            foreach (var level in new[] { (Id: NativeLanguageSettingsAccess.CurrentLevel, Choice: view.CurrentLevel!),
                         (Id: NativeLanguageSettingsAccess.GoalLevel, Choice: view.GoalLevel!) })
            {
                var name = level.Choice.Name;
                language.Add(Choice(level.Id, level.Choice, enabled,
                    value => controller.SetLanguageLevel(name, value)));
            }
            language.AddRange(AppLanguage(controller, view, enabled));
            AddStatus(LearnerSettings.CurrentLevel, LearnerSettings.GoalLevel, LearnerSettings.DisplayLanguage);
            sections.Add(new Section(Id + ".levels.section")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = view.LanguageTitle ?? string.Empty,
                Children = [.. language],
            });
        }

        var study = new List<Element>();
        study.Add(Choice(NativeLanguageSettingsAccess.SessionLength, view.SessionLength, enabled, value =>
        {
            if (LearnerSettings.ParseMinutes(value) is { } minutes)
                controller.SetLanguageSessionMinutes(minutes);
        }));
        study.AddRange(Marks(controller, NativeLanguageSettingsAccess.SessionLength, view.SessionLength, enabled));
        if (view.Language is null)
            study.AddRange(AppLanguage(controller, view, enabled));
        if (view.Language is null)
            AddStatus(LearnerSettings.SessionMinutes, LearnerSettings.DisplayLanguage);
        else
            AddStatus(LearnerSettings.SessionMinutes);
        sections.Add(new Section(Id + ".study.section")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text(LanguageSettingsView.StudyKey),
            Children = [.. study],
        });
        return [.. sections];
    }

    // The app language: a choice of two, or the one language it can be with the reason.
    private static IEnumerable<Element> AppLanguage(AppController controller, LanguageSettingsView view,
        bool enabled)
    {
        var text = AppController.Text;
        var style = controller.Style;
        const string id = NativeLanguageSettingsAccess.AppLanguage;
        if (view.AppLanguage is { } choice)
        {
            yield return Choice(id, choice, enabled, controller.SetLanguageAppLanguage);
            foreach (var mark in Marks(controller, id, choice, enabled))
                yield return mark;
        }
        else
        {
            yield return new LabeledContent(id + ".row")
            {
                Title = text("LanguageSettings_AppLanguage"),
                Children = [new Text(NativeLanguageSettingsAccess.AppLanguageFixed) { Value = view.AppLanguageFixed ?? string.Empty }],
            };
        }
        if (view.AppLanguageNotTranslated is { } reason)
            yield return style.Text(NativeLanguageSettingsAccess.AppLanguageNotTranslated, reason, TextRole.Caption1, AppTextTone.Secondary);
        if (view.AppLanguageFooter is { } footer)
            yield return style.Text(NativeLanguageSettingsAccess.AppLanguageFooter, footer, TextRole.Caption1,
                AppTextTone.Secondary);
    }

    private static IEnumerable<Element> Marks(AppController controller, string id, LanguageSettingsChoice choice,
        bool enabled) =>
        Marks(controller.Style, id,
            new(choice.Name, choice.OnlyFor, choice.ResetTitle, choice.ResetAccessibilityText, choice.Note),
            enabled, () => controller.ResetLanguageSetting(choice.Name));

    /// <summary>
    /// Under the control <paramref name="id"/>: "Only for Korean" with its reset, or which
    /// languages hold their own value. The Voice and Quiz page draws its marks with it too.
    /// </summary>
    internal static IEnumerable<Element> Marks(AppStyle style, string id, LanguageSettingsMark? mark,
        bool enabled, Action reset)
    {
        if (mark?.OnlyFor is { } onlyFor)
        {
            yield return style.Text(NativeLanguageSettingsAccess.Own(id), onlyFor, TextRole.Caption1, strong: true);
            yield return new ActionButton(NativeLanguageSettingsAccess.Reset(id))
            {
                Title = mark.ResetTitle ?? string.Empty,
                AccessibilityText = mark.ResetAccessibilityText ?? string.Empty,
                IsEnabled = enabled,
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                Action = reset,
            };
        }
        if (mark?.Note is { } note)
            yield return style.Text(NativeLanguageSettingsAccess.Note(id), note, TextRole.Caption1,
                AppTextTone.Secondary);
    }

    private static Picker Choice(string id, LanguageSettingsChoice choice, bool enabled, Action<string> changed) =>
        new(id)
        {
            SystemFont = true,
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            Title = choice.Title,
            Style = "menu",
            IsEnabled = enabled,
            Options = Options(choice.Options),
            Selection = choice.Selected,
            Changed = changed,
        };

    internal static PickerOption[] Options(IReadOnlyList<LanguageSettingsOption> options) =>
        [.. options.Select(option => new PickerOption { Value = option.Value, Title = option.Title })];

    // A study language with its current level; the row shows that language's settings.
    private static ActionButton LanguageRow(AppController controller, LanguageSettingsLanguageRow row, bool enabled)
    {
        var style = controller.Style;
        var id = NativeLanguageSettingsAccess.LanguageRow(row.Language);
        return new ActionButton(id)
        {
            IsEnabled = enabled,
            AccessibilityText = string.Format(CultureInfo.CurrentCulture, "{0}, {1}", row.Title, row.Level),
            Action = () => controller.SelectLanguageSettingsScope(row.Language),
            Children = [new Surface(id + ".label")
            {
                Axis = "horizontal",
                Spacing = 12,
                Alignment = "center",
                Children =
                [
                    new Surface(id + ".titlebox")
                    {
                        Alignment = "leading",
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        LayoutPriority = 1,
                        Children = [style.Text(id + ".title", row.Title, TextRole.Body1)],
                    },
                    style.Text(id + ".level", row.Level, TextRole.Body1, AppTextTone.Secondary, lineLimit: 1),
                ],
            }],
        };
    }
}
