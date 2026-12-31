namespace SentenceStudio.Native.iOS.Platform;

/// <summary>Whether the learner asked the system for less motion.</summary>
internal static class NativeMotion
{
#if MACOS
    internal static bool IsReduced => AppKit.NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion;
#else
    internal static bool IsReduced => UIKit.UIAccessibility.IsReduceMotionEnabled;
#endif
}
