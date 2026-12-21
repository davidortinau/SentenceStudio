using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models.Numbers;
namespace SentenceStudio.Services.Numbers;

// DTOs for JSON deserialization
internal record NumberContentSeed(
    string LanguageCode,
    int Version,
    List<NumberContextDto> Contexts,
    List<NumberSubModeDto> SubModes,
    List<NumberCounterDto> Counters
);

internal record NumberContextDto(
    string Code,
    string DisplayName,
    string Icon,
    string DefaultSystem,
    int SortOrder,
    bool IsActive
);

internal record NumberSubModeDto(
    string Code,
    string DisplayName,
    int Phase,
    bool IsActive
);

internal record NumberCounterDto(
    string Counter,
    string Romanization,
    string MeaningEn,
    string System,
    string Notes
);
