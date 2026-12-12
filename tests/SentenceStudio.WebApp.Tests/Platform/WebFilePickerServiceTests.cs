using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.WebApp.Platform;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// A pick that ends because the circuit is gone is an abandoned pick, not "the learner chose no
/// file": the importer treats null as a cancelled dialog and carries on, so the two must differ.
/// </summary>
public sealed class WebFilePickerServiceTests
{
    private static readonly FilePickerRequest Request = new("Pick", [".txt"]);

    [Fact]
    public async Task PickAsync_WhenTheCircuitDisconnects_ThrowsCancellationKeepingTheCause()
    {
        var disconnect = new JSDisconnectedException("circuit gone");
        var service = new WebFilePickerService(new ScriptedJsRuntime(_ => throw disconnect));

        var thrown = await service.Invoking(s => s.PickAsync(Request))
            .Should().ThrowAsync<OperationCanceledException>();

        thrown.Which.InnerException.Should().BeSameAs(disconnect);
    }

    [Fact]
    public async Task PickAsync_WhenTheBrowserRejectsTheCall_StillSurfacesTheJavaScriptError()
    {
        var service = new WebFilePickerService(
            new ScriptedJsRuntime(_ => throw new JSException("picker blocked")));

        await service.Invoking(s => s.PickAsync(Request)).Should().ThrowAsync<JSException>();
    }

    [Fact]
    public async Task PickAsync_WhenTheLearnerDismissesTheDialog_ReturnsNull()
    {
        var service = new WebFilePickerService(new ScriptedJsRuntime(_ => null));

        (await service.PickAsync(Request)).Should().BeNull();
    }

    [Fact]
    public async Task PickAsync_ReturnsTheChosenFile()
    {
        var service = new WebFilePickerService(new ScriptedJsRuntime(resultType =>
        {
            var result = Activator.CreateInstance(resultType)!;
            resultType.GetProperty("FileName")!.SetValue(result, "words.txt");
            resultType.GetProperty("Content")!.SetValue(result, new byte[] { 1, 2, 3 });
            return result;
        }));

        var picked = await service.PickAsync(Request);

        picked.Should().NotBeNull();
        picked!.FileName.Should().Be("words.txt");
        using var copy = new MemoryStream();
        await picked.Content.CopyToAsync(copy);
        copy.ToArray().Should().Equal(1, 2, 3);
    }

    /// <summary>Answers <c>filePickerInterop.pickFile</c> from the script; the argument is the result's type.</summary>
    private sealed class ScriptedJsRuntime(Func<Type, object?> script) : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            identifier.Should().Be("filePickerInterop.pickFile");
            try
            {
                return ValueTask.FromResult((TValue)script(typeof(TValue))!);
            }
            catch (Exception ex)
            {
                return new ValueTask<TValue>(Task.FromException<TValue>(ex));
            }
        }
    }
}
