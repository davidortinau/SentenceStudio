using CoreFoundation;
using Microsoft.SwiftUI;
using SentenceStudio.Native.iOS.Platform;

namespace SentenceStudio.Native.iOS;

public static class Program
{
    public static void Main(string[] args)
    {
#if DEBUG
        if (MountainProof.Asked(out var proof))
        {
#if AILOHA_DEBUG
            AilohaDebug.Start();
#endif
            SwiftUIApplication.Run(proof);
            return;
        }
#endif
        StartupClock.Begin();
        using var controller = new AppController();
        using var scene = new AppRootComponent(controller);
#if AILOHA_DEBUG
        AilohaDebug.Start();
#endif
        try
        {
            var root = scene.Root;
            DispatchQueue.MainQueue.DispatchAsync(controller.Start);
            SwiftUIApplication.Run(root, controller.OnScenePhaseChanged);
        }
        finally
        {
#if AILOHA_DEBUG
            AilohaDebug.Stop();
#endif
        }
    }
}
