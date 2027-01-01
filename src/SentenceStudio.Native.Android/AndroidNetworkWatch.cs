using Android.Content;
using Android.Net;

namespace SentenceStudio.Native.Android;

/// <summary>Tells when the default network is another one. It lives as long as its activity; Android calls it on a thread of its own.</summary>
internal sealed class AndroidNetworkWatch(Action changed) : ConnectivityManager.NetworkCallback
{
    private readonly AndroidNetworkChange _change = new();
    private ConnectivityManager? _manager;

    internal void Start(Context context)
    {
        _manager = context.GetSystemService(Context.ConnectivityService) as ConnectivityManager;
        _manager?.RegisterDefaultNetworkCallback(this);
    }

    internal void Stop()
    {
        _manager?.UnregisterNetworkCallback(this);
        _manager = null;
    }

    /// <summary>The app is looked at again: a call that Android has held back is not waited for.</summary>
    internal void Look()
    {
        using var network = _manager?.ActiveNetwork;
        if (network is not null)
            OnAvailable(network);
    }

    public override void OnAvailable(Network network)
    {
        if (_change.IsOn(network.NetworkHandle))
            changed();
    }

    public override void OnLost(Network network) => _change.Lose(network.NetworkHandle);
}
