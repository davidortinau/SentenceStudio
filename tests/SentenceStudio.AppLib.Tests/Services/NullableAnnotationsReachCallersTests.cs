using System.Reflection;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;

namespace SentenceStudio.AppLib.Tests.Services;

/// <summary>
/// AppLib's project file disables nullable reference types, so a file there that writes
/// <c>?</c> on a reference type needs <c>#nullable enable</c>. Without it the compiler warns
/// CS8632 on each mark, and although the mark itself still reaches a calling project, every
/// reference type the file leaves unmarked says nothing about null: the caller cannot tell
/// "never null" from "not said" (issue 428). This reads what a calling project is told.
/// </summary>
public sealed class NullableAnnotationsReachCallersTests
{
    private static readonly NullabilityInfoContext Nullability = new();

    [Fact]
    public void A_file_that_marks_what_may_be_null_also_says_what_may_not()
    {
        var signIn = typeof(IAuthService).GetMethod(
            nameof(IAuthService.SignInAsync), [typeof(string), typeof(string)])!;
        var userName = typeof(IAuthService).GetProperty(nameof(IAuthService.UserName))!;
        var listConversations = typeof(ICoachApiClient).GetMethod(nameof(ICoachApiClient.ListConversationsAsync))!;
        var cursor = listConversations.GetParameters().Single(parameter => parameter.Name == "cursor");

        // Unmarked: "string email" is a promise, not silence.
        Nullability.Create(signIn.GetParameters()[0]).WriteState.Should().Be(NullabilityState.NotNull);
        Nullability.Create(listConversations.ReturnParameter).ReadState.Should().Be(NullabilityState.NotNull);

        // Marked: still what it said before.
        Nullability.Create(userName).ReadState.Should().Be(NullabilityState.Nullable);
        Nullability.Create(cursor).WriteState.Should().Be(NullabilityState.Nullable);
    }
}
