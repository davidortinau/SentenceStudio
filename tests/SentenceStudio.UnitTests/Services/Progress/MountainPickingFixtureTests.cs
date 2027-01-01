using System.Runtime.CompilerServices;
using System.Text.Json;
using FluentAssertions;
using SentenceStudio.Services.Progress;
using Xunit;

namespace SentenceStudio.UnitTests.Services.Progress;

/// <summary>
/// The web picks a word in the browser (wwwroot/js/mountain-picking.js), so a drag does not wait for the
/// connection. What the shared rule answers is written down here, and tests/js/mountain-picking.test.js asks the
/// browser's rule the same. After a change of the rule: MOUNTAIN_FIXTURE=write dotnet test, and then that test.
/// </summary>
public sealed class MountainPickingFixtureTests
{
    private sealed record Place(double X, double Y, int Nearest, int InLens);

    private sealed record Lens(int Picked, double X, double Y, int[] Words, double[] Points);

    private sealed record Case(int Words, double Width, double Height, double Spacing, float[] Points,
        IReadOnlyList<Lens> Lenses, IReadOnlyList<Place> Places, string Path);

    private sealed record Fixture(double Reach, double Radius, double DotRadius, IReadOnlyList<Case> Cases);

    [Fact]
    public void TheBrowsersRule_IsTestedWithWhatThisOneAnswers()
    {
        var fixture = new Fixture(MountainLens.Reach, MountainLens.Radius, MountainLens.DotRadius,
            [CaseOf(1, 360, 300), CaseOf(12, 360, 300), CaseOf(300, 360, 300), CaseOf(1284, 620, 500), CaseOf(700, 120, 90)]);
        var written = JsonSerializer.Serialize(fixture, new JsonSerializerOptions(JsonSerializerDefaults.Web)) + "\n";
        var file = Path.Combine(Path.GetDirectoryName(Here())!, "../../../fixtures/mountain/picking.json");
        if (Environment.GetEnvironmentVariable("MOUNTAIN_FIXTURE") == "write")
            File.WriteAllText(file, written);
        File.ReadAllText(file).Should().Be(written);
    }

    private static Case CaseOf(int words, double width, double height)
    {
        var layout = MountainLayout.For(words, width, height, 44);
        var (lenses, places) = (new List<Lens>(), new List<Place>());
        // Spread evenly over the room and a little beyond it, the same each time.
        for (var at = 1; at <= 60; at++)
        {
            var x = Math.Round(at * 0.7548776662 % 1 * (width + 60) - 30, 2);
            var y = Math.Round(at * 0.5698402909 % 1 * (height + 60) - 30, 2);
            var picked = at * 37 % words;
            var lens = MountainLens.For(layout, picked, width, height);
            if (at <= 8 && lens is not null)
                lenses.Add(new(picked, Short(lens.X), Short(lens.Y), [.. lens.Words], [.. lens.Points.SelectMany(point => new[] { Short(point.X), Short(point.Y) })]));
            // In the lens too: a place near its middle.
            if (lens is not null && at % 2 == 0)
                (x, y) = (Math.Round(lens.X + (x / width - 0.5) * 120, 2), Math.Round(lens.Y + (y / height - 0.5) * 120, 2));
            places.Add(new(x, y, MountainLens.Pick(layout, null, x, y), MountainLens.Pick(layout, lens, x, y)));
        }
        var layer = new MountainLayer(null, true, true, 1, 0,
            [.. layout.Points.Take(12).SelectMany(point => new[] { (float)point.X, (float)point.Y, (float)layout.Radius })]);
        return new(words, width, height, layout.Spacing, [.. layout.Points.SelectMany(point => new[] { (float)point.X, (float)point.Y })], lenses, places, layer.SvgPath());
    }

    private static double Short(double value) => Math.Round(value, 3);

    private static string Here([CallerFilePath] string path = "") => path;
}
