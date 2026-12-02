using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Coach.Persistence.Cleanup;

namespace SentenceStudio.Api.Tests.Admin;

/// <summary>
/// The admin test host runs no Coach cleanup pass, however far a test moves its clock.
/// </summary>
/// <remarks>
/// The host is Development, so it has the cleanup scheduler, and its clock is a
/// <c>TestTimeProvider</c>, whose timers fire when a test advances it. With the scheduler on, a
/// test that moved the clock ran real passes against the host's Coach database, each deleting
/// whatever the virtual clock called expired (issue 406).
/// </remarks>
public sealed class AdminApiFactoryCleanupTests : IDisposable
{
    private readonly AdminApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Moving_the_clock_thirty_days_runs_no_cleanup_pass()
    {
        // A usage row already past its 90 day retention: the first pass that ran would delete it.
        var staleDay = DateOnly.FromDateTime(_factory.Time.GetUtcNow().UtcDateTime.AddDays(-100));
        await _factory.WithCoachDbAsync(async db =>
        {
            db.CoachUsages.Add(new CoachUsage
            {
                Id = Guid.NewGuid().ToString(),
                UserProfileId = Guid.NewGuid().ToString(),
                LocalDate = staleDay,
                WeekKey = CoachNormalizedJson.WeekKey(staleDay),
                RunCount = 1,
                InputTokens = 10,
                OutputTokens = 5,
                EstimatedCostUsd = 0.001m,
                CreatedAt = _factory.Time.GetUtcNow().UtcDateTime,
                UpdatedAt = _factory.Time.GetUtcNow().UtcDateTime
            });
            await db.SaveChangesAsync();
        });

        _factory.Time.Advance(TimeSpan.FromDays(30));

        // The scheduler, when it is in the host at all, has stopped: nothing is waiting on the
        // host's clock to run a pass. (A pass a timer started runs on another thread, so a loop
        // that is still alive is given the time to show what it deletes.)
        var schedulers = _factory.Services.GetServices<IHostedService>()
            .OfType<CoachCleanupBackgroundService>()
            .ToList();
        var stillWaiting = 0;
        foreach (var scheduler in schedulers)
        {
            var loop = scheduler.ExecuteTask;
            loop.Should().NotBeNull("the host has started its hosted services");
            if (await Task.WhenAny(loop!, Task.Delay(TimeSpan.FromSeconds(5))) != loop)
            {
                stillWaiting++;
            }
        }

        var staleRows = 0;
        await _factory.WithCoachDbAsync(async db =>
            staleRows = await db.CoachUsages.AsNoTracking().CountAsync(u => u.LocalDate == staleDay));

        using (new AssertionScope())
        {
            staleRows.Should().Be(
                1, "no cleanup pass may delete from the admin host's Coach database when a test moves its clock");
            stillWaiting.Should().Be(
                0, "the admin host must not keep a cleanup loop waiting on a clock that tests move");
        }
    }
}
