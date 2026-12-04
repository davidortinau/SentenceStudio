using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace SentenceStudio.Native.iOS.Next;

internal sealed class QuizSettingsComponent(
    Func<SettingsState> readState,
    Func<string, string> text,
    Action<string> selectVoiceLanguage,
    Action<Func<QuizSettingsDraft, QuizSettingsDraft>> quizChanged,
    Action saveQuiz) : Component
{
    protected override Element Body()
    {
        var state = readState();
        return new Form("native.settings.form")
        {
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = text("Settings_VoiceQuizSection"),
            Children = state is { IsOpen: true, OwnerBlocked: false, Quiz: { } quiz }
                ? Sections(quiz, state)
                : [new Section("native.settings.quiz.unavailable.section")
                {
                    Children = [new Text("native.settings.quiz.unavailable")
                    {
                        Value = text("NativeSettings_OwnerUnavailable")
                    }]
                }],
        };
    }

    private Element[] Sections(QuizSettingsDraft quiz, SettingsState state)
    {
        var voice = new List<Element>
        {
            new Picker("native.settings.quiz.voice-language")
            {
                Title = text("Settings_LanguageLabel"),
                Options = NativeQuizSettings.Languages.Select(language =>
                    new PickerOption { Value = language, Title = LanguageName(language) }).ToArray(),
                Selection = quiz.VoiceLanguage,
                Changed = selectVoiceLanguage,
            },
        };
        if (state.VoiceLoading)
            voice.Add(new Progress("native.settings.quiz.voices.loading")
            {
                Title = text("Common_Loading")
            });
        else if (!quiz.VoiceOptions.IsDefaultOrEmpty
            || !string.IsNullOrWhiteSpace(quiz.VoiceId))
            voice.Add(new Picker("native.settings.quiz.voice")
            {
                Title = text("Settings_VoiceLabel"),
                Options = (quiz.VoiceOptions.IsDefaultOrEmpty
                        ? ImmutableArray.Create(new NativeQuizVoiceOption(
                            quiz.VoiceId, text("NativeSettings_CurrentVoice")))
                        : quiz.VoiceOptions).Select(option =>
                        new PickerOption { Value = option.Id, Title = option.Name }).ToArray(),
                Selection = quiz.VoiceId,
                Changed = value => quizChanged(draft => draft with { VoiceId = value }),
            });
        if (state.VoiceErrorKey is { } error)
            voice.Add(new Caption("native.settings.quiz.voices.error") { Value = text(error) });
        voice.Add(new VStack("native.settings.quiz.direction.group")
        {
            Children =
            [
                new Text("native.settings.quiz.direction.label")
                {
                    Value = text("Settings_PromptLanguageLabel")
                },
                new Picker("native.settings.quiz.direction")
                {
                    Title = text("Settings_PromptLanguageLabel"),
                    Style = "segmented",
                    Options =
                    [
                        new PickerOption { Value = "TargetToNative", Title = text("Settings_TargetLanguage") },
                        new PickerOption { Value = "NativeToTarget", Title = text("Settings_NativeLanguage") },
                        new PickerOption { Value = "Mixed", Title = text("Settings_Mixed") },
                    ],
                    Selection = quiz.Direction,
                    Changed = value => quizChanged(draft => draft with { Direction = value }),
                },
                new Caption("native.settings.quiz.direction.help")
                {
                    Value = text("Settings_PromptLanguageHelp")
                },
            ],
        });
        voice.Add(Switch("autoplay", "Settings_AutoplayAudio", quiz.AutoplayAudio,
            value => draft => draft with { AutoplayAudio = value }));
        voice.Add(Switch("mnemonics", "Settings_ShowMnemonics", quiz.ShowMnemonics,
            value => draft => draft with { ShowMnemonics = value }));

        var duration = string.Format(CultureInfo.CurrentCulture,
            text("Settings_AutoAdvanceDurationLabel"),
            quiz.AutoAdvanceSeconds.ToString("0.#", CultureInfo.CurrentCulture));
        var sections = new List<Element>
        {
            new Section("native.settings.quiz.section.voice") { Children = voice.ToArray() },
            new Section("native.settings.quiz.section.modalities")
            {
                HeaderColorLight = NextRoles.Text,
                HeaderColorDark = NextRoles.Text,
                Title = text("Settings_PromptModalitiesLabel"),
                Children =
                [
                    Switch("text", "Settings_TextModality", quiz.TextPrompt,
                        value => draft => draft with { TextPrompt = value }),
                    Switch("audio", "Settings_AudioModality", quiz.AudioPrompt,
                        value => draft => draft with { AudioPrompt = value }),
                    Switch("photo", "Settings_PhotoModality", quiz.PhotoPrompt,
                        value => draft => draft with { PhotoPrompt = value }),
                    new Caption("native.settings.quiz.modalities.help")
                    {
                        Value = text("Settings_ModalitiesHelp")
                    },
                ],
            },
            new Section("native.settings.quiz.section.save")
            {
                Children =
                [
                    new VStack("native.settings.quiz.duration.group")
                    {
                        Children =
                        [
                            new Text("native.settings.quiz.duration.label") { Value = duration },
                            new Slider("native.settings.quiz.duration")
                            {
                                Title = duration, Minimum = 1, Maximum = 10,
                                Step = 0.5,
                                Value = quiz.AutoAdvanceSeconds,
                                Changed = raw => quizChanged(draft => draft with
                                {
                                    AutoAdvanceSeconds = QuizSettingsDraft.SnapDuration(raw)
                                }),
                            },
                        ],
                    },
                    new ActionButton("native.settings.quiz.save")
                    {
                        Title = text("Settings_SavePreferences"),
                        Symbol = "checkmark.circle",
                        IsEnabled = !state.VoiceLoading,
                        Action = saveQuiz,
                    },
                ],
            },
        };
        if (state.FeedbackKey is { } feedback)
            sections.Add(new Section("native.settings.quiz.section.feedback")
            {
                Children = [new Text("native.settings.quiz.feedback") { Value = text(feedback) }]
            });
        return sections.ToArray();
    }

    private Toggle Switch(string key, string titleKey, bool isOn,
        Func<bool, Func<QuizSettingsDraft, QuizSettingsDraft>> change) =>
        new($"native.settings.quiz.{key}")
        {
            Title = text(titleKey), IsOn = isOn,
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
