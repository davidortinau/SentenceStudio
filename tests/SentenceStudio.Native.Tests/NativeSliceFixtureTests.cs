using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;

namespace SentenceStudio.Native.Tests;

public sealed class NativeSliceFixtureTests
{
    /// <summary>A word's photo is read after its editor opens, so a test can end while that read is under way.</summary>
    [Fact]
    public async Task ARead_UnderWayWhenTheTestEnds_IsWaitedFor_AndDoesNotBringTheDatabaseBack()
    {
        var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        var folder = fixture.Root;
        var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var connection = db.Database.GetDbConnection();

        var ending = Task.Run(fixture.Dispose);
        Assert.NotSame(ending, await Task.WhenAny(ending, Task.Delay(200)));
        // Without the wait this makes the deleted database again, empty.
        await connection.OpenAsync();
        scope.Dispose();

        await ending;
        Assert.False(Directory.Exists(folder));
    }
}
