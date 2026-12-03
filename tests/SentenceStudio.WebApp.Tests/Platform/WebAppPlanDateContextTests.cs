using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Platform;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// <see cref="WebAppPlanDateContext"/> on an isolated SQLite database, with every command the
/// database is sent counted: which time zone each owner gets, and that an absent owner (none,
/// empty or only white space) gets UTC without the database being asked anything (issue 557).
/// The owner is given both ways the context takes it: the circuit state and the request's claim.
/// </summary>
public sealed class WebAppPlanDateContextTests
{
    private const string OwnerId = "plan-date-owner";
    private const string OtherId = "plan-date-other";
    private const string OwnerZone = "America/Chicago";
    private const string OtherZone = "Asia/Seoul";

    /// <summary>Where the context reads the owner from.</summary>
    public enum OwnerSource
    {
        Circuit,
        Claim,
    }

    [Theory]
    [InlineData(OwnerSource.Circuit)]
    [InlineData(OwnerSource.Claim)]
    public void OwnerWithATimeZone_GetsThatZone(OwnerSource source)
    {
        using var database = PlanDateDatabase.Create(
            (OwnerId, OwnerZone),
            (OtherId, OtherZone));

        var context = database.Resolve(source, OwnerId);

        context.TimeZone.Id.Should().Be(OwnerZone, "the owner's stored time zone is the plan's");
        database.Commands.Count.Should().Be(1, "one lookup of the owner's row and nothing else");
    }

    [Theory]
    [InlineData(OwnerSource.Circuit)]
    [InlineData(OwnerSource.Claim)]
    public void OwnerWithNoTimeZone_GetsUtc(OwnerSource source)
    {
        using var database = PlanDateDatabase.Create(
            (OwnerId, null),
            (OtherId, OtherZone));

        var context = database.Resolve(source, OwnerId);

        context.TimeZone.Should().Be(TimeZoneInfo.Utc,
            "an owner who has not captured a time zone gets UTC, never another learner's zone");
    }

    [Fact]
    public void NoUser_GetsUtc_AndTheDatabaseIsNotAsked()
    {
        using var database = PlanDateDatabase.Create((OwnerId, OwnerZone));

        var context = database.Resolve(source: null, owner: null);

        context.TimeZone.Should().Be(TimeZoneInfo.Utc);
        database.Commands.Count.Should().Be(0, "with no owner there is nothing to look up");
        database.LoggedProfileResolved.Should().Equal(new[] { false },
            "the absent owner is logged, as not resolved");
    }

    [Theory]
    [InlineData(OwnerSource.Circuit, "")]
    [InlineData(OwnerSource.Circuit, "   ")]
    [InlineData(OwnerSource.Claim, "")]
    [InlineData(OwnerSource.Claim, "   ")]
    public void BlankOwner_GetsUtc_AndTheDatabaseIsNotAsked(OwnerSource source, string blankOwner)
    {
        // A row whose id is the blank owner itself, with a zone that is not UTC: the row a
        // lookup by that value would find, so that a lookup shows in the zone as well as in
        // the count of commands.
        using var database = PlanDateDatabase.Create(
            (OwnerId, OwnerZone),
            (blankOwner, OtherZone));

        var context = database.Resolve(source, blankOwner);

        database.Commands.Count.Should().Be(0,
            "a blank owner is absent: the database is not asked for a profile with that id");
        context.TimeZone.Should().Be(TimeZoneInfo.Utc, "an absent owner means no data");
        database.LoggedProfileResolved.Should().Equal(new[] { false },
            "the absent owner is logged, as not resolved");
    }

    [Fact]
    public void BlankCircuitOwner_FallsBackToTheRequestsClaim()
    {
        // An empty circuit id has always fallen back to the claim; one of spaces now does too,
        // and is never looked up itself.
        using var database = PlanDateDatabase.Create(
            (OwnerId, OwnerZone),
            ("   ", OtherZone));

        var context = database.Resolve(circuitOwner: "   ", claimOwner: OwnerId);

        context.TimeZone.Id.Should().Be(OwnerZone);
        database.Commands.Count.Should().Be(1, "only the claim's owner is looked up");
    }

    /// <summary>
    /// A service provider over an in-memory SQLite database of its own, as the context is given
    /// in the web app: the database context, the circuit state accessor and the HTTP context
    /// accessor. Commands are counted from after the seeding.
    /// </summary>
    private sealed class PlanDateDatabase : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly ServiceProvider _provider;
        private readonly HttpContextAccessor _http;
        private readonly ListLogger _log = new();

        private PlanDateDatabase(SqliteConnection connection, ServiceProvider provider,
            HttpContextAccessor http, CommandCounter commands)
        {
            _connection = connection;
            _provider = provider;
            _http = http;
            Commands = commands;
        }

        public CommandCounter Commands { get; }

        /// <summary>The value of ProfileResolved in each line the context logged.</summary>
        public IReadOnlyList<bool> LoggedProfileResolved => _log.ProfileResolved;

        public static PlanDateDatabase Create(params (string Id, string? Zone)[] profiles)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();

            var commands = new CommandCounter();
            var http = new HttpContextAccessor();
            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlite(connection).AddInterceptors(commands));
            services.AddSingleton<CircuitUserStateAccessor>();
            services.AddSingleton<IHttpContextAccessor>(http);
            var provider = services.BuildServiceProvider();

            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Database.EnsureCreated();
                foreach (var (id, zone) in profiles)
                {
                    db.UserProfiles.Add(new UserProfile
                    {
                        Id = id,
                        Name = "Plan date test",
                        IanaTimeZoneId = zone,
                        CreatedAt = DateTime.UtcNow,
                    });
                }

                db.SaveChanges();
            }

            commands.Reset();
            return new PlanDateDatabase(connection, provider, http, commands);
        }

        /// <summary>Builds the context with the owner in one source; a null source is no user.</summary>
        public WebAppPlanDateContext Resolve(OwnerSource? source, string? owner)
            => source switch
            {
                OwnerSource.Circuit => Resolve(circuitOwner: owner, claimOwner: null, hasCircuit: true),
                OwnerSource.Claim => Resolve(circuitOwner: null, claimOwner: owner, hasCircuit: false),
                _ => Resolve(circuitOwner: null, claimOwner: null, hasCircuit: false),
            };

        public WebAppPlanDateContext Resolve(string? circuitOwner, string? claimOwner, bool hasCircuit = true)
        {
            var accessor = _provider.GetRequiredService<CircuitUserStateAccessor>();
            accessor.Current = hasCircuit ? new CircuitUserState(null, circuitOwner) : null;

            // The request's user: signed in with the profile claim, or anonymous when there is
            // no owner to carry.
            var identity = claimOwner is null
                ? new ClaimsIdentity()
                : new ClaimsIdentity(
                    new[] { new Claim(AuthClaimTypes.UserProfileId, claimOwner) },
                    authenticationType: "Test");
            _http.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };

            try
            {
                return new WebAppPlanDateContext(_provider, _log);
            }
            finally
            {
                accessor.Current = null;
                _http.HttpContext = null;
            }
        }

        public void Dispose()
        {
            _provider.Dispose();
            _connection.Dispose();
        }
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Reset() => Volatile.Write(ref _count, 0);

        public override DbCommand CommandCreated(CommandEndEventData eventData, DbCommand result)
        {
            Interlocked.Increment(ref _count);
            return result;
        }
    }

    private sealed class ListLogger : ILogger<WebAppPlanDateContext>
    {
        private readonly List<bool> _profileResolved = new();

        public IReadOnlyList<bool> ProfileResolved => _profileResolved;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                foreach (var value in values)
                {
                    if (value.Key == "ProfileResolved" && value.Value is bool resolved)
                        _profileResolved.Add(resolved);
                }
            }
        }
    }
}
