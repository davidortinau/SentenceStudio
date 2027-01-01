namespace SentenceStudio.Native.Android;

/// <summary>Whether the device is on another network than before, by the handles Android gives them. The first one seen is no change.</summary>
internal sealed class AndroidNetworkChange
{
    private readonly Lock _gate = new();
    private long? _last;
    private bool _isLost;

    /// <returns>True when connections of before lead nowhere: another network, or the same one after it was lost.</returns>
    internal bool IsOn(long network)
    {
        lock (_gate)
        {
            var isChanged = _last is { } last && (last != network || _isLost);
            (_last, _isLost) = (network, false);
            return isChanged;
        }
    }

    internal void Lose(long network)
    {
        lock (_gate)
            _isLost |= _last == network;
    }
}
