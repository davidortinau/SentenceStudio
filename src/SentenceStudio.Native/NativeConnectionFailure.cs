using System.Net.Http;
using System.Net.Sockets;

namespace SentenceStudio.Native;

/// <summary>
/// Tells a request that was cut off from any other failure (Captain, 2026-11-30: Study showed
/// "Unable to load plan: An unexpected error occurred" after the phone suspended the app
/// mid-request and iOS tore the connection down). A dropped connection does not always arrive
/// as <see cref="HttpRequestException"/>: reading a response that dies under it raises an
/// <see cref="IOException"/> around the socket's error, a request that times out raises a
/// cancellation around the timeout, and the platform's own error can be wrapped inside any of
/// them.
/// </summary>
/// <remarks>
/// Narrow on purpose: a server that answered with a status, an <see cref="IOException"/> with
/// no socket error behind it (a missing or locked file, a full disk), a cancellation nobody can
/// explain and a bare timeout are not called a connection problem. They are told as
/// unexpected, and their types are kept, so they are not hidden behind "the connection".
/// </remarks>
public static class NativeConnectionFailure
{
    /// <summary>
    /// True when <paramref name="exception"/>, or anything it wraps, is the connection failing
    /// or being interrupted. Nothing counts once <paramref name="cancellationToken"/> has been
    /// cancelled by the caller, except a failure that is one on its own (a socket error).
    /// </summary>
    public static bool Is(Exception? exception, CancellationToken cancellationToken) =>
        Is(exception, cancellationToken, 0);

    private static bool Is(Exception? exception, CancellationToken cancellationToken, int depth)
    {
        for (; exception is not null && depth < 8; depth++)
        {
            switch (exception)
            {
                case AggregateException aggregate:
                    var next = depth + 1;
                    return aggregate.InnerExceptions.Any(inner => Is(inner, cancellationToken, next));
                // The server answered: whatever is wrong, the connection worked.
                case HttpRequestException { StatusCode: not null }:
                    return false;
                case HttpRequestException or SocketException:
                    return true;
                // An IOException says nothing by itself (a file, a disk, a stream): only the
                // socket error or request failure inside it, looked at next, makes it one.
                // A cancellation says nothing by itself: the caller's own cancel is no failure,
                // and an unexplained one is not called a connection problem. What it wraps
                // decides (a request's timeout arrives as a cancellation around the timeout).
                case OperationCanceledException when cancellationToken.IsCancellationRequested:
                    return false;
                case TimeoutException when depth > 0:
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

    /// <summary>
    /// The failure's types from the outside in ("InvalidOperationException > IOException"), for
    /// a kept notice or a line that says what was shown. Never a message: a message can carry
    /// request details, and a notice is shown to the learner. (The exception itself, message
    /// and stack, goes to the app's log through the logger's exception argument.)
    /// </summary>
    public static string Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var names = new List<string>();
        for (var current = exception; current is not null && names.Count < 4;
            current = current.InnerException)
            names.Add(current.GetType().Name);
        return string.Join(" > ", names);
    }
}
