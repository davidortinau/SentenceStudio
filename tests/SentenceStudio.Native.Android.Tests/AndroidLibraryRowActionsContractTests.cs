using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Library row actions (backport B82; iOS ResourcesListComponent, VocabularyListComponent and
/// SkillsComponents swipe actions): each Resources, Vocabulary and Skills row has an overflow
/// menu with the same actions as iOS, Delete asks first and names the item, and every action
/// goes through the shared coordinator iOS calls. The Compose shell cannot be loaded off a
/// device, so its source is pinned; the Resources coordinator's behaviour is covered by
/// <see cref="AndroidResourcesCoordinatorTests"/>, the shared browsers' by the Native tests.
/// </summary>
public sealed class AndroidLibraryRowActionsContractTests
{
    private static string Head(string file) => File.ReadAllText(Path.Combine(
        typeof(AndroidLibraryRowActionsContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file));

    private static string Between(string source, string from, string to)
    {
        var start = source.IndexOf(from, StringComparison.Ordinal);
        var end = start < 0 ? -1 : source.IndexOf(to, start + from.Length, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, $"'{from}' then '{to}' not found.");
        return source[start..end];
    }

    [Fact]
    public void ResourceRows_StudyThisAndDeleteThatAsksFirst()
    {
        var source = Head("AndroidSliceShell.Resources.Compose.cs");
        var actions = Between(source, "private ComposableNode ResourceRowActions(",
            "internal static class AndroidResourceDates");
        Assert.Contains("tag + \".more\"", actions);
        Assert.Contains("tag + \".study\"", actions);
        Assert.Contains("StudyResources([resource.Id]);", actions);
        // Smart resources have no Delete; Delete only asks.
        var smart = actions.IndexOf("if (!resource.IsSmartResource)", StringComparison.Ordinal);
        var delete = actions.IndexOf("tag + \".delete\"", StringComparison.Ordinal);
        Assert.True(smart >= 0 && delete > smart);
        // Beside an open form (the Library split view) the list is on screen, so its Delete works there.
        Assert.Contains("resources.RequestListDelete(resource.Id, besideForm: IsLibrarySplitShown);", actions);
        Assert.DoesNotContain("DeleteListedAsync", actions);
        // Only rows that take taps get the menu.
        Assert.Contains("if (enabled)\n            row.Add(ResourceRowActions(", source);

        var dialog = Between(source, "private ComposableNode ResourceListDeleteDialog(",
            "private ComposableNode RenderResourcesPage(");
        Assert.Contains("new TextButton(() => ConfirmResourceListDelete(resources)", dialog);
        Assert.Contains("new TextButton(resources.CancelListDelete", dialog);
        Assert.Contains("new AndroidX.Compose.AlertDialog(resources.CancelListDelete)", dialog);
        Assert.Contains("Text = new Text(message)", dialog);
        Assert.Contains("\"native.resources.delete\"", dialog);
        Assert.Contains("resources.ListDeleteMessage is not { } message", source);

        var back = Between(Head("AndroidSliceShell.Resources.cs"),
            "private bool HandleResourcesBack()", "Back from the Library's Resources page");
        Assert.Contains("_resources.CancelListDelete();", back);
        Assert.Contains("CloseResourceMenu();", back);
    }

    [Fact]
    public void VocabularyRows_StudyThisForAWordInAResourceAndDeleteThatAsksFirst()
    {
        var source = Head("AndroidSliceShell.Vocabulary.Compose.cs");
        var actions = Between(source, "private ComposableNode VocabularyRowActions(",
            "private static string VocabularyStatusKey(");
        var study = actions.IndexOf("if (word.AssociatedResources.Count > 0)", StringComparison.Ordinal);
        Assert.True(study >= 0 && actions.IndexOf("tag + \".study\"", StringComparison.Ordinal) > study);
        Assert.Contains("StudyResources(vocabulary.StudyResourceIds(id));", actions);
        Assert.Contains("vocabulary.RequestListDelete(id);", actions);
        Assert.Contains("tag + \".delete\"", actions);
        Assert.Contains("tag + \".more\"", actions);
        // Select mode keeps the row's tap and checkbox for choosing.
        Assert.Contains("if (!selecting)\n            heading.Add(VocabularyRowActions(", source);

        var dialog = Between(source, "if (vocabulary?.ListDeleteMessage is { } listDelete)",
            "// Add Tags:");
        Assert.Contains("RunMoreOnUi(vocabulary.ConfirmListDeleteAsync)", dialog);
        Assert.Contains("new AndroidX.Compose.AlertDialog(vocabulary.CancelListDelete)", dialog);
        Assert.Contains("Text = new Text(listDelete)", dialog);

        var back = Between(Head("AndroidSliceShell.More.cs"),
            "case MoreScreen.Vocabulary when _vocabulary is { } vocabulary:",
            "case MoreScreen.ImportContent");
        Assert.Contains("vocabulary.CancelListDelete();", back);
    }

    [Fact]
    public void Skills_SearchArchiveViewAndRowArchiveRestoreDelete()
    {
        var source = Head("AndroidSliceShell.Skills.Compose.cs");
        var list = Between(source, "private ComposableNode SkillsListPage(",
            "private ComposableNode SkillsShowButton(");
        Assert.Contains("\"native.skills.search\"", list);
        Assert.Contains("skills.SetSearch(value);", list);
        Assert.Contains("\"native.skills.show\"", list);
        Assert.Contains("!state.Archived", Between(list, "var canAdd", ";"));
        Assert.Contains("\"Skills_NoArchived\"", list);
        Assert.Contains("\"Common_NoResults\"", list);
        Assert.Contains("state.FeedbackIsError", list);
        Assert.Contains("skills?.PendingListDeleteTitle is { } pending", list);

        var show = Between(source, "private ComposableNode SkillsShowButton(",
            "private static ComposableNode SkillsEmptyText(");
        Assert.Contains("s.ShowArchivedAsync(archived)", show);

        var row = Between(source, "private ComposableNode SkillRowActions(",
            "private ComposableNode SkillCard(");
        Assert.Contains("s.ToggleArchivedAsync(id)", row);
        Assert.Contains("state.Archived ? \".restore\" : \".archive\"", row);
        Assert.Contains("s.RequestListDelete(id);", row);
        Assert.Contains("tag + \".delete\"", row);

        var dialog = Between(source, "private ComposableNode SkillListDeleteDialog(",
            "private ComposableNode SkillRowActions(");
        Assert.Contains("s.ConfirmListDeleteAsync", dialog);
        Assert.Contains("s.CancelListDelete()", dialog);
        Assert.Contains("\"Skills_DeleteConfirm\"), title)", dialog);

        // The editor offers Archive or Restore beside Delete, as on iOS.
        var editor = Between(source, "private ComposableNode SkillFormPage(",
            "private static ComposableNode SkillDate(");
        Assert.Contains("s.ToggleFormArchivedAsync", editor);
        Assert.Contains("\"native.skills.form.restore\" : \"native.skills.form.archive\"", editor);
        Assert.Contains("\"native.skills.edit.delete.request\"", editor);
        Assert.Contains("state.StatusKey is { } status", editor);

        var back = Between(Head("AndroidSliceShell.More.cs"),
            "case MoreScreen.Skills when _skills is { } skills:",
            "case MoreScreen.Vocabulary");
        Assert.Contains("skills.CancelListDelete();", back);
    }

    [Fact]
    public void StudyThis_OpensChooseMyOwnWithOnlyTheOfferedResourcesSelected()
    {
        var study = Head("AndroidSliceShell.StudyThis.cs");
        Assert.Contains("_studyDestination = NativeDestination.Dashboard;", study);
        Assert.Contains("SelectTabNow(ShellTab.Study)", study);
        // The shared rule (NativeDashboardPresenter.StudyThisAsync): nothing offered keeps the
        // choice and focus, and the board says why.
        Assert.Contains("await dashboard.StudyThisAsync(ids, cancellationToken)", study);
        Assert.Contains("outcome == NativeStudyThisOutcome.NotOffered", study);
        Assert.Contains("_studyLaunchErrorKey = \"Study_StudyThisNotOffered\"", study);
        Assert.DoesNotContain("SelectChooseOwn(", study);
        // The selection runs after the tab switch's own reload (one queue).
        Assert.True(study.IndexOf("SelectTabNow(", StringComparison.Ordinal)
            < study.IndexOf("Execute(async", StringComparison.Ordinal));
    }
}
