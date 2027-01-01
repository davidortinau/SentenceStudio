using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Common;
using SentenceStudio.Data;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>
/// The word editor (source Features/Vocabulary/VocabularyWordEditView and its Examples part)
/// on the shared <see cref="VocabularyBrowser"/>: Add Word or Edit Word.
/// </summary>
/// <remarks>
/// Delete (trash) and Save are toolbar actions, Delete asks in the system confirmation dialog,
/// and Add to Resource and each sentence's actions are menus, as the source does. A resource
/// row swipes left for Remove, the mnemonic story is a TextEditor and badges scroll sideways.
/// </remarks>
/// <param name="quickAdd">The form Quick add opened over the Library (AppController.NewWord), not the Vocabulary page's.</param>
internal sealed class VocabularyWordComponent(AppController controller, bool creating, bool quickAdd = false) : Component
{
    private const string Prefix = "native.vocabulary.edit";

    // A component root keeps one key, so add and edit are separate instances.
    private string ScreenId => creating ? "native.vocabulary.add.screen" : "native.vocabulary.edit.screen";

    // Source ApplicationScene.Vocabulary: "native.vocabulary.edit.delete" (.confirm/.cancel).
    private string DialogId => creating ? "native.vocabulary.add.delete" : Prefix + ".delete";

    private static readonly SpeechRegister[] Registers = Enum.GetValues<SpeechRegister>();

    // ByteImage keeps its picture while it is given the same array.
    private byte[]? _photoBytes;

    // Announcements sit on controls that stay mounted: Next posts one when its request changes.
    private readonly Announcer _translationAnnouncer = new();
    private readonly Announcer _examplesAnnouncer = new();

    protected override Element Body()
    {
        var text = AppController.Text;
        var browser = quickAdd ? controller.NewWord : controller.Vocabulary;
        if (browser is not { IsFormOpen: true } || browser.IsCreatingWord != creating)
            return SkillsListComponent.Confirmation(DialogId, null, () => { }, () => { },
                new Toolbar(ScreenId + ".toolbar")
                {
                    Children = [new Form(ScreenId)
                    {
                        TitleDisplayMode = "inline",
                        TabBarHidden = true, TabBarHiddenOnlyInCompactWidth = NativeDeviceIdiom.IsPhone,
                        BackgroundLight = AppColors.Page.Light,
                        BackgroundDark = AppColors.Page.Dark,
                        RowBackgroundLight = AppColors.Card.Light,
                        RowBackgroundDark = AppColors.Card.Dark,
                        Title = text(creating ? "VocabWordEdit_AddTitle" : "VocabWordEdit_EditTitle")
                    }]
                });
        var state = browser.EditState;
        var sections = Sections(state, browser, text);
        var page = new Form(ScreenId)
        {
            ScrollDismissesKeyboard = "interactively",
            TitleDisplayMode = "inline",
            TabBarHidden = true, TabBarHiddenOnlyInCompactWidth = NativeDeviceIdiom.IsPhone,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Title = browser.WordFormTitle,
            Children = [.. sections],
        };
        var toolbar = new List<Element> { page };
        if (state.Detail is not null && state.Draft is not null)
        {
            var actions = new List<ActionButton>();
            if (!state.Creating)
                actions.Add(new ActionButton(Prefix + ".delete.request")
                {
                    Title = text("Common_Delete"),
                    Symbol = "trash",
                    IsEnabled = state.CanDelete,
                    Action = browser.RequestDelete,
                });
            // Save last: the trailing place of a confirming action.
            actions.Add(new ActionButton(Prefix + ".save")
            {
                Title = text(state.Creating ? "Common_Add" : "Common_Save"),
                IsEnabled = state.CanSave,
                Action = quickAdd ? controller.SaveNewWord : () => controller.RunVocabulary(browser.SaveAsync),
            });
            toolbar.AddRange(actions.Select((action, index) =>
                new ToolbarItem($"{ScreenId}.action.{index}")
                {
                    Placement = "primaryAction", Children = [action]
                }));
        }
        // In columns the form has no Back; Cancel returns to what was open before Quick add.
        if (quickAdd && controller.IsRegularWidth)
            toolbar.Add(new ToolbarItem(ScreenId + ".cancel.item")
            {
                Placement = "cancellationAction",
                Children = [new ActionButton(Prefix + ".leave")
                {
                    Title = text("Common_Cancel"),
                    IsEnabled = !state.Saving,
                    Action = controller.CloseNewWord,
                }],
            });
        // Source VocabularyDeleteConfirmation: the system confirmation dialog.
        return SkillsListComponent.Confirmation(DialogId,
            browser.IsDeleteConfirmationPresented && !browser.IsDeletePending
                ? browser.DeleteMessage : null,
            () => controller.RunVocabulary(browser.ConfirmDeleteAsync), browser.CancelDeleteLater,
            new Toolbar(ScreenId + ".toolbar") { Children = [.. toolbar] });
    }

    private List<Element> Sections(VocabularyBrowserEdit state, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.PageStyle;
        var sections = new List<Element>();
        var notices = new List<Element>();
        if (state.Loading)
            notices.Add(new Progress(Prefix + ".status") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
        if (state.ErrorText(text) is { } error)
            notices.Add(style.Text(Prefix + ".error", error, TextRole.Body1, AppTextTone.Danger));
        if (state.ErrorKey == VocabularyBrowser.SaveBeforeOpeningAnotherKey
            && state is { Detail: not null, Draft: not null })
        {
            notices.Add(new ActionButton(Prefix + ".unsaved.save")
            {
                Title = text(state.Creating ? "Common_Add" : "Common_Save"),
                Symbol = "checkmark.circle",
                IsEnabled = state.CanSave,
                Action = quickAdd ? controller.SaveNewWord : () => controller.RunVocabulary(browser.SaveAsync),
            });
            notices.Add(new ActionButton(Prefix + ".unsaved.discard")
            {
                Title = text("VocabWordEdit_DiscardChanges"),
                Symbol = "arrow.uturn.backward",
                TintLight = controller.Appearance.DangerButtonFill.Light,
                TintDark = controller.Appearance.DangerButtonFill.Dark,
                IsEnabled = !state.Saving && !state.Deleting,
                Action = quickAdd ? controller.CloseNewWord : state.Creating ? controller.CloseVocabularyWord : browser.DiscardEdits,
            });
        }
        if (state.DeleteError is { } deleteError)
            notices.Add(style.Text(Prefix + ".delete.error", deleteError, TextRole.Body1,
                AppTextTone.Danger));
        if (state.Detail is null || state.Draft is null)
        {
            if (!state.Loading)
                notices.Add(new ActionButton(Prefix + ".retry")
                {
                    Title = text("Common_Retry"),
                    Action = () => controller.RunVocabulary(browser.RetryWordAsync),
                });
            notices.Add(new ActionButton(Prefix + ".cancel")
            {
                Title = text("Common_Cancel"),
                Action = quickAdd ? controller.CloseNewWord : controller.CloseVocabularyWord,
            });
            sections.Add(new Section(Prefix + ".notices") { Children = [.. notices] });
            return sections;
        }

        var detail = state.Detail;
        var draft = state.Draft;
        if (state.Saving)
            notices.Add(new Progress(Prefix + ".saving")
            {
                Title = string.Empty,
                AccessibilityText = text(state.Creating ? "Common_Add" : "Common_Save"),
            });
        if (state.Deleting)
            notices.Add(new Progress(Prefix + ".deleting") { Title = string.Empty, AccessibilityText = text("Common_Delete") });
        if (notices.Count > 0)
            sections.Add(new Section(Prefix + ".notices") { Children = [.. notices] });

        sections.Add(Terms(state, browser, text));
        sections.AddRange(Encoding(detail, state, browser, text));
        if (!state.Creating)
            sections.Add(Examples(state, browser, text));
        if (draft.LexicalUnitType is LexicalUnitType.Phrase or LexicalUnitType.Sentence
            || detail.HasConstituentLinks)
        {
            var constituents = new List<Element>();
            if (detail.HasConstituentLinks)
                constituents.Add(style.Text(Prefix + ".constituents.warning",
                    text("NativeVocabulary_ConstituentsLocked"), TextRole.Body2, AppTextTone.Secondary));
            if (detail.Constituents.Count == 0)
                constituents.Add(style.Text(Prefix + ".constituents.none",
                    text("NativeVocabulary_NoConstituents"), TextRole.Body2, AppTextTone.Secondary));
            else
                constituents.AddRange(detail.Constituents.Select(Element (constituent) =>
                    style.Text($"{Prefix}.constituent.{constituent.Id}",
                        $"{constituent.TargetTerm} · {constituent.NativeTerm}", TextRole.Body2)));
            sections.Add(new Section(Prefix + ".constituents")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = text("NativeVocabulary_Constituents"),
                Children = [.. constituents],
            });
        }
        if (!state.Creating)
        {
            sections.Add(Progress(detail, state, browser, text));
            sections.Add(History(detail, text));
        }
        sections.Add(state.Creating ? NewWordResources(detail, state, browser, text)
            : Resources(detail, state, browser, text));
        if (!state.Creating && VocabularyWordCommands.DeleteBlockedReason(detail, text) is { } blocked)
            sections.Add(new Section(Prefix + ".delete.blocked.section")
            {
                Children = [style.Text(Prefix + ".delete.blocked", blocked, TextRole.Small,
                    AppTextTone.Secondary)]
            });
        return sections;
    }

    // ------------------------------------------------------------------ terms

    private Section Terms(VocabularyBrowserEdit state, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var draft = state.Draft!;
        var rows = new List<Element>
        {
            new LabeledContent(Prefix + ".target.field")
            {
                Title = text("VocabWordEdit_TargetLanguageTerm"),
                Children = [new HStack(Prefix + ".target.row")
                {
                    Spacing = LayoutMetrics.ItemGap,
                    Children =
                    [
                        new TextField(Prefix + ".target")
                        {
                            AccessibilityText = text("VocabWordEdit_TargetLanguageTerm"),
                            Placeholder = text("VocabWordEdit_TargetPlaceholder"),
                            Value = draft.TargetTerm,
                            IsEnabled = !state.Saving,
                            Changed = value => browser.ChangeDraft(nameof(draft.TargetTerm), value),
                            // The released LabeledContent content is .multilineTextAlignment(.trailing).
                            TextAlignment = "trailing",
                        },
                        new ActionButton(Prefix + ".audio")
                        {
                            AccessibilityText = text("VocabWordEdit_PlayAudio"),
                            Style = "plain",
                            TintLight = AppColors.PrimaryText.Light,
                            TintDark = AppColors.PrimaryText.Dark,
                            Children =
                            [
                                new AppSymbol(Prefix + ".audio.symbol")
                                {
                                    Name = state.PlayingAudio ? "speaker.wave.3.fill" : "speaker.wave.2",
                                    ImageScale = AppStyle.SourceImageScale,
                                    ColorLight = AppColors.PrimaryText.Light,
                                    ColorDark = AppColors.PrimaryText.Dark,
                                },
                            ],
                            IsEnabled = !state.PlayingAudio && !state.Saving
                                && !string.IsNullOrWhiteSpace(draft.TargetTerm),
                            Action = () => controller.RunVocabulary(browser.PlayAudioAsync),
                        },
                    ],
                }],
            },
            Field("VocabWordEdit_NativeLanguageTerm", "VocabWordEdit_NativePlaceholder",
                Prefix + ".native", draft.NativeTerm, nameof(draft.NativeTerm), state, browser, text),
        };
        if (!state.Creating)
        {
            rows.Add(Source(state.Detail!.Word, text));
            rows.Add(new ActionButton(Prefix + ".duplicates")
            {
                Title = text("VocabWordEdit_FindDuplicates"),
                Symbol = "doc.on.doc",
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                IsEnabled = state.CanFindDuplicates,
                Action = () => controller.RunVocabulary(browser.FindDuplicatesAsync),
            });
            rows.AddRange(TranslationCheck(state, browser, text));
        }
        return new Section(Prefix + ".terms")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("VocabWordEdit_VocabularyTerms"),
            Children = [.. rows],
        };
    }

    /// <summary>Where the word came from, with its mark: a ring, or a dot once it is Known.</summary>
    private LabeledContent Source(NativeVocabularyEntry word, Func<string, string> text) =>
        new(Prefix + ".source.row")
        {
            Title = text("WordSource_Label"),
            Children = [new HStack(Prefix + ".source")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children =
                [
                    AppSourceMark.Word(Prefix + ".source.mark", word.Source, word.IsKnown, controller.Appearance,
                        controller.PageStyle.TextScale, text(VocabularyListComponent.StatusKey(word))),
                    new Text(Prefix + ".source.name") { Value = text(WordSources.TextKey(word.Source)) },
                ],
            }],
        };

    private IEnumerable<Element> TranslationCheck(VocabularyBrowserEdit state,
        AppVocabularyBrowser browser, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var result = state.TranslationCheck ?? VocabularyTranslationCheckState.Empty;
        var nameKey = result.Checking
            ? "VocabWordEdit_CheckingTranslation" : "VocabWordEdit_CheckTranslation";
        var message = result.Message(text);
        yield return new ActionButton(Prefix + ".translation.check")
        {
            Title = text(nameKey),
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            // Source WithAccessibilityAnnouncement on the result notice.
            Announcement = message ?? string.Empty,
            AnnouncementRequest = _translationAnnouncer.Request(message),
            Symbol = "checkmark.seal",
            IsEnabled = state.CanCheckTranslation,
            Action = () => controller.RunVocabulary(browser.CheckTranslationAsync),
        };
        if (result.Checking)
            yield return new Progress(Prefix + ".translation.progress") { Title = text(nameKey) };
        if (message is null)
            yield break;
        yield return style.Text(Prefix + ".translation.result", message, TextRole.Body1,
            result.IsError ? AppTextTone.Danger : AppTextTone.Body);
        if (result.Explanation is { } explanation)
            yield return style.Text(Prefix + ".translation.explanation", explanation,
                TextRole.Body2, AppTextTone.Secondary);
        if (result.Outcome == VocabularyTranslationCheckOutcome.Suggestion)
            yield return new ActionButton(Prefix + ".translation.use")
            {
                Title = text("VocabWordEdit_UseSuggestedTranslation"),
                Symbol = "arrow.down.doc",
                IsEnabled = state.CanUseSuggestedTranslation,
                Action = browser.UseSuggestedTranslation,
            };
    }

    private static LabeledContent Field(string titleKey, string placeholderKey, string id, string value,
        string property, VocabularyBrowserEdit state, AppVocabularyBrowser browser,
        Func<string, string> text) =>
        new(id + ".row")
        {
            Title = text(titleKey),
            Children = [new TextField(id)
            {
                Placeholder = text(placeholderKey),
                Value = value,
                IsEnabled = !state.Saving,
                Changed = changed => browser.ChangeDraft(property, changed),
                // Source LabeledContent rows: the value at the row's end.
                TextAlignment = "trailing",
                SubmitBehavior = "dismiss",
            }],
        };

    // ------------------------------------------------------------------ encoding and memory aids

    private IEnumerable<Section> Encoding(NativeVocabularyDetail detail, VocabularyBrowserEdit state,
        AppVocabularyBrowser browser, Func<string, string> text)
    {
        var draft = state.Draft!;
        var fields = new List<Element>();
        if (!state.Creating)
            fields.Add(new LabeledContent(Prefix + ".encoding")
            {
                Title = text("VocabWordEdit_EncodingStrength").TrimEnd(':', ' '),
                Children = [new Text(Prefix + ".encoding.value")
                {
                    Value = text(VocabularyExampleText.EncodingKey(detail.Word.EncodingLabel))
                }],
            });
        fields.Add(Field("VocabWordEdit_Lemma", "VocabWordEdit_LemmaPlaceholder", Prefix + ".lemma",
            draft.Lemma ?? string.Empty, nameof(draft.Lemma), state, browser, text));
        var languages = new[] { string.Empty }.Concat(Constants.Languages)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var language = languages.FirstOrDefault(value =>
            value.Equals(draft.Language ?? string.Empty, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        // Source: off while saving.
        fields.Add(new Picker(Prefix + ".language")
        {
            SystemFont = true,
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            Title = text("VocabWordEdit_Language"),
            Style = "menu",
            IsEnabled = !state.Saving,
            Options = [.. languages.Select(value => new PickerOption
            {
                Value = value,
                Title = value.Length == 0 ? text("VocabWordEdit_NotSet") : value,
            })],
            Selection = language,
            Changed = value =>
            {
                if (!state.Saving)
                    browser.ChangeDraft(nameof(draft.Language), value);
            },
        });
        var types = draft.LexicalUnitType is LexicalUnitType.Unknown or LexicalUnitType.Idiom
            ? new[] { draft.LexicalUnitType, LexicalUnitType.Word, LexicalUnitType.Phrase, LexicalUnitType.Sentence }
            : new[] { LexicalUnitType.Word, LexicalUnitType.Phrase, LexicalUnitType.Sentence };
        // Source: off while saving and for a word with constituent links.
        var typeLocked = state.Saving || detail.HasConstituentLinks;
        fields.Add(new Picker(Prefix + ".type")
        {
            SystemFont = true,
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            Title = text("NativeResources_TypeFilter"),
            Style = "menu",
            IsEnabled = !typeLocked,
            Options = [.. types.Select(value => new PickerOption
            {
                Value = value.ToString(),
                Title = text(value switch
                {
                    LexicalUnitType.Phrase => "Vocabulary_FilterTypePhrase",
                    LexicalUnitType.Sentence => "Vocabulary_FilterTypeSentence",
                    LexicalUnitType.Unknown => "VocabWordEdit_Unknown",
                    LexicalUnitType.Idiom => "NativeResources_LexicalIdiom",
                    _ => "Vocabulary_FilterTypeWord"
                }),
            })],
            Selection = draft.LexicalUnitType.ToString(),
            Changed = value =>
            {
                if (!typeLocked)
                    browser.ChangeDraft(nameof(draft.LexicalUnitType), value);
            },
        });
        fields.Add(Field("VocabWordEdit_Tags", "VocabWordEdit_TagsPlaceholder", Prefix + ".tags",
            draft.Tags ?? string.Empty, nameof(draft.Tags), state, browser, text));
        yield return new Section(Prefix + ".encoding.section")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("VocabWordEdit_EncodingMemoryAids"),
            Children = [.. fields],
        };

        // Source NativeForm.Editor: a TextEditor four rows high, named by its section.
        var memory = new List<Element>
        {
            controller.PageStyle.Editor(Prefix + ".mnemonic", text("VocabWordEdit_MnemonicStory"),
                draft.MnemonicText ?? string.Empty,
                value => browser.ChangeDraft(nameof(draft.MnemonicText), value),
                enabled: !state.Saving, rows: 4),
            Field("VocabWordEdit_MnemonicImageUrl", "VocabWordEdit_MnemonicImageUrl", Prefix + ".image.url",
                draft.MnemonicImageUri ?? string.Empty, nameof(draft.MnemonicImageUri), state, browser, text),
        };
        if (state.Photo is { } photo)
        {
            if (!ReferenceEquals(_photoBytes, photo.Bytes))
                _photoBytes = photo.Bytes;
            memory.Add(new ByteImage(Prefix + ".image.preview")
            {
                Data = _photoBytes,
                Height = 120,
                ContentMode = "fit",
                Label = text("VocabWordEdit_MnemonicAlt"),
            });
        }
        else
            _photoBytes = null;
        yield return new Section(Prefix + ".mnemonic.section")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("VocabWordEdit_MnemonicStory"),
            Children = [.. memory],
        };
    }

    // ------------------------------------------------------------------ reference sentences

    private Section Examples(VocabularyBrowserEdit state, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var style = controller.PageStyle;
        var examples = state.Examples ?? VocabularyExamplesState.Empty;
        var locked = state.Saving || state.Deleting || state.HandingOff;
        var rows = new List<Element>
        {
            style.Text(Prefix + ".examples.help", text("RefSentences_Help"), TextRole.Body2,
                AppTextTone.Secondary),
            new ActionButton(Prefix + ".examples.generate")
            {
                Title = text(examples.Generating ? "RefSentences_Generating" : "RefSentences_Generate"),
                Symbol = "sparkles",
                IsEnabled = !examples.Generating && !locked,
                // Source WithAccessibilityAnnouncement on the examples message.
                Announcement = examples.Message ?? string.Empty,
                AnnouncementRequest = _examplesAnnouncer.Request(examples.Message),
                Action = () => controller.RunVocabulary(browser.GenerateExamplesAsync),
            },
        };
        if (examples.Generating)
            rows.Add(new Progress(Prefix + ".examples.generating") { Title = string.Empty, AccessibilityText = text("RefSentences_Generating") });
        if (examples.Message is { } message)
            rows.Add(style.Text(Prefix + ".examples.message", message, TextRole.Body1,
                examples.MessageIsError ? AppTextTone.Danger : AppTextTone.Body));
        var writeLocked = locked || examples.Writing;
        rows.Add(SentenceField(text("RefSentences_AddTargetPlaceholder"), examples.NewTarget,
            value => browser.ChangeNewExample(VocabularyExampleField.Target, value),
            Prefix + ".examples.new.target", !writeLocked));
        rows.Add(SentenceField(text("RefSentences_AddNativePlaceholder"), examples.NewNative,
            value => browser.ChangeNewExample(VocabularyExampleField.Native, value),
            Prefix + ".examples.new.native", !writeLocked));
        rows.Add(RegisterPicker(examples.NewRegister, browser.SetNewExampleRegister,
            Prefix + ".examples.new.register", !writeLocked, text));
        rows.Add(new ActionButton(Prefix + ".examples.add")
        {
            Title = text("RefSentences_Add"),
            Symbol = "plus.circle",
            IsEnabled = !writeLocked && examples.CanAdd,
            Action = () => controller.RunVocabulary(browser.AddExampleAsync),
        });
        if (examples.Suggestions.Count > 0)
        {
            var suggestionTitle = style.Text(Prefix + ".examples.suggestions.text",
                text("RefSentences_Suggestions"), TextRole.Body2,
                AppTextTone.Secondary, strong: true);
            rows.Add(new HStack(Prefix + ".examples.suggestions.title")
            {
                Children =
                [
                    new Symbol(Prefix + ".examples.suggestions.icon")
                    {
                        Name = "sparkles",
                        ColorLight = AppColors.Secondary.Light,
                        ColorDark = AppColors.Secondary.Dark,
                        Size = suggestionTitle.Size,
                        Weight = suggestionTitle.Weight,
                        AccessibilityHidden = true,
                    },
                    suggestionTitle,
                ],
            });
            foreach (var suggestion in examples.Suggestions)
            {
                var id = $"{Prefix}.examples.suggestion.{suggestion.Key}";
                rows.Add(SentenceField(text("RefSentences_AddTargetPlaceholder"), suggestion.TargetSentence,
                    value => browser.ChangeSuggestion(suggestion.Key, VocabularyExampleField.Target, value),
                    id + ".target", !writeLocked));
                rows.Add(SentenceField(text("RefSentences_AddNativePlaceholder"), suggestion.NativeSentence,
                    value => browser.ChangeSuggestion(suggestion.Key, VocabularyExampleField.Native, value),
                    id + ".native", !writeLocked));
                var badges = Badges(null, suggestion.Register, suggestion.DifficultyLevel, false,
                    id + ".badges", text);
                rows.Add(new HStack(id)
                {
                    Children =
                    [
                        .. badges,
                        new Spacer(id + ".spacer"),
                        AppStyle.Prominent(id + ".keep", text("RefSentences_Keep"),
                            !writeLocked && VocabularyExamplesState.CanKeep(examples.Writing, suggestion),
                            () => controller.RunVocabulary(() => browser.KeepSuggestionAsync(suggestion.Key))),
                        new ActionButton(id + ".discard")
                        {
                            Title = text("RefSentences_Discard"),
                            Style = "bordered",
                            IsEnabled = !writeLocked,
                            Action = () => browser.DiscardSuggestion(suggestion.Key),
                        },
                    ],
                });
            }
        }
        if (examples.Sentences.Count == 0 && examples.Suggestions.Count == 0)
            rows.Add(style.Text(Prefix + ".examples.empty", text("RefSentences_Empty"),
                TextRole.Body2, AppTextTone.Secondary));
        foreach (var sentence in examples.Sentences)
        {
            if (examples.EditingId == sentence.Id)
                rows.AddRange(EditedSentence(sentence, examples, writeLocked, browser, text));
            else
                rows.AddRange(Sentence(sentence, writeLocked, examples.IsTranslationHidden(sentence.Id), browser, text));
        }
        return new Section(Prefix + ".examples")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("RefSentences_Title"),
            Children = [.. rows],
        };
    }

    private IEnumerable<Element> Sentence(NativeVocabularyExample sentence, bool busy, bool translationHidden,
        AppVocabularyBrowser browser, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var id = $"{Prefix}.example.{sentence.Id}";
        var lines = new List<Element>
        {
            style.Text(id + ".target", sentence.TargetSentence, TextRole.Body1),
        };
        if (!string.IsNullOrWhiteSpace(sentence.NativeSentence))
        {
            // Issue 782: with the setting on, a button stands in for the translation until tapped.
            if (translationHidden)
                lines.Add(new ActionButton(id + ".show-translation")
                {
                    Title = text("RefSentences_ShowTranslation"),
                    Action = () => browser.RevealTranslation(sentence.Id),
                });
            else
                lines.Add(style.Text(id + ".native", sentence.NativeSentence, TextRole.Body2,
                    AppTextTone.Secondary));
        }
        lines.AddRange(Badges(sentence, sentence.Register, sentence.DifficultyLevel,
            sentence.IsFlagged, id + ".badges", text));
        // Source "{id}.actions": Core, Edit, Flag, then Delete after a divider.
        yield return new HStack(id)
        {
            Children =
            [
                new VStack(id + ".text") { Alignment = HorizontalAlignment.Leading, Spacing = 4, Children = [.. lines] },
                new Spacer(id + ".spacer"),
                new Menu(id + ".actions")
                {
                    Title = text("RefSentences_Actions"),
                    Symbol = "ellipsis.circle",
                    IconOnly = true,
                    IsEnabled = !busy,
                    Children =
                    [
                        new ActionButton(id + ".core")
                        {
                            Title = text(sentence.IsCore ? "RefSentences_UnsetCore" : "RefSentences_SetCore"),
                            Action = () => controller.RunVocabulary(() => browser.ToggleExampleCoreAsync(sentence.Id)),
                        },
                        new ActionButton(id + ".edit")
                        {
                            Title = text("RefSentences_Edit"),
                            Action = () => browser.StartEditExample(sentence.Id),
                        },
                        new ActionButton(id + ".flag")
                        {
                            Title = text(sentence.IsFlagged ? "RefSentences_Unflag" : "RefSentences_Flag"),
                            Action = () => controller.RunVocabulary(() => browser.ToggleExampleFlagAsync(sentence.Id)),
                        },
                        // A section in a menu draws the source's divider.
                        new Section(id + ".actions.danger")
                        {
                            Children = [new ActionButton(id + ".delete")
                            {
                                Title = text("RefSentences_Delete"),
                                Role = "destructive",
                                TintLight = controller.Appearance.DangerButtonFill.Light,
                                TintDark = controller.Appearance.DangerButtonFill.Dark,
                                Action = () => controller.RunVocabulary(() => browser.DeleteExampleAsync(sentence.Id)),
                            }],
                        },
                    ],
                },
            ],
        };
    }

    private IEnumerable<Element> EditedSentence(NativeVocabularyExample sentence,
        VocabularyExamplesState examples, bool locked, AppVocabularyBrowser browser,
        Func<string, string> text)
    {
        var id = $"{Prefix}.example.{sentence.Id}.editor";
        yield return SentenceField(text("RefSentences_AddTargetPlaceholder"), examples.EditTarget,
            value => browser.ChangeEditedExample(VocabularyExampleField.Target, value), id + ".target", !locked);
        yield return SentenceField(text("RefSentences_AddNativePlaceholder"), examples.EditNative,
            value => browser.ChangeEditedExample(VocabularyExampleField.Native, value), id + ".native", !locked);
        yield return RegisterPicker(examples.EditRegister, browser.SetEditedExampleRegister,
            id + ".register", !locked, text);
        yield return new HStack(id)
        {
            Children =
            [
                new Spacer(id + ".spacer"),
                new ActionButton(id + ".cancel")
                {
                    Title = text("RefSentences_Cancel"),
                    Style = "bordered",
                    IsEnabled = !locked && !examples.Writing,
                    Action = browser.CancelEditExample,
                },
                AppStyle.Prominent(id + ".save", text("RefSentences_Save"), !locked && examples.CanSaveEdit,
                    () => controller.RunVocabulary(browser.SaveEditedExampleAsync)),
            ],
        };
    }

    /// <summary>
    /// Source badges: Core, where the sentence came from, its register, its difficulty and
    /// Flagged, each in words. None when there is nothing to say.
    /// </summary>
    private List<Element> Badges(NativeVocabularyExample? sentence, SpeechRegister register,
        int? difficulty, bool flagged, string id, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var labels = new List<(string Label, string Id, bool Strong)>();
        if (sentence?.IsCore == true)
            labels.Add((text("RefSentences_Core"), id + ".core", true));
        if (sentence is not null && VocabularyExampleText.SourceKey(sentence.Source) is { } sourceKey)
            labels.Add((text(sourceKey), id + ".source", false));
        if (register != SpeechRegister.Unspecified)
            labels.Add((text(VocabularyExampleText.RegisterKey(register)), id + ".register", false));
        if (difficulty is { } level)
            labels.Add((string.Format(CultureInfo.CurrentCulture, text("RefSentences_Level"), level),
                id + ".level", false));
        if (flagged)
            labels.Add((text("RefSentences_Flagged"), id + ".flagged", false));
        if (labels.Count == 0)
            return [];
        // Source badges are rounded surfaces in a HorizontalGrid; primary for the strong one,
        // secondary otherwise.
        return [new HScroll(id)
        {
            Spacing = 6,
            Children = [.. labels.Select(badge => (Element)new Surface(badge.Id + ".badge")
            {
                PaddingTop = 4,
                PaddingBottom = 4,
                PaddingLeading = 8,
                PaddingTrailing = 8,
                CornerRadius = 10,
                FillLight = badge.Strong ? AppColors.Primary.Light : controller.Appearance.SecondarySurface.Light,
                FillDark = badge.Strong ? AppColors.Primary.Dark : controller.Appearance.SecondarySurface.Dark,
                BorderLight = badge.Strong ? AppColors.Primary.Light : AppColors.Border.Light,
                BorderDark = badge.Strong ? AppColors.Primary.Dark : AppColors.Border.Dark,
                BorderWidth = 1,
                Children = [style.Text(badge.Id, badge.Label, TextRole.BadgeSmall,
                    badge.Strong ? AppTextTone.OnPrimary : AppTextTone.Body)],
            })],
        }];
    }

    private static TextField SentenceField(string placeholder, string value, Action<string> changed,
        string id, bool enabled) =>
        new(id)
        {
            Placeholder = placeholder,
            Value = value,
            IsEnabled = enabled,
            Changed = changed,
        };

    private Picker RegisterPicker(SpeechRegister value, Action<SpeechRegister> changed, string id,
        bool enabled, Func<string, string> text) =>
        new(id)
        {
            SystemFont = true,
            Title = text("RefSentences_Register"),
            Style = "menu",
            IsEnabled = enabled,
            Options = [.. Registers.Select(register => new PickerOption
            {
                Value = register.ToString(),
                Title = text(VocabularyExampleText.RegisterKey(register)),
            })],
            Selection = value.ToString(),
            Changed = selected =>
            {
                if (enabled && Enum.TryParse<SpeechRegister>(selected, out var register))
                    changed(register);
            },
        };

    // ------------------------------------------------------------------ progress and history

    private Section Progress(NativeVocabularyDetail detail, VocabularyBrowserEdit state,
        AppVocabularyBrowser browser, Func<string, string> text)
    {
        var progress = detail.Progress;
        var status = text(detail.Word.IsKnown ? "VocabWordEdit_Known"
            : detail.Word.Status switch
            {
                LearningStatus.Known => "VocabWordEdit_Known",
                LearningStatus.Learning => "VocabWordEdit_Learning",
                _ => "VocabWordEdit_Unknown"
            });
        // NextReviewDate is a UTC instant; "due now / tomorrow" is the learner's local day.
        var next = progress?.NextReviewDate?.ToLocalTime() is not { } review
            ? text("VocabWordEdit_NotScheduled")
            : review.Date <= DateTime.Now.Date
                ? text("VocabWordEdit_DueNow")
                : review.Date == DateTime.Now.Date.AddDays(1)
                    ? text("VocabWordEdit_Tomorrow")
                    : review.Date <= DateTime.Now.Date.AddDays(7)
                        ? string.Format(CultureInfo.CurrentCulture, text("VocabWordEdit_DaysAway"),
                            (review.Date - DateTime.Now.Date).Days)
                        : review.ToString("MMM d", CultureInfo.CurrentCulture);
        var rows = new List<Element>
        {
            Value("VocabWordEdit_Status", detail.KnownSource switch
            {
                SentenceStudio.Services.VocabularyKnownSource.Learner =>
                    $"{status} · {text("VocabWordEdit_KnownMarked")}",
                SentenceStudio.Services.VocabularyKnownSource.Practice =>
                    $"{status} · {text("VocabWordEdit_EarnedThrough")}",
                _ => status
            }, Prefix + ".progress.status", text),
        };
        if (progress is null)
            rows.Add(Value("VocabWordEdit_Details", text("VocabWordEdit_StartPracticing"),
                Prefix + ".progress.details", text));
        else
        {
            rows.Add(Value("NativeVocabQuiz_Details_CurrentStreak",
                progress.CurrentStreak.ToString("F1", CultureInfo.CurrentCulture),
                Prefix + ".progress.streak", text));
            rows.Add(Value("NativeVocabQuiz_Details_ProductionInStreak",
                $"{progress.ProductionInStreak}/2", Prefix + ".progress.production", text));
            rows.Add(Value("NativeVocabQuiz_Details_MasteryScore",
                progress.MasteryScore.ToString("P0", CultureInfo.CurrentCulture),
                Prefix + ".progress.mastery", text));
        }
        rows.Add(Value("VocabWordEdit_NextReview", next, Prefix + ".progress.review", text));
        if (state.Marking)
            rows.Add(new Progress(Prefix + ".marking") { Title = string.Empty, AccessibilityText = text("VocabWordEdit_Status") });
        void Add(VocabularyLearnerAction action, string id, string symbol) =>
            rows.Add(new ActionButton(id)
            {
                Title = text(VocabularyBrowser.ActionKey(action)),
                Symbol = symbol,
                IsEnabled = state.CanMark,
                Action = () => controller.RunVocabulary(() => browser.MarkOpenWordAsync(action)),
            });
        if (detail.CanPracticeAgain)
            Add(VocabularyLearnerAction.PracticeAgain, Prefix + ".practice-again", "arrow.counterclockwise");
        else if (detail.CanMarkKnown)
            Add(VocabularyLearnerAction.MarkKnown, Prefix + ".mark-known", "checkmark.circle");
        if (detail.CanStartOver)
            Add(VocabularyLearnerAction.StartOver, Prefix + ".start-over", "arrow.uturn.backward");
        return new Section(Prefix + ".progress")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("VocabWordEdit_LearningProgress"),
            Children = [.. rows],
        };
    }

    private Section History(NativeVocabularyDetail detail, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var items = new List<Element>();
        if (detail.History.Count == 0)
            items.Add(style.Text(Prefix + ".history.empty", text("VocabWordEdit_HistoryEmpty"),
                TextRole.Body2, AppTextTone.Secondary));
        else
        {
            var attempts = detail.History.Count(item => !item.IsPassive);
            var exposures = detail.History.Count - attempts;
            items.Add(style.Text(Prefix + ".history.count", string.Format(CultureInfo.CurrentCulture,
                text("VocabWordEdit_HistorySummary"), attempts, exposures),
                TextRole.Caption1, AppTextTone.Secondary));
            items.AddRange(detail.History.Select(Element (item) => style.Text($"{Prefix}.history.{item.Id}",
                $"{text(item.IsPassive ? "VocabWordEdit_HistoryExposure"
                    : item.WasCorrect ? "VocabWordEdit_HistoryCorrect"
                        : "VocabWordEdit_HistoryIncorrect")} · "
                + $"{(item.Activity.Length == 0 ? text("VocabWordEdit_HistoryPractice") : item.Activity)} "
                + $"· {item.LearnedAt.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}"
                + (string.IsNullOrWhiteSpace(item.ResourceTitle) ? string.Empty : $" · {item.ResourceTitle}"),
                TextRole.Body2, item.IsPassive ? AppTextTone.Secondary : AppTextTone.Body)));
        }
        return new Section(Prefix + ".history")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("VocabWordEdit_HistoryTitle"),
            Children = [.. items],
        };
    }

    // ------------------------------------------------------------------ resources

    private Section Resources(NativeVocabularyDetail detail, VocabularyBrowserEdit state,
        AppVocabularyBrowser browser, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var selected = state.SelectedResources;
        var fields = new List<Element>
        {
            style.Text(Prefix + ".resources.count", string.Format(CultureInfo.CurrentCulture,
                text("VocabWordEdit_SelectedCount"), selected.Count), TextRole.Body2, AppTextTone.Secondary),
        };
        if (detail.AvailableResources.Count == 0)
            fields.Add(style.Text(Prefix + ".resources.none", text("VocabWordEdit_NoResources"),
                TextRole.Body2, AppTextTone.Secondary));
        AddResourceNote(fields, state, text);
        foreach (var resource in selected)
        {
            var id = $"{Prefix}.resource.{resource.Id}";
            if (resource.IsSmartResource)
            {
                fields.Add(new HStack(id)
                {
                    Children =
                    [
                        style.Text(id + ".title", resource.Title, TextRole.Body1),
                        new Spacer(id + ".spacer"),
                        style.Text(id + ".smart", text("SmartResource"), TextRole.Caption1,
                            AppTextTone.Secondary),
                    ],
                });
                continue;
            }
            // Source Views.SwipeRow: swipe left to remove the word from it ("{id}.remove"),
            // not while saving.
            var resourceId = resource.Id;
            Element row = new HStack(id)
            {
                Children = [style.Text(id + ".title", resource.Title, TextRole.Body1)],
            };
            if (!state.Saving)
                row = row.SwipeActions(HorizontalEdge.Trailing, false,
                    AppSwipe.Action(id + ".remove",
                        string.Format(CultureInfo.CurrentCulture, text("VocabWordEdit_RemoveFromResource"), resource.Title),
                        "minus.circle",
                        controller.Appearance.DangerButtonFill.Light, controller.Appearance.DangerButtonFill.Dark,
                        () => browser.ToggleResource(resourceId, false),
                        role: "destructive"));
            fields.Add(row);
        }
        var addable = state.AddableResources.ToList();
        if (addable.Count > 0)
        {
            // Source "native.vocabulary.edit.resources.add": a menu of the resources to add.
            fields.Add(new Menu(Prefix + ".resources.add")
            {
                Title = text("VocabWordEdit_AddToResource"),
                Symbol = "plus.circle",
                IsEnabled = !state.Saving,
                Children = [.. addable.Select(resource => new ActionButton($"{Prefix}.resources.add.{resource.Id}")
                {
                    Title = resource.Title,
                    Action = () => browser.ToggleResource(resource.Id, true),
                })],
            });
        }
        return new Section(Prefix + ".resources")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("VocabWordEdit_ResourceAssociations"),
            Children = [.. fields],
        };
    }

    private void AddResourceNote(List<Element> fields, VocabularyBrowserEdit state, Func<string, string> text)
    {
        if (state.ResourceNote(text) is { } note)
            fields.Add(controller.PageStyle.Text(Prefix + ".resources.empty", note, TextRole.Body2,
                AppTextTone.Secondary));
    }

    private Section NewWordResources(NativeVocabularyDetail detail, VocabularyBrowserEdit state,
        AppVocabularyBrowser browser, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var selected = state.Draft!.ResourceIds.ToHashSet(StringComparer.Ordinal);
        var fields = new List<Element>
        {
            style.Text(Prefix + ".resources.count", string.Format(CultureInfo.CurrentCulture,
                text("VocabWordEdit_SelectedCount"), selected.Count), TextRole.Body2, AppTextTone.Secondary),
            style.Text(Prefix + ".resources.help", text("VocabWordEdit_SelectResources"),
                TextRole.Body2, AppTextTone.Secondary),
        };
        if (detail.AvailableResources.Count == 0)
            fields.Add(style.Text(Prefix + ".resources.none", text("VocabWordEdit_NoResources"),
                TextRole.Body2, AppTextTone.Secondary));
        else
            fields.AddRange(detail.AvailableResources.Select(resource => new Toggle($"{Prefix}.resource.{resource.Id}")
            {
                SystemFont = true,
                Title = resource.Title,
                IsOn = selected.Contains(resource.Id),
                IsEnabled = !state.Saving && !resource.IsSmartResource,
                Changed = isOn => browser.ToggleResource(resource.Id, isOn),
            }));
        AddResourceNote(fields, state, text);
        return new Section(Prefix + ".resources")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("VocabWordEdit_ResourceAssociations"),
            Children = [.. fields],
        };
    }

    private static LabeledContent Value(string key, string value, string id, Func<string, string> text) =>
        new(id + ".row")
        {
            Title = text(key),
            Children = [new Text(id) { Value = value }],
        };
}
