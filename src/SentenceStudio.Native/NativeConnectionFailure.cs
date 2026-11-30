using System.Net.Http;
using System.Net.Sockets;

namespace SentenceStudio.Native;

/// <summary>
/// Tells a request that was cut off from any other failure (Captain, 2026-11-30: Study showed
/// "Unable to load plan: An unexpected error occurred" after the phone suspended the app
/// mid-request and iOS tore the connection down). A dropped connection does not always arrive
/// as <see cref="HttpRequestException"/>: reading a response that dies under it raises an
/// <see cref="IOException"/>, a session task the system cancels raises a cancellation nobody
/// asked for, and the platform's own error can be wrapped inside any of them.
/// </summary>
public static class NativeConnectionFailure
{
    /// <summary>
    /// True when <paramref name="exception"/>, or anything it wraps, is the connection failing
    /// or being interrupted. A cancellation counts only when <paramref name="cancellationToken"/>
    /// did not ask for it: the caller's own cancel is not a failure.
    /// </summary>
    public static bool Is(Exception? exception, CancellationToken cancellationToken)
    {
        for (var depth = 0; exception is not null && depth < 8; depth++)
        {
            switch (exception)
            {
                case AggregateException aggregate:
                    return aggregate.InnerExceptions.Any(inner => Is(inner, cancellationToken));
                case OperationCanceledException:
                    return !cancellationToken.IsCancellationRequested;
                case HttpRequestException or IOException or SocketException or TimeoutException:
                    return true;
            }
            // The platform's URL-loading error (iOS NSErrorException, NSURLErrorDomain) has no
            // type this library can name.
            if (exception.GetType().Name == "NSErrorException"
                && exception.Message.Contains("NSURLErrorDomain", StringComparison.Ordinal))
                return true;
            exception = exception.InnerException;
        }
        return false;
    }
}
