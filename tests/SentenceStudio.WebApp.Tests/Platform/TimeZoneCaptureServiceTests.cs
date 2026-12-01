using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Platform;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// <see cref="TimeZoneCaptureService.CaptureAsync"/> on an isolated SQLite database. These call
/// the service: the theory they replace (in SentenceStudio.UnitTests, which cannot reference the
/// web app) only read the service's source as text and never used its cases (issue 403).
/// </summary>
public sealed class TimeZoneCaptureServiceTests
{
    private const string OwnerId = "tz-capture-owner";
    private const string OtherId = "tz-capture-other";
    private const string StoredZone = "America/Chicago";
    private const string BrowserZone = "Asia/Seoul";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CaptureAsync_AbsentOwner_IsRefusedBeforeAnyQuery_AndNoRowChanges(string? absentOwner)
    {
        // One real profile with a time zone, and, where the store can hold it, a row whose id is
        // the absent owner itself: the row a lookup by that value would find and write to.
        var seeded = new List<string> { OwnerId };
        if (absentOwner is not null)
            seeded.Add(absentOwner);

        await using var database = await CaptureDatabase.CreateAsync(seeded);
        var commandsBefore = database.Commands.Count;

        var written = await database.Service.CaptureAsync(absentOwner, BrowserZone);

        written.Should().BeFalse("an absent owner means no write");
        (database.Commands.Count - commandsBefore).Should().Be(0,
            "an absent owner is refused before the database is asked anything");
        database.Log.Should().Contain(entry => entry.Level == LogLevel.Warning,
            "the refusal is logged");
        (await database.ReadZonesAsync()).Should().OnlyContain(row => row.Value == StoredZone,
            "no profile's time zone changes for an absent owner");
    }

    [Fact]
    public async Task CaptureAsync_RealOwner_WritesThatOwnersRow_AndNoOther()
    {
        await using var database = await CaptureDatabase.CreateAsync(new[] { OwnerId, OtherId });

        var written = await database.Service.CaptureAsync(OwnerId, BrowserZone);

        written.Should().BeTrue("a real owner's new time zone is stored");
        var zones = await database.ReadZonesAsync();
        zones[OwnerId].Should().Be(BrowserZone);
        zones[OtherId].Should().Be(StoredZone, "another learner's profile is not touched");

        var again = await database.Service.CaptureAsync(OwnerId, BrowserZone);

        again.Should().BeFalse("the same time zone a second time is not a write");
    }

    /// <summary>
    /// The service over an in-memory SQLite database of its own, with every command the database
    /// is sent and every log entry the service writes kept for the test to read.
    /// </summary>
    private sealed class CaptureDatabase : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly ServiceProvider _provider;

        private CaptureDatabase(SqliteConnection connection, ServiceProvider provider,
            CommandCounter commands, ListLogger log)
        {
            _connection = connection;
            _provider = provider;
            Commands = commands;
            Log = log.Entries;
            Service = new TimeZoneCaptureService(provider, log);
        }

        public TimeZoneCaptureService Service { get; }
        public CommandCounter Commands { get; }
        public IReadOnlyList<(LogLevel Level, string Message)> Log { get; }

        public static async Task<CaptureDatabase> CreateAsync(IEnumerable<string> profileIds)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            var commands = new CommandCounter();
            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlite(connection).AddInterceptors(commands));
            var provider = services.BuildServiceProvider();

            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.EnsureCreatedAsync();
                foreach (var id in profileIds)
                {
                    db.UserProfiles.Add(new UserProfile
                    {
                        Id = id,
                        Name = "Time zone capture test",
                        IanaTimeZoneId = StoredZone,
                        CreatedAt = DateTime.UtcNow,
                    });
                }

                await db.SaveChangesAsync();
            }

            return new CaptureDatabase(connection, provider, commands, new ListLogger());
        }

        /// <summary>Each profile's stored time zone, read through a context of its own.</summary>
        public async Task<Dictionary<string, string?>> ReadZonesAsync()
        {
            using var scope = _provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.UserProfiles.AsNoTracking()
                .ToDictionaryAsync(profile => profile.Id, profile => profile.IanaTimeZoneId);
        }

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public override DbCommand CommandCreated(CommandEndEventData eventData, DbCommand result)
        {
            Interlocked.Increment(ref _count);
            return result;
        }
    }

    private sealed class ListLogger : ILogger<TimeZoneCaptureService>
    {
        private readonly List<(LogLevel Level, string Message)> _entries = new();

        public IReadOnlyList<(LogLevel Level, string Message)> Entries => _entries;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => _entries.Add((logLevel, formatter(state, exception)));
    }
}
