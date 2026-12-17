using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Settings;

/// <summary>
/// The Voice and Quiz page. Its values are the learner's settings for the scope of the picker
/// at its top (docs/settings-by-language.md, "Quiz and voice"), the same scope as the Settings
/// list's picker; each control stores as it changes.
/// </summary>
/// <param name="readEnabled">False while another action or a Settings list change is running.</param>
internal sealed class QuizSettingsComponent(
    Func<AppStyle> readStyle,
    Func<SettingsState> readState,
    Func<string, string> text,
    Func<bool> readEnabled,
    Action<string> selectScope,
    Action<string> selectVoiceLanguage,
    Action<Func<QuizSettingsDraft, QuizSettingsDraft>> quizChanged,
    Action<string> resetSetting,
    Action retry,
    Action saveQuiz,
    Action<long> dismissNotice) : Component
{
    protected override Element Body()
    {
        var state = readState();
        // Source SettingsView.Form (NativeForm.Page): the page container is native.settings.screen
        // around the native.settings.form list.
        var page = new Surface("native.settings.screen")
        {
            FlexibleWidth = true,
            FlexibleHeight = true,
            Children = [Form(state)],
        };
        // A store that did not take is also said over the top, where it is on screen whichever
        // row was changed; the toast also posts it to VoiceOver (issue 615).
        return readStyle().MessageToast("native.settings.quiz.toast", state.Notice, dismissNotice, page);
    }

    private Form Form(SettingsState state) => new("native.settings.form")
        {
            TitleDisplayMode = "inline",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Title = text("Settings_VoiceQuizSection"),
            Children = PageSections(state),
        };

    /// <summary>The page's sections, so a host can show them inside another settings form.</summary>
    internal Element[] PageSections() => PageSections(readState());

    private Element[] PageSections(SettingsState state) =>
        state is { IsOpen: true, OwnerBlocked: false, Quiz: { } quiz }
            ? Sections(quiz, state)
            // Source SettingsView.OwnerUnavailable: the error Notice.
            : [new Section("native.settings.owner-unavailable.section")
            {
                Children = [readStyle().InlineMessage("native.settings.owner-unavailable",
                    text("NativeSettings_OwnerUnavailable"), NativeMessageKind.Error, text, compact: true)]
            }];

    private Element[] Sections(QuizSettingsDraft quiz, SettingsState state)
    {
        var style = readStyle();
        // Without the learner's settings the page shows what this device holds and takes no
        // change: it says that they are being read, or that they could not be.
        var view = state.Overview is { } overview ? QuizSettingsView.From(overview, state.Scope, text) : null;
        var enabled = view is not null && readEnabled();
        // Under a quiz control: "Only for Korean" with its reset, or which languages hold their own.
        IEnumerable<Element> Marks(string name) => LanguageSettingsSections.Marks(
            style, NativeQuizSettingsAccess.Control(name), view?.Mark(name), enabled, () => resetSetting(name));
        // Source: the help and error lines are themed Caption1 text in the secondary tone.
        StyledText Help(string key, string value) =>
            style.Text(key, value, TextRole.Caption1, AppTextTone.Secondary);
        // The message sits in the section of the control that was changed (issue 615): below Save
        // Preferences it is off screen on a phone. It follows the control's own row, before any
        // help line: a help line is several screen heights at large text sizes.
        StyledText Feedback() => style.Text("native.settings.quiz.feedback", text(state.FeedbackKey!),
            TextRole.Body2, AppTextTone.Secondary);
        var voice = new List<Element>();
        if (state.HasFeedbackAt(SettingsFeedbackPlace.Top))
            voice.Add(Feedback());
        // A voice belongs to one language: a language shown by itself has its own voice only.
        if (state.Scope is null && quiz.VoiceLanguage.Length > 0)
            voice.Add(new Picker("native.settings.quiz.voice-language")
            {
                SystemFont = true,
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                Title = text("Settings_LanguageLabel"),
                IsEnabled = enabled,
                Options = NativeQuizSettings.Languages.Select(language =>
                    new PickerOption { Value = language, Title = LanguageName(language) }).ToArray(),
                Selection = quiz.VoiceLanguage,
                Changed = selectVoiceLanguage,
            });
        if (state.VoiceLoading)
            voice.Add(new Progress("native.settings.quiz.voices.loading")
            {
                Title = string.Empty,
                AccessibilityText = text("Common_Loading"),
            });
        else if (!quiz.VoiceOptions.IsDefaultOrEmpty
            || !string.IsNullOrWhiteSpace(quiz.VoiceId))
            voice.Add(new Picker("native.settings.quiz.voice")
            {
                SystemFont = true,
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                Title = text("Settings_VoiceLabel"),
                IsEnabled = enabled,
                Options = (quiz.VoiceOptions.IsDefaultOrEmpty
                        ? ImmutableArray.Create(new NativeQuizVoiceOption(
                            quiz.VoiceId, text("NativeSettings_CurrentVoice")))
                        : quiz.VoiceOptions).Select(option =>
                        new PickerOption { Value = option.Id, Title = option.Name }).ToArray(),
                Selection = quiz.VoiceId,
                Changed = value => quizChanged(draft => draft with { VoiceId = value }),
            });
        if (state.VoiceErrorKey is { } error)
            voice.Add(Help("native.settings.quiz.voices.error", text(error)));
        // Source: a flexible-width VStack, the item gap between label, segments and help.
        voice.Add(new Surface("native.settings.quiz.direction.group")
        {
            Spacing = LayoutMetrics.ItemGap,
            FlexibleWidth = true,
            Children =
            [
                style.Text("native.settings.quiz.direction.label", text("Settings_PromptLanguageLabel"),
                    TextRole.Body1),
                new Picker("native.settings.quiz.direction")
                {
                    SystemFont = true,
                    Title = text("Settings_PromptLanguageLabel"),
                    // Source Picker title: the segments are named by the label (segmented hides it).
                    AccessibilityText = text("Settings_PromptLanguageLabel"),
                    Style = "segmented",
                    IsEnabled = enabled,
                    Options =
                    [
                        new PickerOption { Value = "TargetToNative", Title = text("Settings_TargetLanguage") },
                        new PickerOption { Value = "NativeToTarget", Title = text("Settings_NativeLanguage") },
                        new PickerOption { Value = "Mixed", Title = text("Settings_Mixed") },
                    ],
                    Selection = quiz.Direction,
                    Changed = value => quizChanged(draft => draft with { Direction = value }),
                },
                .. state.HasFeedbackAt(SettingsFeedbackPlace.Direction)
                    ? new Element[] { Feedback() } : [],
                .. Marks(LearnerSettings.QuizDirection),
                Help("native.settings.quiz.direction.help", text("Settings_PromptLanguageHelp")),
            ],
        });
        voice.Add(Switch(LearnerSettings.QuizAutoplayWord, quiz.AutoplayAudio, enabled,
            value => draft => draft with { AutoplayAudio = value }));
        voice.AddRange(Marks(LearnerSettings.QuizAutoplayWord));
        voice.Add(Switch(LearnerSettings.QuizMnemonic, quiz.ShowMnemonics, enabled,
            value => draft => draft with { ShowMnemonics = value }));
        voice.AddRange(Marks(LearnerSettings.QuizMnemonic));
        voice.Add(Switch(LearnerSettings.QuizChoicesHidden, quiz.HideChoices, enabled,
            value => draft => draft with { HideChoices = value }));
        voice.AddRange(Marks(LearnerSettings.QuizChoicesHidden));
        if (quiz.HideChoices)
            voice.Add(new Surface("native.settings.quiz.hide-choices-delay.group")
            {
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                Children =
                [
                    style.Text("native.settings.quiz.hide-choices-delay.label",
                        text("Settings_HideQuizChoicesDelayLabel"), TextRole.Body1),
                    new Picker("native.settings.quiz.hide-choices-delay")
                    {
                        SystemFont = true,
                        Title = text("Settings_HideQuizChoicesDelayLabel"),
                        AccessibilityText = text("Settings_HideQuizChoicesDelayLabel"),
                        Style = "segmented",
                        IsEnabled = enabled,
                        Options = SentenceStudio.Services.VocabularyQuizPreferences.ApprovedRevealDelaysMs.Select(ms =>
                            new PickerOption
                            {
                                Value = ms.ToString(CultureInfo.InvariantCulture),
                                Title = ms == 0
                                    ? text("Settings_HideQuizChoicesDelayTapOnly")
                                    : string.Format(CultureInfo.CurrentCulture,
                                        text("Settings_HideQuizChoicesDelaySeconds"), ms / 1000),
                            }).ToArray(),
                        Selection = quiz.HideChoicesRevealDelayMs.ToString(CultureInfo.InvariantCulture),
                        Changed = value => quizChanged(draft => draft with
                        {
                            HideChoicesRevealDelayMs = int.Parse(value, CultureInfo.InvariantCulture)
                        }),
                    },
                    .. Marks(LearnerSettings.QuizChoicesRevealMs),
                ],
            });
        voice.Add(Switch(LearnerSettings.ReferenceTranslationsHidden, quiz.HideReferenceTranslations, enabled,
            value => draft => draft with { HideReferenceTranslations = value }));
        voice.AddRange(Marks(LearnerSettings.ReferenceTranslationsHidden));
        // The switches' own message stays after the toast over the top has gone.
        if (state.HasFeedbackAt(SettingsFeedbackPlace.Toggles))
            voice.Add(Feedback());

        var duration = string.Format(CultureInfo.CurrentCulture,
            text("Settings_AutoAdvanceDurationLabel"),
            quiz.AutoAdvanceSeconds.ToString("0.#", CultureInfo.CurrentCulture));
        var sections = new List<Element>();
        if (state.IsLoading)
            sections.Add(new Section("native.settings.quiz.section.loading")
            {
                Children = [new Progress(NativeQuizSettingsAccess.Status)
                {
                    Title = string.Empty, AccessibilityText = text("Common_Loading"),
                }],
            });
        else if (state.LoadFailed)
            sections.Add(new Section("native.settings.quiz.section.unavailable")
            {
                Children =
                [
                    style.InlineMessage(NativeQuizSettingsAccess.Status,
                        text(LanguageSettingsCoordinator.LoadFailedKey), NativeMessageKind.Error, text, compact: true),
                    new ActionButton(NativeQuizSettingsAccess.Retry)
                    {
                        Title = text(NativeText.Retry),
                        Action = retry,
                    },
                ],
            });
        // The picker of the Settings list, here too: the page's values are that scope's.
        if (view is { Scopes.Count: > 0 })
            sections.Add(new Section("native.settings.quiz.section.scope")
            {
                Children = [new Surface(NativeQuizSettingsAccess.Scope + ".group")
                {
                    Spacing = LayoutMetrics.ItemGap,
                    FlexibleWidth = true,
                    Children =
                    [
                        new Picker(NativeQuizSettingsAccess.Scope)
                        {
                            SystemFont = true,
                            Title = text(LanguageSettingsView.ScopeLabelKey),
                            // The segmented style hides the title; the segments are named by it.
                            AccessibilityText = text(LanguageSettingsView.ScopeLabelKey),
                            Style = "segmented",
                            IsEnabled = enabled,
                            Options = LanguageSettingsSections.Options(view.Scopes),
                            Selection = view.ScopeSelection,
                            Changed = selectScope,
                        },
                        style.Text(NativeQuizSettingsAccess.ScopeHint, view.ScopeHint ?? string.Empty,
                            TextRole.Caption1, AppTextTone.Secondary),
                    ],
                }],
            });
        sections.AddRange(
        [
            new Section("native.settings.quiz.section.voice") { Children = voice.ToArray() },
            new Section("native.settings.quiz.section.modalities")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = text("Settings_PromptModalitiesLabel"),
                Children =
                [
                    Switch(LearnerSettings.QuizPromptText, quiz.TextPrompt, enabled,
                        value => draft => draft with { TextPrompt = value }),
                    .. Marks(LearnerSettings.QuizPromptText),
                    Switch(LearnerSettings.QuizPromptAudio, quiz.AudioPrompt, enabled,
                        value => draft => draft with { AudioPrompt = value }),
                    .. Marks(LearnerSettings.QuizPromptAudio),
                    Switch(LearnerSettings.QuizPromptPhoto, quiz.PhotoPrompt, enabled,
                        value => draft => draft with { PhotoPrompt = value }),
                    .. Marks(LearnerSettings.QuizPromptPhoto),
                    .. state.HasFeedbackAt(SettingsFeedbackPlace.Modalities)
                        ? new Element[] { Feedback() } : [],
                    Help("native.settings.quiz.modalities.help", text("Settings_ModalitiesHelp")),
                ],
            },
            new Section("native.settings.quiz.section.save")
            {
                Children =
                [
                    new Surface("native.settings.quiz.duration.group")
                    {
                        Spacing = LayoutMetrics.ItemGap,
                        FlexibleWidth = true,
                        Children =
                        [
                            style.Text("native.settings.quiz.duration.label", duration, TextRole.Body1),
                            new Slider("native.settings.quiz.duration")
                            {
                                // Source QuizSettingsView.cs:101-108: the title and the one spoken
                                // name are the duration.
                                // A macOS Slider shows its title as a row label; the text row above already shows it.
                                Title = OperatingSystem.IsMacOS() ? string.Empty : duration, AccessibilityText = duration,
                                Minimum = 1, Maximum = 10,
                                IsEnabled = enabled,
                                // No Step: the source slider is continuous (no tick marks);
                                // SnapDuration snaps the value.
                                Value = quiz.AutoAdvanceSeconds,
                                Changed = raw => quizChanged(draft => draft with
                                {
                                    AutoAdvanceSeconds = QuizSettingsDraft.SnapDuration(raw)
                                }),
                            },
                            .. Marks(LearnerSettings.QuizAdvanceMs),
                        ],
                    },
                    // Source NativeForm.Action (NativeForm.cs:126-128): Primary tint and foreground.
                    ProfileComponent.FormButton("native.settings.quiz.save", text("Settings_SavePreferences"),
                        "checkmark.circle", string.Empty, AppColors.PrimaryText.Light, AppColors.PrimaryText.Dark,
                        enabled && !state.VoiceLoading, saveQuiz),
                    .. state.HasFeedbackAt(SettingsFeedbackPlace.Save)
                        ? new Element[] { Feedback() } : [],
                ],
            },
        ]);
        return sections.ToArray();
    }

    // The switch of a quiz setting, by the setting's name.
    private Toggle Switch(string name, bool isOn, bool enabled,
        Func<bool, Func<QuizSettingsDraft, QuizSettingsDraft>> change) =>
        new(NativeQuizSettingsAccess.Control(name))
        {
            SystemFont = true,
            TintLight = AppColors.SwitchTrack.Light,
            TintDark = AppColors.SwitchTrack.Dark,
            Title = text(QuizSettingsView.TitleKey(name)), IsOn = isOn,
            IsEnabled = enabled,
            Changed = value => quizChanged(change(value)),
        };

    private string LanguageName(string language) => text(language switch
    {
        "Korean" => "NativeVocabQuiz_Language_Korean",
        "English" => "NativeVocabQuiz_Language_English",
        "French" => "NativeVocabQuiz_Language_French",
        "German" => "NativeVocabQuiz_Language_German",
        "Spanish" => "NativeVocabQuiz_Language_Spanish",
        _ => throw new ArgumentOutOfRangeException(nameof(language))
    });
}
