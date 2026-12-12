using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace SentenceStudio.Contracts.Wire;

/// <summary>
/// The tolerant converter for each <see cref="WireEnumFallbackAttribute"/> enum, made without
/// <c>MakeGenericType</c>.
/// </summary>
/// <remarks>
/// NativeAOT cannot make a generic instantiation over a value type at run time unless the
/// compiler saw it, so <see cref="TolerantWireEnumConverterFactory"/> reads this table first.
/// A unit test fails when an annotated enum is not in this table.
/// </remarks>
public static class TolerantWireEnumRegistry
{
    private static readonly FrozenDictionary<Type, Func<JsonConverter>> Converters = Build();

    /// <summary>The enum types (not their nullable forms) that have a registered converter.</summary>
    public static IReadOnlyCollection<Type> RegisteredEnums { get; } = Converters.Keys
        .Where(type => Nullable.GetUnderlyingType(type) is null)
        .ToArray();

    internal static bool TryCreate(Type typeToConvert, out JsonConverter? converter)
    {
        if (Converters.TryGetValue(typeToConvert, out var create))
        {
            converter = create();
            return true;
        }

        converter = null;
        return false;
    }

    private static FrozenDictionary<Type, Func<JsonConverter>> Build()
    {
        var table = new Dictionary<Type, Func<JsonConverter>>();
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationActivityKind>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationCapabilitySurface>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationConfirmationPolicy>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationContinuationPolicy>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationContinuationState>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationContinuationWorkflow>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationDomainViewKind>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationEffectClass>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationExecutionAuthority>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationIdempotencyPolicy>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationLearnerContextKind>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationLimitationReason>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationModelExposureState>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationOperationDecision>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationOperationStatus>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationRequestKind>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationRetryClassification>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationReversalAvailability>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationSensitivity>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ApplicationSynchronizationPolicy>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.ClientActionKind>(table);
        Add<global::SentenceStudio.Contracts.AppOperation.CoachObservationState>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachActivityKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachAlternativeCode>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachAnswerBlockKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachAnswerTopic>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachAvailabilityState>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachCapabilityAvailability>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachCapabilityConfirmation>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachCapabilityEffectClass>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachCapabilityReceiptKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachCapabilityReversal>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachCapabilityScope>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachCapabilityStage>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachCapabilitySurface>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachClientCapabilityCode>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachConstraintField>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachConversationTitleOrigin>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachDefinitionCode>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachDisputeSignal>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachDisputeStatus>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachEnergyLevel>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachEvidenceCoverage>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachEvidenceKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachEvidenceOrder>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachEvidenceUnit>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachEvidenceValueCode>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachExportFormat>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachHintKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachLanguageRole>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachLimitationCode>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachMessageKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachMessageRole>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachPlanActivityType>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachPlanItemChangeKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachRepairDisclosure>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachResponseReportReason>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachResponseReportState>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachRevisionSource>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachRouteName>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachRouteParameterKey>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachRouteSideEffect>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachSessionStatus>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachSkillEmphasis>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachStopReason>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachTurnInputKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachTurnOperationState>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachTurnStatus>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachVocabularyFocusStatus>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachWithheldReason>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachWordListKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachWordListOrder>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachWriteChangeKind>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachWriteRiskClass>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachWriteStatus>(table);
        Add<global::SentenceStudio.Contracts.Coach.CoachWriteTargetKind>(table);
        Add<global::SentenceStudio.Contracts.LearnerMemory.CoachMemoryCorrectionTiming>(table);
        Add<global::SentenceStudio.Contracts.LearnerMemory.CoachMemoryExampleRegister>(table);
        Add<global::SentenceStudio.Contracts.LearnerMemory.CoachMemoryExplanationDepth>(table);
        Add<global::SentenceStudio.Contracts.LearnerMemory.CoachMemoryKind>(table);
        Add<global::SentenceStudio.Contracts.LearnerMemory.CoachMemoryProvenance>(table);
        Add<global::SentenceStudio.Contracts.LearnerMemory.CoachMemoryScope>(table);
        Add<global::SentenceStudio.Contracts.LearnerMemory.CoachMemoryStatus>(table);
        Add<global::SentenceStudio.Contracts.LearnerMemory.CoachMemoryTurnCategory>(table);
        return table.ToFrozenDictionary();
    }

    private static void Add<TEnum>(Dictionary<Type, Func<JsonConverter>> table)
        where TEnum : struct, Enum
    {
        table.Add(typeof(TEnum), static () => new TolerantWireEnumConverter<TEnum>());
        table.Add(typeof(TEnum?), static () => new NullableTolerantWireEnumConverter<TEnum>());
    }
}
