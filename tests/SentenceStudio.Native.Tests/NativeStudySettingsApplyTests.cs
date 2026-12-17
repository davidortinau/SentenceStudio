using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// When the device's quiz and voice preferences are brought in step with the learner's rows
/// (docs/settings-by-language.md, "Quiz and voice"): once the owner is known, and never at the
/// cost of the sign-in. The sync's apply is in OwnerBoundNativeSyncReadinessTests; a study
/// language switch and a Settings change are in NativeQuizSettingsByLanguageTests.
/// </summary>
public sealed class NativeStudySettingsApplyTests
{
    private const string A = NativeSliceFixture.UserA;
    private const string B = NativeSliceFixture.UserB;

    [Fact]
    public async Task SignInAndRestore_GiveTheQuizTheSignedInOwnersSettings()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A, wordCount: 1);
        await fixture.SeedAsync(B, wordCount: 1);
        var profiles = fixture.Provider.GetRequiredService<UserProfileRepository>();
        // What each learner chose on another device, here before either signs in.
        Assert.True(await profiles.SetLanguageSettingAsync(A, LearnerSettings.AllLanguages, LearnerSettings.QuizDirection, "Mixed"));
        Assert.True(await profiles.SetLanguageSettingAsync(A, "Korean", LearnerSettings.QuizAdvanceMs, "7500"));
        Assert.True(await profiles.SetLanguageSettingAsync(B, LearnerSettings.AllLanguages, LearnerSettings.QuizDirection, "NativeToTarget"));
        Assert.Equal("TargetToNative", fixture.QuizPreferences.DisplayDirection);

        var auth = fixture.Auth;
        Assert.Equal(NativePhase.Ready, (await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        Assert.Equal("Mixed", fixture.QuizPreferences.DisplayDirection);
        Assert.Equal(7500, fixture.QuizPreferences.AutoAdvanceDuration);

        // The next owner on this device gets their own, and nothing of the first.
        Assert.Equal(NativePhase.Ready, (await auth.SignOutAsync()).Phase);
        Assert.Equal(NativePhase.Ready, (await auth.SignInAsync(NativeSliceFixture.EmailB, "fixture-password")).Phase);
        Assert.Equal("NativeToTarget", fixture.QuizPreferences.DisplayDirection);
        Assert.Equal(2000, fixture.QuizPreferences.AutoAdvanceDuration);

        // A change that arrived while the app was closed is applied as the session is restored.
        Assert.True(await profiles.SetLanguageSettingAsync(B, LearnerSettings.AllLanguages, LearnerSettings.QuizAdvanceMs, "4000"));
        fixture.Restart();
        Assert.Equal(NativePhase.Ready, (await fixture.Auth.RestoreAsync()).Phase);
        Assert.Equal(4000, fixture.QuizPreferences.AutoAdvanceDuration);
        Assert.Equal("NativeToTarget", fixture.QuizPreferences.DisplayDirection);
    }

    [Fact]
    public async Task AnApplyThatFails_IsLogged_AndDoesNotStopTheSignIn()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A, wordCount: 1);
        // The settings cannot be read on this device.
        using (var scope = fixture.Scope())
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database
                .ExecuteSqlRawAsync("""ALTER TABLE "LearnerSetting" RENAME TO "LearnerSettingAway";""");
        var log = new RecordingLogger();

        Assert.False(await fixture.StudySettings.ApplyLoggedAsync(A, log));
        Assert.Equal(LogLevel.Error, Assert.Single(log.Entries).Level);
        Assert.False(await ((DeviceStudySettings?)null).ApplyLoggedAsync(A, log));
        Assert.Single(log.Entries);

        Assert.Equal(NativePhase.Ready, (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        Assert.Equal("TargetToNative", fixture.QuizPreferences.DisplayDirection);
    }

    private sealed class RecordingLogger : ILogger
    {
        internal List<(LogLevel Level, Exception? Error)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, exception));
    }
}
