using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

internal enum AndroidMountainView { Source, Practice }

/// <summary>
/// The learner's mountain as it was left: its words, the view, what is lit and the picked word. The small
/// picture, the page and the way back from a quiz or a word show the same one, and the last picture stands
/// while the words are read again. The order, the layers, the lens and the texts are the shared ones
/// (docs/moeum.md, "Milestone 4: shared"). Used on the UI thread.
/// </summary>
internal sealed class AndroidMountain
{
    /// <summary>What is lit when it is not one source.</summary>
    internal const string NotKnown = "not-known";

    private IReadOnlyList<MountainWord>? _words;
    private Mountain? _bySource, _byPractice;
    private IReadOnlyList<string>? _oldOnes;
    private (string? Of, MountainLight Light)? _light;
    private (Mountain? In, string? Id, int At) _picked;
    private int _request;

    /// <summary>The words as they were read; null before the first read.</summary>
    internal IReadOnlyList<MountainWord>? Words => _words;

    internal AndroidMountainView View { get; private set; }

    /// <summary>A kind of <see cref="WordSources"/>, <see cref="WordSources.Unsorted"/>, <see cref="NotKnown"/>, or null for every word.</summary>
    internal string? Lit { get; private set; }

    internal string? PickedId { get; private set; }

    /// <summary>The learner and language of the words.</summary>
    internal (string Owner, string? Language) Of { get; private set; }

    internal bool IsReading { get; private set; }

    /// <summary>The last read failed. What was read before is still shown.</summary>
    internal bool Failed { get; private set; }

    /// <summary>The words in the order of the view; null before the first read.</summary>
    internal Mountain? Shown => _words is null ? null
        : View == AndroidMountainView.Source ? BySource : _byPractice ??= Mountain.ByPractice(_words);

    /// <summary>The words by source, whatever the view, for the small picture.</summary>
    internal Mountain? BySource => _words is null ? null : _bySource ??= Mountain.BySource(_words);

    /// <summary>The words "Bring 10 old ones back up" practices; empty hides the button.</summary>
    internal IReadOnlyList<string> OldOnes => _words is null ? [] : _oldOnes ??= MountainPractice.OldOnes(_words);

    internal MountainLight Light => _light is { } light && light.Of == Lit ? light.Light : (_light = (Lit, Lit switch
    {
        null => MountainLight.All,
        NotKnown => MountainLight.NotKnown,
        WordSources.Unsorted => MountainLight.Of(null),
        var source => MountainLight.Of(source),
    })).Value.Light;

    /// <summary>The picked word's dot, or -1. Looked for once for each order of the words.</summary>
    internal int Picked
    {
        get
        {
            if (PickedId is not { } id || Shown is not { } mountain)
                return -1;
            if (!ReferenceEquals(_picked.In, mountain) || _picked.Id != id)
                _picked = (mountain, id, mountain.IndexOf(id));
            return _picked.At;
        }
    }

    /// <returns>This read's number, for <see cref="Took"/>; an older one that ends later changes nothing.</returns>
    internal int StartRead()
    {
        IsReading = true;
        return ++_request;
    }

    /// <param name="words">What was read; null when it failed.</param>
    /// <returns>Whether this was the latest read.</returns>
    internal bool Took(int request, (string Owner, string? Language) of, IReadOnlyList<MountainWord>? words)
    {
        if (request != _request)
            return false;
        IsReading = false;
        Failed = words is null;
        if (words is null)
            return true;
        // Another language's mountain starts with nothing lit or picked.
        if (Of != of)
            (Lit, PickedId) = (null, null);
        Of = of;
        if (_words is null || !_words.SequenceEqual(words))
            (_words, _bySource, _byPractice, _oldOnes) = (words, null, null, null);
        // What is lit or picked may have gone: the last of a source, or a deleted word.
        if (PickedId is not null && Picked < 0)
            PickedId = null;
        if (Lit is not null && Shown!.Count(Light).Met == 0)
            Lit = null;
        return true;
    }

    /// <summary>What is lit belongs to its view.</summary>
    internal void Show(AndroidMountainView view)
    {
        if (view != View)
            (View, Lit, PickedId) = (view, null, null);
    }

    /// <summary>Lights these words, or all again when they are lit already.</summary>
    internal void Toggle(string light) => (Lit, PickedId) = (Lit == light ? null : light, null);

    /// <summary>Another learner: nothing of the last one is kept.</summary>
    internal void Forget()
    {
        _request++;
        (_words, _bySource, _byPractice, _oldOnes, _picked) = (null, null, null, null, default);
        (View, Lit, PickedId, Of, IsReading, Failed) = (default, null, null, default, false, false);
    }

    /// <summary>The word of a dot; none for -1.</summary>
    /// <returns>Whether that is another word than before.</returns>
    internal bool Pick(int index)
    {
        var before = PickedId;
        if (Shown is { } mountain && index >= 0 && index < mountain.Words.Count)
        {
            PickedId = mountain.Words[index].Id;
            _picked = (mountain, PickedId, index);
        }
        else
            PickedId = null;
        return PickedId != before;
    }

    /// <summary>The next (1) or previous (-1) lit word.</summary>
    internal bool Step(int by) => Shown is { } mountain && Pick(mountain.Step(Picked, by, Light));

    /// <summary>
    /// A screen reader's adjustment: one step on goes to the next lit word, and a place further away to the
    /// lit word nearest to it in that direction.
    /// </summary>
    internal bool Adjust(float to)
    {
        if (Shown is not { Met: > 0 } mountain)
            return false;
        var from = Picked;
        var target = (int)Math.Round(to);
        if (target == from)
            return false;
        var by = target > from ? 1 : -1;
        var next = mountain.Step(target - by, by, Light);
        // Nothing lit that far: the last one on the way.
        if (next < 0 || next >= mountain.Met || !Light.On(mountain.Words[next]))
            next = mountain.Step(target, -by, Light);
        if (next < 0 || next == from || !Light.On(mountain.Words[next]))
            return false;
        return Pick(next);
    }
}
