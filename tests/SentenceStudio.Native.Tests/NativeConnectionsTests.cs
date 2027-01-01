using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native.Adapters;

namespace SentenceStudio.Native.Tests;

/// <summary>A server that keeps its connections open, and can go silent on those it has.</summary>
public sealed class NativeConnectionsTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly TaskCompletionSource _slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile int _accepted;
    private volatile int _silentUpTo;

    public NativeConnectionsTests()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public void Dispose() => _listener.Dispose();

    private string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    private async Task AcceptAsync()
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or SocketException)
            {
                return;
            }
            _ = AnswerAsync(client, Interlocked.Increment(ref _accepted));
        }
    }

    private async Task AnswerAsync(TcpClient client, int number)
    {
        using var _ = client;
        using var reader = new StreamReader(client.GetStream());
        await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\r\n" };
        while (await reader.ReadLineAsync() is { } first)
        {
            while (await reader.ReadLineAsync() is { Length: > 0 })
            {
            }
            if (number <= _silentUpTo)
                continue;
            if (first.Contains("/slow", StringComparison.Ordinal))
            {
                // The answer has begun, and its end comes later.
                await writer.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\no");
                await _slow.Task;
                await writer.WriteAsync("k");
            }
            else
                await writer.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok");
        }
    }

    [Fact]
    public async Task AfterAChangeOfNetwork_ARequestDoesNotWaitOnAConnectionFromBefore()
    {
        var connections = new NativeConnections();
        using var client = new HttpClient(connections.CreateHandler()) { Timeout = TimeSpan.FromSeconds(2) };
        Assert.Equal("ok", await client.GetStringAsync(Url));
        Assert.Equal("ok", await client.GetStringAsync(Url));
        Assert.Equal(1, _accepted);

        // The connection is still there on this side, and nobody is at its other end.
        _silentUpTo = 1;
        await Assert.ThrowsAsync<TaskCanceledException>(() => client.GetStringAsync(Url));
        _silentUpTo = 0;
        Assert.Equal("ok", await client.GetStringAsync(Url));
        _silentUpTo = _accepted;
        connections.Renew();
        Assert.Equal("ok", await client.GetStringAsync(Url));
    }

    [Fact]
    public async Task AnAnswerUnderWay_IsReadToItsEnd()
    {
        var connections = new NativeConnections();
        using var client = new HttpClient(connections.CreateHandler()) { Timeout = TimeSpan.FromSeconds(30) };
        using var response = await client.GetAsync(Url + "/slow", HttpCompletionOption.ResponseHeadersRead);
        var content = response.Content.ReadAsStringAsync();
        connections.Renew();
        Assert.Equal("ok", await client.GetStringAsync(Url));
        Assert.False(content.IsCompleted);
        _slow.SetResult();
        Assert.Equal("ok", await content);
    }

    [Theory]
    [InlineData("AuthClient")]
    [InlineData(SentenceStudio.Native.Device.Sync.DeviceSyncService.HttpClientName)]
    public async Task SignInAndSync_UseIt(string name)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpClient("AuthClient", client => client.BaseAddress = new Uri(Url));
        SentenceStudio.Native.Device.DeviceSyncRegistration.AddDeviceSync(services, Path.GetTempPath(), new Uri(Url));
        await using var provider = services.BuildServiceProvider();
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(name);
        client.Timeout = TimeSpan.FromSeconds(5);
        Assert.Equal("ok", await client.GetStringAsync("/"));
        _silentUpTo = _accepted;
        provider.GetRequiredService<NativeConnections>().Renew();
        Assert.Equal("ok", await client.GetStringAsync("/"));
    }
}
