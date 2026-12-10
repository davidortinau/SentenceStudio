using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The Library's Import Content page (source Features/Import/ImportContentView) on the shared
/// <see cref="ImportContentCoordinator"/>: paste, format hints, the auto-detect gate, harvest,
/// the editable preview, the target, duplicate handling, commit and the results.
/// </summary>
internal sealed class ImportContentComponent(NextApplicationController controller) : Component
{
    private const string Prefix = "native.import.content";
    private static readonly SourceColorPair WarningText = new("#664D03", "#FFDA6A");

    /// <summary>
    /// Result rows on one line (source ImportContent.razor:123, the flex-md-row table row of a wide
    /// window): lemma, native term, then the badges and reason. Off by default; iOS rows stay stacked.
    /// </summary>
    internal bool WideResultRows { get; init; }

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var title = text("Import_Content_Title");
        var (sections, actions) = PageContent();
        var page = new Form(Prefix + ".screen")
        {
            ScrollDismissesKeyboard = "interactively",
            Title = title,
            TitleDisplayMode = "inline",
            // Source ApplicationScene.Import.cs:62-63: a browse page that keeps the tab bar.
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Children = [.. sections],
        };
        return WithToast(new Toolbar(Prefix + ".toolbar") { Children = [page, .. actions] });
    }

    /// <summary>The page's sections and toolbar actions, so a host can show them in another layout.</summary>
    internal (Element[] Sections, Element[] Actions) PageContent()
    {
        var text = NextApplicationController.Text;
        var import = controller.ImportContent;
        var sections = new List<Element>();
        var actions = new List<Element>();
        if (import is not null)
        {
            var state = import.State;
            if (Banners(import, text) is { } banners)
                sections.Add(banners);
            if (state.IsCommitting)
                sections.Add(new Section(Prefix + ".committing.section")
                {
                    Children = [new Progress(Prefix + ".committing") { Title = string.Empty, AccessibilityText = text("Import_CommitButton") }],
                });
            // Blocked first: a result set before the device owner changed is never shown.
            else if (state.Blocked)
                sections.Add(new Section(Prefix + ".blocked.section")
                {
                    Children = [controller.Style.Alert(Prefix + ".blocked", text("Import_ProfileNotFound"),
                        NativeMessageKind.Error, compact: true)],
                });
            else if (state.Result is { } result)
                sections.AddRange(Results(import, state, result, text));
            else
                sections.AddRange(Wizard(import, state, text));
            // Source PageHeader PrimaryActions: Import, the toolbar's plain action.
            if (state.CanCommit)
                actions.Add(new ToolbarItem(Prefix + ".commit.item")
                {
                    Placement = "primaryAction",
                    Children = [new ActionButton(Prefix + ".commit")
                    {
                        Title = text("Import_CommitButton"),
                        IsEnabled = !state.IsCommitting && !state.IsParsing,
                        Action = () => controller.RunImport(coordinator => coordinator.CommitAsync()),
                    }],
                });
        }
        return ([.. sections], [.. actions]);
    }

    internal Element WithToast(Element page) =>
        controller.Style.MessageToast(Prefix + ".toast", controller.ImportToast, controller.CloseImportToast, page);

    // Source Messages: errors and warnings on their alert surfaces with one Dismiss.
    private Section? Banners(ImportContentCoordinator import, Func<string, string> text) =>
        YouTubeImportComponent.MessageBanners(controller, Prefix, import.Messages, () =>
        {
            import.DismissMessages();
            controller.RefreshImport();
        }, text);

    // ---------------------------------------------------------------- wizard (source steps 1-6)

    private IEnumerable<Section> Wizard(ImportContentCoordinator import, ImportContentState state,
        Func<string, string> text)
    {
        var style = controller.Style;
        var locked = state.SourceLocked;
        yield return new Section(Prefix + ".step1")
        {
            Title = text("Import_Step1_Title"),
            Children =
            [
                style.Editor(Prefix + ".text", text("Import_PasteContentLabel"), state.RawText, value =>
                {
                    var could = import.CanPreview;
                    import.SetRawText(value);
                    // The Preview button follows the text; only a change of availability redraws.
                    if (could != import.CanPreview)
                        controller.RefreshImport();
                }, !locked, 8, text("Import_PastePlaceholder")),
                Caption(Prefix + ".text.hint", text("Import_PasteHint")),
            ],
        };

        var format = new List<Element>
        {
            Choice(text("Import_ContentTypeLabel"),
            [
                (nameof(ContentType.Vocabulary), text("Import_ContentType_Vocabulary")),
                (nameof(ContentType.Phrases), text("Import_ContentType_Phrases")),
                (nameof(ContentType.Sentences), text("Import_ContentType_Sentences")),
                (nameof(ContentType.Transcript), text("Import_ContentType_Transcript")),
                (nameof(ContentType.Auto), text("Import_ContentType_Auto")),
            ], state.ContentType.ToString(), Prefix + ".type",
                value => import.SetContentType(Enum.Parse<ContentType>(value)), !locked),
            Choice(text("Import_DelimiterLabel"),
            [
                (ImportDelimiters.Auto, text("Import_Delimiter_Auto")),
                (ImportDelimiters.Comma, text("Import_Delimiter_Comma")),
                (ImportDelimiters.Tab, text("Import_Delimiter_Tab")),
                (ImportDelimiters.Pipe, text("Import_Delimiter_Pipe")),
            ], state.Delimiter, Prefix + ".delimiter", import.SetDelimiter, !locked),
            Switch(text("Import_HasHeaderRow"), state.HasHeaderRow, import.SetHasHeaderRow,
                Prefix + ".header", !locked),
            new ActionButton(Prefix + ".preview")
            {
                Title = text("Import_PreviewButton"),
                Symbol = "eye",
                IsEnabled = import.CanPreview,
                Action = () => controller.RunImport(coordinator => coordinator.PreviewAsync()),
            },
        };
        if (state.IsParsing)
            format.Add(new Progress(Prefix + ".parsing") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
        yield return new Section(Prefix + ".step2") { Title = text("Import_Step2_Title"), Children = [.. format] };

        if (state.AutoDetect is { } detected && state.Step >= ImportContentStep.Harvest)
            yield return AutoDetectGate(import, state, detected, text);

        if (state.ShowTypeChooser)
            yield return new Section(Prefix + ".chooser")
            {
                Title = text("Import_SelectContentType"),
                Children =
                [
                    TypeButtons(import, state, text, Prefix + ".chooser"),
                    style.Button(Prefix + ".chooser.cancel", text("Common_Cancel"), () =>
                    {
                        import.CloseTypeChooser();
                    }, NextButtonRole.Outline),
                ],
            };

        if (state.Step >= ImportContentStep.Harvest && state.HarvestStepReady)
        {
            var harvest = new List<Element>
            {
                Caption(Prefix + ".harvest.description", text("Import_HarvestDescription")),
                Harvest(import, state.HarvestTranscript, ImportHarvest.Transcript,
                    "Import_HarvestTranscriptLabel", "Import_HarvestTranscriptHint", "transcript", text),
                Harvest(import, state.HarvestSentences, ImportHarvest.Sentences,
                    "Import_HarvestSentencesLabel", "Import_HarvestSentencesHint", "sentences", text),
                Harvest(import, state.HarvestPhrases, ImportHarvest.Phrases,
                    "Import_HarvestPhrasesLabel", "Import_HarvestPhrasesHint", "phrases", text),
                Harvest(import, state.HarvestWords, ImportHarvest.Words,
                    "Import_HarvestWordsLabel", "Import_HarvestWordsHint", "words", text),
            };
            if (state.ShowHarvestValidationError)
                harvest.Add(style.Alert(Prefix + ".harvest.error", text("Import_HarvestValidationError"),
                    NativeMessageKind.Error, compact: true));
            yield return new Section(Prefix + ".harvest") { Title = text("Import_HarvestTitle"), Children = [.. harvest] };
        }

        if (!state.HasPreview || state.Step < ImportContentStep.Preview)
            yield break;

        yield return PreviewSection(import, state, text);
        yield return new Section(Prefix + ".rows")
        {
            Children = [.. state.Rows.Select(row => PreviewRow(import, row, text))],
        };
        yield return TargetSection(import, state, text);
        yield return DedupSection(import, state, text);
    }

    private Section AutoDetectGate(ImportContentCoordinator import, ImportContentState state,
        ImportAutoDetect detected, Func<string, string> text)
    {
        var style = controller.Style;
        var type = TypeName(detected.ContentType, text);
        var confidence = Percent(detected.Confidence);
        switch (detected.Band)
        {
            case ImportConfidenceBand.High:
                return new Section(Prefix + ".autodetect.section")
                {
                    Children =
                    [
                        new Surface(Prefix + ".autodetect")
                        {
                            Axis = "horizontal",
                            Spacing = 6,
                            Children =
                            [
                                NextStyle.Glyph(Prefix + ".autodetect.symbol", "sparkles", AppColors.Text),
                                new Text(Prefix + ".autodetect.text") { Value = Format(text("Import_AutoDetected"), type, confidence) },
                            ],
                        },
                        new ActionButton(Prefix + ".autodetect.change")
                        {
                            Title = text("Import_AutoDetectChange"),
                            Symbol = "pencil",
                            Action = () => import.OpenTypeChooser(),
                        },
                    ],
                };
            case ImportConfidenceBand.Medium:
            {
                var rows = new List<Element>
                {
                    style.Text(Prefix + ".autodetect", Format(text("Import_AutoDetectLooksLike"), type, confidence),
                        SourceTextRole.Body2),
                };
                if (!state.AutoDetectConfirmed)
                {
                    rows.Add(style.Button(Prefix + ".autodetect.confirm", Format(text("Import_AutoDetectConfirm"), type),
                        () => controller.RunImport(coordinator => coordinator.ConfirmAutoDetectAsync()),
                        enabled: !state.IsParsing));
                    rows.Add(new ActionButton(Prefix + ".autodetect.pick")
                    {
                        Title = text("Import_AutoDetectPickDifferent"),
                        Symbol = "pencil",
                        Action = () => import.OpenTypeChooser(),
                    });
                }
                else
                    rows.Add(style.Text(Prefix + ".autodetect.confirmed",
                        Format(text("Import_AutoDetectConfirmedAs"), TypeName(state.ResolvedContentType, text)),
                        SourceTextRole.Caption1, NextTextTone.Success));
                return new Section(Prefix + ".autodetect.section")
                {
                    Title = text("Import_AutoDetectNotSure"),
                    Children = [.. rows],
                };
            }
            default:
            {
                var rows = new List<Element>();
                if (!string.IsNullOrEmpty(detected.Note))
                    rows.Add(Caption(Prefix + ".autodetect.note", Format(text("Import_AutoDetectLowHint"), type, confidence)));
                rows.Add(style.Text(Prefix + ".autodetect", text("Import_AutoDetectSelectType"), SourceTextRole.Body2));
                rows.Add(TypeButtons(import, state, text, Prefix + ".autodetect"));
                return new Section(Prefix + ".autodetect.section")
                {
                    Title = text("Import_AutoDetectFailed"),
                    Children = [.. rows],
                };
            }
        }
    }

    // Source TypeButtons: the four types in a grid, the chosen one filled.
    private VGrid TypeButtons(ImportContentCoordinator import, ImportContentState state, Func<string, string> text,
        string idPrefix)
    {
        ContentType[] types = [ContentType.Vocabulary, ContentType.Phrases, ContentType.Sentences, ContentType.Transcript];
        return new VGrid(idPrefix + ".types")
        {
            Columns = TypeColumns(controller.Style.ViewportWidth),
            Spacing = SourceUiLayout.ItemGap,
            RowSpacing = SourceUiLayout.ItemGap,
            Children = [.. types.Select(type =>
            {
                var selected = state.ResolvedContentType == type;
                var button = controller.Style.Button($"{idPrefix}.type.{type.ToString().ToLowerInvariant()}",
                    TypeName(type, text),
                    () => controller.RunImport(coordinator => coordinator.OverrideContentTypeAsync(type)),
                    selected ? NextButtonRole.Primary : NextButtonRole.Outline, enabled: !state.IsParsing,
                    fullWidth: true, selected: selected);
                return (Element)button;
            })],
        };
    }

    internal static int TypeColumns(double width) => width < 520 ? 2 : 4;

    internal static int FilterColumns(double width) => width < 520 ? 3 : 5;

    private Surface Harvest(ImportContentCoordinator import, bool isOn, ImportHarvest harvest, string labelKey,
        string hintKey, string id, Func<string, string> text) => new($"{Prefix}.harvest.{id}.row")
    {
        Spacing = 2,
        Alignment = "leading",
        Children =
        [
            Switch(text(labelKey), isOn, value => import.SetHarvest(harvest, value), $"{Prefix}.harvest.{id}", true),
            Caption($"{Prefix}.harvest.{id}.hint", text(hintKey)),
        ],
    };

    // ---------------------------------------------------------------- preview, target, duplicates

    private Section PreviewSection(ImportContentCoordinator import, ImportContentState state, Func<string, string> text)
    {
        var rows = new List<Element>
        {
            new LabeledContent(Prefix + ".format.detected.row")
            {
                Title = text("Import_DetectedFormat"),
                Children = [new Text(Prefix + ".format.detected")
                {
                    Value = ImportServiceText.DetectedFormat(state.DetectedFormat, text),
                }],
            },
        };
        var warnings = state.Warnings.IsDefault ? [] : state.Warnings;
        for (var index = 0; index < warnings.Length; index++)
        {
            var message = ImportServiceText.Message(warnings[index], text);
            rows.Add(new Surface($"{Prefix}.warning.{index}")
            {
                Axis = "horizontal",
                Spacing = 6,
                AccessibilityText = $"{text("NativeMessage_Warning")}: {message}",
                Children =
                [
                    new Symbol($"{Prefix}.warning.{index}.symbol")
                    {
                        Name = "exclamationmark.triangle",
                        ColorLight = WarningText.Light,
                        ColorDark = WarningText.Dark,
                    },
                    controller.Style.Text($"{Prefix}.warning.{index}.text", message, SourceTextRole.Body2,
                        color: WarningText),
                ],
            });
        }
        rows.Add(Switch(text("Vocabulary_SelectAll"), state.SelectAllRows, value =>
        {
            import.SetSelectAll(value);
            controller.RefreshImport();
        }, Prefix + ".select-all", true));
        rows.Add(controller.Style.Text(Prefix + ".selected.count",
            SelectedCount(state.SelectedCount, state.Rows.Length, text), SourceTextRole.Caption1, NextTextTone.Secondary));
        return new Section(Prefix + ".step3") { Title = text("Import_Step3_Title"), Children = [.. rows] };
    }

    private Surface PreviewRow(ImportContentCoordinator import, ImportPreviewRow row, Func<string, string> text)
    {
        var id = $"{Prefix}.row.{row.Index}";
        var number = row.RowNumber.ToString(CultureInfo.CurrentCulture);
        var badges = new List<Element> { StatusBadge(row, text, id) };
        if (row.Duplicate)
            badges.Add(Badge("doc.on.doc", text("Import_PreviewDuplicateBadge"), new("#FFF3CD", "#332701"),
                WarningText, $"{id}.duplicate",
                $"{text("Import_PreviewDuplicateBadge")}: {DuplicateReason(row.DuplicateReason, text)}"));
        if (row.AiTranslated)
            badges.Add(Badge("sparkles", text("Import_AiTranslated_Badge"), new("#CFF4FC", "#032830"),
                new("#055160", "#6EDFF6"), $"{id}.ai",
                $"{text("Import_AiTranslated_Badge")}: {text("Import_AiTranslated_Tooltip")}"));
        return new Surface(id)
        {
            Spacing = SourceUiLayout.ItemGap,
            Alignment = "leading",
            Children =
            [
                new Toggle($"{id}.select")
                {
                    SystemFont = true,
                    TintLight = AppColors.Primary.Light,
                    TintDark = AppColors.Primary.Dark,
                    Title = $"#{number}",
                    AccessibilityText = Format(text("Import_SelectRow"), number),
                    IsOn = row.Selected,
                    IsEnabled = row.Status != RowStatus.Error,
                    Changed = value =>
                    {
                        import.SetRowSelected(row.Index, value);
                        controller.RefreshImport();
                    },
                },
                new Surface($"{id}.badges") {     Axis = "horizontal", Spacing = 6, Children = [.. badges] },
                Field(text("Import_TargetLanguageTerm"), row.Target, $"{id}.target",
                    value => import.SetRowTarget(row.Index, value)),
                Field(text("Import_NativeLanguageTerm"), row.Native, $"{id}.native",
                    value => import.SetRowNative(row.Index, value)),
            ],
        };
    }

    private Surface StatusBadge(ImportPreviewRow row, Func<string, string> text, string id)
    {
        var appearance = controller.Appearance;
        var (symbol, key, fill, ink) = row.Status switch
        {
            RowStatus.Ok => ("checkmark", "Common_OKButton", appearance.Success, new SourceColorPair("#FFFFFF", "#FFFFFF")),
            RowStatus.Warning => ("exclamationmark.triangle", "NativeMessage_Warning", appearance.Warning,
                new SourceColorPair("#000000", "#000000")),
            _ => ("xmark", "Common_Error", appearance.Danger, new SourceColorPair("#FFFFFF", "#FFFFFF")),
        };
        // Source shows the row's error as the badge's title (a hover tooltip).
        var label = row.Error is { Length: > 0 } error
            ? $"{text(key)}: {ImportServiceText.Message(error, text)}"
            : text(key);
        return Badge(symbol, text(key), fill, ink, $"{id}.status", label);
    }

    private Section TargetSection(ImportContentCoordinator import, ImportContentState state, Func<string, string> text)
    {
        var style = controller.Style;
        var rows = new List<Element>
        {
            new Picker(Prefix + ".target.mode")
            {
                Title = text("Import_Step5_Title"),
                Style = "segmented",
                Options =
                [
                    new PickerOption { Value = nameof(ImportTargetMode.New), Title = text("Import_CreateNewResource") },
                    new PickerOption { Value = nameof(ImportTargetMode.Existing), Title = text("Import_AddToExistingResource") },
                ],
                Selection = state.TargetMode.ToString(),
                Changed = value =>
                {
                    import.SetTargetMode(Enum.Parse<ImportTargetMode>(value));
                    controller.RefreshImport();
                },
            },
        };
        if (state.TargetMode == ImportTargetMode.New)
        {
            rows.Add(Field(text("Import_ResourceTitleLabel"), state.NewResourceTitle, Prefix + ".title", value =>
            {
                if (import.SetNewResourceTitle(value))
                    controller.RefreshImport();
            }, text("Import_ResourceTitlePlaceholder")));
            if (state.ShowTitleValidationError)
                rows.Add(style.Alert(Prefix + ".title.error", text("Import_NewResourceTitleRequired"),
                    NativeMessageKind.Error, compact: true));
            rows.Add(Field(text("Import_ResourceDescriptionLabel"), state.NewResourceDescription,
                Prefix + ".description", import.SetNewResourceDescription, text("Import_ResourceDescriptionPlaceholder")));
            var languages = ImportContentCoordinator.Languages.Select(language => (language, language)).ToArray();
            rows.Add(Choice(text("Import_TargetLanguageLabel"), languages, state.TargetLanguage,
                Prefix + ".target.language", import.SetTargetLanguage, true));
            rows.Add(Choice(text("Import_NativeLanguageLabel"), languages, state.NativeLanguage,
                Prefix + ".native.language", import.SetNativeLanguage, true));
        }
        else
        {
            const string none = Prefix + ".resource.none";
            var options = new List<(string, string)> { (none, text("Import_SelectResourcePlaceholder")) };
            options.AddRange(state.Resources.Select(resource => (resource.Id, $"{resource.Title} ({resource.Language})")));
            // A selected id not (or not yet) in the list shows the placeholder, never the raw id.
            var selected = options.Any(option => option.Item1 == state.SelectedResourceId) ? state.SelectedResourceId : none;
            rows.Add(Choice(text("Import_SelectExistingResourceLabel"), options, selected, Prefix + ".resource",
                value => import.SetSelectedResource(value == none ? string.Empty : value), !state.ResourcesLoading));
            if (state.ResourcesLoading)
                rows.Add(new Progress(Prefix + ".resource.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
            else if (state.ResourcesErrorKey is { } error)
            {
                rows.Add(style.Alert(Prefix + ".resource.error", text(error), NativeMessageKind.Error, compact: true));
                rows.Add(new ActionButton(Prefix + ".resource.retry")
                {
                    Title = text(NativeText.Retry),
                    Symbol = "arrow.clockwise",
                    Action = () => controller.RunImport(coordinator => coordinator.RetryResourcesAsync()),
                });
            }
        }
        return new Section(Prefix + ".step5") { Title = text("Import_Step5_Title"), Children = [.. rows] };
    }

    private Section DedupSection(ImportContentCoordinator import, ImportContentState state, Func<string, string> text) =>
        new(Prefix + ".step6")
        {
            Title = text("Import_Step6_Title"),
            Children =
            [
                Option(import, text("Import_DedupMode_Skip"), text("Import_DedupMode_Skip_Help"),
                    state.DedupMode == DedupMode.Skip, DedupMode.Skip, Prefix + ".dedup.skip"),
                Option(import, text("Import_DedupMode_Update"), text("Import_DedupMode_Update_Help"),
                    state.DedupMode == DedupMode.Update, DedupMode.Update, Prefix + ".dedup.update", warningHelp: true),
                Option(import, text("Import_DedupMode_ImportAll"), text("Import_DedupMode_ImportAll_Help"),
                    state.DedupMode == DedupMode.ImportAll, DedupMode.ImportAll, Prefix + ".dedup.import-all"),
            ],
        };

    private ActionButton Option(ImportContentCoordinator import, string label, string help, bool selected, DedupMode mode,
        string id, bool warningHelp = false)
    {
        var style = controller.Style;
        return new ActionButton(id)
        {
            Style = "plain",
            AccessibilityText = $"{label}. {help}",
            AccessibilitySelected = selected,
            Action = () =>
            {
                import.SetDedupMode(mode);
                controller.RefreshImport();
            },
            Children =
            [
                new Surface(id + ".row")
                {
                    Axis = "horizontal",
                    Spacing = SourceUiLayout.ItemGap,
                    Children =
                    [
                        new Surface(id + ".text")
                        {
                            Spacing = 2,
                            Alignment = "leading",
                            Children =
                            [
                                style.Text(id + ".label", label, SourceTextRole.Body1),
                                warningHelp
                                    ? style.Text(id + ".help", help, SourceTextRole.Caption1, color: controller.Appearance.Warning)
                                    : style.Text(id + ".help", help, SourceTextRole.Caption1, NextTextTone.Secondary),
                            ],
                        },
                        new Spacer(id + ".spacer"),
                        new AppSymbol(id + ".check")
                        {
                            Name = "checkmark",
                            ColorLight = AppColors.PrimaryText.Light,
                            ColorDark = AppColors.PrimaryText.Dark,
                            ImageScale = NextStyle.SourceImageScale,
                            Opacity = selected ? 1 : 0,
                        },
                    ],
                },
            ],
        };
    }

    // ---------------------------------------------------------------- results (source step 7)

    private IEnumerable<Section> Results(ImportContentCoordinator import, ImportContentState state,
        ContentImportResult result, Func<string, string> text)
    {
        var appearance = controller.Appearance;
        yield return new Section(Prefix + ".results")
        {
            Children =
            [
                new Surface(Prefix + ".complete")
                {
                    Axis = "horizontal",
                    Spacing = 6,
                    Children =
                    [
                        new Symbol(Prefix + ".complete.symbol")
                        {
                            Name = "checkmark.circle.fill",
                            ColorLight = appearance.Success.Light,
                            ColorDark = appearance.Success.Dark,
                        },
                        controller.Style.Text(Prefix + ".complete.text", text("Import_ImportComplete"), SourceTextRole.Body1,
                            color: appearance.Success),
                    ],
                },
                Stat(result.CreatedCount, text("Import_Created"), appearance.Success, "created"),
                Stat(result.SkippedCount, text("Import_Skipped"), new("#0DCAF0", "#6EDFF6"), "skipped"),
                Stat(result.UpdatedCount, text("Import_Updated"), appearance.Warning, "updated"),
                Stat(result.FailedCount, text("Import_Failed"), appearance.Danger, "failed"),
                new ActionButton(Prefix + ".view-resource")
                {
                    Title = text("Import_ViewResource"),
                    Symbol = "book",
                    Action = () =>
                    {
                        if (!string.IsNullOrEmpty(result.ResourceId))
                            controller.ViewImportedResource(result.ResourceId);
                    },
                },
                new ActionButton(Prefix + ".import-more")
                {
                    Title = text("Import_ImportMore"),
                    Symbol = "arrow.clockwise",
                    Action = () => import.StartNewImport(),
                },
            ],
        };

        if (result.Items.Count == 0)
            yield break;
        var pills = new List<Element>
        {
            Pill(import, text("Import_FilterAll"), result.Items.Count, null, state.ResultFilter, "all"),
        };
        if (result.CreatedCount > 0)
            pills.Add(Pill(import, text("Import_Created"), result.CreatedCount, ImportItemStatus.Created, state.ResultFilter, "created"));
        if (result.UpdatedCount > 0)
            pills.Add(Pill(import, text("Import_Updated"), result.UpdatedCount, ImportItemStatus.Updated, state.ResultFilter, "updated"));
        if (result.SkippedCount > 0)
            pills.Add(Pill(import, text("Import_Skipped"), result.SkippedCount, ImportItemStatus.Skipped, state.ResultFilter, "skipped"));
        if (result.FailedCount > 0)
            pills.Add(Pill(import, text("Import_Failed"), result.FailedCount, ImportItemStatus.Failed, state.ResultFilter, "failed"));
        var rows = new List<Element>
        {
            new VGrid(Prefix + ".filter")
            {
                Columns = FilterColumns(controller.Style.ViewportWidth),
                Spacing = SourceUiLayout.ItemGap,
                RowSpacing = SourceUiLayout.ItemGap,
                Children = [.. pills],
            },
        };
        rows.AddRange(state.FilteredItems.Select(Element (item, index) => ResultRow(item, index, text)));
        yield return new Section(Prefix + ".details") { Title = text("Import_ResultDetails"), Children = [.. rows] };
    }

    private LabeledContent Stat(int value, string label, SourceColorPair color, string id)
    {
        var count = value.ToString(CultureInfo.CurrentCulture);
        return new LabeledContent($"{Prefix}.stat.{id}")
        {
            Title = label,
            AccessibilityText = $"{label}: {count}",
            Children = [controller.Style.Text($"{Prefix}.stat.{id}.value", count, SourceTextRole.Body1Strong, color: color)],
        };
    }

    private ActionButton Pill(ImportContentCoordinator import, string label, int count, ImportItemStatus? status,
        ImportItemStatus? current, string id)
    {
        var selected = status == current;
        var button = controller.Style.Button($"{Prefix}.filter.{id}", $"{label} {count.ToString(CultureInfo.CurrentCulture)}",
            () =>
            {
                import.SetResultFilter(status);
                controller.RefreshImport();
            }, selected ? NextButtonRole.Primary : NextButtonRole.Outline, fullWidth: true, compact: true,
            selected: selected);
        return button;
    }

    // Source ResultRow: a row whose word can open (CanOpenWord) is a plain button with the
    // open-in-editor glyph after the lemma; it opens the word editor over the results.
    private ActionButton ResultRow(ContentImportItemResult item, int index, Func<string, string> text)
    {
        var clickable = ImportContentCoordinator.CanOpenWord(item);
        var style = controller.Style;
        var appearance = controller.Appearance;
        var id = $"{Prefix}.item.{index}";
        var (typeSymbol, typeKey) = item.Type switch
        {
            LexicalUnitType.Word => ("textformat", "Vocabulary_FilterTypeWord"),
            LexicalUnitType.Phrase => ("quote.bubble", "Vocabulary_FilterTypePhrase"),
            LexicalUnitType.Sentence => ("text.alignleft", "Vocabulary_FilterTypeSentence"),
            _ => ("questionmark.circle", "Vocabulary_Unknown"),
        };
        var (statusSymbol, statusKey, statusFill, statusInk) = item.Status switch
        {
            ImportItemStatus.Created => ("plus.circle", "Import_Created", appearance.Success, new SourceColorPair("#FFFFFF", "#FFFFFF")),
            ImportItemStatus.Updated => ("pencil", "Import_Updated", appearance.Warning, new SourceColorPair("#000000", "#000000")),
            ImportItemStatus.Skipped => ("forward", "Import_Skipped", new SourceColorPair("#0DCAF0", "#0DCAF0"),
                new SourceColorPair("#000000", "#000000")),
            ImportItemStatus.Failed => ("xmark.circle", "Import_Failed", appearance.Danger, new SourceColorPair("#FFFFFF", "#FFFFFF")),
            _ => ("questionmark.circle", "Vocabulary_Unknown", appearance.SecondaryText, new SourceColorPair("#FFFFFF", "#FFFFFF")),
        };
        var reason = ImportServiceText.Message(item.Reason, text);
        var lemma = new List<Element> { style.Text(id + ".lemma", item.Lemma, SourceTextRole.Body1Strong) };
        if (clickable)
            lemma.Add(NextStyle.Glyph(id + ".lemma.open", "arrow.up.right.square", AppColors.Secondary, imageScale: NextStyle.SourceImageScale));
        var badges = new List<Element>
        {
            Badge(typeSymbol, text(typeKey), appearance.SecondarySurface, appearance.Text, $"{id}.type", text(typeKey)),
            Badge(statusSymbol, text(statusKey), statusFill, statusInk, $"{id}.status", text(statusKey)),
        };
        var column = new List<Element>
        {
            // Source ImportContent.razor:125: the wide table's lemma cell has min-width:140px.
            new Surface(id + ".lemma.row") { Axis = "horizontal", Spacing = 4, MinWidth = WideResultRows ? 140 : 0, Children = [.. lemma] },
            WideResultRows
                ? new Surface(id + ".native.cell")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Children = [style.Text(id + ".native", item.NativeLanguageTerm, SourceTextRole.Body2, NextTextTone.Secondary)],
                }
                : style.Text(id + ".native", item.NativeLanguageTerm, SourceTextRole.Body2, NextTextTone.Secondary),
        };
        // Source: the badges and the reason share one flex row on a wide window.
        var trailing = WideResultRows ? badges : column;
        if (!WideResultRows)
            column.Add(new Surface(id + ".badges") { Axis = "horizontal", Spacing = 6, Children = [.. badges] });
        if (reason.Length > 0)
            trailing.Add(new Surface(id + ".reason")
            {
                Axis = "horizontal",
                Spacing = 4,
                Children =
                [
                    new AppSymbol(id + ".reason.symbol")
                    {
                        Name = "exclamationmark.circle",
                        ColorLight = AppColors.Danger.Light,
                        ColorDark = AppColors.Danger.Dark,
                        ImageScale = NextStyle.SourceImageScale,
                    },
                    style.Text(id + ".reason.text", reason, SourceTextRole.Caption1, NextTextTone.Danger),
                ],
            });
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = clickable,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            AccessibilityText = string.Join(", ", new[] { item.Lemma, item.NativeLanguageTerm, text(typeKey), text(statusKey), reason }
                .Where(part => !string.IsNullOrWhiteSpace(part))),
            Action = () =>
            {
                if (clickable && item.VocabularyWordId is { } word)
                    controller.OpenImportedWord(word);
            },
            Children = [WideResultRows
                ? new Surface(id + ".body")
                {
                    Axis = "horizontal",
                    Spacing = 16,
                    Alignment = "center",
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Children = [.. column, new Surface(id + ".badges")
                    {
                        Axis = "horizontal",
                        Spacing = 8,
                        Alignment = "center",
                        // The tags keep their size; the translation column takes the rest.
                        LayoutPriority = 1,
                        Children = [.. badges],
                    }],
                }
                : new Surface(id + ".body")
                {
                    Spacing = 4,
                    Alignment = "leading",
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Children = [.. column],
                }],
        };
    }

    // ---------------------------------------------------------------- small pieces

    private Surface Badge(string symbol, string label, SourceColorPair fill, SourceColorPair ink, string id,
        string accessibility) => new(id)
    {
        Axis = "horizontal",
        Spacing = 3,
        PaddingTop = 4,
        PaddingBottom = 4,
        PaddingLeading = 8,
        PaddingTrailing = 8,
        CornerRadius = 6,
        FillLight = fill.Light,
        FillDark = fill.Dark,
        AccessibilityText = accessibility,
        Children =
        [
            new AppSymbol(id + ".symbol")
            {
                Name = symbol,
                ColorLight = ink.Light,
                ColorDark = ink.Dark,
                ImageScale = NextStyle.SourceImageScale,
            },
            controller.Style.Text(id + ".label", label, SourceTextRole.BadgeSmall, color: ink),
        ],
    };

    private static Picker Choice(string label, IReadOnlyList<(string Value, string Title)> options, string selected,
        string id, Action<string> changed, bool enabled) => new(id)
    {
        SystemFont = true,
        TintLight = AppColors.PrimaryText.Light,
        TintDark = AppColors.PrimaryText.Dark,
        Title = label,
        Style = "menu",
        IsEnabled = enabled,
        Options = [.. options.Select(option => new PickerOption { Value = option.Value, Title = option.Title })],
        Selection = selected,
        Changed = changed,
    };

    private static Toggle Switch(string label, bool isOn, Action<bool> changed, string id, bool enabled) => new(id)
    {
        SystemFont = true,
        TintLight = AppColors.Primary.Light,
        TintDark = AppColors.Primary.Dark,
        Title = label,
        IsOn = isOn,
        IsEnabled = enabled,
        Changed = changed,
    };

    private static LabeledContent Field(string label, string value, string id, Action<string> changed,
        string placeholder = "") => new(id + ".row")
    {
        Title = label,
        Children = [new TextField(id)
        {
            Placeholder = placeholder,
            Value = value,
            AccessibilityText = label,
            Changed = changed,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
        }],
    };

    private StyledText Caption(string id, string value) =>
        controller.Style.Text(id, value, SourceTextRole.Caption1, NextTextTone.Secondary);

    private static string SelectedCount(int selected, int total, Func<string, string> text) =>
        $"{text("Import_SelectedCount")}: {selected.ToString(CultureInfo.CurrentCulture)} / "
        + total.ToString(CultureInfo.CurrentCulture);

    private static string DuplicateReason(string? reason, Func<string, string> text) => reason switch
    {
        "AlreadyInVocabulary" => text("Import_PreviewDuplicate_AlreadyInVocabulary"),
        "DuplicateWithinBatch" => text("Import_PreviewDuplicate_DuplicateWithinBatch"),
        _ => text("Import_PreviewDuplicateBadge"),
    };

    private static string TypeName(ContentType type, Func<string, string> text) => type switch
    {
        ContentType.Vocabulary => text("Import_ContentType_Vocabulary"),
        ContentType.Phrases => text("Import_ContentType_Phrases"),
        ContentType.Sentences => text("Import_ContentType_Sentences"),
        ContentType.Transcript => text("Import_ContentType_Transcript"),
        _ => text("Import_ContentType_Auto"),
    };

    private static string Percent(float confidence) =>
        (confidence * 100).ToString("F0", CultureInfo.CurrentCulture) + "%";

    private static string Format(string template, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, template, values);
}
