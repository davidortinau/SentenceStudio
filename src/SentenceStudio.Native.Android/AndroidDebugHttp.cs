namespace SentenceStudio.Native.Android;

/// <summary>
/// The hosts a Debug build may reach over plain HTTP, for the API and for API-served media: the
/// emulator's alias for the Mac (10.0.2.2), and a phone's own loopback, which reaches the Mac only
/// through <c>adb reverse</c> over USB (docs/native-android-device.md). IPv6 loopback ([::1]) is
/// not included: adb reverse listens on IPv4. The same list is in
/// Resources/xml/native_network_security_config.xml, and a test keeps the two equal. Release
/// builds allow no plain HTTP at all.
/// </summary>
internal static class AndroidDebugHttp
{
    public static bool IsAllowedHost(string host) =>
        host is "10.0.2.2" or "127.0.0.1" or "localhost";
}
