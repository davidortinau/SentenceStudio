using Foundation;

namespace SentenceStudio.MacCatalyst;

/// <summary>
/// Adopts the UIScene lifecycle, as the iOS head does. The .NET 11 SDK refuses to build a Mac
/// Catalyst app without one (MT7199). Named in Info.plist (UIApplicationSceneManifest).
/// </summary>
[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
}
