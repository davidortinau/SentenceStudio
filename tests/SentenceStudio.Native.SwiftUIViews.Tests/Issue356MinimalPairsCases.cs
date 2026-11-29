using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

// Issue 356, Minimal Pairs: the real MinimalPairsScreen on a real NativeMinimalPairsPresenter
// over a scratch database (Issue356Scratch) holding one pair of the learner's words, "죽다\n"
// and " 부엌", stored with that white space or without it. Only the voice is stood in for: the
// speech source has no clip and the player plays nothing, so a trial shows its two tiles with
// the same "no audio" notice either way. Nothing here trims: what is shown clean was made
// clean by the presenter.
//
// Covered: the pair list (each pair's row: its texts, and the row's painted height, the row
// taken out of the list and hosted by itself) and a listening trial's two tiles (their texts
// and the painted height of the row of tiles, taken out of the session page). Not covered: the
// create form's word options (they are drawn only while its search field has text, which the
// screen takes from the field itself).
static class Issue356MinimalPairsCases
{
    private const string WordA = "w-0";
    private const string WordB = "w-1";

    public static (string Name, Action Test)[] Cases(Func<SwiftView, double, double, double> paintedHeight) =>
    [
        ("Minimal Pairs: a pair of words stored with a line break or a space around them is listed by its words alone (issue 356)", () =>
        {
            foreach (var width in new[] { 402d, 951d })
            {
                var (stored, clean) = (ListRow(padded: true, width, paintedHeight), ListRow(padded: false, width, paintedHeight));
                CheckTexts("pair row", stored.Texts, clean.Texts);
                if (Math.Abs(stored.Height - clean.Height) > 1)
                    throw new Exception($"At {width} points the pair's row is {stored.Height:0.#} points high with its words as stored and {clean.Height:0.#} with the same words stored clean.");
            }
        }),
        ("Minimal Pairs: a trial's two tiles are drawn for words stored with white space as for the same words stored clean (issue 356)", () =>
        {
            foreach (var width in new[] { 402d, 951d })
            {
                var (stored, clean) = (Tiles(padded: true, width, paintedHeight), Tiles(padded: false, width, paintedHeight));
                CheckTexts("tiles", stored.Texts, clean.Texts);
                if (Math.Abs(stored.Height - clean.Height) > 1)
                    throw new Exception($"At {width} points the row of tiles is {stored.Height:0.#} points high with the words as stored and {clean.Height:0.#} with the same words stored clean.");
            }
        }),
    ];

    // The pair's row as the list page draws it: its texts in order, and its painted height once
    // it is taken out of the list (a node inside a page cannot be hosted as a root).
    private static (string[] Texts, double Height) ListRow(bool padded, double width,
        Func<SwiftView, double, double, double> paintedHeight)
    {
        using var scratch = Open(padded);
        var screen = new MinimalPairsScreen(scratch.Host());
        try
        {
            Issue356Scratch.Wait(() => screen.OpenAsync(Launch(), CancellationToken.None));
            var presenter = scratch.Services.GetRequiredService<NativeMinimalPairsPresenter>();
            var pairs = presenter.State.List?.Pairs ?? [];
            if (pairs.Length != 1)
                throw new Exception($"The list has {pairs.Length} pairs, not the one this case stores (phase {presenter.State.Phase}).");
            var pair = pairs[0];
            using var page = screen.Render(Style(width));
            var row = Find(page, pair.AccessibilityId)
                ?? throw new Exception($"No {pair.AccessibilityId} on the list page.");
            var texts = EveryText(row).ToArray();
            var swipeId = NativeMinimalPairsAccess.PairSwipe(pair.Id);
            var swipe = Find(page, swipeId) ?? throw new Exception($"No {swipeId} on the list page.");
            Detach(page, swipe);
            using (swipe)
                return (texts, paintedHeight(swipe, width, 600));
        }
        finally
        {
            screen.Dispose();
        }
    }

    // A Focus session on the pair: the two tiles of its first trial, their texts in order of
    // the word they stand for, and the painted height of the row of tiles taken out of the page.
    private static (string[] Texts, double Height) Tiles(bool padded, double width,
        Func<SwiftView, double, double, double> paintedHeight)
    {
        using var scratch = Open(padded);
        var screen = new MinimalPairsScreen(scratch.Host());
        try
        {
            Issue356Scratch.Wait(() => screen.OpenAsync(Launch(), CancellationToken.None));
            var presenter = scratch.Services.GetRequiredService<NativeMinimalPairsPresenter>();
            var pairs = presenter.State.List?.Pairs ?? [];
            if (pairs.Length != 1)
                throw new Exception($"The list has {pairs.Length} pairs, not the one this case stores (phase {presenter.State.Phase}).");
            var pairId = pairs[0].Id;
            Issue356Scratch.Wait(() => presenter.SelectPairAsync(pairId));
            Issue356Scratch.Wait(() => presenter.StartSessionAsync());
            // The screen takes the presenter's later states on the main queue, which this
            // thread is: let it run until the screen draws the trial's tiles.
            var style = Style(width);
            SwiftView? child = null;
            for (var attempt = 0; attempt < 400 && child is null; attempt++)
            {
                NSRunLoop.Main.RunUntil(NSDate.FromTimeIntervalSinceNow(0.025));
                if (presenter.State.Session is not { HasTrial: true } || !screen.HasChildPage)
                    continue;
                var drawn = screen.RenderChild(style);
                if (Find(drawn, NativeMinimalPairsAccess.LeftTile) is not null
                    && Find(drawn, NativeMinimalPairsAccess.RightTile) is not null)
                    child = drawn;
                else
                    drawn.Dispose();
            }
            if (child is null)
                throw new Exception($"The session never drew a trial's tiles (page {presenter.State.Page}, phase {presenter.State.Phase}).");
            SwiftView session = child;
            using (session)
            {
                var trial = presenter.State.Session!;
                var byWord = new[] { (trial.Left!, NativeMinimalPairsAccess.LeftTile), (trial.Right!, NativeMinimalPairsAccess.RightTile) }
                    .OrderBy(tile => tile.Item1.WordId, StringComparer.Ordinal)
                    .Select(tile => string.Join("|", EveryText(Find(session, tile.Item2)!)))
                    .ToArray();
                var contentId = $"{NativeMinimalPairsAccess.Session}.content";
                var content = Find(session, contentId) ?? throw new Exception($"No {contentId} on the session page.");
                var index = -1;
                for (var item = 0; item < content.Children.Count && index < 0; item++)
                    if (Find(content.Children[item], NativeMinimalPairsAccess.LeftTile) is not null)
                        index = item;
                if (index < 0)
                    throw new Exception("The tiles are not in the session page's content.");
                var tiles = content.Children[index];
                content.RemoveAt(index);
                using (tiles)
                    return (byWord, paintedHeight(tiles, width, 600));
            }
        }
        finally
        {
            screen.Dispose();
        }
    }

    private static void CheckTexts(string what, string[] stored, string[] clean)
    {
        if (stored.Length == 0)
            throw new Exception($"The {what} shows no text at all.");
        for (var index = 0; index < stored.Length; index++)
            if (stored[index].Length == 0 || char.IsWhiteSpace(stored[index][0]) || char.IsWhiteSpace(stored[index][^1])
                || stored[index].Contains('\n') || stored[index].Contains('\r'))
                throw new Exception($"Text {index} of the {what} ({stored[index].Length} characters) keeps the white space its word was stored with.");
        if (!stored.SequenceEqual(clean, StringComparer.Ordinal))
            throw new Exception($"The {what} shows {string.Join("+", stored.Select(text => text.Length))} characters with the words as stored and {string.Join("+", clean.Select(text => text.Length))} with the same words stored clean.");
    }

    private static Issue356Scratch Open(bool padded) => Issue356Scratch.Open(padded,
        services =>
        {
            services.AddSingleton<NativeActivityOwner>();
            services.AddSingleton<NativeMinimalPairStore>();
            services.AddSingleton<UserProfileRepository>();
            services.AddSingleton(provider => new NativeMinimalPairsPresenter(
                provider.GetRequiredService<NativeActivityOwner>(),
                provider.GetRequiredService<NativeMinimalPairStore>(),
                provider.GetRequiredService<UserProfileRepository>(),
                new MinimalPairsNoSpeech(), new MinimalPairsNoPlayer(),
                provider.GetRequiredService<ILogger<NativeMinimalPairsPresenter>>())
            {
                FirstPromptDelay = TimeSpan.FromMilliseconds(5),
                AdvanceDelay = TimeSpan.FromMilliseconds(5),
                Random = new Random(7),
            });
        },
        (db, _) =>
        {
            var day = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
            db.MinimalPairs.Add(new MinimalPair
            {
                Id = SentenceStudio.Services.SyncIds.MinimalPair(Issue356Scratch.Owner, WordA, WordB),
                UserId = Issue356Scratch.Owner,
                VocabularyWordAId = WordA,
                VocabularyWordBId = WordB,
                CreatedAt = day,
                UpdatedAt = day,
            });
        });

    private static NativeActivityLaunch Launch() =>
        new(NativeActivityCatalog.MinimalPairs, Issue356Scratch.Owner, new DateOnly(2026, 11, 1),
            null, [], null, [], false, null, null);

    private static SourceUiStyle Style(double width) =>
        new(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);

    private static SwiftView? Find(SwiftView node, string id)
    {
        if (node.AccessibilityIdentifier == id)
            return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } match)
                return match;
        return null;
    }

    private static IEnumerable<string> EveryText(SwiftView node) =>
        (string.IsNullOrEmpty(node.Text) ? [] : new[] { node.Text! })
            .Concat(node.Children.SelectMany(EveryText));

    // Takes a node out of the view it is in, so that it can be hosted by itself.
    private static void Detach(SwiftView root, SwiftView node)
    {
        for (var index = 0; index < root.Children.Count; index++)
        {
            if (ReferenceEquals(root.Children[index], node))
            {
                root.RemoveAt(index);
                return;
            }
        }
        foreach (var child in root.Children)
        {
            if (Find(child, node.AccessibilityIdentifier ?? string.Empty) is not null)
            {
                Detach(child, node);
                return;
            }
        }
        throw new Exception("The node to take out is not in the view.");
    }

    // No clip for any text: the trial says its audio is unavailable and shows its tiles.
    private sealed class MinimalPairsNoSpeech : INativeShadowingSpeech
    {
        public Task<NativeSpeechClip> GetAsync(string owner, string text, string language,
            CancellationToken cancellationToken) =>
            Task.FromResult(new NativeSpeechClip(NativeSpeechClipStatus.Failed));
    }

    private sealed class MinimalPairsNoPlayer : INativeShadowingPlayer
    {
        public bool Load(byte[] audio) => false;
        public bool Play(float rate) => false;
        public void Pause() { }
        public void Seek(double fraction) { }
        public void Stop() { }
        public bool IsLoaded => false;
        public bool IsPlaying => false;
        public double DurationSeconds => 0;
        public double PositionSeconds => 0;
#pragma warning disable CS0067 // Nothing is ever played, so nothing ends.
        public event Action? Ended;
#pragma warning restore CS0067
        public void Dispose() { }
    }
}
