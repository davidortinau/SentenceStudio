using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Next;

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
/// Add (+) is a toolbar action and Delete asks first in a sheet, as the source does.
/// Waits for Next runtime: the system search field (searchable), the toolbar Show menu (R11),
/// row swipe actions, and a confirmation dialog (R13). Until then the search is a TextField,
/// Show is a segmented picker, Archive/Restore and Delete are under the open row's buttons, and
/// the confirmation is a small sheet with the source's destructive Delete and Cancel.
/// </remarks>
internal sealed class SkillsListComponent(NextApplicationController controller) : Component
{
    private string? _expandedId;

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var skills = controller.Skills;
        if (skills is null)
            return Confirmation("native.skills.delete.dialog", null, "native.skills.delete",
                () => { }, () => { },
                new Form("native.skills.screen") { BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Title = text("Skills_Title") },
                controller.Appearance.DangerButtonFill);
        var state = skills.ListState;
        var ready = state.Phase is SkillsListPhase.Empty or SkillsListPhase.Populated;
        var sections = new List<Element>();

        var tools = new List<Element>
        {
            new TextField("native.skills.search")
            {
                Placeholder = text("Common_Search"),
                Value = state.Search,
                Changed = skills.SetSearch,
            },
            new Picker("native.skills.show")
            {
                Title = text("Skills_Show"),
                Style = "segmented",
                Options =
                [
                    new PickerOption { Value = "active", Title = text("Skills_ShowActive") },
                    new PickerOption { Value = "archived", Title = text("Skills_ShowArchived") },
                ],
                Selection = state.Archived ? "archived" : "active",
                Changed = value => controller.RunSkills(() => skills.ShowArchivedAsync(value == "archived")),
            },
        };
        sections.Add(new Section("native.skills.tools") { Children = [.. tools] });

        if (state.FeedbackKey is { } feedback)
            sections.Add(new Section("native.skills.feedback.section")
            {
                Children = [new Text("native.skills.feedback")
                {
                    Value = SkillsText.Error(feedback, text)
                }]
            });

        sections.Add(new Section("native.skills") { Children = [.. Rows(state, skills, text)] });
        var page = new Form("native.skills.screen")
        {
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = text("Skills_Title"),
            Children = [.. sections],
        };
        // Source SkillsView: the same plain Add (+) as every browse page; new skills are
        // active, so Add belongs to Skill Profiles, not the archive.
        var add = new ActionButton("native.skills.add")
        {
            Title = text("Skills_AddSkillProfile"),
            Symbol = "plus",
            IsEnabled = ready && !state.Busy && !state.Archived,
            Action = () => controller.OpenSkillCreate(),
        };
        var pending = skills.PendingListDeleteTitle;
        return Confirmation("native.skills.delete.dialog",
            pending is null ? null
                : string.Format(CultureInfo.CurrentCulture, text("Skills_DeleteConfirm"), pending),
            "native.skills.delete",
            () => controller.RunSkills(skills.ConfirmListDeleteAsync),
            skills.CancelListDelete,
            new Toolbar("native.skills.toolbar")
            {
                Children = [page, new ToolbarItem("native.skills.add.item")
                {
                    Placement = "primaryAction", Children = [add]
                }],
            },
            controller.Appearance.DangerButtonFill);
    }

    private IEnumerable<Element> Rows(SkillsListState state, SkillsCoordinator skills,
        Func<string, string> text)
    {
        switch (state.Phase)
        {
            case SkillsListPhase.Loading:
                yield return new Progress("native.skills.loading") { Title = text("Common_Loading") };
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
                yield return new Caption("native.skills.empty") { Value = text("Skills_NoArchived") };
                break;
            case SkillsListPhase.Empty:
                yield return new Caption("native.skills.empty") { Value = text("Skills_NoProfilesYet") };
                yield return new ActionButton("native.skills.empty.add")
                {
                    Title = text("Skills_AddFirstProfile"),
                    Symbol = "plus",
                    IsEnabled = !state.Busy,
                    Action = () => controller.OpenSkillCreate(),
                };
                break;
            case SkillsListPhase.Populated when state.Profiles.Count == 0:
                yield return new Caption("native.skills.empty") { Value = text("Common_NoResults") };
                break;
            case SkillsListPhase.Populated:
                foreach (var profile in state.Profiles)
                    foreach (var element in Row(profile, state, skills, text))
                        yield return element;
                break;
        }
    }

    private IEnumerable<Element> Row(SkillProfile profile, SkillsListState state,
        SkillsCoordinator skills, Func<string, string> text)
    {
        var id = $"native.skills.item.{profile.Id}";
        var lines = new List<Element>
        {
            new Text(id + ".title") { Value = profile.Title ?? string.Empty }
        };
        if (!string.IsNullOrEmpty(profile.Description))
            lines.Add(new Caption(id + ".description") { Value = profile.Description });
        yield return new HStack(id + ".row")
        {
            Children =
            [
                new Button(id)
                {
                    Action = () => controller.OpenSkillEdit(profile.Id),
                    Children = [new HStack(id + ".label")
                    {
                        Children =
                        [
                            NextStyle.Glyph(id + ".icon", state.Archived ? "archivebox" : "target"),
                            new VStack(id + ".terms") { Children = [.. lines] },
                            new Spacer(id + ".spacer"),
                        ],
                    }],
                },
                // Stands in for the row's swipe: shows the row's Archive/Restore and Delete.
                new Button(id + ".swipe")
                {
                    Action = () =>
                    {
                        _expandedId = _expandedId == profile.Id ? null : profile.Id;
                        Render("skills-row-actions");
                    },
                    Children = [new Symbol(id + ".swipe.icon") { Name = "ellipsis.circle" }],
                },
            ],
        };
        if (_expandedId != profile.Id)
            yield break;
        yield return state.Archived
            ? new ActionButton(id + ".restore")
            {
                Title = text("Skills_Restore"),
                Symbol = "arrow.uturn.backward",
                IsEnabled = !state.Busy,
                Action = () => controller.RunSkills(() => skills.ToggleArchivedAsync(profile.Id)),
            }
            : new ActionButton(id + ".archive")
            {
                Title = text("Skills_Archive"),
                Symbol = "archivebox",
                IsEnabled = !state.Busy,
                Action = () => controller.RunSkills(() => skills.ToggleArchivedAsync(profile.Id)),
            };
        yield return new ActionButton(id + ".delete")
        {
            Title = text("Common_Delete"),
            Symbol = "trash",
            Role = "destructive",
            IsEnabled = !state.Busy,
            Action = () => skills.RequestListDelete(profile.Id),
        };
    }

    /// <summary>
    /// Stands in for the source confirmation dialog (R13): a small sheet over the page, shown
    /// while a delete waits, with a destructive Delete and Cancel. A swipe down cancels.
    /// The sheet keeps one key, so the page updates in place.
    /// </summary>
    internal static Sheet Confirmation(string id, string? message, string actionId,
        Action confirm, Action cancel, Element page, SourceColorPair danger)
    {
        var text = NextApplicationController.Text;
        return new Sheet(id)
        {
            Destination = message is null ? null : new VStack(id + ".content")
            {
                Children =
                [
                    new Text(id + ".message") { Value = message },
                    new ActionButton(actionId + ".confirm")
                    {
                        Title = text("Common_Delete"),
                        Role = "destructive",
                        Style = "borderedProminent",
                        TintLight = danger.Light,
                        TintDark = danger.Dark,
                        FullWidth = true,
                        Action = confirm,
                    },
                    new ActionButton(actionId + ".cancel")
                    {
                        Title = text("Common_Cancel"),
                        Role = "cancel",
                        Style = "bordered",
                        FullWidth = true,
                        Action = cancel,
                    },
                ],
            },
            Detents = "height:220",
            DragIndicator = "visible",
            Dismissed = _ => cancel(),
            Children = [page],
        };
    }
}

/// <summary>
/// The skill editor (source Features/Skills/SkillProfileFormView) on the shared SkillsCoordinator.
/// </summary>
/// <remarks>
/// Save, Archive/Restore and Delete are toolbar actions, as the source does.
/// Waits for Next runtime: a confirmation dialog (R13). Until then the confirmation is a small
/// sheet.
/// </remarks>
internal sealed class SkillFormComponent(NextApplicationController controller, bool creating) : Component
{
    // A component root keeps one key, so add and edit are separate instances.
    private string ScreenId => creating ? "native.skills.add.screen" : "native.skills.edit.screen";

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var skills = controller.Skills;
        if (skills is not { IsFormOpen: true } || skills.FormState.Creating != creating)
            return SkillsListComponent.Confirmation(ScreenId + ".delete", null,
                "native.skills.edit.delete", () => { }, () => { },
                new Form(ScreenId) { TabBarHidden = true, BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Title = text(creating ? "SkillAdd_Title" : "SkillEdit_Title") },
                controller.Appearance.DangerButtonFill);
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
                Title = text(state.Phase switch
                {
                    SkillFormPhase.Loading => "Common_Loading",
                    SkillFormPhase.Deleting => "Common_Delete",
                    _ => "Common_Save"
                })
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
                        Value = state.Title,
                        IsEnabled = !busy,
                        Changed = skills.SetTitle,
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
                HeaderColorLight = NextRoles.Text,
                HeaderColorDark = NextRoles.Text,
                Title = text("SkillAdd_DescriptionLabel"),
                Children = [controller.Style.Input("native.skills.form.description",
                    state.Creating ? text("SkillAdd_DescriptionPlaceholder") : string.Empty,
                    state.Description, skills.SetDescription, enabled: !busy, multiline: true, minHeight: 88)],
            });
        }

        var page = new Form(ScreenId)
        {
            TabBarHidden = true,
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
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
        return SkillsListComponent.Confirmation(ScreenId + ".delete",
            skills.IsDeleteConfirmationPresented && !skills.IsDeletePending
                ? text("SkillEdit_DeleteMessage") : null,
            "native.skills.edit.delete",
            () => controller.RunSkills(skills.ConfirmDeleteAsync), skills.CancelDelete,
            new Toolbar(ScreenId + ".toolbar") { Children = [.. toolbar] },
            controller.Appearance.DangerButtonFill);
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
