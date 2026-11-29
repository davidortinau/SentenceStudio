using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SwiftUI;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

// Issue 356, the flashcards: the real FlashcardScreen over the real NativeFlashcardPresenter,
// whose cards are the preview words of the owner's plan for today, read from a scratch SQLite
// database through the real PlanService (NativePlanLeaseFactory). The plan is written with the
// white space a term can be stored with ("죽다\n", " to die\n", " 부엌") and again with the same
// words clean. Nothing here trims: a card that shows its word alone was made so by the
// presenter. Only the plan generator is a stand-in, and it is never called: the flashcards read
// the plan that is stored and make none.
//
// States drawn, each at 402 and 951 points: every card's front (the target term), every card's
// back after a flip (the meaning), and the summary after the last answer (one row per card,
// the term, an arrow and the meaning). For each, the texts of the control are compared with
// the same word stored clean, and so is the painted height of the page's content. The page
// itself paints its background over the whole host, so its content (the VStack inside the
// scroll view) is taken out of the scroll view and hosted as the root.
static class Issue356FlashcardCases
{
    public static (string Name, Action Test)[] Cases(Func<SwiftView, double, double, double> paintedHeight) =>
    [
        ("Flashcards: a card's front, its back and the summary are drawn for a plan word stored with white space as for a clean one (issue 356)", () =>
        {
            foreach (var width in new[] { 402d, 951d })
            {
                var (stored, clean) = (Walk(padded: true, width, paintedHeight), Walk(padded: false, width, paintedHeight));
                if (stored.Count != clean.Count)
                    throw new Exception($"At {width} points the flashcards went through {stored.Count} states with the words as stored and {clean.Count} with the same words stored clean.");
                for (var index = 0; index < stored.Count; index++)
                {
                    var (asStored, asClean) = (stored[index], clean[index]);
                    if (asStored.What != asClean.What)
                        throw new Exception($"State {index} is {asStored.What} with the words as stored and {asClean.What} with the same words stored clean.");
                    foreach (var text in asStored.Texts)
                        if (text.Length == 0 || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])
                            || text.Contains('\n') || text.Contains('\r'))
                            throw new Exception($"At {width} points the {asStored.What} shows a text of {text.Length} characters with the white space its word was stored with.");
                    if (!asStored.Texts.SequenceEqual(asClean.Texts))
                        throw new Exception($"At {width} points the {asStored.What} shows {string.Concat(asStored.Texts).Length} characters where the same word stored clean shows {string.Concat(asClean.Texts).Length}: the white space it was stored with is drawn.");
                    if (Math.Abs(asStored.Height - asClean.Height) > 1)
                        throw new Exception($"At {width} points the {asStored.What} is {asStored.Height:0.#} points high with the word as stored and {asClean.Height:0.#} with the same word stored clean.");
                }
            }
        }),
    ];

    private static readonly (string Id, string Target, string Native)[] PreviewWords =
    [
        ("w-0", "죽다\n", " to die\n"), ("w-1", " 부엌", " kitchen"),
        ("w-2", "장마", "rainy season"), ("w-3", "많이\r\n", "many\r\n"),
    ];

    // Opens the screen on today's stored plan and goes through the deck: front, flip, back,
    // answer, for every card, then the summary. Returns what each state shows and how high its
    // content is painted.
    private static List<(string What, string[] Texts, double Height)> Walk(
        bool padded, double width, Func<SwiftView, double, double, double> paintedHeight)
    {
        var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
        var date = new PlanDateContext(TimeZoneInfo.Utc);
        using var scratch = Issue356Scratch.Open(padded,
            services =>
            {
                services.AddSingleton<IPlanDateContext>(date);
                services.AddSingleton<IDeterministicPlanGenerator, FlashcardNoPlanGenerator>();
                services.AddSingleton<IPlanCopyProvider, EnglishPlanCopyProvider>();
                services.AddSingleton<NativeActivityOwner>();
                services.AddSingleton<NativePlanLeaseFactory>();
                // One presenter for the screen and for this case, which flips and answers through it.
                services.AddSingleton<NativeFlashcardPresenter>();
            },
            (db, stored) => db.DailyPlans.Add(new DailyPlan
            {
                Id = "view-test-plan",
                UserProfileId = Issue356Scratch.Owner,
                // PlanService's key for a day: its midnight, marked UTC.
                Date = date.UserLocalDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                GeneratedAtUtc = date.UtcNow,
                Strategy = "deterministic",
                // PlanFactsSerializer's camelCase wire format, as the plan stores it.
                NarrativeFacts = JsonSerializer.Serialize(new
                {
                    story = "synthetic",
                    focusAreas = Array.Empty<string>(),
                    resources = Array.Empty<object>(),
                    vocabInsight = new
                    {
                        totalDue = PreviewWords.Length,
                        reviewCount = 0,
                        newCount = PreviewWords.Length,
                        averageMastery = 0f,
                        strugglingCategories = Array.Empty<object>(),
                        sampleStrugglingWords = Array.Empty<string>(),
                        previewWords = PreviewWords.Select(word => new
                        {
                            wordId = word.Id,
                            targetTerm = stored(word.Target),
                            nativeTerm = stored(word.Native),
                        }).ToArray(),
                    },
                }),
                CreatedAt = date.UtcNow,
                UpdatedAt = date.UtcNow,
            }));
        // The owner the launch names is the active one (NativeActivityOwner reads both).
        scratch.Services.GetRequiredService<IPreferencesService>()
            .Set(UserProfileRepository.ActiveProfileIdKey, Issue356Scratch.Owner);
        scratch.Services.GetRequiredService<DeviceUserScopeProvider>().SetActiveUser(Issue356Scratch.Owner);
        var presenter = scratch.Services.GetRequiredService<NativeFlashcardPresenter>();
        presenter.AnswerDelay = TimeSpan.Zero;
        using var screen = new FlashcardScreen(scratch.Host());
        // As NativeActivityLaunchService.FromPlanPreview makes it.
        var launch = new NativeActivityLaunch(
            NativeActivityCatalog.FlashcardPreview, Issue356Scratch.Owner, date.UserLocalDate, null,
            ImmutableArray<string>.Empty, null, ImmutableArray<string>.Empty, false, null);
        Issue356Scratch.Wait(() => screen.OpenAsync(launch, CancellationToken.None));
        var opened = presenter.State;
        if (opened.Phase != NativePhase.Ready || opened.Total != PreviewWords.Length)
            throw new Exception($"The flashcards opened in {opened.Phase} with {opened.Total} cards, not ready with the {PreviewWords.Length} this case stores (error key {opened.ErrorKey ?? "none"}).");

        var states = new List<(string What, string[] Texts, double Height)>();
        void Shoot(string what, string id)
        {
            using var page = screen.Render(look);
            var control = Find(page, id) ?? throw new Exception($"No {id} on the flashcard page for the {what}.");
            var texts = EveryText(control).ToArray();
            if (texts.Length == 0)
                throw new Exception($"The {what} ({id}) shows no text.");
            var content = Find(page, "native.flashcards.content")
                ?? throw new Exception("No native.flashcards.content on the flashcard page.");
            var parent = ParentOf(page, content)
                ?? throw new Exception("The flashcard page's content has no parent to be taken out of.");
            parent.RemoveAt(IndexOf(parent, content));
            using (content)
                states.Add((what, texts, paintedHeight(content, width, 3000)));
        }

        for (var index = 0; index < PreviewWords.Length; index++)
        {
            Shoot($"front of card {index}", NativeFlashcardAccess.Card);
            var flipped = Issue356Scratch.Wait(() => presenter.FlipAsync());
            if (!flipped.IsFlipped)
                throw new Exception($"Card {index} did not flip (phase {flipped.Phase}).");
            Shoot($"back of card {index}", NativeFlashcardAccess.Card);
            Issue356Scratch.Wait(() => presenter.AnswerAsync(index % 2 == 0));
        }
        var ended = presenter.State;
        if (ended.Phase != NativePhase.Summary)
            throw new Exception($"After the last answer the flashcards are in {ended.Phase}, not the summary.");
        for (var index = 0; index < PreviewWords.Length; index++)
            Shoot($"summary row of card {index}", $"{NativeFlashcardAccess.SummaryRow}.{index}");
        return states;
    }

    private static IEnumerable<string> EveryText(SwiftView node) =>
        (string.IsNullOrEmpty(node.Text) ? [] : new[] { node.Text! })
            .Concat(node.Children.SelectMany(EveryText));

    private static SwiftView? Find(SwiftView node, string id)
    {
        if (node.AccessibilityIdentifier == id)
            return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } match)
                return match;
        return null;
    }

    private static SwiftView? ParentOf(SwiftView node, SwiftView target)
    {
        foreach (var child in node.Children)
        {
            if (ReferenceEquals(child, target))
                return node;
            if (ParentOf(child, target) is { } match)
                return match;
        }
        return null;
    }

    private static int IndexOf(SwiftView parent, SwiftView child)
    {
        for (var index = 0; index < parent.Children.Count; index++)
            if (ReferenceEquals(parent.Children[index], child))
                return index;
        throw new Exception("The content is not among its parent's children.");
    }

    // The flashcards read the plan that is stored and never make one.
    private sealed class FlashcardNoPlanGenerator : IDeterministicPlanGenerator
    {
        public Task<PlanSkeleton?> GenerateAsync(string? userProfileId = null, CancellationToken ct = default) =>
            throw new InvalidOperationException("The flashcard case reads a stored plan; nothing may generate one.");
    }
}
