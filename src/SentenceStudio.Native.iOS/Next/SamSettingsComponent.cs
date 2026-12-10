using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.LearnerMemory;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>Settings > Learning Coach (source SamSettingsView): delete history and what Sam remembers.</summary>
internal sealed class SamSettingsComponent(NextApplicationController controller) : Component
{
    private static string Text(string key) => NextApplicationController.Text(key);

    private static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), args);

    // Source SamSettingsView inside SettingsView.Form (SettingsView.cs:340-342).
    protected override Element Body() => NextFormPage.Screen(new Form(NextFormPage.FormId)
    {
        TitleDisplayMode = "inline",
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        RowBackgroundLight = AppColors.Card.Light,
        RowBackgroundDark = AppColors.Card.Dark,
        Title = Text("Coach_SettingsSection"),
        Children = PageSections(),
    });

    /// <summary>The page's sections, so a host can show them inside another settings form.</summary>
    internal Element[] PageSections()
    {
        var state = controller.SamState;
        var style = controller.Style;
        var sections = new List<Element> { Coach(style, state.SafeSettings) };
        if (Memory(style, state.SafeMemory) is { } memory)
            sections.Add(memory);
        return [.. sections];
    }

    // Source SamSettingsView.Danger (SamSettingsView.cs:227-230): a destructive row tinted and inked Danger.
    private static ActionButton Destructive(string id, string title, Action action, bool enabled = true,
        string symbol = "") => new(id)
    {
        Title = title,
        Symbol = symbol,
        Role = "destructive",
        TintLight = AppColors.Danger.Light,
        TintDark = AppColors.Danger.Dark,
        ForegroundLight = AppColors.Danger.Light,
        ForegroundDark = AppColors.Danger.Dark,
        IsEnabled = enabled,
        Action = action,
    };

    // Source NativeForm.Destructive (NativeForm.cs:161-167): a borderedProminent Danger fill, OnPrimary label.
    private static ActionButton Confirm(string id, string title, Action action) =>
        NextStyle.Prominent(id, title, true, action, AppColors.Danger, "destructive");

    // Source SamSettingsView: NativeForm.Prominent for Save and Approve; otherwise NativeForm.Bordered
    // (NativeForm.cs:137-143), tinted and inked Primary.
    private static ActionButton Bordered(string id, string title, Action action, bool enabled = true,
        bool prominent = false) => prominent ? NextStyle.Prominent(id, title, enabled, action) : new(id)
    {
        Title = title,
        Style = "bordered",
        TintLight = AppColors.Primary.Light,
        TintDark = AppColors.Primary.Dark,
        ForegroundLight = AppColors.Primary.Light,
        ForegroundDark = AppColors.Primary.Dark,
        IsEnabled = enabled,
        Action = action,
    };

    // Side by side where every button's own width fits, else stacked: a label never wraps or is cut at
    // the system's larger text sizes on a phone (the same ViewThatFits rule as the activity rows).
    private static AppFitStack Row(string id, params Element[] buttons) => new(id) { Spacing = 8, Children = buttons };

    private Section Coach(NextStyle style, NativeSamSettingsState settings)
    {
        var rows = new List<Element>
        {
            style.Text("native.sam.settings.description", Text("Coach_SettingsDescription"), SourceTextRole.Caption1,
                NextTextTone.Secondary),
        };
        if (!settings.IsAvailable)
            rows.Add(style.Text("native.sam.settings.unavailable", Text("Coach_SettingsUnavailable"),
                SourceTextRole.Caption1, NextTextTone.Tertiary));
        else
        {
            rows.Add(Destructive("native.sam.settings.delete",
                Text(settings.Deleting ? "Common_Loading" : "Coach_SettingsDelete"),
                () => controller.SamAct(sam => sam.AskDeleteHistory()),
                !settings.Deleting && !settings.ConfirmingDelete, "trash"));
            rows.Add(style.Text("native.sam.settings.delete.caption", Text("Coach_DeleteConfirm"),
                SourceTextRole.Caption1, NextTextTone.Secondary));
            if (settings.ConfirmingDelete)
                rows.Add(Confirmation(style, "native.sam.settings.delete.dialog", Text("Coach_DeleteDialogTitle"),
                    Text("Coach_DeleteDialogBody"), null,
                    Bordered("native.sam.settings.delete.cancel", Text("Coach_Cancel"),
                        () => controller.SamAct(sam => sam.CancelDeleteHistory())),
                    Confirm("native.sam.settings.delete.confirm", Text("Coach_DeleteDialogConfirm"),
                        () => controller.SamDo((sam, token) => sam.ConfirmDeleteHistoryAsync(token)))));
        }
        if (settings.NoticeKey is { } notice)
            rows.Add(style.Text("native.sam.settings.notice", Text(notice), SourceTextRole.Body2,
                notice == "Coach_SettingsDeleted" ? NextTextTone.Success : NextTextTone.Secondary));
        // Untitled: the Learning Coach page's title bar names it.
        return new Section("native.sam.settings.coach") { Children = [.. rows] };
    }

    private Section? Memory(NextStyle style, NativeSamMemoryState memory)
    {
        // The whole surface disappears when the feature is off or the data is not this learner's.
        if (memory.Availability != NativeSamMemoryAvailability.Available)
            return null;
        var rows = new List<Element>
        {
            new Surface("native.sam.memory.explainer")
            {
                Spacing = 4,
                Alignment = "leading",
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children =
                [
                    style.Text("native.sam.memory.explainer.body", Text("Coach_MemoryExplainer"), SourceTextRole.Body2,
                        NextTextTone.Secondary),
                    style.Text("native.sam.memory.explainer.settings", Text("Coach_MemoryVsSettings"),
                        SourceTextRole.Caption1, NextTextTone.Secondary),
                ],
            },
            new Picker("native.sam.memory.tabs")
            {
                Title = Text("Coach_MemoryTitle"),
                Style = "segmented",
                Options =
                [
                    new PickerOption
                    {
                        Value = nameof(NativeSamMemoryTab.Active),
                        Title = Format("Coach_MemoryTabActive", memory.SafeActive.Length),
                    },
                    new PickerOption
                    {
                        Value = nameof(NativeSamMemoryTab.Candidates),
                        Title = Format("Coach_MemoryTabCandidates", memory.SafeCandidates.Length),
                    },
                ],
                Selection = memory.Tab.ToString(),
                Changed = value =>
                {
                    if (Enum.TryParse<NativeSamMemoryTab>(value, out var tab))
                        controller.SamAct(sam => sam.SelectMemoryTab(tab));
                },
            },
        };
        if (memory.NoticeKey is { } notice)
            rows.Add(style.Text("native.sam.memory.panel.notice", Text(notice), SourceTextRole.Caption1,
                NextTextTone.Secondary));
        if (memory.Tab == NativeSamMemoryTab.Active)
        {
            if (memory.IsPaused)
                rows.Add(style.Text("native.sam.memory.paused", Text("Coach_MemoryPaused"), SourceTextRole.Body2,
                    NextTextTone.Secondary));
            else
            {
                for (var index = 0; index < memory.SafeActive.Length; index++)
                    rows.Add(Fact(style, memory, memory.SafeActive[index], index, isCandidate: false));
                rows.Add(Destructive("native.sam.memory.forgetall", Text("Coach_MemoryForgetAll"),
                    () => controller.SamAct(sam => sam.AskForgetAllMemories()), !memory.Busy, "trash"));
                rows.Add(style.Text("native.sam.memory.forgetall.caption", Text("Coach_MemoryForgetAllImpact"),
                    SourceTextRole.Caption1, NextTextTone.Secondary));
                if (memory.ConfirmingForgetAll)
                    rows.Add(Confirmation(style, "native.sam.memory.forgetall.dialog", Text("Coach_MemoryForgetAllTitle"),
                        Text("Coach_MemoryForgetAllBody"), Text("Coach_MemoryForgetAllImpact"),
                        // Source order: Forget all, then Cancel.
                        Confirm("native.sam.memory.forgetall.confirm", Text("Coach_MemoryForgetAllConfirm"),
                            () => controller.SamDo((sam, token) => sam.ForgetAllMemoriesAsync(token))),
                        Bordered("native.sam.memory.forgetall.cancel", Text("Coach_Cancel"),
                            () => controller.SamAct(sam => sam.CancelForgetAllMemories()))));
            }
        }
        else if (memory.SafeCandidates.IsEmpty)
            rows.Add(style.Text("native.sam.memory.nocandidates", Text("Coach_MemoryNoCandidates"),
                SourceTextRole.Body2, NextTextTone.Secondary));
        else
            for (var index = 0; index < memory.SafeCandidates.Length; index++)
                rows.Add(Fact(style, memory, memory.SafeCandidates[index], index, isCandidate: true));
        if (memory.Busy)
            rows.Add(new Progress("native.sam.memory.busy") { Title = string.Empty, AccessibilityText = Text("Common_Loading") });
        return new Section("native.sam.memory")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = Text("Coach_MemoryTitle"),
            Children = [.. rows],
        };
    }

    private Surface Fact(NextStyle style, NativeSamMemoryState memory, CoachMemoryFactDto fact, int index,
        bool isCandidate)
    {
        var prefix = isCandidate ? $"native.sam.memory.candidate.{index}" : $"native.sam.memory.active.{index}";
        static string Date(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime()
            .ToString("d", CultureInfo.CurrentCulture);
        var meta = $"{Text("Coach_MemoryScopeLabel")}: {SamComponent.MemoryScope(fact)} · "
            + $"{Text("Coach_MemoryProvenanceLabel")}: "
            + Text(fact.Provenance == CoachMemoryProvenance.UserConfirmed
                ? "Coach_MemoryProvenanceConfirmed" : "Coach_MemoryProvenanceStated")
            + $" · {Text("Coach_MemorySavedAtLabel")}: {Date(fact.ConfirmedAtUtc ?? fact.CreatedAtUtc)}"
            + (fact.LastUsedAtUtc is { } used ? $" · {Text("Coach_MemoryLastUsedLabel")}: {Date(used)}" : "");
        var rows = new List<Element>
        {
            style.Text(prefix + ".value", fact.DisplayText, SourceTextRole.Body2),
            style.Text(prefix + ".meta", meta, SourceTextRole.Caption1, NextTextTone.Secondary),
        };
        var enabled = !memory.Busy;
        if (memory.EditingId == fact.Id)
        {
            rows.Add(new TextField(prefix + ".editfield")
            {
                Placeholder = Text("Coach_MemoryEditLabel"),
                AccessibilityText = Text("Coach_MemoryEditLabel"),
                Value = memory.EditText,
                Changed = value => controller.SamAct(sam => sam.SetMemoryEditText(value)),
            });
            rows.Add(Row(prefix + ".editbuttons",
                Bordered($"{prefix}.saveedited", Text("Coach_MemorySaveEdited"),
                    () => controller.SamDo((sam, token) => sam.SaveMemoryEditAsync(token)),
                    enabled && !string.IsNullOrWhiteSpace(memory.EditText), prominent: true),
                Bordered($"{prefix}.canceledit", Text("Coach_Cancel"),
                    () => controller.SamAct(sam => sam.CancelMemoryEdit()), enabled)));
        }
        else
        {
            var id = fact.Id;
            var buttons = new List<Element>();
            if (isCandidate)
                buttons.Add(Bordered($"{prefix}.save", Text("Coach_MemorySave"),
                    () => controller.SamDo((sam, token) => sam.ApproveMemoryAsync(id, token)), enabled, prominent: true));
            if (fact.Kind == CoachMemoryKind.PersistentStudyGoal)
                buttons.Add(Bordered($"{prefix}.edit", Text("Coach_MemoryEdit"),
                    () => controller.SamAct(sam => sam.BeginMemoryEdit(id)), enabled));
            buttons.Add(isCandidate
                ? Bordered($"{prefix}.notnow", Text("Coach_MemoryNotNow"),
                    () => controller.SamDo((sam, token) => sam.RejectMemoryAsync(id, token)), enabled)
                : Bordered($"{prefix}.forget", Text("Coach_MemoryForget"),
                    () => controller.SamDo((sam, token) => sam.ForgetMemoryAsync(id, token)), enabled));
            rows.Add(Row(prefix + ".buttons", [.. buttons]));
        }
        return new Surface(prefix)
        {
            Spacing = 6,
            Alignment = "leading",
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children = [.. rows],
        };
    }

    private static Surface Confirmation(NextStyle style, string id, string title, string body, string? impact,
        Element first, Element second)
    {
        var lines = new List<Element>
        {
            style.Text(id + ".title", title, SourceTextRole.Body1Strong, heading: true),
            style.Text(id + ".body", body, SourceTextRole.Body2),
        };
        if (impact is not null)
            lines.Add(style.Text(id + ".impact", impact, SourceTextRole.Caption1, NextTextTone.Secondary));
        lines.Add(Row(id + ".buttons", first, second));
        return new Surface(id)
        {
            Spacing = 8,
            Alignment = "leading",
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Children = [.. lines],
        };
    }
}
