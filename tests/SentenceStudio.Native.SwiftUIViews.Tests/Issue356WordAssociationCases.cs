using Microsoft.Extensions.DependencyInjection;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

// Issue 356, Word Association: the real WordAssociationScreen on a real
// NativeWordAssociationPresenter, over words written to a scratch SQLite database with the
// white space a term can be stored with, beside the same words stored clean. Nothing here
// trims: what is drawn without white space was made so by the presenter.
//
// Covered: the Ready state of a round as it opens, for each stored word, which is the only
// state that draws the word: the heading (the target term) and the meaning under it. The
// clue rows, the grading line and the round's summary draw no stored term.
static class Issue356WordAssociationCases
{
    private static readonly string[] Words = ["w-0", "w-1", "w-2", "w-3"];

    public static (string Name, Action Test)[] Cases(Func<SwiftView, double, double, double> paintedHeight) =>
    [
        ("Word Association: the heading and the meaning of a word stored with white space are drawn as for the same word stored clean (issue 356)", () =>
        {
            using var stored = Open(padded: true);
            using var clean = Open(padded: false);
            foreach (var width in new[] { 402d, 951d })
            {
                var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
                foreach (var word in Words)
                {
                    var asStored = Draw(stored, word, look, width, paintedHeight);
                    var asClean = Draw(clean, word, look, width, paintedHeight);
                    foreach (var (name, shown) in new[] { ("heading", asStored.Target), ("meaning", asStored.Native) })
                        if (shown.Length == 0 || char.IsWhiteSpace(shown[0]) || char.IsWhiteSpace(shown[^1])
                            || shown.Contains('\n') || shown.Contains('\r'))
                            throw new Exception($"The {name} of {word} shows {shown.Length} characters: the white space the word was stored with is drawn. At {width} points the content is {asStored.Height:0.#} points high, and {asClean.Height:0.#} with the same word stored clean.");
                    if (asStored.Target != asClean.Target || asStored.Native != asClean.Native)
                        throw new Exception($"The heading and the meaning of {word} show {asStored.Target.Length} and {asStored.Native.Length} characters where the same word stored clean shows {asClean.Target.Length} and {asClean.Native.Length}.");
                    if (Math.Abs(asStored.Height - asClean.Height) > 1)
                        throw new Exception($"At {width} points the round's content for {word} is {asStored.Height:0.#} points high with the word as stored and {asClean.Height:0.#} with the same word stored clean.");
                }
            }
        })
    ];

    // The presenter shuffles a round's words and its state names no word, so each word gets a
    // resource of its own here: a round opened on it has that word and no other.
    private static string ResourceOf(string word) => $"view-test-word-association-{word}";

    private static Issue356Scratch Open(bool padded) => Issue356Scratch.Open(padded,
        services =>
        {
            // As NativeSliceRegistration registers them; the AI is not reached (nothing is graded).
            services.AddSingleton<NativeActivityOwner>();
            services.AddSingleton<INativeWordAssociationAi, WordAssociationNoAi>();
            services.AddTransient<NativeWordAssociationScores>();
            services.AddTransient<NativeWordAssociationPresenter>();
        },
        (db, _) =>
        {
            foreach (var word in Words)
            {
                db.LearningResources.Add(new LearningResource
                {
                    Id = ResourceOf(word), UserProfileId = Issue356Scratch.Owner, Language = "Korean",
                    MediaType = "Vocabulary List", Title = word,
                    CreatedAt = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc)
                });
                db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                {
                    Id = $"map-word-association-{word}", ResourceId = ResourceOf(word), VocabularyWordId = word
                });
            }
        });

    // Opens the screen on the one word's resource and draws it. The texts are read from the
    // page's own heading and meaning. The page paints its background over the whole host and
    // docks its input bar at the bottom, so the page's height says nothing: the scrolling
    // content (the word header and what is under it) is taken out of the page's scroll view
    // and drawn by itself, which is the node the screen built and not a copy.
    private static (string Target, string Native, double Height) Draw(Issue356Scratch scratch, string word,
        SourceUiStyle look, double width, Func<SwiftView, double, double, double> paintedHeight)
    {
        using var screen = new WordAssociationScreen(scratch.Host());
        var launch = new NativeActivityLaunch(NativeActivityCatalog.WordAssociation, Issue356Scratch.Owner,
            new DateOnly(2026, 11, 1), null, [ResourceOf(word)], null, [], false, ResourceOf(word));
        Issue356Scratch.Wait(() => screen.OpenAsync(launch, CancellationToken.None));
        using var page = screen.Render(look);
        var target = Find(page, NativeWordAssociationAccess.Target)
            ?? throw new Exception($"The round on {word} did not open on a word: no {NativeWordAssociationAccess.Target} on the page.");
        var native = Find(page, NativeWordAssociationAccess.NativeTerm)
            ?? throw new Exception($"No {NativeWordAssociationAccess.NativeTerm} on the page of {word}.");
        var texts = (Target: AllText(target), Native: AllText(native));
        var scroll = Find(page, NativeWordAssociationAccess.Screen)
            ?? throw new Exception($"No {NativeWordAssociationAccess.Screen} on the page of {word}.");
        var content = Find(scroll, "native.word-association.content")
            ?? throw new Exception($"No native.word-association.content on the page of {word}.");
        var index = -1;
        for (var child = 0; child < scroll.Children.Count; child++)
            if (ReferenceEquals(scroll.Children[child], content))
                index = child;
        if (index < 0)
            throw new Exception("The round's content is not the scroll view's own child, so it cannot be drawn by itself.");
        scroll.RemoveAt(index);
        using (content)
            return (texts.Target, texts.Native, paintedHeight(content, width, 600));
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

    private static string AllText(SwiftView node) =>
        (node.Text ?? string.Empty) + string.Concat(node.Children.Select(AllText));

    private sealed class WordAssociationNoAi : INativeWordAssociationAi
    {
        public Task<WordAssociationGradeResponse?> GradeAsync(string owner, string targetTerm,
            string? nativeTerm, IReadOnlyList<string> clues, string targetLanguage,
            string nativeLanguage, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("This view case grades no clue.");
    }
}
