using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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
        var repository = new UserProfileRepository(provider, NullLogger<UserProfileRepository>.Instance);

        var backfill = repository.EnsureMultiUserBackfillAsync();

        await backfill; // throws if it tried the database
        Assert.True(backfill.IsCompletedSuccessfully);
    }
}
