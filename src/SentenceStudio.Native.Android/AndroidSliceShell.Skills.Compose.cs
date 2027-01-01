using System.Globalization;
using AndroidX.Compose;
using SentenceStudio.Native.Features.Skills;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Skills (source Skills.razor, SkillAdd.razor, SkillEdit.razor; iOS SkillsView and
/// SkillProfileFormView) on the shared owner-scoped SkillsCoordinator: a lazy grid
/// of skill profiles, add and edit forms, and a cancelable delete confirmation.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private ComposableNode RenderSkills(AndroidVisualPalette palette) =>
        SkillsDetail(palette) ?? SkillsListPage(_skills, palette);

    /// <summary>The skill form, above the list or beside it (the Library split view); null while closed.</summary>
    private ComposableNode? SkillsDetail(AndroidVisualPalette palette)
    {
        if (_skills is not { IsFormOpen: true } form)
            return null;
        return new Composed(composer =>
        {
            var scroll = composer.Remember(() => new AndroidX.Compose.ScrollState(),
                form.FormState.Creating);
            return SkillFormPage(form, palette, scroll);
        });
    }

    private ComposableNode SkillsListPage(SkillsCoordinator? skills, AndroidVisualPalette palette)
    {
        var state = skills?.ListState
            ?? new SkillsListState(SkillsListPhase.Blocked, [], NativeText.InvalidCredentials);
        var ready = state.Phase is SkillsListPhase.Empty or SkillsListPhase.Populated;
        // New skills are active: Add belongs to the learner's skills, not the archive.
        var canAdd = skills is not null && !skills.IsPending && ready && !state.Archived;
        var add = new IconButton(() => SkillsCommand(s => s.OpenCreate()), enabled: canAdd)
        {
            Modifier = Modifier.TestTag("native.skills.add")
                .Semantics(semantics => semantics.ContentDescription(
                    Localize("Skills_AddSkillProfile"))),
        };
        add.Add(new Icon(Icons.Default.Add, Localize("Skills_AddSkillProfile"))
        {
            Modifier = Modifier.Size(24),
            Tint = palette.Text,
        });
        var header = ScreenHeader(Localize("Skills_Title"), palette, back: true,
            backAutomationId: "native.skills.back");
        if (header is TopAppBar bar)
            bar.Actions = add;
        var page = new Column
        {
            Modifier.FillMaxSize().TestTag("native.skills.screen"),
            header,
        };
        var top = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth().Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 8),
        };
        if (skills is not null && (ready || state.Archived))
        {
            top.Add(new OutlinedTextField(state.Search, value =>
            {
                skills.SetSearch(value);
                RenderMoreNow();
                // Stays enabled while a list action runs: disabling it would drop the keyboard mid-word.
            }, enabled: true, singleLine: true)
            {
                Modifier = Modifier.FillMaxWidth().TestTag("native.skills.search")
                    .Semantics(semantics => semantics.ContentDescription(Localize("Common_Search"))),
                Placeholder = new Text(Localize("Common_Search")),
                LeadingIcon = new Icon(Icons.Default.Search, Localize("Common_Search"))
                {
                    Modifier = Modifier.Size(20),
                    Tint = palette.SecondaryText,
                },
            });
            // iOS's Show menu (the learner's skills or the archive) as Material segments.
            var show = new SingleChoiceSegmentedButtonRow
            {
                Modifier = Modifier.FillMaxWidth().TestTag("native.skills.show"),
            };
            show.Add(SkillsShowButton(false, "Skills_ShowActive", state));
            show.Add(SkillsShowButton(true, "Skills_ShowArchived", state));
            top.Add(show);
            if (ready)
            {
                var count = Body(string.Format(CultureInfo.CurrentCulture,
                    Localize(state.Archived ? "Skills_ArchivedCount" : "Skills_ProfileCount"),
                    state.Profiles.Count), palette, secondary: true,
                    modifier: Modifier.TestTag("native.skills.count"));
                count.FontSize = palette.Sp(AndroidVisualTheme.CaptionSize);
                top.Add(count);
            }
        }
        if (state.FeedbackKey is { } feedback)
            top.Add(state.FeedbackIsError
                ? StatusAlert(SkillError(feedback), palette, error: true,
                    automationId: "native.skills.feedback")
                : StatusAlert(Localize(feedback), palette, success: true,
                    automationId: "native.skills.feedback"));
        switch (state.Phase)
        {
            case SkillsListPhase.Loading:
                top.Add(new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
                {
                    Modifier.FillMaxWidth().TestTag("native.skills.loading"),
                    new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                    Body(Localize("Common_Loading"), palette, secondary: true),
                });
                break;
            case SkillsListPhase.Blocked:
            case SkillsListPhase.LoadError:
                top.Add(StatusAlert(SkillError(state.ErrorKey), palette, error: true,
                    automationId: "native.skills.error"));
                if (state.Phase == SkillsListPhase.LoadError && skills is not null)
                    top.Add(Action(Localize(NativeText.Retry), "native.skills.retry",
                        () => SkillsCommand(s => _ = s.ReloadAsync()), true, primary: false));
                break;
            case SkillsListPhase.Empty when state.Archived:
                top.Add(SkillsEmptyText(Localize("Skills_NoArchived"), palette));
                break;
            case SkillsListPhase.Populated when state.Profiles.Count == 0:
                top.Add(SkillsEmptyText(Localize("Common_NoResults"), palette));
                break;
            case SkillsListPhase.Empty:
                var message = Body(Localize("Skills_NoProfilesYet"), palette, secondary: true,
                    modifier: Modifier.FillMaxWidth());
                message.Align = TextAlign.Center;
                top.Add(new Column(Arrangement.SpacedBy(16), Alignment.Horizontal.CenterHorizontally)
                {
                    Modifier.FillMaxWidth().Padding(32).TestTag("native.skills.empty"),
                    message,
                    Action(Localize("Skills_AddFirstProfile"), "native.skills.empty.add",
                        () => SkillsCommand(s => s.OpenCreate()), canAdd),
                });
                break;
        }
        page.Add(top);
        if (state.Phase == SkillsListPhase.Populated && state.Profiles.Count > 0)
        {
            var columns = LibraryPageWidthDp < 768 ? 1 : LibraryPageWidthDp < 992 ? 2 : 3;
            page.Add(new LazyVerticalGrid<SkillProfile>(GridCells.Fixed(columns),
                state.Profiles.ToArray(), profile => SkillCard(profile, state, palette))
            {
                Key = profile => profile.Id,
                Modifier = Modifier.FillMaxWidth().Weight(1f)
                    .Padding(horizontal: AndroidVisualTheme.PagePadding)
                    .TestTag("native.skills.grid"),
                VerticalArrangement = Arrangement.SpacedBy(12),
                HorizontalArrangement = Arrangement.SpacedBy(12),
            });
        }
        // A row's Delete asks first, naming the skill (iOS swipe Delete's dialog).
        if (skills?.PendingListDeleteTitle is { } pending)
            return new Box { Modifier.FillMaxSize(), page, SkillListDeleteDialog(pending, palette) };
        return page;
    }

    private ComposableNode SkillsShowButton(bool archived, string labelKey, SkillsListState state)
    {
        var label = Localize(labelKey);
        var selected = state.Archived == archived;
        var button = new SegmentedButton(selected: selected, onClick: () =>
        {
            if (!state.Busy)
                SkillsCommand(s => RunSkills(() => s.ShowArchivedAsync(archived)));
        })
        {
            Modifier = Modifier.TestTag(archived ? "native.skills.show.archived" : "native.skills.show.active")
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.Selected(selected);
                }),
        };
        button.Add(new Text(label));
        return button;
    }

    private static ComposableNode SkillsEmptyText(string text, AndroidVisualPalette palette)
    {
        var message = Body(text, palette, secondary: true,
            modifier: Modifier.FillMaxWidth().Padding(32).TestTag("native.skills.empty"));
        message.Align = TextAlign.Center;
        return message;
    }

    private ComposableNode SkillListDeleteDialog(string title, AndroidVisualPalette palette)
    {
        var confirm = new TextButton(() => SkillsCommand(s => RunSkills(s.ConfirmListDeleteAsync)),
            enabled: true)
        {
            Modifier = Modifier.TestTag("native.skills.delete.confirm"),
        };
        confirm.Add(new Text(Localize("Common_Delete")) { Color = palette.Danger });
        var cancel = new TextButton(() => SkillsCommand(s => s.CancelListDelete()), enabled: true)
        {
            Modifier = Modifier.TestTag("native.skills.delete.cancel"),
        };
        cancel.Add(new Text(Localize("Common_Cancel")));
        return new AndroidX.Compose.AlertDialog(() => SkillsCommand(s => s.CancelListDelete()))
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag("native.skills.delete")),
            Title = new Text(Localize("SkillEdit_ConfirmDelete")),
            Text = new Text(string.Format(CultureInfo.CurrentCulture,
                Localize("Skills_DeleteConfirm"), title)),
            ConfirmButton = confirm,
            DismissButton = cancel,
        };
    }

    /// <summary>
    /// A row's actions (iOS swipe Delete and Archive, or Restore in the archive) in its
    /// overflow menu. Delete asks first; Archive and Restore delete nothing.
    /// </summary>
    private ComposableNode SkillRowActions(SkillProfile profile, SkillsListState state,
        AndroidVisualPalette palette)
    {
        var id = profile.Id;
        var tag = $"native.skills.item.{id}";
        var key = $"skills.row.{id}";
        var label = $"{profile.Title}, {Localize("More")}";
        var more = new IconButton(() => ToggleMoreMenu(key), enabled: !state.Busy)
        {
            Modifier = Modifier.TestTag(tag + ".more")
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        more.Add(new Icon(Icons.Default.MoreVert, label)
        {
            Modifier = Modifier.Size(24),
            Tint = palette.SecondaryText,
        });
        var menu = PopupMenu(expanded: _moreMenu == key, onDismissRequest: CloseMoreMenu);
        menu.Add(new DropdownMenuItem(
            text: new Text(Localize(state.Archived ? "Skills_Restore" : "Skills_Archive")), onClick: () =>
        {
            CloseMoreMenu();
            SkillsCommand(s =>
            {
                if (!s.ListState.Busy)
                    RunSkills(() => s.ToggleArchivedAsync(id));
            });
        })
        {
            Modifier = Modifier.TestTag(tag + (state.Archived ? ".restore" : ".archive")),
        });
        menu.Add(new DropdownMenuItem(
            text: new Text(Localize("Common_Delete")) { Color = palette.Danger }, onClick: () =>
        {
            CloseMoreMenu();
            SkillsCommand(s =>
            {
                if (!s.ListState.Busy)
                    s.RequestListDelete(id);
            });
        })
        {
            Modifier = Modifier.TestTag(tag + ".delete"),
        });
        return new Box { more, menu };
    }

    private ComposableNode SkillCard(SkillProfile profile, SkillsListState state,
        AndroidVisualPalette palette)
    {
        var title = profile.Title ?? string.Empty;
        var id = profile.Id;
        var heading = Heading(title, palette, 20, Modifier.Weight(1f)
            .TestTag($"native.skills.item.{id}.title"));
        var content = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().HeightIn(min: 120).Padding(start: AndroidVisualTheme.CardPadding,
                top: 4, end: 4, bottom: AndroidVisualTheme.CardPadding),
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                heading,
                SkillRowActions(profile, state, palette),
            },
        };
        if (!string.IsNullOrEmpty(profile.Description))
            content.Add(new Text(profile.Description)
            {
                Modifier = Modifier.TestTag($"native.skills.item.{id}.description"),
                Color = palette.SecondaryText,
                FontSize = palette.Sp(14),
                MaxLines = 1,
                Overflow = TextOverflow.Ellipsis,
            });
        var card = new Surface
        {
            Modifier = Modifier.FillMaxWidth()
                .Clip(Shape.RoundedCorners(AndroidVisualTheme.CardRadius))
                .Clickable(() => SkillsCommand(s => _ = s.OpenEditAsync(id)))
                .TestTag($"native.skills.item.{id}")
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(title);
                    semantics.Role(SemanticsRole.Button);
                }),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card,
        };
        card.Add(content);
        return card;
    }

    private ComposableNode SkillFormPage(SkillsCoordinator skills, AndroidVisualPalette palette,
        AndroidX.Compose.ScrollState scroll)
    {
        var state = skills.FormState;
        var busy = state.Phase is SkillFormPhase.Saving or SkillFormPhase.Deleting;
        var editable = state.Phase is SkillFormPhase.Creating or SkillFormPhase.Editing
            or SkillFormPhase.SaveError or SkillFormPhase.DeleteError
            or SkillFormPhase.Saving or SkillFormPhase.Deleting;
        var header = ScreenHeader(Localize(state.Creating ? "SkillAdd_Title" : "SkillEdit_Title"),
            palette, back: true, backAutomationId: "native.skills.form.back");
        // As on iOS: one Save, a plain text action at every width; Archive (or Restore) and
        // Delete, icons on iOS, are the overflow menu's (the core icon set has no archive
        // icon); no Save or Cancel under the form (Back leaves).
        if (editable && header is TopAppBar bar)
        {
            var save = new TextButton(() => SkillsCommand(s => _ = s.SaveAsync()), enabled: !busy)
            {
                Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                    .TestTag("native.skills.form.save")
                    .Semantics(semantics => semantics.ContentDescription(Localize("Common_Save"))),
            };
            save.Add(new Text(Localize("Common_Save")));
            var actions = new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically) { save };
            if (!state.Creating)
            {
                var more = new IconButton(() => ToggleMoreMenu("skills.form.more"), enabled: !busy)
                {
                    Modifier = Modifier.TestTag("native.skills.form.more")
                        .Semantics(semantics => semantics.ContentDescription(Localize("More"))),
                };
                more.Add(new Icon(Icons.Default.MoreVert, Localize("More"))
                {
                    Modifier = Modifier.Size(24),
                    Tint = palette.Text,
                });
                var menu = PopupMenu(expanded: _moreMenu == "skills.form.more",
                    onDismissRequest: CloseMoreMenu);
                menu.Add(new DropdownMenuItem(
                    text: new Text(Localize(state.Archived ? "Skills_Restore" : "Skills_Archive")),
                    onClick: () =>
                    {
                        CloseMoreMenu();
                        SkillsCommand(s => RunSkills(s.ToggleFormArchivedAsync));
                    })
                {
                    Enabled = !state.Busy,
                    Modifier = Modifier.TestTag(state.Archived
                        ? "native.skills.form.restore" : "native.skills.form.archive"),
                });
                menu.Add(new DropdownMenuItem(
                    text: new Text(Localize("Common_Delete")) { Color = palette.Danger }, onClick: () =>
                {
                    CloseMoreMenu();
                    SkillsCommand(s => s.RequestDelete());
                })
                {
                    Enabled = !state.Busy,
                    Modifier = Modifier.TestTag("native.skills.edit.delete.request"),
                });
                actions.Add(new Box { more, menu });
            }
            bar.Actions = actions;
        }
        var fields = new Column(Arrangement.SpacedBy(16))
        {
            Modifier = Modifier.FillMaxSize().VerticalScroll(scroll)
                .Padding(AndroidVisualTheme.PagePadding)
                .TestTag("native.skills.form.scroll"),
        };
        var page = new Column
        {
            Modifier.FillMaxSize().TestTag(state.Creating
                ? "native.skills.add.screen" : "native.skills.edit.screen"),
            header,
            fields,
        };
        if (state.Phase is SkillFormPhase.Loading or SkillFormPhase.Saving or SkillFormPhase.Deleting)
            fields.Add(new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.skills.form.progress"),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                Body(Localize(state.Phase switch
                {
                    SkillFormPhase.Loading => "Common_Loading",
                    SkillFormPhase.Deleting => "Common_Delete",
                    _ => "Common_Save",
                }), palette, secondary: true),
            });
        if (state.StatusKey is { } status && state.ErrorKey is null)
            fields.Add(StatusAlert(Localize(status), palette, success: true,
                automationId: "native.skills.form.status"));
        if (state.ErrorKey is { } error)
            fields.Add(StatusAlert(SkillError(error), palette, error: true,
                automationId: "native.skills.form.error"));
        if (editable)
        {
            var title = new OutlinedTextField(state.Title, value =>
            {
                skills.SetTitle(value);
                RenderMoreNow();
            }, enabled: !busy, singleLine: true)
            {
                Modifier = Modifier.FillMaxWidth().TestTag("native.skills.form.title")
                    .Semantics(semantics => semantics.ContentDescription(Localize("SkillAdd_TitleLabel"))),
                Label = new Text(Localize("SkillAdd_TitleLabel")),
            };
            if (state.Creating)
                title.Placeholder = new Text(Localize("SkillAdd_TitlePlaceholder"));
            var description = new OutlinedTextField(state.Description, value =>
            {
                skills.SetDescription(value);
                RenderMoreNow();
            }, enabled: !busy, minLines: 6)
            {
                Modifier = Modifier.FillMaxWidth().TestTag("native.skills.form.description")
                    .Semantics(semantics => semantics.ContentDescription(
                        Localize("SkillAdd_DescriptionLabel"))),
                Label = new Text(Localize("SkillAdd_DescriptionLabel")),
            };
            if (state.Creating)
                description.Placeholder = new Text(Localize("SkillAdd_DescriptionPlaceholder"));
            fields.Add(Card(palette, "native.skills.form.fields", title, description));

            if (!state.Creating && state.CreatedAt is { } created && state.UpdatedAt is { } updated)
                fields.Add(Card(palette, "native.skills.form.details",
                    Heading(Localize("SkillEdit_DetailsTitle"), palette, 20,
                        Modifier.Semantics(semantics => semantics.Heading())),
                    SkillDate(Localize("SkillEdit_Created"),
                        AndroidResourceDates.DetailCreatedDate(created, isSmartResource: false),
                        "native.skills.form.created", palette),
                    SkillDate(Localize("SkillEdit_Updated"),
                        AndroidResourceDates.DetailUpdatedDate(updated),
                        "native.skills.form.updated", palette)));

        }
        else if (state.Phase == SkillFormPhase.LoadError)
            fields.Add(Action(Localize(NativeText.Retry), "native.skills.form.retry",
                () => SkillsCommand(s => _ = s.RetryEditAsync()), true, primary: false));
        if (state.ShowDeleteConfirmation)
            page.Add(SkillDeleteDialog(skills, state.Phase == SkillFormPhase.Deleting));
        return page;
    }

    private static ComposableNode SkillDate(string name, string value, string tag,
        AndroidVisualPalette palette)
    {
        var label = Strong(name, palette);
        return new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().TestTag(tag)
                .Semantics(semantics => semantics.ContentDescription($"{name}: {value}")),
            label,
            Body(value, palette),
        };
    }

    private ComposableNode SkillDeleteDialog(SkillsCoordinator skills, bool pending)
    {
        var confirm = new TextButton(() => SkillsCommand(s => _ = s.ConfirmDeleteAsync()),
            enabled: !pending)
        {
            Modifier = Modifier.TestTag("native.skills.edit.delete.confirm"),
        };
        confirm.Add(new Text(Localize("Common_Delete")));
        var cancel = new TextButton(() => SkillsCommand(s => s.CancelDelete()), enabled: !pending)
        {
            Modifier = Modifier.TestTag("native.skills.edit.delete.cancel"),
        };
        cancel.Add(new Text(Localize("Common_Cancel")));
        return new AndroidX.Compose.AlertDialog(() =>
        {
            if (!skills.IsPending)
                skills.CancelDelete();
        })
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag("native.skills.edit.delete")),
            Title = new Text(Localize("SkillEdit_ConfirmDelete")),
            Text = new Text(Localize("SkillEdit_DeleteMessage")),
            ConfirmButton = confirm,
            DismissButton = cancel,
        };
    }

    /// <summary>Runs a Skills action on the UI thread; a failure it did not report itself is shown.</summary>
    private void RunSkills(Func<Task> action) => _ = GuardMoreAsync(action);

    /// <summary>The Skills coordinator is not thread-safe (iOS main thread): commands run on the UI thread.</summary>
    private void SkillsCommand(Action<SkillsCoordinator> command)
    {
        if (_skills is { } skills && MorePage == MoreScreen.Skills)
            Post(() =>
            {
                if (ReferenceEquals(_skills, skills))
                    command(skills);
            });
    }

    private static string SkillError(string? errorKey)
    {
        var key = errorKey ?? NativeText.UnexpectedError;
        var message = Localize(key);
        return key is "SkillAdd_SaveFailed" or "SkillEdit_LoadFailed"
            or "SkillEdit_SaveFailed" or "SkillEdit_DeleteFailed"
            ? string.Format(CultureInfo.CurrentCulture, message,
                Localize(NativeText.UnexpectedError))
            : message;
    }
}
