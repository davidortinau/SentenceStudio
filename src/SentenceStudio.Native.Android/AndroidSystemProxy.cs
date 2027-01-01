using System.Net;
using Java.Net;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The proxy of the Wi-Fi or the VPN the device is on, for .NET's own HTTP handler, which reads only environment variables on
/// Android. The platform's handler asks the same selector.
/// </summary>
internal sealed class AndroidSystemProxy : IWebProxy
{
    public ICredentials? Credentials { get; set; }

    public System.Uri? GetProxy(System.Uri destination)
    {
        using var asked = new URI(destination.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped));
        foreach (var proxy in ProxySelector.Default?.Select(asked) ?? [])
        {
            // A direct way has no address, and comes in the order it is to be tried in.
            if (proxy.Address() is null)
                return null;
            if (Equals(proxy.InvokeType(), Proxy.Type.Http) && proxy.Address() is InetSocketAddress { HostString: { Length: > 0 } host } address)
                return new UriBuilder(System.Uri.UriSchemeHttp, host, address.Port).Uri;
        }
        return null;
    }

    public bool IsBypassed(System.Uri host) => GetProxy(host) is null;
}
