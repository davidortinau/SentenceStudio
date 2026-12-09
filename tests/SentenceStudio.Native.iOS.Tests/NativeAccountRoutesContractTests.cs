using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Source LoginPage/RegisterPage/ForgotPasswordPage and the MainLayout sync
/// overlay (AF-N01, AF-N03, AF-N05) rendered as C# SwiftUI declarations.
/// </summary>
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

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void RestoreSessionRetry_IsTranslated(string resourceFile)
    {
        var path = Path.GetFullPath(Path.Combine(HeadPath,
            "../SentenceStudio.Shared/Resources/Strings", resourceFile));
        Assert.Contains(XDocument.Load(path).Descendants("data"), data =>
            data.Attribute("name")?.Value == "NativeAuth_RestoreSessionRetry"
            && !string.IsNullOrWhiteSpace(data.Element("value")?.Value));
    }

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!,
        "../../src/SentenceStudio.Native.iOS"));

    private static string Source(string name) =>
        File.ReadAllText(Path.Combine(HeadPath, name));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
