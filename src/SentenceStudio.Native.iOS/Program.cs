using CoreFoundation;
using Microsoft.SwiftUI.Next;
using SentenceStudio.Native.iOS.Next;
using SentenceStudio.Native.iOS.Platform;

namespace SentenceStudio.Native.iOS;

public static class Program
{
    public static void Main(string[] args)
    {
        using var controller = new NextApplicationController();
        using var scene = new NextAppComponent(controller);
#if AILOHA_DEBUG
        AilohaDebug.Start();
#endif
        try
        {
            var root = scene.Root;
            DispatchQueue.MainQueue.DispatchAsync(controller.Start);
            // Scene-phase recovery waits for the runtime's scene contract.
            NextApplication.Run(root);
        }
        finally
        {
#if AILOHA_DEBUG
            AilohaDebug.Stop();
#endif
        }
    }
}
