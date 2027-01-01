using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeAccountRoutesContractTests
{
    [Fact]
    public void ProfileAuthAdapter_ForwardsOutcomeBearingAccountCalls()
    {
        var adapter = Source("Platform/NativeProfileAuthService.cs");
        Assert.Contains("identity.RegisterWithOutcomeAsync(", adapter);
        Assert.Contains("identity.RequestPasswordRecoveryAsync(", adapter);
        Assert.Contains("profiles.EnsureLocalProfileAsync(session.AccessToken)", adapter);
    }

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!,
        "../../src/SentenceStudio.Native.iOS"));

    private static string Source(string name) =>
        File.ReadAllText(Path.Combine(HeadPath, name));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
