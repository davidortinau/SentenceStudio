using System.Collections.Immutable;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>The rules of the page that brings in what an activity needs (<see cref="Services.MaterialAdding"/>), apart from Compose.</summary>
internal static class AndroidMaterialRules
{
    /// <summary>The launch again, with what was made. A plan step keeps its own resource, which its row is checked against.</summary>
    internal static NativeActivityLaunch Again(NativeActivityLaunch launch, ImmutableArray<string> made) => launch.IsPlanItem ? launch : launch with
    {
        ResourceIds = NativeActivityCatalog.TakesResourceList(launch.Route) ? made : [made[0]], TimerResourceId = made[0],
    };

    /// <summary>The lines of a field: fewer where the keyboard, or a phone on its side, leaves no room for them and the button under it.</summary>
    /// <param name="room">The height there is, in dp.</param>
    internal static int Lines(int wanted, double room, double textScale) =>
        Math.Clamp((int)((room - RoomBesideTheLines * Math.Max(1, textScale)) / (LineHeight * Math.Max(1, textScale))), 1, wanted);

    /// <summary>Where the page has to stand so that the field in use and its button are both in view; null when they are.</summary>
    internal static double? ScrollTo(double top, double height, double scrolled, double room)
    {
        if (top + height > scrolled + room)
            return Math.Min(top, top + height - room);
        return top < scrolled ? top : null;
    }

    private const double LineHeight = 24, RoomBesideTheLines = 150;
}
