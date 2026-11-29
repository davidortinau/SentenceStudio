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
// and the painted height of the row of tiles, taken out of the session page), and the create
// form: its two search fields are typed into (the screen takes a search from the field's own
// text handler, so the case calls that handler where the bridge keeps it), the word found is
// pressed, and the found row and the chosen word are compared in text and painted height.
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
        ("Minimal Pairs: the create form finds, lists and shows as chosen a word stored with white space as the same word stored clean (issue 356)", () =>
        {
            foreach (var width in new[] { 402d, 951d })
            {
                var (stored, clean) = (CreateForm(padded: true, width, paintedHeight), CreateForm(padded: false, width, paintedHeight));
                CheckTexts("create form", stored.Texts, clean.Texts);
                for (var index = 0; index < stored.Heights.Length; index++)
                    if (Math.Abs(stored.Heights[index] - clean.Heights[index]) > 1)
                        throw new Exception($"At {width} points the create form's {CreateParts[index]} is {stored.Heights[index]:0.#} points high with the word as stored and {clean.Heights[index]:0.#} with the same word stored clean.");
            }
        }),
    ];

    private static readonly string[] CreateParts =
        ["first word's found row", "first word as chosen", "second word's found row", "second word as chosen"];

    // The create page, opened by the screen's own Create Pair. For each word in turn: its search
    // field is typed into (one syllable the stored term starts with once its white space is
    // gone), the row found for it is read and pressed, and the page drawn after the choice shows
    // the chosen word. Texts and heights are in the order of CreateParts; each height is of the
    // piece taken out of the page and hosted by itself.
    private static (string[] Texts, double[] Heights) CreateForm(bool padded, double width,
        Func<SwiftView, double, double, double> paintedHeight)
    {
        using var scratch = Issue356Scratch.Open(padded, Register);
        var screen = new MinimalPairsScreen(scratch.Host());
        try
        {
            Issue356Scratch.Wait(() => screen.OpenAsync(Launch(), CancellationToken.None));
            var presenter = scratch.Services.GetRequiredService<NativeMinimalPairsPresenter>();
            var style = Style(width);
            screen.OpenCreate();
            var texts = new List<string>();
            var heights = new List<double>();
            foreach (var (slot, wordId, typed) in new[] { ('A', WordA, "죽"), ('B', WordB, "부") })
            {
                var searchId = slot == 'A' ? NativeMinimalPairsAccess.SearchA : NativeMinimalPairsAccess.SearchB;
                var chosenId = slot == 'A' ? NativeMinimalPairsAccess.SelectedA : NativeMinimalPairsAccess.SelectedB;
                var optionId = NativeMinimalPairsAccess.WordOption(slot, wordId);
                using (var form = DrawChild(screen, presenter, style, page => Find(page, searchId) is not null,
                           $"the create form with the search field of word {slot}"))
                {
                    Type(Find(form, searchId)!, typed);
                    var option = Find(form, optionId)
                        ?? throw new Exception($"Typing {typed.Length} character in the search of word {slot} did not find {wordId}: the form lists {presenter.State.Create?.Filter(typed).Length} words for it.");
                    texts.Add(string.Join("|", EveryText(option)));
                    option.InvokeAction();
                    Detach(form, option);
                    using (option)
                        heights.Add(paintedHeight(option, width, 600));
                }
                using var chosenPage = DrawChild(screen, presenter, style, page => Find(page, chosenId) is not null,
                    $"the create form with word {slot} chosen");
                if ((slot == 'A' ? presenter.State.Create?.WordAId : presenter.State.Create?.WordBId) != wordId)
                    throw new Exception($"Pressing the row found for word {slot} did not choose {wordId}.");
                var chosen = Find(chosenPage, chosenId)!;
                texts.Add(string.Join("|", EveryText(chosen)));
                // The chosen word's line (its checkmark and the word) is what holds the word.
                var (section, index) = ParentOf(chosenPage, ParentOf(chosenPage, chosen).Parent);
                var line = section.Children[index];
                section.RemoveAt(index);
                using (line)
                    heights.Add(paintedHeight(line, width, 600));
            }
            if (presenter.State.Create is not { CanCreate: true })
                throw new Exception("With both words chosen the form's Create is not enabled.");
            return (texts.ToArray(), heights.ToArray());
        }
        finally
        {
            screen.Dispose();
        }
    }

    // The screen takes the presenter's states on the main queue, which this thread is: let it
    // run until the child page the screen draws is the one asked for.
    private static SwiftView DrawChild(MinimalPairsScreen screen, NativeMinimalPairsPresenter presenter,
        SourceUiStyle style, Func<SwiftView, bool> ready, string what)
    {
        for (var attempt = 0; attempt < 400; attempt++)
        {
            if (screen.HasChildPage)
            {
                var drawn = screen.RenderChild(style);
                if (ready(drawn))
                    return drawn;
                drawn.Dispose();
            }
            NSRunLoop.Main.RunUntil(NSDate.FromTimeIntervalSinceNow(0.025));
        }
        throw new Exception($"The screen never drew {what} (page {presenter.State.Page}, phase {presenter.State.Phase}).");
    }

    // Typing: the bridge gives a field's text to the handler the screen set on it, and has no
    // public way to do that from a test, so the handler is taken from where the bridge keeps it.
    private static void Type(SwiftView field, string text)
    {
        var handler = typeof(SwiftView).GetField("_textChangedHandler",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(field) as Action<string>
            ?? throw new Exception("The search field has no text handler where the bridge kept it (_textChangedHandler): type into it the way the bridge has now.");
        handler(text);
    }

    // The node that holds this one, and where in it.
    private static (SwiftView Parent, int Index) ParentOf(SwiftView root, SwiftView node) =>
        FindParent(root, node) ?? throw new Exception("The node is not in the view.");

    private static (SwiftView Parent, int Index)? FindParent(SwiftView root, SwiftView node)
    {
        for (var index = 0; index < root.Children.Count; index++)
        {
            if (ReferenceEquals(root.Children[index], node))
                return (root, index);
        }
        foreach (var child in root.Children)
        {
            if (FindParent(child, node) is { } found)
                return found;
        }
        return null;
    }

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

    private static Issue356Scratch Open(bool padded) => Issue356Scratch.Open(padded, Register,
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

    private static void Register(IServiceCollection services)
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
    }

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
