using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SwiftUI;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

// Issue 356, Reading: the word panel (the sheet ReadingScreen.RenderSheet draws) shows a stored
// word's term and meaning. The real NativeReadingPresenter is opened on a resource with a
// passage in a scratch SQLite database (Issue356Scratch), the real ReadingScreen is opened on
// it, a passage word is tapped through the presenter as the screen's own button does, and the
// sheet the screen renders is read and measured, beside the same words stored clean.
//
// States covered: the panel of a word of the resource (its meaning stored " weather\n"), and the
// panel of a tapped word that is not in the resource and is found among the learner's own
// words, by its term (the meaning stored "  park\n ") and by its meaning (the term stored
// " 벗\n"). Not covered: a resource word whose own term is stored with white space, because the
// presenter matches a passage word to a resource word by the exact stored term, so such a word
// is not a resource word's token at all (an older fault, not this issue's); and the panel while
// a lookup is running, which shows no stored word.
//
// Nothing here trims: the only words changed between the two runs are the ones written to the
// database, and what the panel shows clean was made clean by the presenter.
static class Issue356ReadingCases
{
    private const string Transcript = "오늘은 날씨가 좋아요. 저는 공원에 가요! 친구를 만나요.";
    private const string ResourceWord = "reading-word";
    private const string ByTarget = "reading-by-target";
    private const string ByMeaning = "reading-by-meaning";

    public static (string Name, Action Test)[] Cases(Func<SwiftView, double, double, double> paintedHeight) =>
    [
        ("Reading: the word panel is drawn for a word stored with white space as for the same word stored clean (issue 356)", () =>
        {
            foreach (var width in new[] { 402d, 951d })
            {
                var (stored, clean) = (Panels(padded: true, width, paintedHeight), Panels(padded: false, width, paintedHeight));
                if (stored.Length != 3 || clean.Length != 3)
                    throw new Exception($"{stored.Length} panels were drawn with the words as stored and {clean.Length} with them clean, not the three this case opens.");
                for (var index = 0; index < stored.Length; index++)
                {
                    var (asStored, asClean) = (stored[index], clean[index]);
                    foreach (var (part, shown, same) in new[]
                    {
                        ("word", asStored.Word, asClean.Word), ("definition", asStored.Definition, asClean.Definition)
                    })
                    {
                        if (shown.Length == 0)
                            throw new Exception($"The panel {asStored.Name} shows no {part}.");
                        if (shown.Contains('\n') || shown.Contains('\r')
                            || char.IsWhiteSpace(shown[0]) || char.IsWhiteSpace(shown[^1]))
                            throw new Exception($"The panel {asStored.Name} shows a {part} of {shown.Length} characters with the white space it was stored with.");
                        if (shown != same)
                            throw new Exception($"The panel {asStored.Name} shows a {part} of {shown.Length} characters where the same word stored clean shows {same.Length}.");
                    }
                    if (Math.Abs(asStored.Height - asClean.Height) > 1)
                        throw new Exception($"At {width} points the panel {asStored.Name} is {asStored.Height:0.#} points high with the word as stored and {asClean.Height:0.#} with the same word stored clean.");
                }
            }
        }),
    ];

    // The three panels, each as the screen renders it: its two texts and the painted height of
    // the panel's own column, taken out of the sheet's scroll view so that it is a root the host
    // can draw (the sheet itself is a page that paints the whole host).
    private static (string Name, string Word, string Definition, double Height)[] Panels(
        bool padded, double width, Func<SwiftView, double, double, double> paintedHeight)
    {
        var translator = new ReadingNoTranslator();
        using var scratch = Issue356Scratch.Open(padded,
            services =>
            {
                services.AddSingleton<NativeActivityOwner>();
                services.AddSingleton<UserProfileRepository>();
                services.AddSingleton<SkillProfileRepository>();
                services.AddSingleton<UserActivityRepository>();
                services.AddSingleton<VocabularyLookupRepository>();
                services.AddSingleton<ProgressCacheService>();
                services.AddSingleton<ILlmPlanGenerationService, ReadingNoLlmPlan>();
                services.AddSingleton<IProgressService, ProgressService>();
                services.AddSingleton<NativeActivityTimer>();
                services.AddSingleton<INativeReadingAudioSource, ReadingNoAudio>();
                services.AddSingleton<IAudioPlayerFactory, ReadingNoPlayers>();
                services.AddSingleton<IOwnerBoundNativeAiGateway>(translator);
                services.AddSingleton<NativeReadingPresenter>();
            },
            (db, stored) =>
            {
                var resource = db.LearningResources.Local.FirstOrDefault(item => item.Id == Issue356Scratch.ResourceId)
                    ?? db.LearningResources.Find(Issue356Scratch.ResourceId)
                    ?? throw new Exception("The scratch database has no resource to give a passage.");
                resource.MediaType = "Text";
                resource.Transcript = Transcript;
                // A word of the resource. Its term is stored clean either way: a passage word is
                // matched to a resource word by the exact stored term.
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = ResourceWord, UserProfileId = Issue356Scratch.Owner, Language = "Korean",
                    TargetLanguageTerm = "날씨가", NativeLanguageTerm = stored(" weather\n")
                });
                db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                {
                    Id = $"map-{ResourceWord}", ResourceId = Issue356Scratch.ResourceId, VocabularyWordId = ResourceWord
                });
                // Two words of the learner's that are in no resource: a tapped passage word finds
                // the first by its term and the second by its meaning.
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = ByTarget, UserProfileId = Issue356Scratch.Owner, Language = "Korean",
                    TargetLanguageTerm = "공원에", NativeLanguageTerm = stored("  park\n ")
                });
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = ByMeaning, UserProfileId = Issue356Scratch.Owner, Language = "Korean",
                    TargetLanguageTerm = stored(" 벗\n"), NativeLanguageTerm = "친구를"
                });
            });
        var presenter = scratch.Services.GetRequiredService<NativeReadingPresenter>();
        var screen = new ReadingScreen(scratch.Host());
        try
        {
            var launch = new NativeActivityLaunch(NativeActivityCatalog.Reading, Issue356Scratch.Owner,
                DateOnly.FromDateTime(DateTime.UtcNow), null, [Issue356Scratch.ResourceId], null, [], false,
                Issue356Scratch.ResourceId, PlanActivityType.Reading);
            Issue356Scratch.Wait(async () =>
            {
                await screen.OpenAsync(launch, CancellationToken.None);
                await presenter.AudioTask;
            });
            var opened = presenter.State;
            if (opened.Phase != NativePhase.Ready)
                throw new Exception($"Reading opened in the phase {opened.Phase}, not on its passage.");
            var tokens = opened.Sentences.SelectMany(sentence => sentence.Tokens).ToList();
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);

            (string Name, string Word, string Definition, double Height) Panel(string name, int tokenId)
            {
                Issue356Scratch.Wait(() => presenter.TapWordAsync(tokenId));
                if (!screen.IsSheetPresented)
                    throw new Exception($"The screen has no panel to show for {name} after the presenter opened one.");
                using var sheet = screen.RenderSheet(look);
                var column = Find(sheet, NativeReadingAccess.WordPanel)
                    ?? throw new Exception($"No {NativeReadingAccess.WordPanel} in the sheet for {name}.");
                var word = Find(column, NativeReadingAccess.WordPanelWord)
                    ?? throw new Exception($"No {NativeReadingAccess.WordPanelWord} in the panel {name}.");
                var definition = Find(column, NativeReadingAccess.WordPanelDefinition)
                    ?? throw new Exception($"No {NativeReadingAccess.WordPanelDefinition} in the panel {name}.");
                var texts = (AllText(word), AllText(definition));
                var (parent, at) = ParentOf(sheet, column)
                    ?? throw new Exception($"The panel {name} is the sheet's root, not a column in its scroll view.");
                parent.RemoveAt(at);
                using (column)
                    return (name, texts.Item1, texts.Item2, paintedHeight(column, width, 600));
            }

            var resourceToken = tokens.Where(token => token.IsVocabulary).ToList();
            if (resourceToken.Count != 1)
                throw new Exception($"{resourceToken.Count} words of the passage are words of the resource, not the one this case stores.");
            var panels = new[]
            {
                Panel("resource-word", resourceToken[0].Id),
                Panel("found-by-term", tokens.Single(token => token.Text == "공원에").Id),
                Panel("found-by-meaning", tokens.Single(token => token.Text == "친구를").Id)
            };
            if (translator.Calls != 0)
                throw new Exception($"The translator was asked {translator.Calls} times: a panel was not made from the learner's stored word.");

            // The stored words are as they were written: only what is shown is without white space.
            using var scope = scratch.Services.CreateScope();
            var rows = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().VocabularyWords
                .AsNoTracking().Where(word => word.UserProfileId == Issue356Scratch.Owner).ToDictionary(word => word.Id);
            string Stored(string term) => padded ? term : term.Trim();
            if (rows[ResourceWord].NativeLanguageTerm != Stored(" weather\n")
                || rows[ByTarget].NativeLanguageTerm != Stored("  park\n ")
                || rows[ByMeaning].TargetLanguageTerm != Stored(" 벗\n"))
                throw new Exception("A stored word was changed by showing it.");
            return panels;
        }
        finally
        {
            screen.Dispose();
        }
    }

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

    private static (SwiftView Parent, int Index)? ParentOf(SwiftView node, SwiftView target)
    {
        for (var index = 0; index < node.Children.Count; index++)
        {
            if (ReferenceEquals(node.Children[index], target))
                return (node, index);
            if (ParentOf(node.Children[index], target) is { } found)
                return found;
        }
        return null;
    }

    // No network in this program: the passage has no audio, and a lookup that reached the
    // translator is counted and fails the case.
    private sealed class ReadingNoAudio : INativeReadingAudioSource
    {
        public Task<SentenceStudio.Models.TimestampedAudio?> GetAsync(
            string owner, LearningResource resource, CancellationToken cancellationToken) =>
            Task.FromResult<SentenceStudio.Models.TimestampedAudio?>(null);
    }

    private sealed class ReadingNoPlayers : IAudioPlayerFactory
    {
        public bool CanPlayLocally => true;
        public IUiAudioPlayer? CreatePlayer(Stream audioStream) => null;
    }

    private sealed class ReadingNoTranslator : IOwnerBoundNativeAiGateway
    {
        private int _calls;
        public int Calls => _calls;

        public Task<T?> SendPromptAsync<T>(string owner, string prompt, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult<T?>(default);
        }
    }

    private sealed class ReadingNoLlmPlan : ILlmPlanGenerationService
    {
        public Task<SentenceStudio.Shared.Models.DailyPlanGeneration.DailyPlanResponse?> GeneratePlanAsync(
            CancellationToken ct = default) =>
            Task.FromResult<SentenceStudio.Shared.Models.DailyPlanGeneration.DailyPlanResponse?>(null);
    }
}
