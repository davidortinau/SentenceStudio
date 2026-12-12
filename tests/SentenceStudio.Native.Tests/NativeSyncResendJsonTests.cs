using System.Net.Http.Json;
using System.Text.Json;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests;

public sealed class NativeSyncResendJsonTests
{
    [Fact]
    public void SourceGeneratedBody_MatchesTheReflectionWebContract()
    {
        var request = new SyncResendRequest(["StreamHistory", "NumberAttempt"]);

        var generated = JsonSerializer.Serialize(request, SyncResendJsonContext.Default.SyncResendRequest);

        Assert.Equal("""{"tables":["StreamHistory","NumberAttempt"]}""", generated);
        Assert.Equal(JsonSerializer.Serialize(request, JsonSerializerOptions.Web), generated);
    }

    [Fact]
    public async Task SourceGeneratedBody_IsReadByTheApiBinder()
    {
        using var content = JsonContent.Create(new SyncResendRequest(["ActivitySession"]),
            SyncResendJsonContext.Default.SyncResendRequest);

        var read = JsonSerializer.Deserialize<SyncResendRequest>(
            await content.ReadAsStringAsync(), JsonSerializerOptions.Web);

        Assert.Equal(["ActivitySession"], read!.Tables);
    }
}
