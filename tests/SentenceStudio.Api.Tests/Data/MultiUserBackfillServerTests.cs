using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Tests.Data;

/// <summary>
/// The legacy multi-user backfill guesses owners (the first profile, or one with the same
/// language). On the server every learner shares the database, and /auth, which runs it, is open
/// to anyone, so it must never run there (AGENTS.md, Data, owners and migrations).
/// </summary>
public sealed class MultiUserBackfillServerTests
{
    [Fact]
    public async Task On_PostgreSQL_the_backfill_touches_no_row()
    {
        var services = new ServiceCollection();
        // Nothing listens on port 1: any statement would fail to connect.
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseNpgsql("Host=127.0.0.1;Port=1;Database=unused;Timeout=1;Command Timeout=1"));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // The backfill itself, not EnsureMultiUserBackfillAsync: that one runs once per process
        // (a static flag other tests set), so it would pass here without running anything.
        var method = typeof(UserProfileRepository).GetMethod(
            "BackfillUserProfileIdsAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        var backfill = (Task)method.Invoke(null, [db])!;

        await backfill; // throws if it tried the database
        Assert.True(backfill.IsCompletedSuccessfully);
    }
}
