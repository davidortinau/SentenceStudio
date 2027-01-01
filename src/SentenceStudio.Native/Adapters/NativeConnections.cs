namespace SentenceStudio.Native.Adapters;

/// <summary>
/// The connections to the API that are kept for the next request. One from before the device changed its network leads
/// nowhere, and a request sent on it waits for its whole time-out. A head calls <see cref="Renew"/> when the network changed and
/// when the app comes back; the next request then opens its own.
/// </summary>
/// <remarks>A request under way is never cut off, however long it takes: its connection ends when it does.</remarks>
public sealed class NativeConnections
{
    private int _generation;

    public void Renew() => Interlocked.Increment(ref _generation);

    /// <summary>The primary handler of an API client.</summary>
    public HttpMessageHandler CreateHandler() => new Handler(this);

    private sealed class Handler(NativeConnections connections) : HttpMessageHandler
    {
        private readonly object _gate = new();
        private (int Generation, HttpMessageInvoker Invoker)? _current;

        private HttpMessageInvoker Current()
        {
            lock (_gate)
            {
                var generation = Volatile.Read(ref connections._generation);
                // The one before is not disposed, as an answer can still be read from it. What it kept closes by itself once idle.
                if (_current is not { } current || current.Generation != generation)
                    _current = current = (generation, new(new SocketsHttpHandler
                    {
                        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
                        ConnectTimeout = TimeSpan.FromSeconds(15),
                    }));
                return current.Invoker;
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Current().SendAsync(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                lock (_gate)
                    _current?.Invoker.Dispose();
            base.Dispose(disposing);
        }
    }
}
