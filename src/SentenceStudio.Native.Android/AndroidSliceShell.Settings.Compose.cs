using System.Globalization;
using AndroidX.Compose;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Quiz page (docs/settings-by-language.md, "Native heads: quiz and voice"; iOS
/// QuizSettingsComponent): the learner's quiz settings for the language of the Language row at
/// its top, the same choice as on the Languages page. Prompt direction, autoplay, mnemonics,
/// hidden choices with their reveal delay, hidden translations, prompt modalities and the
/// approved 1-10 s auto-advance in 0.5 s steps (AF-Q14, AF-Q15); each control stores as it
/// changes through the shared SettingsCoordinator. The voices are on the Languages page.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private IReadOnlyList<ComposableNode> QuizSettingsCards(
        SettingsState state, QuizSettingsDraft quiz, AndroidVisualPalette palette)
    {
        // Without the learner's settings the page shows what this device holds and takes no
        // change: it says that they are being read, or that they could not be.
        var view = state.Overview is { } overview ? QuizSettingsView.From(overview, state.Scope, Localize) : null;
        var enabled = view is not null && QuizSettingsEnabled;
        var cards = new List<ComposableNode>();
        if (state.IsLoading)
            cards.Add(LanguageSettingsCard(palette, "native.settings.quiz.loading",
                new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
                {
                    Modifier.FillMaxWidth().TestTag(NativeQuizSettingsAccess.Status),
                    new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                    Body(Localize("Common_Loading"), palette, secondary: true),
                }));
        else if (state.LoadFailed)
            cards.Add(LanguageSettingsCard(palette, "native.settings.quiz.unavailable",
                StatusAlert(Localize(LanguageSettingsCoordinator.LoadFailedKey), palette, error: true,
                    automationId: NativeQuizSettingsAccess.Status),
                Action(Localize(NativeText.Retry), NativeQuizSettingsAccess.Retry,
                    () => Publish(OpenLanguageSettings), enabled: true, primary: false)));
        // The Language row of the Languages page, here too: the page's values are that scope's.
        if (view is { Scopes.Count: > 0 })
            cards.Add(LanguageSettingsCard(palette, "native.settings.quiz.scope.group",
                LanguageScopeMenu("settings.quiz.scope", NativeQuizSettingsAccess.Scope, view.Scopes,
                    view.ScopeSelection, enabled, palette),
                Caption(view.ScopeHint ?? string.Empty, palette, NativeQuizSettingsAccess.ScopeHint)));

        // The message sits beside the control that was changed (issue 615): at the page's end it
        // is off screen on a phone.
        ComposableNode Feedback() => Body(Localize(state.FeedbackKey!), palette, secondary: true,
            modifier: Modifier.TestTag("native.settings.quiz.feedback"));
        var rows = new List<ComposableNode>();
        // Under a quiz control: "Only for Korean" with its reset, or which languages hold their own.
        void Marks(string name) => AddMarks(rows, NativeQuizSettingsAccess.Control(name), view?.Mark(name),
            enabled, palette, () => ResetQuizSetting(name));
        // The switch of a quiz setting, by the setting's name.
        void Switch(string name, bool value, Func<bool, Func<QuizSettingsDraft, QuizSettingsDraft>> change)
        {
            rows.Add(SettingSwitch(Localize(QuizSettingsView.TitleKey(name)), NativeQuizSettingsAccess.Control(name),
                value, chosen => EditQuizSettings(change(chosen)), enabled, palette));
            Marks(name);
        }

        if (state.HasFeedbackAt(SettingsFeedbackPlace.Top))
            rows.Add(Feedback());
        // No heading: the page's title bar names it.
        rows.Add(Strong(Localize(QuizSettingsView.TitleKey(LearnerSettings.QuizDirection)), palette));
        rows.Add(MoreSegments(NativeQuizSettingsAccess.Control(LearnerSettings.QuizDirection),
            [
                ("TargetToNative", Localize("Settings_TargetLanguage")),
                ("NativeToTarget", Localize("Settings_NativeLanguage")),
                ("Mixed", Localize("Settings_Mixed")),
            ], quiz.Direction,
            value => EditQuizSettings(draft => draft with { Direction = value }), enabled));
        if (state.HasFeedbackAt(SettingsFeedbackPlace.Direction))
            rows.Add(Feedback());
        Marks(LearnerSettings.QuizDirection);
        rows.Add(Caption(Localize("Settings_PromptLanguageHelp"), palette));
        Switch(LearnerSettings.QuizAutoplayWord, quiz.AutoplayAudio,
            value => draft => draft with { AutoplayAudio = value });
        Switch(LearnerSettings.QuizMnemonic, quiz.ShowMnemonics,
            value => draft => draft with { ShowMnemonics = value });
        Switch(LearnerSettings.QuizChoicesHidden, quiz.HideChoices,
            value => draft => draft with { HideChoices = value });
        // Issue 789, as iOS: how long hidden options wait before they show themselves.
        if (quiz.HideChoices)
        {
            var delayLabel = Localize(QuizSettingsView.TitleKey(LearnerSettings.QuizChoicesRevealMs));
            rows.Add(Strong(delayLabel, palette));
            rows.Add(MoreSegments(NativeQuizSettingsAccess.Control(LearnerSettings.QuizChoicesRevealMs),
                LearnerSettings.QuizChoicesRevealDelaysMs.Select(ms => (
                    ms.ToString(CultureInfo.InvariantCulture),
                    ms == 0
                        ? Localize("Settings_HideQuizChoicesDelayTapOnly")
                        : string.Format(CultureInfo.CurrentCulture,
                            Localize("Settings_HideQuizChoicesDelaySeconds"), ms / 1000))).ToArray(),
                quiz.HideChoicesRevealDelayMs.ToString(CultureInfo.InvariantCulture),
                value => EditQuizSettings(draft => draft with
                {
                    HideChoicesRevealDelayMs = int.Parse(value, CultureInfo.InvariantCulture)
                }), enabled));
            Marks(LearnerSettings.QuizChoicesRevealMs);
        }
        Switch(LearnerSettings.ReferenceTranslationsHidden, quiz.HideReferenceTranslations,
            value => draft => draft with { HideReferenceTranslations = value });
        if (state.HasFeedbackAt(SettingsFeedbackPlace.Toggles))
            rows.Add(Feedback());
        rows.Add(Strong(Localize("Settings_PromptModalitiesLabel"), palette));
        Switch(LearnerSettings.QuizPromptText, quiz.TextPrompt,
            value => draft => draft with { TextPrompt = value });
        Switch(LearnerSettings.QuizPromptAudio, quiz.AudioPrompt,
            value => draft => draft with { AudioPrompt = value });
        Switch(LearnerSettings.QuizPromptPhoto, quiz.PhotoPrompt,
            value => draft => draft with { PhotoPrompt = value });
        if (state.HasFeedbackAt(SettingsFeedbackPlace.Modalities))
            rows.Add(Feedback());
        rows.Add(Caption(Localize("Settings_ModalitiesHelp"), palette));

        var duration = DurationTitle(quiz.AutoAdvanceSeconds);
        rows.Add(Body(duration, palette,
            modifier: Modifier.TestTag("native.settings.quiz.duration.label")));
        rows.Add(new Composed(composer => new Slider((float)quiz.AutoAdvanceSeconds,
            raw => EditQuizSettings(draft => draft with
            {
                AutoAdvanceSeconds = QuizSettingsDraft.SnapDuration(raw)
            }),
            enabled: enabled,
            // NativeQuizTiming.ApprovedDurationsMs: 1 to 10 s in 0.5 s steps, 19 values.
            steps: NativeQuizTiming.ApprovedDurationsMs.Count - 2)
        {
            Colors = composer.SliderColors(inactiveTrackColor: palette.Track),
            ValueRange = new FloatRange(1f, 10f),
            Modifier = Modifier.FillMaxWidth().TestTag(NativeQuizSettingsAccess.Control(LearnerSettings.QuizAdvanceMs))
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(duration);
                    semantics.StateDescription(duration);
                }),
        }));
        Marks(LearnerSettings.QuizAdvanceMs);
        rows.Add(Action(Localize("Settings_SavePreferences"), "native.settings.quiz.save",
            SaveQuizSettings, enabled));
        if (state.HasFeedbackAt(SettingsFeedbackPlace.Save))
            rows.Add(Feedback());
        cards.Add(Card(palette, "native.settings.quiz", rows.ToArray()));
        return cards;
    }

    /// <summary>
    /// Learning mode (docs/known-words-plan.md, source Settings.razor; iOS SettingsView):
    /// Learner-led or Practice-led, with what the chosen one means under it. A change is saved
    /// at once; the choice is off while it saves. Null until the mode has been read.
    /// </summary>
    private ComposableNode? RenderLearningModeSection(AndroidVisualPalette palette)
    {
        if (_learningMode is not { } setting)
            return null;
        var state = setting.State;
        var rows = new List<ComposableNode>
        {
            // No heading: the page's title bar names it.
        };
        if (state.Mode is { } mode)
        {
            rows.Add(MoreSegments("native.settings.learning-mode",
                [
                    (nameof(LearningMode.LearnerLed), Localize("LearningMode_LearnerLed")),
                    (nameof(LearningMode.PracticeLed), Localize("LearningMode_PracticeLed")),
                ], mode.ToString(),
                value =>
                {
                    if (Enum.TryParse<LearningMode>(value, out var chosen))
                        RunMoreOnUi(() => setting.SetAsync(chosen));
                }, enabled: !state.Saving && !Busy.Value));
            rows.Add(Caption(Localize(mode == LearningMode.LearnerLed
                    ? "LearningMode_LearnerLedDetail" : "LearningMode_PracticeLedDetail"), palette,
                "native.settings.learning-mode.detail"));
            if (state.Saving)
                rows.Add(new LinearProgressIndicator
                {
                    TrackColor = palette.Track,
                    Modifier = Modifier.FillMaxWidth().TestTag("native.settings.learning-mode.saving"),
                });
        }
        else if (state.ErrorKey is null)
            return null;
        if (state.ErrorKey is { } error)
            rows.Add(StatusAlert(Localize(error), palette, error: true,
                automationId: "native.settings.learning-mode.error"));
        return Card(palette, "native.settings.learning", rows.ToArray());
    }

    private static string DurationTitle(double seconds) =>
        string.Format(CultureInfo.CurrentCulture,
            Localize("Settings_AutoAdvanceDurationLabel"),
            seconds.ToString("0.#", CultureInfo.CurrentCulture));

    // A stored language name ("Korean") in the display language; one the app does not list is
    // shown as stored. Selection values stay the stored names.
    private static string LanguageName(string language) =>
        SentenceStudio.Contracts.Profiles.LearnerProfileOptions.LanguageNameKey(language) is { } key
            ? Localize(key) : language;

    // ------------------------------------------------------------ More screen controls

    /// <summary>A labelled select (source &lt;select&gt;): an outlined anchor and a Material menu.</summary>
    private ComposableNode MoreDropdown(string key, string tag, string label,
        IReadOnlyList<(string Value, string Label)> options, string selected,
        Action<string> changed, bool enabled, AndroidVisualPalette palette)
    {
        var selectedIndex = -1;
        for (var index = 0; index < options.Count; index++)
            if (string.Equals(options[index].Value, selected, StringComparison.Ordinal))
                selectedIndex = index;
        var shown = selectedIndex >= 0 ? options[selectedIndex].Label
            : options.Count > 0 ? options[0].Label : string.Empty;
        var anchor = new OutlinedButton(() => ToggleMoreMenu(key), enabled: enabled)
        {
            Modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag(tag)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription($"{label}: {shown}");
                    semantics.StateDescription(shown);
                }),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
        };
        anchor.Add(new Row(Arrangement.SpaceBetween, Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            new Text(shown)
            {
                Modifier = Modifier.Weight(1f),
                MaxLines = 1,
                Overflow = TextOverflow.Ellipsis,
                Color = palette.Text,
            },
            new Icon(Icons.Default.ArrowDropDown, label)
            {
                Modifier = Modifier.Size(20),
                Tint = palette.Text,
            },
        });
        var menu = new DropdownMenu(expanded: _moreMenu == key, onDismissRequest: CloseMoreMenu)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag($"{tag}.menu")),
        };
        for (var index = 0; index < options.Count; index++)
        {
            var (value, text) = options[index];
            var isSelected = index == selectedIndex;
            menu.Add(new DropdownMenuItem(text: new Text(text), onClick: () =>
            {
                CloseMoreMenu();
                changed(value);
            })
            {
                Modifier = Modifier.TestTag($"{tag}.option.{index}").Semantics(semantics =>
                {
                    semantics.ContentDescription(text);
                    semantics.Selected(isSelected);
                }),
                TrailingIcon = isSelected
                    ? new Icon(Icons.Default.Check, text) { Modifier = Modifier.Size(20), Tint = palette.Text }
                    : null,
            });
        }
        return new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth(),
            Caption(label, palette),
            new Box { Modifier.FillMaxWidth(), anchor, menu },
        };
    }

    /// <summary>
    /// A single-choice segmented control (source btn-group / iOS segmented picker). A segment's
    /// tag is the row's tag and its value, or what <paramref name="segmentTag"/> makes of a
    /// value that cannot be part of a tag.
    /// </summary>
    private static ComposableNode MoreSegments(string tag,
        IReadOnlyList<(string Value, string Label)> options, string selected,
        Action<string> changed, bool enabled, bool allowReselect = false,
        Func<string, string>? segmentTag = null, Sp? size = null)
    {
        var row = new SingleChoiceSegmentedButtonRow
        {
            // The binding's SegmentedButton has no enabled state, so a row that takes no tap is dimmed.
            Modifier = enabled ? Modifier.FillMaxWidth().TestTag(tag) : Modifier.FillMaxWidth().Alpha(0.38f),
        };
        foreach (var (value, label) in options)
        {
            var isSelected = string.Equals(value, selected, StringComparison.Ordinal);
            var button = new SegmentedButton(selected: isSelected, onClick: () =>
            {
                if (enabled && (allowReselect || !isSelected))
                    changed(value);
            })
            {
                Modifier = Modifier.TestTag(segmentTag?.Invoke(value) ?? $"{tag}.{value}").Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.Selected(isSelected);
                }),
            };
            var text = new Text(label) { MaxLines = 1, Overflow = TextOverflow.Ellipsis };
            if (size is { } own)
                text.FontSize = own;
            button.Add(text);
            row.Add(button);
        }
        if (enabled)
            return row;
        // Nor has its semantics scope a disabled marker, so TalkBack would read each segment as
        // one to activate. A row that takes no tap is one node instead: the chosen value and
        // "Unavailable", with no action and nothing of the segments under it.
        var chosen = options.FirstOrDefault(option => string.Equals(option.Value, selected,
            StringComparison.Ordinal)).Label ?? string.Empty;
        var unavailable = Localize("NativeCommon_Unavailable");
        return new Box
        {
            Modifier.FillMaxWidth().TestTag(tag).ClearAndSetSemantics(semantics =>
            {
                semantics.ContentDescription(chosen);
                semantics.StateDescription(unavailable);
            }),
            row,
        };
    }

    private static ComposableNode SettingSwitch(string label, string tag, bool value,
        Action<bool> changed, bool enabled, AndroidVisualPalette palette) =>
        new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight),
            Body(label, palette, modifier: Modifier.Weight(1f)),
            new AndroidX.Compose.Switch(value, changed, enabled)
            {
                Modifier = Modifier.TestTag(tag)
                    .Semantics(semantics => semantics.ContentDescription(label)),
            },
        };
}
