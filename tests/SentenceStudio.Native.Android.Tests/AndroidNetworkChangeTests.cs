using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

public sealed class AndroidNetworkChangeTests
{
    [Fact]
    public void OnlyAnotherNetwork_OrTheSameAfterItWasLost_IsAChange()
    {
        var change = new AndroidNetworkChange();
        // Registering and each return to the app name the network there is.
        Assert.False(change.IsOn(1));
        Assert.False(change.IsOn(1));
        Assert.True(change.IsOn(2));
        Assert.False(change.IsOn(2));
        // The one before goes away after the change.
        change.Lose(1);
        Assert.False(change.IsOn(2));
        // Airplane mode on and off.
        change.Lose(2);
        Assert.True(change.IsOn(2));
        Assert.False(change.IsOn(2));
    }

    [Fact]
    public void TheWatch_LivesAsLongAsTheActivity_AndRenewsTheSharedConnections()
    {
        var activity = Source("MainActivity.cs");
        Assert.Contains("_network.Start(this);", activity);
        Assert.Contains("_network?.Look();", activity);
        // The sync of a return to the app must not take a connection of the network before.
        Assert.True(activity.IndexOf("_network?.Look();", StringComparison.Ordinal)
            < activity.IndexOf("_shell?.OnReturnedToForeground();", StringComparison.Ordinal));
        // Before the shell it calls.
        Assert.True(activity.IndexOf("_network?.Stop();", StringComparison.Ordinal) is > 0 and var stops
            && stops < activity.IndexOf("_shell?.Dispose();", StringComparison.Ordinal));
        Assert.Contains("GetService<NativeConnections>()?.Renew();", Source("AndroidSliceShell.Foreground.cs"));
    }

    [Fact]
    public void TheDevicesProxy_IsThereBeforeTheFirstRequest()
    {
        var host = Source("AndroidServiceHost.cs");
        Assert.True(host.IndexOf("HttpClient.DefaultProxy = new AndroidSystemProxy();", StringComparison.Ordinal) is > 0 and var proxy
            && proxy < host.IndexOf("services.AddHttpClient(", StringComparison.Ordinal));
        Assert.Contains("ProxySelector.Default?.Select(", Source("AndroidSystemProxy.cs"));
    }

    private static string Source(string name) => File.ReadAllText(Path.Combine(typeof(AndroidNetworkChangeTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, name));
}
