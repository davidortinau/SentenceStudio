using Microsoft.JSInterop;
#pragma warning disable BL0016

namespace SentenceStudio.UI.Tests;

/// <summary>
/// A JS runtime whose calls fail as a circuit's do: the faulted task comes back from the call
/// (an <c>await</c> in the component throws), never a throw from the call itself.
/// </summary>
/// <remarks>
/// <see cref="Failures"/> maps an identifier, on the runtime or on an imported module, to the
/// exception that call raises. Every other call succeeds with the type's default.
/// </remarks>
internal sealed class ScriptedJsRuntime : IJSRuntime
{
    public Dictionary<string, Exception> Failures { get; } = new(StringComparer.Ordinal);

    public List<string> Calls { get; } = [];

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
        InvokeAsync<TValue>(identifier, CancellationToken.None, args);

    public ValueTask<TValue> InvokeAsync<TValue>(
        string identifier, CancellationToken cancellationToken, object?[]? args)
    {
        Calls.Add(identifier);
        if (Failures.TryGetValue(identifier, out var failure))
            return new ValueTask<TValue>(Task.FromException<TValue>(failure));
        if (identifier == "import")
            return ValueTask.FromResult((TValue)(object)new Module(this));
        return ValueTask.FromResult(default(TValue)!);
    }

    private sealed class Module(ScriptedJsRuntime owner) : IJSObjectReference
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) =>
            owner.InvokeAsync<TValue>(identifier, cancellationToken, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
#pragma warning restore BL0016
