namespace SentenceStudio.Native.iOS.Next;

/// <summary>The reason a Next <c>Sheet</c> or <c>Cover</c> gives to <c>Dismissed</c>.</summary>
/// <remarks>
/// From <c>0.2.0-next.20261204.12</c>, <c>Dismissed</c> also comes after C# clears the
/// destination ("programmatic"), once the presentation has gone. The C# state is closed already,
/// so a handler that closes state acts only for a user or system dismiss ("dismissed").
/// </remarks>
internal static class NextPresentation
{
    internal const string Programmatic = "programmatic";

    internal static bool ByApp(string reason) =>
        string.Equals(reason, Programmatic, StringComparison.Ordinal);
}
