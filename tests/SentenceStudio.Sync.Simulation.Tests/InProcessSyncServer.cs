using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The API's two sync endpoints, called in process over a device's <see cref="HttpClient"/>: the
/// request and answer go through JSON as on the wire, and the server code is the API's own
/// (<see cref="DeviceSyncEndpoints"/>) on the scratch database. The bearer token is the learner's
/// profile ID, which is what the API's sign-in gives the endpoints. One per device, so a lost
/// answer is that device's alone.
/// </summary>
internal sealed class InProcessSyncServer(ApplicationOperationPostgresHarness harness, IServiceProvider app)
    : HttpMessageHandler
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The next push is applied on the server but its answer never reaches the device.</summary>
    public bool LoseNextPushAnswer { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var owner = request.Headers.Authorization is AuthenticationHeaderValue { Scheme: "Bearer" } bearer
            ? bearer.Parameter
            : null;
        if (string.IsNullOrWhiteSpace(owner))
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        await using var db = harness.NewContext();
        string json;
        if (request.RequestUri!.AbsolutePath.EndsWith("/pull", StringComparison.Ordinal))
        {
            var pull = JsonSerializer.Deserialize<SyncPullRequest>(body, Web)!;
            json = JsonSerializer.Serialize(
                await DeviceSyncEndpoints.PullAsync(db, owner, pull, cancellationToken), Web);
        }
        else
        {
            var push = JsonSerializer.Deserialize<SyncPushRequest>(body, Web)!;
            var answer = await DeviceSyncEndpoints.PushAsync(db, owner, push, NullLogger.Instance, cancellationToken,
                app.GetRequiredService<LearningResourceRepository>(), app.GetRequiredService<DeviceSyncRepairs>());
            if (LoseNextPushAnswer)
            {
                LoseNextPushAnswer = false;
                throw new HttpRequestException("The push's answer was lost on the way back (simulated).");
            }
            json = JsonSerializer.Serialize(answer, Web);
        }
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }
}
