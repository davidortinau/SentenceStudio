using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>Source SkillProfileFormView.Error: the save/load/delete failures name the cause.</summary>
internal static class SkillsText
{
    internal static string Error(string? errorKey, Func<string, string> text)
    {
        var key = errorKey ?? NativeText.UnexpectedError;
        var message = text(key);
        return key is "SkillAdd_SaveFailed" or "SkillEdit_LoadFailed"
            or "SkillEdit_SaveFailed" or "SkillEdit_DeleteFailed"
            ? string.Format(CultureInfo.CurrentCulture, message, text(NativeText.UnexpectedError))
            : message;
    }
}

/// <summary>
/// The Skills list (source Features/Skills/SkillsView) on the shared SkillsCoordinator.
/// </summary>
/// <remarks>
/// Show (a menu) and Add (+) are toolbar actions and Delete asks first in the system
/// confirmation dialog, as the source does. The system search field filters the list, and a
/// row swipes left for Delete (asks first) and Archive, or Restore in the archive.
/// </remarks>
internal sealed class SkillsListComponent(AppController controller) : Component
{
    // Source ApplicationController.SkillsSubtitle: the count under the title.
    private static string Subtitle(SkillsListState state, bool ready, Func<string, string> text) =>
        !ready
            ? (state.Archived ? text("Skills_ShowArchived") : string.Empty)
            : string.Format(CultureInfo.CurrentCulture,
                text(state.Archived ? "Skills_ArchivedCount" : "Skills_ProfileCount"),
                state.Profiles.Count);

    protected override Element Body()
    {
        var text = AppController.Text;
        var skills = controller.Skills;
        if (skills is null)
            return Confirmation("native.skills.delete", null, () => { }, () => { },
                new Form("native.skills.screen") { TitleDisplayMode = "inline", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Page.Light, RowBackgroundDark = AppColors.Page.Dark, Title = text("Skills_Title") });
        var state = skills.ListState;
        var ready = state.Phase is SkillsListPhase.Empty or SkillsListPhase.Populated;
        var sections = new List<Section>();

        if (state.FeedbackKey is { } feedback)
            sections.Add(new Section("native.skills.feedback.section")
            {
                Children = [new Text("native.skills.feedback")
                {
                    Value = SkillsText.Error(feedback, text)
                }]
            });

        sections.Add(new Section("native.skills") { Children = [.. Rows(state, skills, text)] });
        var page = new Microsoft.SwiftUI.Elements.List("native.skills.screen")
        {
            TitleDisplayMode = "inline",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Page.Light,
            RowBackgroundDark = AppColors.Page.Dark,
            NavigationSubtitle = Subtitle(state, ready, text),
            // Source BrowserPage.PageSearch: the system search field, one outline in every state.
            SearchEnabled = true,
            // Source BrowserPage.SingleColumn: a plain native List, its search in the bottom
            // bar with the toolbar kept usable while searching.
            SearchPlacement = controller.LibrarySearchPlacement,
            SearchKeepsToolbar = true,
            SearchText = state.Search,
            SearchPrompt = text("Common_Search"),
            SearchChanged = skills.SetSearch,
            Children = [.. sections.SelectMany(section => section.Children)],
        }.ListStyle(Microsoft.SwiftUI.Elements.ListStyle.Plain)
            .NavigationTitle(text("Skills_Title"));
        // Source SkillsView: the same plain Add (+) as every browse page; new skills are
        // active, so Add belongs to Skill Profiles, not the archive.
        var add = new ActionButton("native.skills.add")
        {
            Title = text("Skills_AddSkillProfile"),
            Symbol = "plus",
            IsEnabled = ready && !state.Busy && !state.Archived,
            Action = () => controller.OpenSkillCreate(),
        };
        // Source SkillsView.ShowMenu: the filter menu holds the Show picker (a checkmark on the
        // collection shown); its symbol is filled while the archive shows.
        var show = new Menu("native.skills.filters.open")
        {
            Title = text("Skills_Show"),
            Symbol = state.Archived ? "line.3.horizontal.decrease.circle.fill"
                : "line.3.horizontal.decrease.circle",
            IconOnly = true,
            IsEnabled = (ready || state.Archived) && !state.Busy,
            Children = [new Picker("native.skills.show")
            {
                SystemFont = true,
                Title = text("Skills_Show"),
                Style = "inline",
                Options =
                [
                    new PickerOption { Value = "active", Title = text("Skills_ShowActive") },
                    new PickerOption { Value = "archived", Title = text("Skills_ShowArchived") },
                ],
                Selection = state.Archived ? "archived" : "active",
                Changed = value => controller.RunSkills(() => skills.ShowArchivedAsync(value == "archived")),
            }],
        };
        var pending = skills.PendingListDeleteTitle;
        return Confirmation("native.skills.delete",
            pending is null ? null
                : string.Format(CultureInfo.CurrentCulture, text("Skills_DeleteConfirm"), pending),
            () => controller.RunSkills(skills.ConfirmListDeleteAsync),
            skills.CancelListDelete,
            new Toolbar("native.skills.toolbar")
            {
                Children =
                [
                    page,
                    new ToolbarItem("native.skills.show.item") { Placement = "primaryAction", Children = [show] },
                    new ToolbarItem("native.skills.add.item") { Placement = "primaryAction", Children = [add] },
                ],
            });
    }

    private IEnumerable<Element> Rows(SkillsListState state, SkillsCoordinator skills,
        Func<string, string> text)
    {
        switch (state.Phase)
        {
            case SkillsListPhase.Loading:
                yield return new Progress("native.skills.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") };
                break;
            case SkillsListPhase.Blocked:
            case SkillsListPhase.LoadError:
                yield return new Text("native.skills.error")
                {
                    Value = SkillsText.Error(state.ErrorKey, text)
                };
                if (state.Phase == SkillsListPhase.LoadError)
                    yield return new ActionButton("native.skills.retry")
                    {
                        Title = text(NativeText.Retry),
                        Symbol = "arrow.clockwise",
                        Action = () => controller.RunSkills(skills.ReloadAsync),
                    };
                break;
            case SkillsListPhase.Empty when state.Archived:
                yield return EmptyText(text("Skills_NoArchived"));
                break;
            case SkillsListPhase.Empty:
                yield return new Surface("native.skills.empty")
                {
                    Spacing = LayoutMetrics.LargeCardInset,
                    PaddingTop = 48,
                    PaddingLeading = 48,
                    PaddingBottom = 48,
                    PaddingTrailing = 48,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    // Source WithFlexibleWidth(Center), but the released app draws the padded
                    // stack at the row's leading edge (measured: x 64 = 16 row inset + 48).
                    FrameAlignment = "leading",
                    Children =
                    [
                        controller.PageStyle.Text("native.skills.empty.message", text("Skills_NoProfilesYet"),
                            TextRole.Body1, AppTextTone.Secondary),
                        controller.PageStyle.Button("native.skills.empty.add", text("Skills_AddFirstProfile"),
                            () => controller.OpenSkillCreate(), enabled: !state.Busy),
                    ],
                };
                break;
            case SkillsListPhase.Populated when state.Profiles.Count == 0:
                yield return EmptyText(text("Common_NoResults"));
                break;
            case SkillsListPhase.Populated:
                foreach (var profile in state.Profiles)
                    yield return Row(profile, state, skills, text);
                break;
        }

    }

    private Element EmptyText(string message) => new Surface("native.skills.empty")
    {
        PaddingTop = 48,
        PaddingLeading = 48,
        PaddingBottom = 48,
        PaddingTrailing = 48,
        FlexibleWidth = true,
        Alignment = "center",
        FrameAlignment = "center",
        Children = [controller.PageStyle.Text("native.skills.empty.message", message,
            TextRole.Body1, AppTextTone.Secondary)],
    };

    private Element Row(SkillProfile profile, SkillsListState state,
        SkillsCoordinator skills, Func<string, string> text)
    {
        var id = $"native.skills.item.{profile.Id}";
        var title = profile.Title ?? string.Empty;
        var lines = new List<Element>
        {
            controller.PageStyle.Text(id + ".title", title, TextRole.ListTitle, lineLimit: 1)
        };
        if (!string.IsNullOrEmpty(profile.Description))
            lines.Add(controller.PageStyle.Text(id + ".description", profile.Description,
                TextRole.Small, AppTextTone.Secondary, lineLimit: 1));
        var appearance = controller.Appearance;
        // Source Views.SwipeRow: Delete is red, not destructive, because it asks first; no
        // action runs on a full swipe. The buttons keep the source IDs "{id}.{action}".
        Element row = new Button(id)
        {
            AccessibilityText = string.IsNullOrEmpty(profile.Description) ? title
                : $"{title}, {profile.Description}",
            Action = () => controller.OpenSkillEdit(profile.Id),
            Children = [new HStack(id + ".label")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children =
                [
                    AppStyle.Glyph(id + ".icon", state.Archived ? "archivebox" : "target", imageScale: AppStyle.SourceImageScale),
                    new Surface(id + ".terms")
                    {
                        Alignment = "leading",
                        Spacing = 2,
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Children = [.. lines],
                    },
                ],
            }.Frame(maxWidth: double.PositiveInfinity, minHeight: LayoutMetrics.MinimumTouchHeight,
                alignment: Alignment.Leading).ContentShape(Shape.Rectangle)],
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
        return row.SwipeActions(HorizontalEdge.Trailing, false,
            AppSwipe.Action(id + ".delete", text("Common_Delete"), "trash",
                appearance.DangerButtonFill.Light, appearance.DangerButtonFill.Dark,
                () =>
                {
                    if (!skills.ListState.Busy)
                        skills.RequestListDelete(profile.Id);
                }),
            state.Archived
                ? AppSwipe.Action(id + ".restore", text("Skills_Restore"), "arrow.uturn.backward",
                    appearance.SwipeFill.Light, appearance.SwipeFill.Dark, ToggleArchived)
                : AppSwipe.Action(id + ".archive", text("Skills_Archive"), "archivebox",
                    appearance.SwipeAccentFill.Light, appearance.SwipeAccentFill.Dark, ToggleArchived));

        void ToggleArchived()
        {
            if (!skills.ListState.Busy)
                controller.RunSkills(() => skills.ToggleArchivedAsync(profile.Id));
        }
    }

    /// <summary>
    /// Source SystemDeleteDialog / ConfirmationDialog(page, message): the system confirmation
    /// dialog over <paramref name="page"/>, titled with the message, with a destructive
    /// <paramref name="confirmTitle"/> (Delete by default) and Cancel. Their identifiers are
    /// "{key}.confirm" and "{key}.cancel". A dismissal (a tap outside the popover) cancels.
    /// The dialog is always there with one key, so the page updates in place.
    /// </summary>
    internal static ConfirmationDialog Confirmation(string key, string? message,
        Action confirm, Action cancel, Element page, string? confirmTitle = null)
    {
        var text = AppController.Text;
        return new ConfirmationDialog(key)
        {
            Title = message ?? string.Empty,
            IsPresented = message is not null,
            Actions =
            [
                new DialogAction { Identifier = "confirm", Title = confirmTitle ?? text("Common_Delete"), Role = "destructive" },
                new DialogAction { Identifier = "cancel", Title = text("Common_Cancel"), Role = "cancel" },
            ],
            Selected = id =>
            {
                if (id == "confirm")
                    confirm();
                else
                    cancel();
            },
            Dismissed = _ => cancel(),
            Children = [page],
        };
    }
}

/// <summary>
/// The skill editor (source Features/Skills/SkillProfileFormView) on the shared SkillsCoordinator.
/// </summary>
/// <remarks>
/// Save, Archive/Restore and Delete are toolbar actions, and Delete asks first in the system
/// confirmation dialog, as the source does.
/// </remarks>
internal sealed class SkillFormComponent(AppController controller, bool creating) : Component
{
    // A component root keeps one key, so add and edit are separate instances.
    private string ScreenId => creating ? "native.skills.add.screen" : "native.skills.edit.screen";

    // Source ApplicationScene: the edit dialog is "native.skills.edit.delete" (.confirm/.cancel).
    private string DialogId => creating ? "native.skills.add.delete" : "native.skills.edit.delete";

    protected override Element Body()
    {
        var text = AppController.Text;
        var skills = controller.Skills;
        if (skills is not { IsFormOpen: true } || skills.FormState.Creating != creating)
            return SkillsListComponent.Confirmation(DialogId, null, () => { }, () => { },
                new Form(ScreenId) { TitleDisplayMode = "inline", TabBarHidden = true, TabBarHiddenOnlyInCompactWidth = NativeDeviceIdiom.IsPhone, BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Title = text(creating ? "SkillAdd_Title" : "SkillEdit_Title") });
        var state = skills.FormState;
        var busy = state.Phase is SkillFormPhase.Saving or SkillFormPhase.Deleting;
        var editable = state.Phase is SkillFormPhase.Creating
            or SkillFormPhase.Editing or SkillFormPhase.SaveError
            or SkillFormPhase.DeleteError or SkillFormPhase.Saving
            or SkillFormPhase.Deleting;
        var sections = new List<Element>();

        var notices = new List<Element>();
        if (state.Phase is SkillFormPhase.Loading or SkillFormPhase.Saving or SkillFormPhase.Deleting)
            notices.Add(new Progress("native.skills.form.progress")
            {
                Title = string.Empty,
                AccessibilityText = text(state.Phase switch
                {
                    SkillFormPhase.Loading => "Common_Loading",
                    SkillFormPhase.Deleting => "Common_Delete",
                    _ => "Common_Save"
                }),
            });
        if (state.StatusKey is { } status && state.ErrorKey is null)
            notices.Add(new Text("native.skills.form.status") { Value = text(status) });
        if (state.ErrorKey is { } error)
            notices.Add(new Text("native.skills.form.error")
            {
                Value = SkillsText.Error(error, text)
            });
        if (state.Phase == SkillFormPhase.LoadError)
            notices.Add(new ActionButton("native.skills.form.retry")
            {
                Title = text(NativeText.Retry),
                Symbol = "arrow.clockwise",
                Action = () => controller.RunSkills(skills.RetryEditAsync),
            });
        if (notices.Count > 0)
            sections.Add(new Section("native.skills.form.notices") { Children = [.. notices] });

        if (editable)
        {
            var basic = new List<Element>
            {
                new LabeledContent("native.skills.form.title.row")
                {
                    Title = text("SkillAdd_TitleLabel"),
                    Children = [new TextField("native.skills.form.title")
                    {
                        Placeholder = text(state.Creating ? "SkillAdd_TitlePlaceholder" : "Common_Required"),
                        AccessibilityText = text("SkillAdd_TitleLabel"),
                        Value = state.Title,
                        IsEnabled = !busy,
                        Changed = skills.SetTitle,
                        TextAlignment = "trailing",
                        SubmitBehavior = "dismiss",
                    }],
                },
            };
            if (!state.Creating && state.CreatedAt is { } created && state.UpdatedAt is { } updated)
            {
                basic.Add(new LabeledContent("native.skills.form.created.row")
                {
                    Title = text("SkillEdit_Created"),
                    Children = [new Text("native.skills.form.created")
                    {
                        Value = NativeResourceDateFormatter.DetailCreatedDate(created, isSmartResource: false)
                    }],
                });
                basic.Add(new LabeledContent("native.skills.form.updated.row")
                {
                    Title = text("SkillEdit_Updated"),
                    Children = [new Text("native.skills.form.updated")
                    {
                        Value = NativeResourceDateFormatter.DetailUpdatedDate(updated)
                    }],
                });
            }
            sections.Add(new Section("native.skills.form.basic") { Children = [.. basic] });
            sections.Add(new Section("native.skills.form.description.section")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = text("SkillAdd_DescriptionLabel"),
                // Source NativeForm.TextSection: a TextEditor six rows high.
                Children = [controller.PageStyle.Editor("native.skills.form.description",
                    text("SkillAdd_DescriptionLabel"), state.Description, skills.SetDescription,
                    enabled: !busy, rows: 6,
                    placeholder: state.Creating ? text("SkillAdd_DescriptionPlaceholder") : string.Empty)],
            });
        }

        var page = new Form(ScreenId)
        {
            ScrollDismissesKeyboard = "interactively",
            TitleDisplayMode = "inline",
            // Source ApplicationScene.cs:437. In a regular width the Library split keeps the tab bar.
            TabBarHidden = true, TabBarHiddenOnlyInCompactWidth = NativeDeviceIdiom.IsPhone,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Title = text(state.Creating ? "SkillAdd_Title" : "SkillEdit_Title"),
            Children = [.. sections],
        };
        var toolbar = new List<Element> { page };
        if (editable)
            toolbar.AddRange(Actions(state, busy, skills, text).Select((action, index) =>
                new ToolbarItem($"{ScreenId}.action.{index}")
                {
                    Placement = "primaryAction", Children = [action]
                }));
        return SkillsListComponent.Confirmation(DialogId,
            skills.IsDeleteConfirmationPresented && !skills.IsDeletePending
                ? text("SkillEdit_DeleteMessage") : null,
            () => controller.RunSkills(skills.ConfirmDeleteAsync), skills.CancelDelete,
            new Toolbar(ScreenId + ".toolbar") { Children = [.. toolbar] });
    }

    // Source SkillProfileFormView: Archive or Restore and Delete are icons (titled for
    // VoiceOver), then one plain-text Save as the toolbar's last action.
    private IEnumerable<ActionButton> Actions(SkillProfileFormState state, bool busy,
        SkillsCoordinator skills, Func<string, string> text)
    {
        var enabled = !busy && !state.Busy;
        var save = new ActionButton("native.skills.form.save")
        {
            Title = text("Common_Save"),
            IsEnabled = enabled,
            Action = () => controller.RunSkills(skills.SaveAsync),
        };
        if (state.Creating)
        {
            yield return save;
            yield break;
        }
        yield return new ActionButton(state.Archived ? "native.skills.form.restore" : "native.skills.form.archive")
        {
            Title = text(state.Archived ? "Skills_Restore" : "Skills_Archive"),
            Symbol = state.Archived ? "arrow.uturn.backward" : "archivebox",
            IsEnabled = enabled,
            Action = () => controller.RunSkills(skills.ToggleFormArchivedAsync),
        };
        yield return new ActionButton("native.skills.edit.delete.request")
        {
            Title = text("Common_Delete"),
            Symbol = "trash",
            Role = "destructive",
            IsEnabled = enabled,
            Action = skills.RequestDelete,
        };
        yield return save;
    }
}
