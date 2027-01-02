using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Auth;

namespace SentenceStudio.UI.Tests.Auth;

/// <summary>
/// The web's <see cref="ServerAuthService"/> deletes an account by asking the API
/// (<c>DELETE /api/auth/account</c>) for the signed-in account, once, as the apps do (issue 925).
/// The API erases what Sam and feedback keep before the profile; a local Identity delete did not.
/// Real Identity on scratch SQLite; the API is a recording handler.
/// </summary>
public sealed class ServerAuthAccountDeletionTests : IAsyncLifetime
{
    private const string Email = "account-deletion@test.local";
    private const string Password = "SquadTest!2026";

    private SqliteConnection _connection = null!;
    private ServiceProvider _provider = null!;
    private readonly RecordingApi _api = new();
    private readonly StubHttpContextAccessor _http = new();

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        await _connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(_connection));
        services.AddIdentityCore<ApplicationUser>(o => o.SignIn.RequireConfirmedAccount = false)
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();
        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddCookie(IdentityConstants.ApplicationScheme);
        services.AddSingleton<IHttpContextAccessor>(_http);
        services.AddSingleton<IWebHostEnvironment>(new StubWebHostEnvironment());
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            })
            .Build());
        services.AddSingleton<IHttpClientFactory>(_api);
        _provider = services.BuildServiceProvider();
        _http.HttpContext!.RequestServices = _provider;
        await using var scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Deleting_AsksTheApiOnce_ForTheSignedInAccount_AndLeavesTheLocalRowsToIt()
    {
        var auth = CreateService();
        await auth.RegisterAsync(Email, Password, "Learner");
        var userId = await SignInAsync();
        _api.Answer = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"message":"Account deleted."}""", Encoding.UTF8, "application/json"),
        };

        var outcome = await ((IAuthService)auth).DeleteAccountWithOutcomeAsync();

        outcome.Deleted.Should().BeTrue();
        var request = _api.Requests.Should().ContainSingle("one click is one request").Subject;
        request.Method.Should().Be(HttpMethod.Delete);
        request.Path.Should().Be("/api/auth/account");
        request.Bearer.Should().NotBeNullOrEmpty("the API acts on the account its token names");
        new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(request.Bearer)
            .Claims.Should().Contain(c => c.Type == ClaimTypes.NameIdentifier && c.Value == userId);
        await using var scope = _provider.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.CountAsync(u => u.Id == userId))
            .Should().Be(1, "the API deletes the login after it has erased the learner's data; the web does not");
    }

    [Theory]
    [InlineData(AccountDeletionProblem.PartlyRemoved)]
    [InlineData(AccountDeletionProblem.NothingRemoved)]
    public async Task ARefusal_IsPassedOn_WithTheApisDetail(string detail)
    {
        var auth = CreateService();
        await auth.RegisterAsync(Email, Password, "Learner");
        await SignInAsync();
        _api.Answer = () => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent($$"""{"status":500,"detail":"{{detail}}"}""", Encoding.UTF8, "application/problem+json"),
        };

        var outcome = await ((IAuthService)auth).DeleteAccountWithOutcomeAsync();

        outcome.Deleted.Should().BeFalse();
        outcome.Detail.Should().Be(detail);
        _api.Requests.Should().ContainSingle("a refusal is not retried");
    }

    [Fact]
    public async Task ASecondTry_ThatFindsNoAccount_IsADeletion()
    {
        var auth = CreateService();
        await auth.RegisterAsync(Email, Password, "Learner");
        await SignInAsync();
        _api.Answer = () => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("""{"error":"Account not found."}""", Encoding.UTF8, "application/json"),
        };

        (await ((IAuthService)auth).DeleteAccountWithOutcomeAsync()).Deleted.Should().BeTrue();
    }

    [Fact]
    public async Task Nobody_SignedIn_SendsNothing_AndDeletesNothing()
    {
        var auth = CreateService();
        await auth.RegisterAsync(Email, Password, "Learner");

        (await ((IAuthService)auth).DeleteAccountWithOutcomeAsync()).Deleted.Should().BeFalse();

        _api.Requests.Should().BeEmpty();
        await using var scope = _provider.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.CountAsync()).Should().Be(1);
    }

    // The web app's HttpClient stack (a named client without a resilience pipeline) re-sends a request whose connection the server closed without
    // an answer (SocketsHttpHandler does, even on a new connection), so a lost reply can turn into
    // a second DELETE before ServerAuthService sees anything fail. It finds no account, which is a
    // deletion: the learner ends signed out, as the browser run for issue 927 showed.
    [Fact]
    public async Task ALostReply_ThatTheTransportResends_EndsAsADeletion()
    {
        await using var api = new LostReplyApi(lostReplies: 1);
        _api.Real = api;
        var auth = CreateService();
        await auth.RegisterAsync(Email, Password, "Learner");
        await SignInAsync();

        var outcome = await ((IAuthService)auth).DeleteAccountWithOutcomeAsync();

        outcome.Deleted.Should().BeTrue("the re-sent request found no account");
        api.Requests.Should().BeGreaterThan(1, "the first request reached the API and its answer was lost");
    }

    [Fact]
    public async Task WhenNoAnswerEverArrives_TheOutcomeIsUnconfirmed_AndASecondPressFindingNoAccountIsADeletion()
    {
        await using var api = new LostReplyApi(lostReplies: int.MaxValue);
        _api.Real = api;
        var auth = CreateService();
        await auth.RegisterAsync(Email, Password, "Learner");
        await SignInAsync();

        var first = await ((IAuthService)auth).DeleteAccountWithOutcomeAsync();

        first.Deleted.Should().BeFalse();
        first.Unconfirmed.Should().BeTrue("the page then says the deletion could not be confirmed");

        api.StopLosingReplies();
        var second = await ((IAuthService)auth).DeleteAccountWithOutcomeAsync();

        second.Deleted.Should().BeTrue("the account is gone, so the second press goes through sign-out");
    }

    private ServerAuthService CreateService() => new(
        _provider.GetRequiredService<IServiceScopeFactory>(),
        _http,
        new SentenceStudio.WebApp.Platform.CircuitUserStateAccessor(),
        _provider.GetRequiredService<IConfiguration>(),
        _provider.GetRequiredService<ILogger<ServerAuthService>>());

    private async Task<string> SignInAsync()
    {
        await using var scope = _provider.CreateAsyncScope();
        var userId = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users
            .Where(u => u.UserName == Email).Select(u => u.Id).SingleAsync();
        _http.HttpContext!.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId), new Claim(ClaimTypes.Name, Email)], "TestAuth"));
        return userId;
    }

    private sealed record SentRequest(HttpMethod Method, string Path, string? Bearer);

    private sealed class RecordingApi : HttpMessageHandler, IHttpClientFactory
    {
        public List<SentRequest> Requests { get; } = new();
        public Func<HttpResponseMessage> Answer { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK);

        // A real socket server instead of the recording handler, for the cases where the
        // transport's own behaviour matters.
        public LostReplyApi? Real { get; set; }

        public HttpClient CreateClient(string name) => Real is { } real
            ? RegisteredClient(name, real.Address)
            : new(this, disposeHandler: false) { BaseAddress = new Uri("https://api.test") };

        // The named client with no resilience pipeline, as Program.cs registers it; the host's
        // other defaults (service discovery, the 60 s timeout) are left out, as neither re-sends.
        private static HttpClient RegisteredClient(string name, Uri address)
        {
            var services = new ServiceCollection();
#pragma warning disable EXTEXP0001
            services.AddHttpClient(name, client => client.BaseAddress = address).RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
            // The provider lives as long as the client; the test process ends it.
            return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient(name);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new(request.Method, request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Parameter));
            return Task.FromResult(Answer());
        }
    }


    /// <summary>
    /// An API on a real socket whose first <c>lostReplies</c> requests reach it and get no answer:
    /// the connection is closed after the request was read. Every later request is answered
    /// <c>404</c> "Account not found.", which is what the API says once the account is gone.
    /// </summary>
    private sealed class LostReplyApi : IAsyncDisposable
    {
        private readonly System.Net.Sockets.TcpListener _listener = new(IPAddress.Loopback, 0);
        private int _lostReplies;
        private int _requests;

        public LostReplyApi(int lostReplies)
        {
            _lostReplies = lostReplies;
            _listener.Start();
            _ = Task.Run(AcceptAsync);
        }

        public Uri Address => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");
        public int Requests => Volatile.Read(ref _requests);
        public void StopLosingReplies() => Volatile.Write(ref _lostReplies, 0);

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => ServeAsync(client));
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or System.Net.Sockets.SocketException or InvalidOperationException)
            {
                // The listener was stopped by DisposeAsync.
            }
        }

        private async Task ServeAsync(System.Net.Sockets.TcpClient client)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var buffer = new byte[1024];
                    while (!head.ToString().Contains("\r\n\r\n"))
                    {
                        var read = await stream.ReadAsync(buffer);
                        if (read == 0)
                            return;
                        head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }
                    var number = Interlocked.Increment(ref _requests);
                    if (number <= Volatile.Read(ref _lostReplies))
                        return;
                    var body = """{"error":"Account not found."}""";
                    var answer = $"HTTP/1.1 404 Not Found\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    // The client went away first.
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext();
    }

    private sealed class StubWebHostEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ApplicationName { get; set; } = "SentenceStudio.UI.Tests";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Production";
    }
}
