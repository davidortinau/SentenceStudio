using Microsoft.Extensions.DependencyInjection;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

// Issue 356, Writing: the real WritingScreen on a real NativeWritingPresenter, over words
// written to a scratch SQLite database with the white space a term can be stored with, and
// again with the same words stored clean. Nothing here trims: what is drawn without white
// space was made so by the presenter.
//
// Covered: the word blocks (each block's text, and the painted height of the "Choose
// vocabulary" section the screen built, taken out of its page and drawn by itself), and the
// Translate message for a word the learner owns, found by its term and found by its meaning
// (the message is the scene's toast: ApplicationScene.Activities draws screen.Toast through
// SourceUiStyle.MessageToast, and so does this case).
// Not covered: the graded sentence cards and the summary (they show what the learner typed and
// what the grader said, not a stored word). The whole page's height is not compared: the page
// paints its own background, so every pixel of its host is painted.
static class Issue356WritingCases
{
    public static (string Name, Action Test)[] Cases(Func<SwiftView, double, double, double> paintedHeight) =>
    [
        ("Writing: the word blocks and the Translate message are drawn for words stored with white space as for clean ones (issue 356)", () =>
        {
            foreach (var width in new[] { 402d, 951d })
            {
                var stored = Draw(padded: true, width, paintedHeight);
                var clean = Draw(padded: false, width, paintedHeight);
                if (stored.Blocks.Count != 4 || clean.Blocks.Count != 4)
                    throw new Exception($"Writing shows {stored.Blocks.Count} blocks ({clean.Blocks.Count} stored clean), not the four words this case stores.");
                foreach (var (wordId, shown) in stored.Blocks)
                {
                    if (shown != shown.Trim() || shown.Contains('\n') || shown.Contains('\r'))
                        throw new Exception($"The block of {wordId} shows {shown.Length} characters: the white space its term was stored with is drawn.");
                    if (!clean.Blocks.TryGetValue(wordId, out var same) || shown != same)
                        throw new Exception($"The block of {wordId} does not show the same text as the same word stored clean.");
                }
                if (Math.Abs(stored.BlocksHeight - clean.BlocksHeight) > 1)
                    throw new Exception($"At {width} points the blocks are {stored.BlocksHeight:0.#} points high with the words as stored and {clean.BlocksHeight:0.#} with the same words stored clean.");
                for (var index = 0; index < stored.Messages.Length; index++)
                {
                    var (asStored, asClean) = (stored.Messages[index], clean.Messages[index]);
                    if (asStored.Shown != asStored.Shown.Trim() || asStored.Shown.Contains('\n') || asStored.Shown.Contains('\r'))
                        throw new Exception($"Translate message {index} shows {asStored.Shown.Length} characters: the white space the owned word was stored with is shown.");
                    if (asStored.Text != asClean.Text)
                        throw new Exception($"Translate message {index} is drawn with {asStored.Text.Length} characters where the same word stored clean has {asClean.Text.Length}.");
                    if (Math.Abs(asStored.Height - asClean.Height) > 1)
                        throw new Exception($"At {width} points Translate message {index} is {asStored.Height:0.#} points high with the word as stored and {asClean.Height:0.#} with the same word stored clean.");
                }
            }
        }),
    ];

    private sealed record Message(string Shown, string Text, double Height);

    private sealed record Drawn(Dictionary<string, string> Blocks, double BlocksHeight, Message[] Messages);

    private static Drawn Draw(bool padded, double width, Func<SwiftView, double, double, double> paintedHeight)
    {
        using var scratch = Issue356Scratch.Open(padded,
            services =>
            {
                services.AddSingleton<NativeActivityOwner>();
                services.AddSingleton<IProgressService, WritingViewProgress>();
                services.AddSingleton<NativeActivityTimer>();
                services.AddSingleton<INativeWritingAi, WritingViewAi>();
                services.AddSingleton<VocabularyLookupRepository>();
                services.AddSingleton<NativeWritingPresenter>();
            },
            (db, stored) =>
            {
                // Two words of the learner's that are in no resource (so never a block): one
                // Translate finds by its term and shows the meaning of, one it finds by its
                // meaning and shows the term of. The side it looks up by is stored clean,
                // because that lookup is an exact match; the side it shows is stored padded.
                var day = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = "w-writing-by-term", UserProfileId = Issue356Scratch.Owner, Language = "Korean",
                    LexicalUnitType = LexicalUnitType.Word, TargetLanguageTerm = "학교",
                    NativeLanguageTerm = stored("  school\n "), CreatedAt = day, UpdatedAt = day
                });
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = "w-writing-by-meaning", UserProfileId = Issue356Scratch.Owner, Language = "Korean",
                    LexicalUnitType = LexicalUnitType.Word, TargetLanguageTerm = stored(" 공원\n"),
                    NativeLanguageTerm = "park", CreatedAt = day, UpdatedAt = day
                });
            });
        var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
        var screen = new WritingScreen(scratch.Host());
        try
        {
            var launch = new NativeActivityLaunch(NativeActivityCatalog.Writing, Issue356Scratch.Owner,
                new DateOnly(2026, 11, 1), null, [Issue356Scratch.ResourceId], null, [], false,
                Issue356Scratch.ResourceId, PlanActivityType.Writing);
            Issue356Scratch.Wait(() => screen.OpenAsync(launch, CancellationToken.None));
            // The same presenter the screen took from the services (a singleton here).
            var presenter = scratch.Services.GetRequiredService<NativeWritingPresenter>();
            var state = presenter.State;
            if (state.Phase != NativePhase.Ready)
                throw new Exception($"Writing opened in the phase {state.Phase} ({state.ErrorKey}), not Ready, so nothing of it was drawn.");

            var blocks = new Dictionary<string, string>();
            double blocksHeight;
            var page = screen.Render(look);
            try
            {
                foreach (var block in state.Blocks)
                {
                    var button = Find(page, block.AccessibilityId)
                        ?? throw new Exception($"No {block.AccessibilityId} on the Writing page.");
                    blocks[block.WordId] = AllText(button);
                }
                // The section the screen built, taken out of the page so that it can be a root.
                var section = Detach(page, NativeWritingAccess.ChooseVocab)
                    ?? throw new Exception($"No {NativeWritingAccess.ChooseVocab} on the Writing page.");
                try
                {
                    blocksHeight = paintedHeight(section, width, 600);
                }
                finally
                {
                    section.Dispose();
                }
            }
            finally
            {
                page.Dispose();
            }

            var messages = new List<Message>();
            foreach (var typed in new[] { "학교", "park" })
            {
                presenter.SetDraft(typed);
                Issue356Scratch.Wait<NativeWritingState>(() => presenter.TranslateAsync());
                var notice = screen.Toast;
                if (notice is not { Kind: NativeMessageKind.Info, Argument: { } shown })
                    throw new Exception($"Translate did not answer from the learner's own words: the notice is {notice?.Kind.ToString() ?? "missing"} ({notice?.Key}).");
                var toast = look.MessageToast(notice, key => key, () => { });
                try
                {
                    messages.Add(new(shown, string.Join("|", EveryText(toast)),
                        paintedHeight(toast, Math.Min(width, 402), 600)));
                }
                finally
                {
                    toast.Dispose();
                }
            }
            return new(blocks, blocksHeight, [.. messages]);
        }
        finally
        {
            screen.Dispose();
        }
    }

    private static IEnumerable<string> EveryText(SwiftView node) =>
        (string.IsNullOrEmpty(node.Text) ? [] : new[] { node.Text! })
            .Concat(node.Children.SelectMany(EveryText));

    private static string AllText(SwiftView node) =>
        (node.Text ?? string.Empty) + string.Concat(node.Children.Select(AllText));

    private static SwiftView? Find(SwiftView node, string id)
    {
        if (node.AccessibilityIdentifier == id)
            return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } match)
                return match;
        return null;
    }

    // Takes the view with this id out of its parent and returns it; null when there is none.
    private static SwiftView? Detach(SwiftView node, string id)
    {
        for (var index = 0; index < node.Children.Count; index++)
        {
            var child = node.Children[index];
            if (child.AccessibilityIdentifier == id)
            {
                node.RemoveAt(index);
                return child;
            }
            if (Detach(child, id) is { } match)
                return match;
        }
        return null;
    }
}

// The grader and the translator are never reached by this case: every lookup is answered from
// the learner's own words. One that is reached fails the case through the presenter's error.
sealed class WritingViewAi : INativeWritingAi
{
    public Task<GradeResponse?> GradeAsync(string owner, string sentence, string targetLanguage,
        string nativeLanguage, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The Writing view case does not grade.");

    public Task<string?> TranslateAsync(string owner, string text, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The Writing view case translates from the learner's own words only.");
}

// What the activity timer asks of the progress service to start and stop a session the learner
// chose by themself; the rest of the service is not part of this screen.
sealed class WritingViewProgress : IProgressService
{
    private static NotSupportedException NotHere() => new("The Writing view case has no plan or progress.");

    public Task<List<ResourceProgress>> GetRecentResourceProgressAsync(DateTime fromUtc, int max = 3, CancellationToken ct = default) => throw NotHere();
    public Task<List<SkillProgress>> GetRecentSkillProgressAsync(DateTime fromUtc, int max = 3, CancellationToken ct = default) => throw NotHere();
    public Task<SkillProgress?> GetSkillProgressAsync(string skillId, CancellationToken ct = default) => throw NotHere();
    public Task<VocabProgressSummary> GetVocabSummaryAsync(DateTime fromUtc, CancellationToken ct = default) => throw NotHere();
    public Task<IReadOnlyList<PracticeHeatPoint>> GetPracticeHeatAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) => throw NotHere();
    public Task<TodaysPlan> GenerateTodaysPlanAsync(CancellationToken ct = default) => throw NotHere();
    public Task<TodaysPlan?> GetCachedPlanAsync(DateTime? date = null, CancellationToken ct = default) => throw NotHere();
    public Task ClearCachedPlanAsync(DateTime? date = null, CancellationToken ct = default) => throw NotHere();
    public void InvalidateCachedPlan(DateTime? date = null) { }
    public Task MarkPlanItemCompleteAsync(string planItemId, int minutesSpent, CancellationToken ct = default) => throw NotHere();
    public Task UpdatePlanItemProgressAsync(string planItemId, int minutesSpent, CancellationToken ct = default) => throw NotHere();
    public Task<ValidatedPlanItemProgress?> ValidatePlanItemAsync(string userId, string planItemId,
        PlanActivityType expectedActivityType, string? resourceId, string? skillId,
        IReadOnlyCollection<string>? vocabularyWordIds, CancellationToken ct = default) => throw NotHere();
    public Task<bool> UpdatePlanItemProgressAsync(string userId, string planItemId, int minutesSpent,
        CancellationToken ct = default) => Task.FromResult(true);
    public Task<string> StartAdHocSessionAsync(PlanActivityType activityType, string? resourceId, string? skillId,
        int estimatedMinutes = 10, CancellationToken ct = default) => throw NotHere();
    public Task<string> StartAdHocSessionAsync(PlanActivityType activityType, string? resourceId, string? skillId,
        IReadOnlyCollection<string>? vocabularyWordIds, int estimatedMinutes = 10, CancellationToken ct = default) => throw NotHere();
    public Task<string> StartAdHocSessionAsync(string userId, PlanActivityType activityType, string? resourceId,
        string? skillId, IReadOnlyCollection<string>? vocabularyWordIds, int estimatedMinutes = 10,
        CancellationToken ct = default) => Task.FromResult("adhoc-writing-view-case");
    public Task<bool> DiscardAdHocSessionAsync(string userId, string planItemId, CancellationToken ct = default) =>
        Task.FromResult(true);
    public Task<List<ActivityLogWeek>> GetActivityLogAsync(DateTime fromUtc, DateTime toUtc,
        ActivityCategory? filter = null, CancellationToken ct = default) => throw NotHere();
}
