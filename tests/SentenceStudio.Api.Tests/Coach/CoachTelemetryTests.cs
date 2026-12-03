using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Coach.Agents;
using SentenceStudio.Api.Coach.Runtime;
using SentenceStudio.Api.Coach.Telemetry;
using SentenceStudio.Api.Tests.Coach.History;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Contracts.Coach.Intent;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>
/// The telemetry allow-list guard. The coach handles learner text, due vocabulary, and user
/// identifiers, so the rule is not "avoid logging secrets" but "only these tag names, and only
/// enum, boolean, numeric, or known-tool-name values".
/// </summary>
/// <remarks>
/// Runs in <see cref="GlobalTelemetryListenerCollection"/> because <c>TelemetryCapture</c> below
/// registers a process-global <see cref="ActivityListener"/> / <see cref="MeterListener"/>, which
/// would otherwise capture coach activities produced by test classes running in parallel. See that
/// collection for the full explanation.
/// </remarks>
[Collection(GlobalTelemetryListenerCollection.Name)]
public class CoachTelemetryTests
{
    /// <summary>
    /// Names that must never appear as a coach tag, whatever a future change makes convenient.
    /// </summary>
    public static readonly string[] ForbiddenTagNames =
    {
        "user_id",
        "user_profile_id",
        "tenant_id",
        "email",
        "prompt",
        "response",
        "learner_text",
        "message",
        "tool_arguments",
        "tool_result",
        "evidence",
        "term",
        "vocabulary_term",
        "session",
        "session_json",
        "diary",
        "transcript"
    };

    [Fact]
    public void MetricTags_AreASubsetOfActivityTags()
        => CoachTelemetryTags.AllowedMetricTags.Should().BeSubsetOf(CoachTelemetryTags.AllowedActivityTags);

    [Fact]
    public void AllowedTags_ContainNoIdentityOrContentName()
    {
        CoachTelemetryTags.AllowedActivityTags.Should().NotIntersectWith(ForbiddenTagNames);
        CoachTelemetryTags.AllowedMetricTags.Should().NotIntersectWith(ForbiddenTagNames);
    }

    [Fact]
    public void AllowedMetricTags_AreExactlyTheApprovedDimensions()
        => CoachTelemetryTags.AllowedMetricTags.Should().BeEquivalentTo(new[]
        {
            "outcome",
            "stop_reason",
            "tool_name",
            "success",
            "implementation",
            "constraint_field",
            "revision_source",
            "acceptance",
            // Added with durable history. It is a metric dimension rather than a span-only count
            // because the whole point is to compare restoration outcomes across runs, and its
            // values are closed: NormalizeValue refuses any string outside KnownRebuildReasons,
            // so the dimension cannot be widened by a caller passing free text.
            "rebuild_reason"
        });

    [Fact]
    public void RebuildReason_RefusesAValueOutsideItsClosedSet()
    {
        var act = () => CoachTelemetryTags.MetricTag(CoachTelemetryTags.RebuildReason, "whatever_happened");

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void RebuildReason_AcceptsEveryKnownReason()
    {
        foreach (var reason in CoachTelemetryTags.KnownRebuildReasons)
        {
            var tag = CoachTelemetryTags.MetricTag(CoachTelemetryTags.RebuildReason, reason);
            tag.Value.Should().Be(reason);
        }
    }

    [Theory]
    [InlineData("user_profile_id")]
    [InlineData("prompt")]
    [InlineData("learner_text")]
    [InlineData("anything_else")]
    public void ActivityTag_RejectsAnUnknownName(string name)
    {
        var act = () => CoachTelemetryTags.ActivityTag(name, 1);

        act.Should().Throw<InvalidOperationException>().WithMessage("*allow-list*");
    }

    [Fact]
    public void MetricTag_RejectsASpanOnlyCountName()
    {
        var act = () => CoachTelemetryTags.MetricTag(CoachTelemetryTags.InputTokens, 10L);

        act.Should().Throw<InvalidOperationException>("per-run counts must not become metric dimensions");
    }

    [Fact]
    public void ActivityTag_AcceptsASpanOnlyCountName()
        => CoachTelemetryTags.ActivityTag(CoachTelemetryTags.InputTokens, 10L).Value.Should().Be(10L);

    [Fact]
    public void Tag_RejectsFreeText()
    {
        var act = () => CoachTelemetryTags.MetricTag(CoachTelemetryTags.Outcome, "the learner said hello");

        act.Should().Throw<InvalidOperationException>().WithMessage("*free-text*");
    }

    [Fact]
    public void Tag_RejectsAnUnknownToolName()
    {
        var act = () => CoachTelemetryTags.MetricTag(CoachTelemetryTags.ToolName, "write_plan_directly");

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Tag_AcceptsAKnownToolName()
        => CoachTelemetryTags.MetricTag(CoachTelemetryTags.ToolName, CoachToolNames.PreviewPracticePlan)
            .Value.Should().Be(CoachToolNames.PreviewPracticePlan);

    [Fact]
    public void Tag_RejectsNull()
    {
        var act = () => CoachTelemetryTags.MetricTag(CoachTelemetryTags.Success, null);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Tag_RejectsAnArbitraryObject()
    {
        var act = () => CoachTelemetryTags.ActivityTag(CoachTelemetryTags.Outcome, new { Secret = "value" });

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Tag_ConvertsEnumsToNamesAndDecimalsToDouble()
    {
        CoachTelemetryTags.MetricTag(CoachTelemetryTags.StopReason, CoachStopReason.Timeout)
            .Value.Should().Be("Timeout");
        CoachTelemetryTags.ActivityTag(CoachTelemetryTags.EstimatedCostUsd, 0.25m)
            .Value.Should().Be(0.25d);
    }

    [Fact]
    public void ToolNames_NormalizeUnknownInputToTheUnknownSentinel()
    {
        CoachToolNames.Normalize("get_practice_balance").Should().Be(CoachToolNames.GetPracticeBalance);
        CoachToolNames.Normalize("DROP TABLE plans").Should().Be(CoachToolNames.Unknown);
        CoachToolNames.Normalize(null).Should().Be(CoachToolNames.Unknown);
        CoachToolNames.IsKnown("get_learner_profile_summary").Should().BeTrue();
    }

    [Fact]
    public void EmittedSpanAndMetricTags_StayInsideTheAllowList()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();

        using (var runActivity = telemetry.StartRun(CoachImplementation.Baseline))
        {
            using (var toolActivity = telemetry.StartToolCall(CoachToolNames.GetPracticeBalance))
            {
                telemetry.RecordToolCall(CoachToolNames.GetPracticeBalance, success: true, TimeSpan.FromMilliseconds(12));
            }

            telemetry.RecordConstraintChange(new[]
            {
                CoachConstraintField.AvailableMinutes,
                CoachConstraintField.AudioAllowed
            });
            telemetry.RecordPlanRevision(CoachRevisionSource.DirectRequest, success: true, 2, 1, runActivity);
            telemetry.RecordSuggestionOutcome(CoachAcceptanceState.Accepted);
            telemetry.RecordRunCompleted(
                runActivity,
                CoachImplementation.Baseline,
                CoachTurnStatus.Completed,
                CoachStopReason.Completed,
                TimeSpan.FromSeconds(3),
                modelIterations: 2,
                toolCalls: 1,
                new CoachRunUsage(900, 300, 0.011m));
        }

        telemetry.RecordRunDenied(CoachImplementation.Baseline, CoachStopReason.RateLimit);

        capture.ActivityTagNames.Should().NotBeEmpty();
        capture.ActivityTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedActivityTags);
        capture.MetricTagNames.Should().NotBeEmpty();
        capture.MetricTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedMetricTags);
        capture.TagValues.Should().OnlyContain(v => IsLowCardinalityValue(v));
    }

    [Fact]
    public void RunSpan_CarriesOutcomeStopReasonAndCounts()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();

        using (var runActivity = telemetry.StartRun(CoachImplementation.Harness))
        {
            telemetry.RecordRunCompleted(
                runActivity,
                CoachImplementation.Harness,
                CoachTurnStatus.Incomplete,
                CoachStopReason.IterationLimit,
                TimeSpan.FromSeconds(45),
                modelIterations: 6,
                toolCalls: 4,
                new CoachRunUsage(1_500, 1_200, 0.03m));
        }

        var run = capture.Activities.Single(a => a.OperationName == CoachTelemetry.RunActivityName);
        run.GetTagItem(CoachTelemetryTags.Implementation).Should().Be("Harness");
        run.GetTagItem(CoachTelemetryTags.Outcome).Should().Be("Incomplete");
        run.GetTagItem(CoachTelemetryTags.StopReason).Should().Be("IterationLimit");
        run.GetTagItem(CoachTelemetryTags.ModelIterations).Should().Be(6);
        run.GetTagItem(CoachTelemetryTags.ToolCalls).Should().Be(4);
        run.GetTagItem(CoachTelemetryTags.InputTokens).Should().Be(1_500L);
        run.GetTagItem(CoachTelemetryTags.OutputTokens).Should().Be(1_200L);
        run.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public void ToolSpan_NormalizesAModelSuppliedName()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();

        using (telemetry.StartToolCall("delete_everything; --learner said so")) { }

        var tool = capture.Activities.Single(a => a.OperationName == CoachTelemetry.ToolActivityName);
        tool.GetTagItem(CoachTelemetryTags.ToolName).Should().Be(CoachToolNames.Unknown);
    }

    [Fact]
    public void RecordToolCall_WithAnUnknownName_DoesNotThrowAndRecordsTheSentinel()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();

        telemetry.RecordToolCall("something the model made up", success: false, TimeSpan.FromMilliseconds(5));

        capture.MetricTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedMetricTags);
        capture.TagValues.Should().Contain(CoachToolNames.Unknown);
    }

    [Fact]
    public void TelemetryNames_MatchTheDocumentedSourceAndMeter()
    {
        CoachTelemetry.ActivitySourceName.Should().Be("SentenceStudio.Coach");
        CoachTelemetry.MeterName.Should().Be("SentenceStudio.Coach");
    }

    // ------------------------------------------------- a cancelled turn's run (issue 370)

    [Fact]
    public async Task A_turn_cancelled_while_the_model_runs_is_recorded_once_with_the_cancelled_stop_reason_and_its_tokens()
    {
        using var harness = new CoachConversationHarness();
        using var capture = new TelemetryCapture();

        var turn = await CancelledTurnAsync(
            harness,
            cancelDuringCall: 1,
            Reply("Nothing to change.", inputTokens: 1_200, outputTokens: 340, estimatedCostUsd: 0.0125m));

        turn.IsOk.Should().BeTrue(turn.Detail);
        turn.Value!.State.Should().Be(CoachTurnOperationState.Cancelled);
        harness.Coach.RunCount.Should().Be(1);

        // The model answered and its tokens were charged to the learner, so the run is counted:
        // once, as a run that was stopped, and with what it spent.
        var run = capture.Measurements.Where(m => m.Instrument == "coach.runs").Should().ContainSingle().Subject;
        run.Value.Should().Be(1);
        run.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Cancelled));
        run.Tags[CoachTelemetryTags.Outcome].Should().Be(nameof(CoachTurnStatus.Incomplete));
        run.Tags[CoachTelemetryTags.Implementation].Should().Be(nameof(CoachImplementation.Baseline));

        capture.Measurements.Where(m => m.Instrument == "coach.run.duration").Should().ContainSingle()
            .Which.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Cancelled));

        var input = capture.Measurements.Where(m => m.Instrument == "coach.tokens.input").Should().ContainSingle().Subject;
        input.Value.Should().Be(1_200);
        input.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Cancelled));

        var output = capture.Measurements.Where(m => m.Instrument == "coach.tokens.output").Should().ContainSingle().Subject;
        output.Value.Should().Be(340);
        output.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Cancelled));

        var cost = capture.Measurements.Where(m => m.Instrument == "coach.cost.estimated").Should().ContainSingle().Subject;
        cost.Value.Should().Be(0.0125);
        cost.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Cancelled));

        capture.MetricTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedMetricTags);
    }

    [Fact]
    public async Task A_turn_asked_for_twice_and_then_cancelled_is_recorded_as_one_run_with_the_tokens_of_both_calls()
    {
        using var harness = new CoachConversationHarness();
        using var capture = new TelemetryCapture();

        // A reply that says content is coming and holds none is asked for once more (issue 289);
        // both calls are charged to the turn's one run, and the cancel lands during the second.
        var turn = await CancelledTurnAsync(
            harness,
            cancelDuringCall: 2,
            Reply("Here are three example sentences:", inputTokens: 900, outputTokens: 40, estimatedCostUsd: 0.25m),
            Reply(
                "1. 공을 차요. 2. 문을 발로 찼어요. 3. 축구공을 세게 찼어요.",
                inputTokens: 1_000,
                outputTokens: 300,
                estimatedCostUsd: 0.5m));

        turn.Value!.State.Should().Be(CoachTurnOperationState.Cancelled);
        harness.Coach.RunCount.Should().Be(2);

        var run = capture.Measurements.Where(m => m.Instrument == "coach.runs").Should().ContainSingle().Subject;
        run.Value.Should().Be(1);
        run.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Cancelled));

        capture.Measurements.Where(m => m.Instrument == "coach.tokens.input").Should().ContainSingle()
            .Which.Value.Should().Be(1_900);
        capture.Measurements.Where(m => m.Instrument == "coach.tokens.output").Should().ContainSingle()
            .Which.Value.Should().Be(340);
        capture.Measurements.Where(m => m.Instrument == "coach.cost.estimated").Should().ContainSingle()
            .Which.Value.Should().Be(0.75);
    }

    [Fact]
    public async Task A_turn_whose_lease_was_lost_after_the_model_answered_is_recorded_though_its_token_is_cancelled()
    {
        // The conversation layer's probe also says yes when the worker has lost its lease, and
        // the turn's token is the lease's, so it is cancelled by then. The tokens are charged
        // without a token; the run metric goes with the charge.
        using var harness = new CoachConversationHarness();
        var conversationId = await harness.CreateConversationAsync();
        await harness.TurnAsync(conversationId, "Set us up");
        harness.Coach.Script.Enqueue(Reply("Nothing to change.", inputTokens: 700, outputTokens: 90, estimatedCostUsd: 0m));
        using var lease = new CancellationTokenSource();
        using var capture = new TelemetryCapture();

        var turn = await harness.App.Service.SubmitTurnAsync(
            conversationId,
            new CoachTurnRequest { InputKind = CoachTurnInputKind.Text, Text = "Is there anything to change?" },
            new SentenceStudio.Api.Coach.Application.CoachTurnExecutionContext
            {
                BypassProcessIdempotency = true,
                IsCancelRequested = _ =>
                {
                    lease.Cancel();
                    return new ValueTask<bool>(true);
                }
            },
            lease.Token);

        turn.Status.Should().Be(SentenceStudio.Api.Coach.Application.CoachOperationStatus.RunCancelled);
        capture.Measurements.Where(m => m.Instrument == "coach.runs").Should().ContainSingle()
            .Which.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Cancelled));
        capture.Measurements.Where(m => m.Instrument == "coach.tokens.input").Should().ContainSingle()
            .Which.Value.Should().Be(700);
        capture.Measurements.Where(m => m.Instrument == "coach.tokens.output").Should().ContainSingle()
            .Which.Value.Should().Be(90);
    }

    // ------------------------------------------------- the run's own span (issue 476)

    [Fact]
    public async Task A_run_that_completed_says_so_on_its_span_with_its_tool_calls_and_tokens()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();
        var coach = RunSpanCoach(telemetry, new RunSpanChatClient(
            ToolCall(CoachToolNames.GetPracticeBalance, inputTokens: 400, outputTokens: 20),
            Answer(NoChangeJson, inputTokens: 500, outputTokens: 60)));

        var result = await coach.RunTurnAsync(RunSpanRequest());

        result.Outcome.Should().Be(CoachAgentOutcome.Completed);
        result.Usage.Should().Be(new CoachRunUsage(900, 80, 0m));

        var run = capture.Activities.Should()
            .ContainSingle(a => a.OperationName == CoachTelemetry.RunActivityName).Subject;
        run.GetTagItem(CoachTelemetryTags.Implementation).Should().Be(nameof(CoachImplementation.Baseline));
        run.GetTagItem(CoachTelemetryTags.StopReason).Should().Be(nameof(CoachStopReason.Completed));
        run.GetTagItem(CoachTelemetryTags.ToolCalls).Should().Be(1);
        run.GetTagItem(CoachTelemetryTags.InputTokens).Should().Be(900L);
        run.GetTagItem(CoachTelemetryTags.OutputTokens).Should().Be(80L);
        run.GetTagItem(CoachTelemetryTags.DurationMs).Should().BeOfType<long>();
        run.Status.Should().Be(ActivityStatusCode.Ok);

        // Nothing prices a run yet, and a span that said 0 would read as a run that was free.
        run.GetTagItem(CoachTelemetryTags.EstimatedCostUsd).Should().BeNull();

        capture.ActivityTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedActivityTags);
        capture.TagValues.Should().OnlyContain(v => IsLowCardinalityValue(v));

        // The span is the run's. The run metrics are the turn's and stay with the session
        // service, once per turn: a run on its own records none of them.
        capture.Measurements.Select(m => m.Instrument).Should().NotContain(
            new[] { "coach.runs", "coach.run.duration", "coach.tokens.input", "coach.tokens.output" });
    }

    [Theory]
    [InlineData("this is not json", false, nameof(CoachStopReason.ValidationFailed))]
    [InlineData("", true, nameof(CoachStopReason.OutputTokenLimit))]
    public async Task A_run_whose_answer_could_not_be_read_says_why_on_its_span_with_what_it_spent(
        string text, bool stoppedAtTheCap, string expectedStopReason)
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();
        var answer = Answer(text, inputTokens: 700, outputTokens: 90);
        answer.FinishReason = stoppedAtTheCap ? ChatFinishReason.Length : ChatFinishReason.Stop;
        var coach = RunSpanCoach(telemetry, new RunSpanChatClient(answer));

        var result = await coach.RunTurnAsync(RunSpanRequest());

        result.Intent.Should().BeNull();
        var run = capture.Activities.Should()
            .ContainSingle(a => a.OperationName == CoachTelemetry.RunActivityName).Subject;
        run.GetTagItem(CoachTelemetryTags.StopReason).Should().Be(expectedStopReason);
        run.GetTagItem(CoachTelemetryTags.ToolCalls).Should().Be(0);
        run.GetTagItem(CoachTelemetryTags.InputTokens).Should().Be(700L);
        run.GetTagItem(CoachTelemetryTags.OutputTokens).Should().Be(90L);
        run.Status.Should().Be(ActivityStatusCode.Error);
        capture.ActivityTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedActivityTags);
    }

    [Fact]
    public async Task A_run_that_was_cancelled_says_so_on_its_span()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();
        var coach = RunSpanCoach(telemetry, new RunSpanChatClient(Answer(NoChangeJson, 1, 1)));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var result = await coach.RunTurnAsync(RunSpanRequest(), cancelled.Token);

        result.Outcome.Should().Be(CoachAgentOutcome.Cancelled);
        var run = capture.Activities.Should()
            .ContainSingle(a => a.OperationName == CoachTelemetry.RunActivityName).Subject;
        run.GetTagItem(CoachTelemetryTags.StopReason).Should().Be(nameof(CoachStopReason.Cancelled));
        run.GetTagItem(CoachTelemetryTags.InputTokens).Should().Be(0L);
        run.GetTagItem(CoachTelemetryTags.OutputTokens).Should().Be(0L);
        run.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task A_run_that_ran_out_of_time_says_so_on_its_span()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();
        var coach = RunSpanCoach(
            telemetry,
            new RunSpanChatClient { NeverAnswers = true },
            new CoachOptions { Enabled = true, RequestTimeoutSeconds = 1 });

        var result = await coach.RunTurnAsync(RunSpanRequest());

        result.Outcome.Should().Be(CoachAgentOutcome.Timeout);
        var run = capture.Activities.Should()
            .ContainSingle(a => a.OperationName == CoachTelemetry.RunActivityName).Subject;
        run.GetTagItem(CoachTelemetryTags.StopReason).Should().Be(nameof(CoachStopReason.Timeout));
        run.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task A_run_whose_tool_call_failed_still_counts_the_call_on_its_span()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();
        var coach = RunSpanCoach(
            telemetry,
            new RunSpanChatClient(
                ToolCall(CoachToolNames.GetPracticeBalance, inputTokens: 400, outputTokens: 20),
                Answer(NoChangeJson, inputTokens: 500, outputTokens: 60)),
            toolFails: true);

        var result = await coach.RunTurnAsync(RunSpanRequest());

        // The model is told that the read failed and answers without it, so the run completes.
        // The count is of calls made, whether or not they answered.
        result.Outcome.Should().Be(CoachAgentOutcome.Completed);
        var run = capture.Activities.Should()
            .ContainSingle(a => a.OperationName == CoachTelemetry.RunActivityName).Subject;
        run.GetTagItem(CoachTelemetryTags.StopReason).Should().Be(nameof(CoachStopReason.Completed));
        run.GetTagItem(CoachTelemetryTags.ToolCalls).Should().Be(1);
        run.GetTagItem(CoachTelemetryTags.InputTokens).Should().Be(900L);
        capture.ActivityTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedActivityTags);
    }

    [Fact]
    public async Task A_run_that_was_not_made_because_its_saved_session_could_not_be_read_claims_no_ending_on_its_span()
    {
        using var capture = new TelemetryCapture();
        using var telemetry = new CoachTelemetry();
        var client = new RunSpanChatClient(Answer(NoChangeJson, 1, 1));
        var coach = RunSpanCoach(telemetry, client);

        var result = await coach.RunTurnAsync(RunSpanRequest() with { AgentSessionJson = "not a session" });

        // The turn goes back to be rebuilt from the ledger and is run again, under a span of
        // its own. This one made no model call, so it has no stop reason and no verdict.
        result.RequiresRebuild.Should().BeTrue();
        client.CallCount.Should().Be(0);
        var run = capture.Activities.Should()
            .ContainSingle(a => a.OperationName == CoachTelemetry.RunActivityName).Subject;
        run.GetTagItem(CoachTelemetryTags.RebuildReason).Should().Be("deserialization_fallback");
        run.GetTagItem(CoachTelemetryTags.StopReason).Should().BeNull();
        run.Status.Should().Be(ActivityStatusCode.Unset);
        capture.ActivityTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedActivityTags);
    }

    private const string NoChangeJson = """{"Kind":"NoChange","CoachMessage":"ok"}""";

    /// <summary>
    /// The plain-agent arm over a scripted model, as <see cref="BaselineLearningCoachTests"/>
    /// builds it, but on the telemetry instance the test listens to.
    /// </summary>
    private static BaselineLearningCoach RunSpanCoach(
        CoachTelemetry telemetry, IChatClient chatClient, CoachOptions? coachOptions = null, bool toolFails = false)
    {
        var provider = new ServiceCollection().AddSingleton(chatClient).BuildServiceProvider();
        var options = new TestOptionsMonitor<CoachOptions>(coachOptions ?? new CoachOptions { Enabled = true });

        return new BaselineLearningCoach(
            new CoachAgentFactory(provider, options, NullLoggerFactory.Instance),
            new RunSpanToolFactory(toolFails),
            options,
            telemetry,
            NullLogger<BaselineLearningCoach>.Instance);
    }

    private static CoachAgentTurnRequest RunSpanRequest() => new()
    {
        SessionId = "session-1",
        LearnerText = "hello",
        ActiveConstraints = new CoachConstraintSetDto
        {
            AvailableMinutes = 20,
            AudioAllowed = true,
            SpeechAllowed = true,
            TypingAllowed = true,
            EnergyLevel = CoachEnergyLevel.Normal
        },
        ClarificationsRemaining = 2,
        UserLocalDate = new DateOnly(2026, 8, 14)
    };

    private static ChatResponse Answer(string text, long inputTokens, long outputTokens) =>
        new(new ChatMessage(ChatRole.Assistant, text))
        {
            Usage = new UsageDetails { InputTokenCount = inputTokens, OutputTokenCount = outputTokens }
        };

    private static ChatResponse ToolCall(string toolName, long inputTokens, long outputTokens) =>
        new(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", toolName)]))
        {
            FinishReason = ChatFinishReason.ToolCalls,
            Usage = new UsageDetails { InputTokenCount = inputTokens, OutputTokenCount = outputTokens }
        };

    /// <summary>A model that gives its scripted responses in order, each with its token usage.</summary>
    private sealed class RunSpanChatClient(params ChatResponse[] script) : IChatClient
    {
        private readonly Queue<ChatResponse> _script = new(script);

        public int CallCount { get; private set; }

        /// <summary>Waits for the run's own timeout instead of answering.</summary>
        public bool NeverAnswers { get; init; }

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            if (NeverAnswers)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return _script.Dequeue();
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The coach never streams in version 1.");

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    /// <summary>The production tool names with no data access; each call answers or fails as told.</summary>
    private sealed class RunSpanToolFactory(bool fails) : SentenceStudio.Api.Coach.Tools.ICoachToolFactory
    {
        public IReadOnlyList<AIFunction> CreateTools() =>
            SentenceStudio.Api.Coach.Tools.CoachToolNames.All
                .Select(name => AIFunctionFactory.Create(
                    () => fails
                        ? throw new SentenceStudio.Api.Coach.Tools.CoachToolException(
                            SentenceStudio.Api.Coach.Tools.CoachToolFailureKind.DataAccess, name, "The read failed.")
                        : "stub",
                    new AIFunctionFactoryOptions { Name = name, Description = $"Reads {name}." }))
                .ToList();
    }

    // ------------------------------- a turn that fails after the model answered (issue 475)

    [Fact]
    public async Task A_turn_that_fails_while_the_reply_is_applied_is_recorded_once_as_a_failed_run_with_its_tokens()
    {
        using var harness = new CoachConversationHarness();
        var conversationId = await harness.CreateConversationAsync();
        await harness.TurnAsync(conversationId, "Set us up");
        harness.Coach.Script.Enqueue(
            Reply("Nothing to change.", inputTokens: 1_200, outputTokens: 340, estimatedCostUsd: 0.0125m));

        // The plan cannot be read from the moment the model is in its call: the model answers,
        // its tokens are charged, and the read made while the reply is applied throws.
        harness.Coach.OnRun = _ =>
        {
            harness.App.PlanService.SnapshotFault = new InvalidOperationException("The plan could not be read.");
            return Task.CompletedTask;
        };
        using var capture = new TelemetryCapture();

        var act = () => harness.App.Service.SubmitTurnAsync(
            conversationId,
            new CoachTurnRequest { InputKind = CoachTurnInputKind.Text, Text = "Is there anything to change?" },
            new SentenceStudio.Api.Coach.Application.CoachTurnExecutionContext { BypassProcessIdempotency = true },
            CancellationToken.None);

        // The turn ends as it did before: the exception reaches the caller.
        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("The plan could not be read.");
        harness.Coach.RunCount.Should().Be(2);

        var run = capture.Measurements.Where(m => m.Instrument == "coach.runs").Should().ContainSingle().Subject;
        run.Value.Should().Be(1);
        run.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Failed));
        run.Tags[CoachTelemetryTags.Outcome].Should().Be(nameof(CoachTurnStatus.Failed));
        run.Tags[CoachTelemetryTags.Implementation].Should().Be(nameof(CoachImplementation.Baseline));

        capture.Measurements.Where(m => m.Instrument == "coach.run.duration").Should().ContainSingle()
            .Which.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Failed));

        var input = capture.Measurements.Where(m => m.Instrument == "coach.tokens.input").Should().ContainSingle().Subject;
        input.Value.Should().Be(1_200);
        input.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Failed));

        var output = capture.Measurements.Where(m => m.Instrument == "coach.tokens.output").Should().ContainSingle().Subject;
        output.Value.Should().Be(340);
        output.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Failed));

        var cost = capture.Measurements.Where(m => m.Instrument == "coach.cost.estimated").Should().ContainSingle().Subject;
        cost.Value.Should().Be(0.0125);
        cost.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Failed));

        capture.MetricTagNames.Should().BeSubsetOf(CoachTelemetryTags.AllowedMetricTags);
    }

    [Fact]
    public async Task A_turn_whose_token_is_cancelled_while_the_reply_is_applied_is_recorded_once_as_a_cancelled_run_with_its_tokens()
    {
        // The cancel check says no and the turn's token is cancelled just after it (the worker
        // loses its lease between the check and the first write), so applying the reply throws.
        using var harness = new CoachConversationHarness();
        var conversationId = await harness.CreateConversationAsync();
        await harness.TurnAsync(conversationId, "Set us up");
        harness.Coach.Script.Enqueue(Reply("Nothing to change.", inputTokens: 700, outputTokens: 90, estimatedCostUsd: 0m));
        using var lease = new CancellationTokenSource();
        using var capture = new TelemetryCapture();

        var act = () => harness.App.Service.SubmitTurnAsync(
            conversationId,
            new CoachTurnRequest { InputKind = CoachTurnInputKind.Text, Text = "Is there anything to change?" },
            new SentenceStudio.Api.Coach.Application.CoachTurnExecutionContext
            {
                BypassProcessIdempotency = true,
                IsCancelRequested = _ =>
                {
                    lease.Cancel();
                    return new ValueTask<bool>(false);
                }
            },
            lease.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        var run = capture.Measurements.Where(m => m.Instrument == "coach.runs").Should().ContainSingle().Subject;
        run.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Cancelled));
        run.Tags[CoachTelemetryTags.Outcome].Should().Be(nameof(CoachTurnStatus.Incomplete));
        capture.Measurements.Where(m => m.Instrument == "coach.tokens.input").Should().ContainSingle()
            .Which.Value.Should().Be(700);
        capture.Measurements.Where(m => m.Instrument == "coach.tokens.output").Should().ContainSingle()
            .Which.Value.Should().Be(90);
    }

    [Fact]
    public async Task A_turn_whose_cancel_check_fails_after_the_model_answered_is_recorded_once_as_a_failed_run_with_its_tokens()
    {
        // The cancel check reads the database, after the charge: it can fail too.
        using var harness = new CoachConversationHarness();
        var conversationId = await harness.CreateConversationAsync();
        await harness.TurnAsync(conversationId, "Set us up");
        harness.Coach.Script.Enqueue(Reply("Nothing to change.", inputTokens: 700, outputTokens: 90, estimatedCostUsd: 0m));
        using var capture = new TelemetryCapture();

        var act = () => harness.App.Service.SubmitTurnAsync(
            conversationId,
            new CoachTurnRequest { InputKind = CoachTurnInputKind.Text, Text = "Is there anything to change?" },
            new SentenceStudio.Api.Coach.Application.CoachTurnExecutionContext
            {
                BypassProcessIdempotency = true,
                IsCancelRequested = _ => ValueTask.FromException<bool>(
                    new InvalidOperationException("The cancel request could not be read."))
            },
            CancellationToken.None);

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("The cancel request could not be read.");

        var run = capture.Measurements.Where(m => m.Instrument == "coach.runs").Should().ContainSingle().Subject;
        run.Tags[CoachTelemetryTags.StopReason].Should().Be(nameof(CoachStopReason.Failed));
        run.Tags[CoachTelemetryTags.Outcome].Should().Be(nameof(CoachTurnStatus.Failed));
        capture.Measurements.Where(m => m.Instrument == "coach.tokens.input").Should().ContainSingle()
            .Which.Value.Should().Be(700);
        capture.Measurements.Where(m => m.Instrument == "coach.tokens.output").Should().ContainSingle()
            .Which.Value.Should().Be(90);
    }

    private static CoachAgentTurnResult Reply(
        string text, long inputTokens, long outputTokens, decimal estimatedCostUsd) =>
        CoachDurableTurnTests.Reply(text) with
        {
            Usage = new CoachRunUsage(inputTokens, outputTokens, estimatedCostUsd)
        };

    /// <summary>
    /// One turn in a new conversation, cancelled by the learner while the model is in the call
    /// with this number: the request goes to the database, and the running turn notices it there
    /// once the model has answered.
    /// </summary>
    private static async Task<SentenceStudio.Api.Coach.Application.CoachOperationResult<CoachTurnOperationDto>> CancelledTurnAsync(
        CoachConversationHarness harness, int cancelDuringCall, params CoachAgentTurnResult[] script)
    {
        var conversationId = await harness.CreateConversationAsync();
        foreach (var result in script)
        {
            harness.Coach.Script.Enqueue(result);
        }

        harness.Coach.OnRun = async _ =>
        {
            if (harness.Coach.RunCount == cancelDuringCall)
            {
                var operationId = await harness.LatestOperationIdAsync(conversationId);
                await harness.Operations.RequestCancelAsync(harness.Owner, conversationId, operationId!);
            }
        };

        return await harness.TurnAsync(conversationId, "give me three Korean only sentences for this word");
    }

    private static bool IsLowCardinalityValue(object? value) => value switch
    {
        bool or int or long or double => true,
        string s => IsEnumName(s) || CoachToolNames.IsKnown(s),
        _ => false
    };

    private static bool IsEnumName(string value)
        => Enum.GetNames<CoachTurnStatus>().Contains(value)
           || Enum.GetNames<CoachStopReason>().Contains(value)
           || Enum.GetNames<CoachConstraintField>().Contains(value)
           || Enum.GetNames<CoachRevisionSource>().Contains(value)
           || Enum.GetNames<CoachAcceptanceState>().Contains(value)
           || Enum.GetNames<CoachImplementation>().Contains(value);

    /// <summary>
    /// Listens to the coach <see cref="ActivitySource"/> and <see cref="Meter"/> and records every
    /// tag name and value that was actually emitted.
    /// </summary>
    private sealed class TelemetryCapture : IDisposable
    {
        private readonly ActivityListener _activityListener;
        private readonly MeterListener _meterListener;
        private readonly object _gate = new();

        public TelemetryCapture()
        {
            _activityListener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == CoachTelemetry.ActivitySourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = OnActivityStopped
            };

            // PROCESS-GLOBAL. AddActivityListener has no per-instance scope and the only filter
            // available is the source NAME, so this listener sees coach activities started by any
            // test running concurrently — not just this one. That is why CoachTelemetryTests lives
            // in GlobalTelemetryListenerCollection (DisableParallelization). Removing that attribute
            // reintroduces a ~1-in-10 "Sequence contains more than one matching element" failure on
            // the .Single(...) assertions below.
            ActivitySource.AddActivityListener(_activityListener);

            _meterListener = new MeterListener();
            _meterListener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == CoachTelemetry.MeterName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _meterListener.SetMeasurementEventCallback<long>(
                (instrument, value, tags, _) => OnMeasurement(instrument, value, tags));
            _meterListener.SetMeasurementEventCallback<double>(
                (instrument, value, tags, _) => OnMeasurement(instrument, value, tags));
            _meterListener.Start();
        }

        public List<Activity> Activities { get; } = new();
        public HashSet<string> ActivityTagNames { get; } = new(StringComparer.Ordinal);
        public HashSet<string> MetricTagNames { get; } = new(StringComparer.Ordinal);
        public List<object?> TagValues { get; } = new();

        /// <summary>Every measurement, in order: the instrument's name, the value and its tags.</summary>
        public List<(string Instrument, double Value, Dictionary<string, object?> Tags)> Measurements { get; } = new();

        private void OnActivityStopped(Activity activity)
        {
            lock (_gate)
            {
                Activities.Add(activity);
                foreach (var tag in activity.TagObjects)
                {
                    ActivityTagNames.Add(tag.Key);
                    TagValues.Add(tag.Value);
                }
            }
        }

        private void OnMeasurement(
            Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            lock (_gate)
            {
                var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var tag in tags)
                {
                    MetricTagNames.Add(tag.Key);
                    TagValues.Add(tag.Value);
                    copy[tag.Key] = tag.Value;
                }

                Measurements.Add((instrument.Name, value, copy));
            }
        }

        public void Dispose()
        {
            _activityListener.Dispose();
            _meterListener.Dispose();
        }
    }
}
