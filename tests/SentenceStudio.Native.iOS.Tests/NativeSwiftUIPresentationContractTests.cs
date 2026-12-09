using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeSwiftUIPresentationContractTests
{
    [Fact]
    public void NormalEntry_UsesManagedServicesInsideSwiftUIOwnedAppAndWindowGroup()
    {
        var program = Source("Program.cs");
        var scene = Source("Next/NextAppComponent.cs");
        var controller = Source("Next/NextApplicationController.cs");
        var manifest = Source("Info.plist");

        Assert.Contains("NextApplication.Run(root, controller.OnScenePhaseChanged)", program);
        Assert.Contains("DispatchQueue.MainQueue.DispatchAsync(controller.Start)", program);
        Assert.Contains("new NextAppComponent(controller)", program);
        Assert.Contains("Style.Root(Content(), _controller.ChangeViewportWidth)", scene);
        Assert.Contains("VStack Content() => new(\"native.app.root\")", scene);
        Assert.Contains("NativeServices.Create()", controller);
        Assert.Contains("await _auth.RestoreAsync(_lifetime.Token)", controller);
        Assert.DoesNotContain("UIApplication.Main(", program);
        Assert.DoesNotContain("UIApplicationSceneManifest", manifest);
        Assert.DoesNotContain("Platform.Init(", program);
        Assert.DoesNotContain("SwiftUIHost.CreateController", scene);
    }

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
