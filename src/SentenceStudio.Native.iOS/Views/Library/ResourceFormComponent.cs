using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Common;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>
/// The resource add and edit form (source Features/LearningResources/LearningResourceView,
/// FieldsView, VocabularyView, QuickAddView and StudyHistoryView) on the shared presenter
/// through <see cref="AppResourcesBrowser"/>.
/// </summary>
/// <remarks>
/// A component root keeps one key, so add and edit are separate instances. Save and the
/// Delete icon are toolbar actions; Delete asks first. Quick add and the edit page's paste
/// import open as sheets, as in the source.
/// </remarks>
internal sealed class ResourceFormComponent(AppController controller, bool creating) : Component
{
    private const string Id = "native.resources.form.";

    private string ScreenId => creating ? "native.resources.add.screen" : "native.resources.edit.screen";

    private string DialogId => creating ? "native.resources.add.delete" : "native.resources.edit.delete";

    private string SheetId => creating ? "native.resources.add.sheet" : "native.resources.edit.sheet";

    // Source ApplicationScene.cs:776-787: the conflict alert shows once each time the phase
    // becomes Conflict; Keep Editing (or a dismiss) leaves the inline notice and Reload.
    private bool _conflictAcknowledged;

    protected override Element Body()
    {
        var text = AppController.Text;
        var resources = controller.ResourceForm;
        var title = text(creating ? "ResourceAdd_Title" : "Resources_Title");
        if (resources is not { IsFormOpen: true } || resources.IsCreating != creating)
            return Wrap(null, null, () => { }, () => { }, _ => { },
                new Toolbar(ScreenId + ".toolbar")
                {
                    Children = [ConflictAlert(false, null, text, Page([], title))],
                });
        var state = resources.FormState;
        var conflict = state.Phase == NativeResourceDetailPhase.Conflict;
        if (!conflict)
            _conflictAcknowledged = false;
        // Source ResourceFormTitle: the edit page shows the resource's (draft) title.
        if (!creating && state.Title is { Length: > 0 } named)
            title = named;
        var page = ConflictAlert(conflict && !_conflictAcknowledged, resources, text,
            Page(Sections(state, resources, text), title, SplitLayout.ResourceFormHidesTabBar(creating, state.IsSmartResource,
                controller.IsResourceFormFromStudy)));
        var toolbar = new List<Element> { page };
        toolbar.AddRange(Actions(state, resources, text).Select((action, index) =>
            new ToolbarItem($"{ScreenId}.action.{index}") { Placement = "primaryAction", Children = [action] }));
        return Wrap(resources.FormDeleteMessage, SheetDestination(state, resources, text),
            () => controller.RunResources(resources.ConfirmDeleteAsync), resources.CancelDelete,
            resources.OnSheetDismissed,
            new Toolbar(ScreenId + ".toolbar") { Children = [.. toolbar] });
    }

    // Source ApplicationScene.cs:693-703: the file importer wraps the sheet, inside the delete
    // confirmation. One file event comes after Dismissed; C# closes it in every outcome. The
    // sheet's Dismissed comes after a swipe and after a C# close (Choose File opens from it).
    private Element Wrap(string? message, Element? sheet, Action confirm, Action cancel,
        Action<string> sheetDismissed,
        Element page)
    {
        var resources = controller.ResourceForm;
        return SkillsListComponent.Confirmation(DialogId, message, confirm, cancel,
            new FileImporter(Id + "vocabulary.file.importer")
            {
                IsPresented = resources is { IsFileImporterPresented: true, IsFormOpen: true }
                    && resources.IsCreating == creating,
                ContentTypes = AppResourcesBrowser.FileContentTypes,
                MaxBytes = AppResourcesBrowser.FileMaxBytes,
                Dismissed = _ => resources?.OnFileImporterClosed(),
                Cancelled = _ => resources?.OnFileImporterClosed(),
                Failed = code => resources?.OnFileImportFailed(code),
                Imported = file =>
                {
                    if (resources is not null)
                        controller.RunResources(() => resources.ImportFileAsync(file.Bytes, file.Name));
                },
                Children =
                [
                    new Sheet(SheetId)
                    {
                        Destination = sheet,
                        Detents = "medium,large",
                        DragIndicator = "visible",
                        Dismissed = sheetDismissed,
                        Children = [page],
                    },
                ],
            });
    }

    private Alert ConflictAlert(bool presented, AppResourcesBrowser? resources, Func<string, string> text,
        Element page) => new(Id + "conflict.alert")
    {
        Title = text("NativeResources_ConflictTitle"),
        Message = text("NativeResources_Conflict"),
        IsPresented = presented,
        Actions =
        [
            new DialogAction { Identifier = NativeAccess.ResourceReload, Title = text("NativeResources_ReloadDiscard") },
            new DialogAction { Identifier = "native.resources.edit.conflict.keep", Title = text("NativeResources_KeepEditing") },
        ],
        Selected = id =>
        {
            _conflictAcknowledged = true;
            if (id == NativeAccess.ResourceReload && resources is not null)
                controller.RunResources(resources.ReloadDraftAsync);
            else
                Render("conflict-keep");
        },
        Dismissed = _ =>
        {
            if (_conflictAcknowledged)
                return;
            _conflictAcknowledged = true;
            Render("conflict-dismissed");
        },
        Children = [page],
    };

    private Form Page(List<Element> sections, string title, bool hidesTabBar = true) => new(ScreenId)
    {
        TitleDisplayMode = "inline",
        // Source LearningResourceView.cs:228 (NativeForm.Page): a drag of the rows puts the keyboard away.
        ScrollDismissesKeyboard = "interactively",
        // In a regular width the Library split keeps the tab bar (AppRootComponent.LibrarySplit).
        TabBarHidden = hidesTabBar, TabBarHiddenOnlyInCompactWidth = NativeDeviceIdiom.IsPhone,
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        RowBackgroundLight = AppColors.Card.Light,
        RowBackgroundDark = AppColors.Card.Dark,
        Title = title,
        Children = [.. sections],
    };

    private static bool Busy(LearningResourceViewState state) =>
        state.IsSaving || state.IsReloading || state.IsGenerating || state.IsImporting
        || state.IsQuickAddAttaching
        || state.Phase is NativeResourceDetailPhase.Saving or NativeResourceDetailPhase.Deleting;

    // Source WithToolbar: Delete (a trash icon, edit only) then one plain-text Save.
    private IEnumerable<ActionButton> Actions(LearningResourceViewState state, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        var editable = !state.IsSmartResource && state.Phase is NativeResourceDetailPhase.Ready
            or NativeResourceDetailPhase.Creating or NativeResourceDetailPhase.SaveError;
        if (!editable)
            yield break;
        var busy = Busy(state);
        if (!creating)
            yield return new ActionButton(Id + "delete.request")
            {
                Title = text("Common_Delete"),
                Symbol = "trash",
                Role = "destructive",
                IsEnabled = !busy,
                Action = resources.RequestDelete,
            };
        yield return new ActionButton(NativeAccess.ResourceSave)
        {
            Title = text("Common_Save"),
            IsEnabled = !busy && resources.CanSave,
            Action = () => controller.RunResources(resources.SaveAsync),
        };
    }

    private List<Element> Sections(LearningResourceViewState state, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        var style = controller.PageStyle;
        var sections = new List<Element>();
        var unavailable = state.Phase is NativeResourceDetailPhase.Idle or NativeResourceDetailPhase.Loading
            or NativeResourceDetailPhase.NotFound or NativeResourceDetailPhase.LoadError
            or NativeResourceDetailPhase.Blocked;
        var busy = Busy(state);
        if (creating && state.IsSaving)
        {
            sections.Add(new Section(Id + "notices")
            {
                Children = [new Progress(Id + "status") { Title = string.Empty, AccessibilityText = text("Common_Save") }],
            });
            return sections;
        }
        var notices = new List<Element>();
        if (!creating && state.IsSaving)
            notices.Add(new Progress(Id + "saving") { Title = string.Empty, AccessibilityText = text("Common_Save") });
        if (state.Status is { Length: > 0 } status)
            notices.Add(style.Text(Id + "status", status, TextRole.Body2, AppTextTone.Secondary));
        if (state.ErrorKey is { } error
            && !(state.IsSmartResource && state.Phase == NativeResourceDetailPhase.ReadOnly
                && error == "ResourceEdit_AutoUpdated"))
            notices.Add(style.Alert(state.Phase == NativeResourceDetailPhase.Conflict
                    ? NativeAccess.ResourceConflict : Id + "error",
                FormatError(error, text, state.StoredTitle), NativeMessageKind.Error, compact: true));
        if (unavailable)
        {
            if (state.Status is null && state.ErrorKey is null)
                notices.Add(state.Phase == NativeResourceDetailPhase.Loading
                    ? new Progress(Id + "status") { Title = string.Empty, AccessibilityText = text("Common_Loading") }
                    : style.Text(Id + "status", text("NativeResources_LoadError"), TextRole.Body1));
            if (state.Phase == NativeResourceDetailPhase.LoadError)
                notices.Add(new ActionButton(Id + "retry")
                {
                    Title = text(NativeText.Retry),
                    Action = () => controller.RunResources(resources.ReloadFormAsync),
                });
            notices.Add(new ActionButton(NativeAccess.ResourceCancel)
            {
                Title = text("Common_Cancel"),
                IsEnabled = !busy,
                Action = controller.CloseResourceForm,
            });
            sections.Add(new Section(Id + "notices") { Children = [.. notices] });
            return sections;
        }
        if (state.IsSmartResource)
            notices.Insert(0, new Surface(Id + "readonly")
            {
                Alignment = "leading",
                Spacing = 4,
                Children =
                [
                    new Surface(Id + "readonly.label")
                    {
                        Axis = "horizontal",
                        Spacing = 6,
                        Children =
                        [
                            AppStyle.Glyph(Id + "readonly.icon", "sparkles", AppColors.PrimaryText),
                            style.Text(Id + "readonly.title", text("ResourceEdit_SmartResource"), TextRole.Body1, AppTextTone.Primary),
                        ],
                    },
                    style.Text(Id + "readonly.message", text("ResourceEdit_AutoUpdated"), TextRole.Body2, AppTextTone.Secondary),
                ],
            });
        if (notices.Count > 0)
            sections.Add(new Section(Id + "notices") { Children = [.. notices] });

        var readOnly = state.IsSmartResource;
        var enabled = !busy;
        var basic = new List<Element>
        {
            Field(text(creating ? "ResourceAdd_TitleLabel" : "ResourceEdit_Title"), state.Title,
                NativeAccess.ResourceTitle, value => resources.ChangeDraft(NativeResourceField.Title, value),
                readOnly, enabled, text(creating ? "ResourceAdd_TitlePlaceholder" : "Common_Required")),
            Select(text(creating ? "ResourceAdd_MediaTypeLabel" : "ResourceEdit_MediaType"), state.MediaType,
                Constants.MediaTypes, Id + "media.type",
                value => resources.ChangeDraft(NativeResourceField.MediaType, value), readOnly, enabled),
            Select(text(creating ? "ResourceAdd_LanguageLabel" : "ResourceEdit_Language"), state.Language,
                Constants.Languages, Id + "language",
                value => resources.ChangeDraft(NativeResourceField.Language, value), readOnly, enabled && !state.LanguageFixed),
        };
        // Under the type, which says it when nothing is chosen.
        if (state.HasSource)
            basic.Insert(2, SourcePicker(state, resources, enabled, text));
        if (!creating && !readOnly)
            basic.Add(Field(text("ResourceEdit_MediaUrl"), state.MediaUrl, Id + "media.url",
                value => resources.ChangeDraft(NativeResourceField.MediaUrl, value), false, enabled, "https://..."));
        basic.Add(Field(text(creating ? "ResourceAdd_TagsLabel" : "ResourceEdit_Tags"), state.Tags,
            NativeAccess.ResourceTags, value => resources.ChangeDraft(NativeResourceField.Tags, value),
            readOnly, enabled, text(creating ? "ResourceAdd_TagsPlaceholder" : "Common_Optional")));
        if (!creating)
        {
            basic.Add(Value(text("ResourceEdit_Created"),
                NativeResourceDateFormatter.DetailCreatedDate(state.CreatedAt, state.IsSmartResource), Id + "created"));
            basic.Add(Value(text("ResourceEdit_Updated"),
                NativeResourceDateFormatter.DetailUpdatedDate(state.UpdatedAt), Id + "updated"));
        }
        sections.Add(new Section(Id + "basic")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text(creating ? "ResourceAdd_BasicInfo" : "ResourceEdit_BasicInfo"),
            Children = [.. basic],
        });
        sections.Add(Area(text(creating ? "ResourceAdd_DescriptionLabel" : "ResourceEdit_Description"),
            state.Description, NativeAccess.ResourceDescription,
            value => resources.ChangeDraft(NativeResourceField.Description, value), readOnly, enabled,
            placeholder: creating ? text("ResourceAdd_DescriptionPlaceholder") : string.Empty));
        if (!creating)
            AddStudyHistory(sections, state.Study, resources, text);
        if (creating && state.MediaType != "Vocabulary List")
        {
            sections.Add(new Section(Id + "media.section")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = text("ResourceAdd_MediaContent"),
                Children = [Field(text("ResourceAdd_MediaUrlLabel"), state.MediaUrl, Id + "media.url",
                    value => resources.ChangeDraft(NativeResourceField.MediaUrl, value), false, enabled, "https://...")],
            });
            sections.Add(Area(text("ResourceAdd_TranscriptLabel"), state.Transcript, Id + "transcript",
                value => resources.ChangeDraft(NativeResourceField.Transcript, value), false, enabled, 5,
                text("ResourceAdd_TranscriptPlaceholder")));
            sections.Add(Area(text("ResourceAdd_TranslationLabel"), state.Translation, Id + "translation",
                value => resources.ChangeDraft(NativeResourceField.Translation, value), false, enabled, 5,
                text("ResourceAdd_TranslationPlaceholder")));
        }
        if (!creating && !readOnly)
        {
            sections.Add(Area(text("ResourceEdit_Transcript"), state.Transcript, Id + "transcript",
                value => resources.ChangeDraft(NativeResourceField.Transcript, value), false, enabled, 6));
            sections.Add(Area(text("ResourceEdit_Translation"), state.Translation, Id + "translation",
                value => resources.ChangeDraft(NativeResourceField.Translation, value), false, enabled, 6));
        }
        AddVocabulary(sections, state, busy, resources, text);
        if (state.HasDraft && (state.Phase is NativeResourceDetailPhase.Conflict
                or NativeResourceDetailPhase.NotFound or NativeResourceDetailPhase.ReadOnly
            || state.ErrorKey is "NativeResources_ReloadError" or "NativeResources_SaveInvalid"))
            sections.Add(new Section(Id + "reload.section")
            {
                Children = [new ActionButton(NativeAccess.ResourceReload)
                {
                    Title = text("NativeResources_ReloadDiscard"),
                    IsEnabled = !busy,
                    Action = () => controller.RunResources(resources.ReloadDraftAsync),
                }],
            });
        return sections;
    }

    internal static string FormatError(string key, Func<string, string> text, string? storedTitle = null) =>
        key is "ResourceEdit_DeleteFailed" or "FailedToLoadVocabularyData"
            ? string.Format(CultureInfo.CurrentCulture, text(key), text("Common_Error"))
            : NativeMyWordsText.Of(text, key, storedTitle);

    // ------------------------------------------------------------------ fields

    private Element Field(string label, string? value, string id, Action<string> changed, bool readOnly,
        bool enabled, string placeholder = "") =>
        readOnly
            ? Value(label, value, id)
            : new LabeledContent(id + ".row")
            {
                Title = label,
                Children = [new TextField(id)
                {
                    Placeholder = placeholder,
                    Value = value ?? string.Empty,
                    AccessibilityText = label,
                    IsEnabled = enabled,
                    Changed = changed,
                    // Source LabeledContent rows: the value at the row's end.
                    TextAlignment = "trailing",
                    SubmitBehavior = "dismiss",
                    // Source Field sets no placeholder colour (system placeholder); only the
                    // source Area text editor uses TertiaryText.
                }],
            };

    private static LabeledContent Value(string label, string? value, string id) => new(id + ".row")
    {
        Title = label,
        Children = [new Text(id) { Value = value ?? string.Empty }],
    };

    private Section Area(string label, string? value, string id, Action<string> changed, bool readOnly,
        bool enabled, int rows = 3, string placeholder = "") => new(id + ".section")
    {
        HeaderColorLight = AppColors.Text.Light,
        HeaderColorDark = AppColors.Text.Dark,
        Title = label,
        Children = [readOnly
            ? new Text(id) { Value = value ?? string.Empty }
            : controller.PageStyle.Editor(id, label, value ?? string.Empty, changed, enabled, rows, placeholder)],
    };

    /// <summary>Source ResourceRequiredPicker: a value outside the catalog stays, first.</summary>
    private static Element Select(string label, string? current, IReadOnlyList<string> catalog, string id,
        Action<string> changed, bool readOnly, bool enabled)
    {
        if (readOnly)
            return Value(label, current, id);
        var picker = new ResourceRequiredPicker(current, catalog);
        var selected = picker.SelectedIndex >= 0 ? picker.Options[picker.SelectedIndex] : picker.Options[0];
        return new Picker(id)
        {
            SystemFont = true,
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            Title = label,
            Style = "menu",
            IsEnabled = enabled,
            Options = [.. picker.Options.Select(value => new PickerOption { Value = value, Title = value })],
            Selection = selected,
            Changed = value =>
            {
                var index = picker.Options.ToList().IndexOf(value);
                if (index >= 0)
                    picker.Select(index, changed);
            },
        };
    }

    /// <summary>"Where is this from?": six kinds, or not set, which names what the type says.</summary>
    private static Picker SourcePicker(LearningResourceViewState state, AppResourcesBrowser resources,
        bool enabled, Func<string, string> text) => new(Id + "source")
    {
        SystemFont = true,
        TintLight = AppColors.PrimaryText.Light,
        TintDark = AppColors.PrimaryText.Dark,
        Title = text("WordSource_Question"),
        Style = "menu",
        IsEnabled = enabled,
        Options =
        [
            new PickerOption { Value = SourceNotSet, Title = WordSources.NotSetText(state.MediaType, text) },
            .. WordSources.All.Select(source => new PickerOption { Value = source, Title = text(WordSources.TextKey(source)) }),
        ],
        Selection = WordSources.Known(state.SourceKind) ?? SourceNotSet,
        Changed = value => resources.ChangeDraft(NativeResourceField.SourceKind, WordSources.Known(value)),
    };

    private const string SourceNotSet = "not-set";

    // ------------------------------------------------------------------ study history

    private void AddStudyHistory(List<Element> sections, NativeResourceStudyState study,
        AppResourcesBrowser resources, Func<string, string> text)
    {
        var style = controller.PageStyle;
        switch (study.Phase)
        {
            case NativeResourceStudyPhase.Loading:
                sections.Add(new Section(Id + "study")
                {
                    HeaderColorLight = AppColors.Text.Light,
                    HeaderColorDark = AppColors.Text.Dark,
                    Title = text("ResourceEdit_StudyHistory"),
                    Children = [new Progress(Id + "study.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") }],
                });
                return;
            case NativeResourceStudyPhase.Failed:
                sections.Add(new Section(Id + "study")
                {
                    HeaderColorLight = AppColors.Text.Light,
                    HeaderColorDark = AppColors.Text.Dark,
                    Title = text("ResourceEdit_StudyHistory"),
                    Children =
                    [
                        style.Alert(Id + "study.error", text("ResourceEdit_StudyLoadFailed"), NativeMessageKind.Error, compact: true),
                        new ActionButton(Id + "study.retry")
                        {
                            Title = text(NativeText.Retry),
                            Action = () => controller.RunResources(resources.RetryStudyHistoryAsync),
                        },
                    ],
                });
                return;
            case NativeResourceStudyPhase.Ready when study.Summary is { } summary:
                var lines = ResourceStudyText.From(summary, text, CultureInfo.CurrentUICulture);
                sections.Add(new Section(Id + "study")
                {
                    HeaderColorLight = AppColors.Text.Light,
                    HeaderColorDark = AppColors.Text.Dark,
                    Title = lines.StudyTitle,
                    Children = [.. StudyRows(lines.StudyEmpty, "study.empty", lines.Study)],
                });
                sections.Add(new Section(Id + "mastery")
                {
                    HeaderColorLight = AppColors.Text.Light,
                    HeaderColorDark = AppColors.Text.Dark,
                    Title = lines.MasteryTitle,
                    Children = [.. StudyRows(lines.MasteryEmpty, "mastery.empty", lines.Mastery)],
                });
                return;
        }
    }

    private IEnumerable<Element> StudyRows(string? empty, string emptyId, IReadOnlyList<ResourceStudyLine> lines) =>
        empty is { } message
            ? [controller.PageStyle.Text(Id + emptyId, message, TextRole.Body2, AppTextTone.Secondary)]
            : lines.Select(line => (Element)Value(line.Label, line.Value, Id + line.Id));

    // ------------------------------------------------------------------ vocabulary

    private void AddVocabulary(List<Element> sections, LearningResourceViewState state, bool busy,
        AppResourcesBrowser resources, Func<string, string> text)
    {
        var style = controller.PageStyle;
        if (creating)
        {
            sections.Add(new Section(Id + "vocabulary.import.section")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = text("ResourceAdd_VocabularySection"),
                Children = [.. ImportRows(state, busy, resources, text, includeImport: true)],
            });
            if (state.Vocabulary.Count > 0)
                sections.Add(new Section(Id + "vocabulary.staged")
                {
                    HeaderColorLight = AppColors.Text.Light,
                    HeaderColorDark = AppColors.Text.Dark,
                    Title = string.Format(CultureInfo.CurrentCulture, text("ResourceAdd_VocabWordsAdded"),
                        state.Vocabulary.Count),
                    Children = [.. state.Vocabulary.Select(word => StagedRow(word, busy, resources, text))],
                });
            return;
        }
        var rows = new List<Element>();
        if (!state.IsSmartResource && !string.IsNullOrWhiteSpace(state.Transcript))
            rows.Add(state.IsGenerating
                ? new Progress("native.resources.edit.generate.progress") { Title = text("ResourceEdit_Generating") }
                : RowAction("native.resources.edit.generate", text("ResourceEdit_GenerateFromTranscript"), "sparkles",
                    !busy, () => controller.RunResources(resources.GenerateVocabularyAsync)));
        if (!state.IsSmartResource)
        {
            rows.Add(RowAction("native.resources.edit.quick.add", text("ResourceEdit_QuickAddLabel"), "plus",
                state.CanQuickAdd && !busy, resources.OpenQuickAdd));
            if (!state.CanQuickAdd && state.Phase != NativeResourceDetailPhase.Conflict)
                rows.Add(style.Text("native.resources.edit.quick.hint", text(
                    string.IsNullOrWhiteSpace(state.Language)
                    || string.Equals(state.Language, "Other", StringComparison.OrdinalIgnoreCase)
                        ? "ResourceEdit_SetLanguageFirst" : "NativeResources_SaveLanguageBeforeQuickAdd"),
                    TextRole.Caption1, AppTextTone.Secondary));
            rows.Add(RowAction("native.resources.edit.bulk.toggle", text("ResourceEdit_BulkImportToggle"),
                "square.and.arrow.down", !busy, resources.OpenBulk));
            if (state.IsImporting)
                rows.Add(new Progress(Id + "vocabulary.import.progress") { Title = text("ResourceEdit_Importing") });
            if (state.FileStatus is { Length: > 0 } fileStatus)
                rows.Add(FileStatus(fileStatus));
        }
        if (state.Vocabulary.Count == 0)
            rows.Add(style.Text(Id + "vocabulary.empty", text("ResourceEdit_NoVocabYet"), TextRole.Body2,
                AppTextTone.Secondary));
        else
        {
            // Source: a long list builds its first rows and Load More adds the next ones.
            rows.AddRange(state.Vocabulary.Take(resources.WordWindow)
                .Select(word => EditRow(word, state.IsSmartResource, busy, resources, text)));
            if (state.Vocabulary.Count > resources.WordWindow)
                rows.Add(RowAction(Id + "vocabulary.more", text("Common_LoadMore"), null, true, resources.ShowMoreWords));
        }
        sections.Add(new Section(Id + "vocabulary")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = string.Format(CultureInfo.CurrentCulture, text("ResourceEdit_VocabularySection"),
                state.Vocabulary.Count),
            Children = [.. rows],
        });
    }

    private static ActionButton RowAction(string id, string title, string? symbol, bool enabled, Action action) =>
        new(id)
        {
            Title = title,
            Symbol = symbol ?? string.Empty,
            IsEnabled = enabled,
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            Action = action,
        };

    /// <summary>
    /// Source ImportRows: the paste editor and the delimiter, then Import (unless a toolbar holds
    /// it), and a file to import instead, with the file's status and progress.
    /// </summary>
    private List<Element> ImportRows(LearningResourceViewState state, bool busy, AppResourcesBrowser resources,
        Func<string, string> text, bool includeImport)
    {
        var rows = new List<Element>
        {
            controller.PageStyle.Editor(Id + "vocabulary.paste",
                text(creating ? "ResourceAdd_PasteVocabLabel" : "ResourceEdit_ImportVocabLabel"),
                resources.PasteText, resources.SetPasteText, !busy, creating ? 6 : 8,
                text(creating ? "ResourceAdd_VocabPlaceholder" : "ResourceEdit_VocabPlaceholder")),
            new Picker(Id + "vocabulary.delimiter")
            {
                Title = text("ResourceAdd_CommaDelimiter"),
                Style = "segmented",
                Options =
                [
                    new PickerOption { Value = "comma", Title = text(creating ? "ResourceAdd_CommaDelimiter" : "ResourceEdit_Comma") },
                    new PickerOption { Value = "tab", Title = text(creating ? "ResourceAdd_TabDelimiter" : "ResourceEdit_Tab") },
                ],
                Selection = resources.Delimiter,
                Changed = resources.SetDelimiter,
            },
        };
        if (includeImport)
            rows.Add(RowAction(Id + "vocabulary.import",
                text(creating ? "ResourceAdd_ImportVocabulary" : "ResourceEdit_Import"), null,
                !busy && !string.IsNullOrWhiteSpace(resources.PasteText),
                () => controller.RunResources(resources.ImportVocabularyTextAsync)));
        rows.Add(RowAction(Id + "vocabulary.file", text(creating ? "ResourceAdd_ChooseFile" : "ResourceEdit_ChooseFile"),
            "doc", true, resources.ChooseFile));
        if (creating && state.FileStatus is { Length: > 0 } fileStatus)
            rows.Add(FileStatus(fileStatus));
        if (creating && state.IsImporting)
            rows.Add(new Progress(Id + "vocabulary.import.progress") { Title = text("ResourceAdd_Importing") });
        return rows;
    }

    private Element FileStatus(string status) =>
        controller.PageStyle.Text(Id + "vocabulary.file.status", status, TextRole.Caption1, AppTextTone.Secondary);

    private Element Terms(LearningResourceWord word)
    {
        var style = controller.PageStyle;
        var children = new List<Element>
        {
            style.Text($"{Id}vocabulary.target.{word.Id}", word.TargetTerm, TextRole.Body1Bold, strong: true),
        };
        if (!string.IsNullOrEmpty(word.NativeTerm))
            children.Add(style.Text($"{Id}vocabulary.native.{word.Id}", word.NativeTerm, TextRole.Body1,
                AppTextTone.Secondary));
        children.Add(new Spacer($"{Id}vocabulary.spacer.{word.Id}"));
        return new Surface($"{Id}vocabulary.terms.{word.Id}") {     Axis = "horizontal", Spacing = LayoutMetrics.ItemGap, Children = [.. children] };
    }

    private Element EditRow(LearningResourceWord word, bool smart, bool busy, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        var id = $"{Id}vocabulary.word.{word.Id}";
        if (smart || busy)
            return new Surface(id) { Alignment = "leading", Children = [Terms(word)] };
        return RemovableRow(id, [Terms(word)], word, resources, text);
    }

    private Element StagedRow(LearningResourceWord word, bool busy, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        var style = controller.PageStyle;
        var id = $"{Id}vocabulary.word.{word.Id}";
        var details = new List<Element> { Terms(word) };
        if (!string.IsNullOrWhiteSpace(word.Tags))
            details.Add(style.Text($"{Id}vocabulary.tags.{word.Id}", word.Tags, TextRole.Caption1,
                AppTextTone.Secondary));
        var kind = new Picker($"{Id}vocabulary.kind.{word.Id}")
        {
            Title = string.Empty,
            AccessibilityText = text("Import_ColType"),
            Style = "menu",
            IsEnabled = !busy,
            Options =
            [
                new PickerOption { Value = nameof(LexicalUnitType.Word), Title = text("Vocabulary_FilterTypeWord") },
                new PickerOption { Value = nameof(LexicalUnitType.Phrase), Title = text("Vocabulary_FilterTypePhrase") },
                new PickerOption { Value = nameof(LexicalUnitType.Sentence), Title = text("Vocabulary_FilterTypeSentence") },
            ],
            Selection = word.LexicalUnitType is LexicalUnitType.Phrase or LexicalUnitType.Sentence
                ? word.LexicalUnitType.ToString() : nameof(LexicalUnitType.Word),
            Changed = value => resources.SetStagedType(word.Id,
                Enum.TryParse<LexicalUnitType>(value, out var parsed) ? parsed : LexicalUnitType.Word),
        };
        var content = new Surface(id + ".content")
        {
            Axis = "horizontal",
            Children = [new Surface(id + ".info") { Alignment = "leading", Spacing = 2, Children = [.. details] }, kind],
        };
        if (busy)
            return new Surface(id) { Alignment = "leading", Children = [content] };
        return RemovableRow(id, [content], word, resources, text);
    }

    // Source RemoveAction: a red swipe Remove that acts at once (no dialog); the released row allows no full swipe.
    private Element RemovableRow(string id, Element[] children, LearningResourceWord word,
        AppResourcesBrowser resources, Func<string, string> text)
    {
        var appearance = controller.Appearance;
        Element row = new ActionButton(id) { Style = "plain", Children = children };
        return row.SwipeActions(HorizontalEdge.Trailing, false,
            AppSwipe.Action($"native.resources.form.vocabulary.remove.{word.Id}", text("ResourceEdit_RemoveWord"), "trash",
                appearance.DangerButtonFill.Light, appearance.DangerButtonFill.Dark,
                () => controller.RunResources(() => resources.RemoveVocabularyAsync(word.Id))));
    }

    // ------------------------------------------------------------------ sheets

    private Element? SheetDestination(LearningResourceViewState state, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        if (resources.IsQuickAddOpen)
            return QuickAddSheet(state, resources, text);
        if (resources.IsBulkOpen)
            return BulkSheet(state, resources, text);
        return null;
    }

    /// <summary>Source quick-add sheet: the system search field, the matches, and Done.</summary>
    private Element QuickAddSheet(LearningResourceViewState state, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        var busy = Busy(state);
        var rows = QuickRows(state, resources.QuickQuery, busy, resources, text);
        return new NavigationStack("native.resources.edit.quick.sheet")
        {
            Children = [new Toolbar("native.resources.edit.quick.toolbar")
            {
                Children =
                [
                    new Form("native.resources.edit.quick.screen")
                    {
                        TitleDisplayMode = "inline",
                        BackgroundLight = AppColors.Page.Light,
                        BackgroundDark = AppColors.Page.Dark,
                        RowBackgroundLight = AppColors.Page.Light,
                        RowBackgroundDark = AppColors.Page.Dark,
                        Title = text("ResourceEdit_QuickAddLabel"),
                        SearchEnabled = true,
                        SearchText = resources.QuickQuery,
                        SearchPrompt = text("ResourceEdit_QuickAddPlaceholder"),
                        SearchChanged = query => controller.RunResources(() => resources.QuickQueryChangedAsync(query)),
                        // Waits for Next runtime: a search submit callback (source OnSubmit(SubmitAddWords),
                        // LearningResourcesCoordinator.cs:381,399); .10 has TextField.Submitted only.
                        Children = [new Section("native.resources.edit.quick.results") { Children = [.. rows] }],
                    },
                    new ToolbarItem("native.resources.edit.quick.done.item")
                    {
                        Placement = "confirmationAction",
                        Children = [new ActionButton("native.resources.edit.quick.done")
                        {
                            Title = text("Common_Done"),
                            Action = resources.CloseQuickAdd,
                        }],
                    },
                ],
            }],
        };
    }

    private List<Element> QuickRows(LearningResourceViewState state, string query, bool busy,
        AppResourcesBrowser resources, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var rows = new List<Element>();
        if (resources.LastAddedTerm is { } added)
            rows.Add(style.Text("native.resources.edit.quick.added",
                string.Format(CultureInfo.CurrentCulture, text("ResourceEdit_WordAddedNamed"), added),
                TextRole.Body2, AppTextTone.Success));
        if (string.IsNullOrWhiteSpace(query))
            return rows;
        if (state.IsQuickAddSearching)
        {
            rows.Add(new Progress("native.resources.edit.quick.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
            return rows;
        }
        if (!state.QuickAddResultsAvailable)
            return rows;
        if (state.QuickAddResults.Count > 0)
        {
            rows.AddRange(state.QuickAddResults.Select(candidate => (Element)new ActionButton($"native.resources.edit.quick.option.{candidate.Id}")
            {
                IsEnabled = !busy,
                AccessibilityText = string.IsNullOrEmpty(candidate.NativeTerm)
                    ? candidate.TargetTerm : $"{candidate.TargetTerm}, {candidate.NativeTerm}",
                Action = () => controller.RunResources(() => resources.AttachVocabularyAsync(candidate.Id)),
                Children = [new Surface($"native.resources.edit.quick.option.{candidate.Id}.label")
                {
                    Alignment = "leading",
                    Spacing = 2,
                    Children =
                    [
                        style.Text($"native.resources.edit.quick.option.{candidate.Id}.target", candidate.TargetTerm, TextRole.Body1Bold, strong: true),
                        style.Text($"native.resources.edit.quick.option.{candidate.Id}.native", candidate.NativeTerm ?? string.Empty, TextRole.Body2, AppTextTone.Secondary),
                    ],
                }],
            }));
            return rows;
        }
        rows.Add(new Text("native.resources.edit.quick.none") { Value = text("ResourceEdit_NoMatches") });
        var addTitle = string.Format(CultureInfo.CurrentCulture, text("ResourceEdit_AddNewWord"), query.Trim());
        if (!resources.CreateWordExpanded)
            rows.Add(RowAction("native.resources.edit.quick.new", addTitle, "plus.circle", true, resources.ExpandCreateWord));
        else if (busy)
            rows.Add(new Progress("native.resources.edit.quick.adding") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
        else
        {
            rows.Add(new TextField("native.resources.edit.quick.native")
            {
                Placeholder = text("ResourceEdit_NativeTermPrompt"),
                AccessibilityText = text("ResourceEdit_NativeTermPrompt"),
                Value = resources.QuickNativeTerm,
                Changed = resources.SetQuickNativeTerm,
            });
            rows.Add(RowAction("native.resources.edit.quick.create", addTitle, "plus.circle.fill", true,
                () => controller.RunResources(resources.CreateVocabularyAsync)));
        }
        return rows;
    }

    /// <summary>Source bulk sheet: the paste editor and delimiter, Cancel, and Import.</summary>
    private Element BulkSheet(LearningResourceViewState state, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        var busy = Busy(state);
        var rows = ImportRows(state, busy, resources, text, includeImport: false);
        return new NavigationStack("native.resources.edit.bulk.sheet")
        {
            Children = [new Toolbar("native.resources.edit.bulk.toolbar")
            {
                Children =
                [
                    new Form("native.resources.edit.bulk.screen")
                    {
                        TitleDisplayMode = "inline",
                        BackgroundLight = AppColors.Page.Light,
                        BackgroundDark = AppColors.Page.Dark,
                        RowBackgroundLight = AppColors.Card.Light,
                        RowBackgroundDark = AppColors.Card.Dark,
                        Title = text("ResourceEdit_BulkImportToggle"),
                        // Source RenderImportSheet: the pasted words and delimiter, then a file instead.
                        Children =
                        [
                            new Section("native.resources.edit.bulk.rows")
                            {
                                Title = text("ResourceEdit_ImportVocabLabel"),
                                Children = [.. rows.Take(2)],
                            },
                            new Section("native.resources.edit.bulk.file")
                            {
                                Title = text("ResourceEdit_OrImportFile"),
                                Children = [.. rows.Skip(2)],
                            },
                        ],
                    },
                    new ToolbarItem("native.resources.edit.bulk.cancel.item")
                    {
                        Placement = "cancellationAction",
                        Children = [new ActionButton("native.resources.edit.bulk.cancel")
                        {
                            Title = text("Common_Cancel"),
                            Action = resources.CloseBulk,
                        }],
                    },
                    new ToolbarItem("native.resources.edit.bulk.import.item")
                    {
                        Placement = "confirmationAction",
                        Children = [new ActionButton("native.resources.edit.bulk.import")
                        {
                            Title = text("ResourceEdit_Import"),
                            IsEnabled = !busy && !string.IsNullOrWhiteSpace(resources.PasteText),
                            Action = () => controller.RunResources(resources.ImportVocabularyTextAsync),
                        }],
                    },
                ],
            }],
        };
    }
}
