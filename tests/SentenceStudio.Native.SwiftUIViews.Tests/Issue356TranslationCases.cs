using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SwiftUI;
using SentenceStudio.Data;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.DailyPlanGeneration;

// Issue 356, Translation: the intro that lists the words to be practised, one line each
// ("죽다 — to die"). The real TranslationScreen is opened on a real NativeTranslationPresenter
// over the scratch resource's four words (Issue356Scratch), which are the launch's focus
// words, stored with white space and then stored clean. Only the AI is a stand-in: it returns
// the same five sentences either way and names no stored word, so every stored word on the
// intro got there through the presenter's own mapping. Nothing here trims.
//
// Covered: the intro (the resource line, the word list, Start). Not covered: the sentence
// page's blocks, the feedback card and the summary, which show the AI's words and the
// learner's answer, not a stored term.
static class Issue356TranslationCases
{
    private static readonly string[] WordIds = ["w-0", "w-1", "w-2", "w-3"];

    public static (string Name, Action Test)[] Cases(Func<SwiftView, double, double, double> paintedHeight) =>
    [
        ("Translation: the intro lists a word stored with white space as it lists the same word stored clean (issue 356)", () =>
        {
            foreach (var width in new[] { 402d, 951d })
            {
                var (asStored, asClean) = (Intro(padded: true, width, paintedHeight), Intro(padded: false, width, paintedHeight));
                if (asStored.Lines.Length < WordIds.Length)
                    throw new Exception($"The intro lists {asStored.Lines.Length} words, not the {WordIds.Length} this case stores.");
                foreach (var line in asStored.Lines)
                    if (line != line.Trim() || line.Contains('\n') || line.Contains('\r') || line.Contains("  "))
                        throw new Exception($"An intro line of {line.Length} characters shows the white space its word was stored with.");
                if (!asStored.Lines.Order(StringComparer.Ordinal).SequenceEqual(asClean.Lines.Order(StringComparer.Ordinal)))
                    throw new Exception($"The intro's {asStored.Lines.Length} lines ({asStored.Lines.Sum(line => line.Length)} characters) are not the {asClean.Lines.Length} lines ({asClean.Lines.Sum(line => line.Length)} characters) of the same words stored clean.");
                if (Math.Abs(asStored.Height - asClean.Height) > 1)
                    throw new Exception($"At {width} points the intro is {asStored.Height:0.#} points high with the words as stored and {asClean.Height:0.#} with the same words stored clean.");
            }
        }),
    ];

    // Opens the screen on the scratch words and returns the intro's word lines as drawn and the
    // intro's painted height. The page paints its own background over the whole host, so the
    // intro is taken out of the page it was rendered in and hosted by itself.
    private static (string[] Lines, double Height) Intro(bool padded, double width,
        Func<SwiftView, double, double, double> paintedHeight)
    {
        using var scratch = Issue356Scratch.Open(padded, services =>
        {
            services.AddSingleton<UserProfileRepository>();
            services.AddSingleton<SkillProfileRepository>();
            services.AddSingleton<UserActivityRepository>();
            services.AddSingleton<ProgressCacheService>();
            services.AddSingleton<ILlmPlanGenerationService, TranslationNoLlmPlan>();
            services.AddSingleton<IProgressService, ProgressService>();
            services.AddSingleton<NativeActivityOwner>();
            services.AddSingleton<NativeActivityTimer>();
            services.AddSingleton<INativeTranslationAi, TranslationScratchAi>();
            services.AddSingleton<NativeTranslationPresenter>();
        });
        var launch = new NativeActivityLaunch(NativeActivityCatalog.Translation, Issue356Scratch.Owner,
            DateOnly.FromDateTime(DateTime.UtcNow), null, [Issue356Scratch.ResourceId], null,
            [.. WordIds], false, Issue356Scratch.ResourceId, PlanActivityType.Translation);
        using var screen = new TranslationScreen(scratch.Host());
        Issue356Scratch.Wait(() => screen.OpenAsync(launch, CancellationToken.None));

        var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
        using var page = screen.Render(look);
        var intro = Find(page, NativeTranslationAccess.Intro)
            ?? throw new Exception($"The screen is not on its intro: no {NativeTranslationAccess.Intro} in what it rendered.");
        var words = Find(intro, NativeTranslationAccess.IntroVocabulary)
            ?? throw new Exception($"No {NativeTranslationAccess.IntroVocabulary} on the intro.");
        // Each row is a bullet and the line; the line is the row's last text.
        var lines = words.Children.Select(row => EveryText(row).Last()).ToArray();

        // The words are still stored as this case wrote them.
        using (var scope = scratch.Services.CreateScope())
        {
            var first = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .VocabularyWords.AsNoTracking().Single(word => word.Id == "w-0");
            if (padded && (first.TargetLanguageTerm != "죽다\n" || first.NativeLanguageTerm != " to die\n"))
                throw new Exception("Opening Translation changed the word w-0 as it is stored.");
        }

        var parent = ParentOf(page, intro)
            ?? throw new Exception("The intro has no parent in the page it was rendered in.");
        var index = 0;
        while (!ReferenceEquals(parent.Children[index], intro))
            index++;
        parent.RemoveAt(index);
        using (intro)
            return (lines, paintedHeight(intro, width, 3000));
    }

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

    private static IEnumerable<string> EveryText(SwiftView node) =>
        (string.IsNullOrEmpty(node.Text) ? [] : new[] { node.Text })
            .Concat(node.Children.SelectMany(EveryText));

    // The AI stand-in: five sentences, the same whatever is stored, whose only word is one
    // the learner does not have.
    private sealed class TranslationScratchAi : INativeTranslationAi
    {
        public Task<TranslationResponse?> GenerateAsync(
            string owner, string renderedPrompt, CancellationToken cancellationToken) =>
            Task.FromResult<TranslationResponse?>(new TranslationResponse
            {
                Sentences = Enumerable.Range(0, 5).Select(index => new TranslationDto
                {
                    SentenceText = $"가고 싶어요 {index}",
                    RecommendedTranslation = $"I want to go {index}.",
                    TranslationVocabulary = ["싶다"]
                }).ToList()
            });

        public Task<GradeResponse?> GradeAsync(
            string owner, string renderedPrompt, CancellationToken cancellationToken) =>
            Task.FromResult<GradeResponse?>(null);
    }

    private sealed class TranslationNoLlmPlan : ILlmPlanGenerationService
    {
        public Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken ct = default) =>
            Task.FromResult<DailyPlanResponse?>(null);
    }
}
