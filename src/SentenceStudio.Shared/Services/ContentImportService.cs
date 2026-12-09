using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.Abstractions;
using System.ComponentModel;
using System.Text.Json;
using Scriban;

namespace SentenceStudio.Services;

/// <summary>
/// Service for importing content (vocabulary, phrases, transcripts) from text or file sources.
/// v1.1: Vocabulary, Phrases, Transcripts, and Auto-detect with checkbox harvest model.
/// </summary>
public interface IContentImportService
{
    /// <summary>
    /// Parse content from text or file input and return a preview of rows to import.
    /// </summary>
    Task<ContentImportPreview> ParseContentAsync(ContentImportRequest request, CancellationToken ct = default);

    /// <summary>
    /// Classify content type using AI. Returns type, confidence, reasoning, and signals.
    /// Confidence tiers: >=0.85 auto-route, 0.70-0.84 suggest, <0.70 user must pick.
    /// </summary>
    Task<ContentClassificationResult> ClassifyContentAsync(string content, string? formatHint, CancellationToken ct = default);

    /// <summary>
    /// Commit the parsed import to the database. Creates or appends to a LearningResource,
    /// creates VocabularyWord rows with dedup, and creates ResourceVocabularyMapping rows.
    /// Respects harvest checkboxes (harvestTranscript, harvestPhrases, harvestWords).
    /// </summary>
    Task<ContentImportResult> CommitImportAsync(ContentImportCommit commit, CancellationToken ct = default);

    /// <summary>
    /// Enrich preview rows with duplicate-detection info by checking existing vocabulary in a
    /// tenant-scoped batched DB query. Sets IsDuplicate and DuplicateReason on each ImportRow.
    /// Uses the same normalization policy as CommitImportAsync.
    /// </summary>
    Task EnrichPreviewWithDuplicateInfoAsync(ContentImportPreview preview, CancellationToken ct = default);

    /// <summary>
    /// Parse shared text using the share-specific extraction prompt that ALWAYS preserves the
    /// complete input as the first vocabulary item (verbatim, classified, translated), then
    /// extracts constituent words/phrases/idioms as subsequent items.
    /// Used by <see cref="SharedIngestProcessor"/> for TEXT-kind shared items only.
    /// URL/article items continue to use <see cref="ParseContentAsync"/>.
    /// </summary>
    Task<ContentImportPreview> ParseSharedTextAsync(string text, string targetLanguage, string nativeLanguage, CancellationToken ct = default);
}

public class ContentImportService : IContentImportService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly LearningResourceRepository _resourceRepo;
    private readonly ILogger<ContentImportService> _logger;
    private readonly IAiService _aiService;
    private readonly IFileSystemService _fileSystem;
    private readonly SentenceStudio.Abstractions.IPreferencesService? _preferences;

    public ContentImportService(
        IServiceProvider serviceProvider,
        LearningResourceRepository resourceRepo,
        ILogger<ContentImportService> logger,
        IAiService aiService,
        IFileSystemService fileSystem)
    {
        _serviceProvider = serviceProvider;
        _resourceRepo = resourceRepo;
        _logger = logger;
        _aiService = aiService;
        _fileSystem = fileSystem;
        _preferences = serviceProvider?.GetService<SentenceStudio.Abstractions.IPreferencesService>();
    }

    /// <summary>
    internal static string NormalizeTargetTerm(string? term) => VocabularyDuplicatePolicy.NormalizeTargetTerm(term);

    private static string BuildImportDedupKey(string? targetTerm, string? language, LexicalUnitType lexicalUnitType) =>
        string.Join('\u001f',
            VocabularyDuplicatePolicy.NormalizeTargetTerm(targetTerm),
            VocabularyDuplicatePolicy.NormalizeKeyPart(language),
            ((int)NormalizeImportLexicalUnitType(lexicalUnitType)).ToString());

    private static LexicalUnitType NormalizeImportLexicalUnitType(LexicalUnitType lexicalUnitType) =>
        lexicalUnitType == LexicalUnitType.Unknown ? LexicalUnitType.Word : lexicalUnitType;

    private string ActiveUserId => _preferences?.Get("active_profile_id", string.Empty) ?? string.Empty;


    public async Task<ContentImportPreview> ParseContentAsync(ContentImportRequest request, CancellationToken ct = default)
    {
        var preview = await ParseContentCoreAsync(request, ct);
        // Each row remembers the term as parsed, so the commit can tell a learner's edit (B72).
        foreach (var row in preview.Rows)
            row.ParsedTargetLanguageTerm = row.TargetLanguageTerm;
        return preview;
    }

    private async Task<ContentImportPreview> ParseContentCoreAsync(ContentImportRequest request, CancellationToken ct)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        ct.ThrowIfCancellationRequested();

        var rows = new List<ImportRow>();
        var warnings = new List<string>();

        // Extract raw content from either RawText or FileBytes
        string content;
        if (!string.IsNullOrEmpty(request.RawText))
        {
            content = request.RawText;
        }
        else if (request.FileBytes != null && request.FileBytes.Length > 0)
        {
            content = System.Text.Encoding.UTF8.GetString(request.FileBytes);
        }
        else
        {
            throw new ArgumentException("Either RawText or FileBytes must be provided.", nameof(request));
        }

        // --- Auto-detect branch ---
        // If ContentType is Auto, run classification FIRST before any DB persistence.
        // Confidence gate: >=0.85 auto-route, 0.70-0.84 suggest, <0.70 user picks.
        ContentClassificationResult? classification = null;
        var effectiveContentType = request.ContentType;

        if (request.ContentType == ContentType.Auto)
        {
            classification = await ClassifyContentAsync(content, request.FormatHint, ct);

            if (classification.Confidence >= 0.85f)
            {
                effectiveContentType = classification.ContentType;
                _logger.LogInformation("Auto-detect: high confidence ({Confidence:F2}) → routing to {Type}",
                    classification.Confidence, effectiveContentType);
            }
            else
            {
                // Return classification result to UI for user confirmation — do NOT persist yet.
                return new ContentImportPreview
                {
                    Rows = Array.Empty<ImportRow>(),
                    DetectedFormat = "Pending classification confirmation",
                    DetectedContentType = new ContentTypeDetectionResult
                    {
                        ContentType = classification.ContentType,
                        Confidence = classification.Confidence,
                        Note = classification.Reasoning
                    },
                    Classification = classification,
                    Warnings = classification.Confidence >= 0.70f
                        ? new[] { $"Auto-detect suggests '{classification.ContentType}' ({classification.Confidence:P0} confidence). Please confirm before import." }
                        : new[] { $"Auto-detect is uncertain ({classification.Confidence:P0} confidence). Please select a content type manually." },
                    RequiresUserConfirmation = true,
                    SourceText = content
                };
            }
        }

        // --- Transcript branch ---
        // For Transcript content, we store the full text and extract words (not phrases).
        if (effectiveContentType == ContentType.Transcript)
        {
            // Reject content >30KB (v1.1 limit; chunking deferred to v1.2)
            if (content.Length > 30_000)
            {
                throw new InvalidOperationException(
                    $"Transcript is too large ({content.Length:N0} chars, limit 30,000). " +
                    "Chunking support is planned for v1.2. Please split the transcript into smaller segments.");
            }

            // Extract vocabulary from transcript using the existing prompt
            rows = await ExtractVocabularyFromTranscriptAsync(content, request.TargetLanguage, request.NativeLanguage, ct);

            // Filter based on harvest checkboxes
            if (!request.HarvestWords && !request.HarvestPhrases)
            {
                // User only wants the transcript stored, no vocab extraction
                rows.Clear();
                warnings.Add("Transcript will be stored but no vocabulary extraction was requested.");
            }
            else
            {
                rows = FilterRowsByHarvestFlags(rows, request.HarvestWords, request.HarvestPhrases);
            }

            return new ContentImportPreview
            {
                Rows = rows,
                DetectedFormat = "Transcript",
                DetectedContentType = new ContentTypeDetectionResult
                {
                    ContentType = ContentType.Transcript,
                    Confidence = classification?.Confidence ?? 1.0f,
                    Note = effectiveContentType == request.ContentType ? "Explicitly set by user" : $"Auto-detected ({classification?.Confidence:P0})"
                },
                Classification = classification,
                Warnings = rows.Count == 0 && (request.HarvestWords || request.HarvestPhrases)
                    ? new[] { "No vocabulary extracted from transcript. The transcript will still be stored on the resource." }
                    : warnings,
                SourceText = content
            };
        }

        // --- Phrases / Sentences branch ---
        // Content type is Phrases or Sentences: parse delimited lines as primary entries,
        // then optionally run AI to harvest constituent words/phrases.
        if (effectiveContentType == ContentType.Phrases || effectiveContentType == ContentType.Sentences)
        {
            if (content.Length > 50_000)
            {
                warnings.Add($"Content is too large for phrase extraction ({content.Length} chars). Please split into smaller chunks.");
                rows.Add(new ImportRow
                {
                    RowNumber = 1,
                    Status = RowStatus.Error,
                    Error = "Content exceeds size limit for phrase extraction (50KB)."
                });
            }
            else
            {
                // Step 1: Parse delimited lines to create primary phrase/sentence entries.
                // The user's original content is preserved as-is in each row.
                var (phraseFormatType, phraseDelimiter) = DetectFormat(content, request.DelimiterOverride, request.FormatHint);

                List<ImportRow> primaryRows;
                if (phraseFormatType is "CSV" or "TSV" or "Pipe")
                {
                    primaryRows = ParseDelimitedContent(content, phraseDelimiter!.Value, request.HasHeaderRow);
                    // Reclassify: delimited parser defaults to Word, but these are phrases/sentences.
                    // Use the user's explicit content type as the strongest hint — Captain's directive:
                    // ContentType=Sentences → Sentence, ContentType=Phrases → Phrase (for multi-token).
                    var typeHint = effectiveContentType == ContentType.Sentences
                        ? LexicalUnitType.Sentence
                        : LexicalUnitType.Phrase;
                    foreach (var row in primaryRows)
                    {
                        row.LexicalUnitType = ResolveLexicalUnitType(typeHint, row.TargetLanguageTerm);
                    }
                }
                else
                {
                    // Unstructured input: no delimited primary rows to create.
                    primaryRows = new List<ImportRow>();
                }

                // Step 2: Run AI extraction to harvest constituent words/phrases.
                // Use the Sentences prompt when content type is Sentences (passes harvest
                // flags so the AI knows which entry types to produce); use Phrases prompt otherwise.
                List<ImportRow> aiRows = new();
                if (request.HarvestWords || primaryRows.Count == 0)
                {
                    try
                    {
                        if (effectiveContentType == ContentType.Sentences)
                        {
                            aiRows = await ExtractVocabularyFromSentencesAsync(
                                content, request.TargetLanguage, request.NativeLanguage,
                                request.HarvestSentences, request.HarvestPhrases, request.HarvestWords, ct);
                        }
                        else
                        {
                            aiRows = await ExtractVocabularyFromPhrasesAsync(
                                content, request.TargetLanguage, request.NativeLanguage, ct);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "AI extraction failed for {ContentType}", effectiveContentType);
                        warnings.Add($"AI word extraction failed: {ex.Message}. Primary entries are still available.");
                    }
                }

                // Step 3: Combine primary entries + AI-extracted entries, deduplicating by target term.
                var seenTargets = new HashSet<string>(StringComparer.Ordinal);
                rows = new List<ImportRow>();

                foreach (var row in primaryRows)
                {
                    if (!string.IsNullOrWhiteSpace(row.TargetLanguageTerm))
                    {
                        seenTargets.Add(row.TargetLanguageTerm.Trim());
                        rows.Add(row);
                    }
                }

                int rowNum = rows.Count;
                foreach (var row in aiRows)
                {
                    if (!string.IsNullOrWhiteSpace(row.TargetLanguageTerm)
                        && seenTargets.Add(row.TargetLanguageTerm.Trim()))
                    {
                        row.RowNumber = ++rowNum;
                        rows.Add(row);
                    }
                }

                // Step 4: Single-column translation for rows missing native terms
                var phraseSingleColumnRows = rows.Where(r =>
                    string.IsNullOrWhiteSpace(r.NativeLanguageTerm)
                    && !string.IsNullOrWhiteSpace(r.TargetLanguageTerm)).ToList();
                if (phraseSingleColumnRows.Any())
                {
                    try
                    {
                        await TranslateMissingNativeTermsAsync(phraseSingleColumnRows, request.TargetLanguage, request.NativeLanguage, ct);
                        foreach (var row in phraseSingleColumnRows.Where(r => !string.IsNullOrWhiteSpace(r.NativeLanguageTerm)))
                        {
                            row.IsAiTranslated = true;
                            if (row.Status == RowStatus.Warning && row.Error?.Contains("missing") == true)
                            {
                                row.Status = RowStatus.Ok;
                                row.Error = null;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "AI translation failed for phrase import single-column rows");
                    }
                }

                // Step 5: Filter by harvest flags
                rows = FilterRowsByHarvestFlags(rows, request.HarvestWords, request.HarvestPhrases, request.HarvestSentences);
            }

            var formatLabel = effectiveContentType == ContentType.Sentences
                ? "Sentences (parsed + AI-extracted)"
                : "Phrases (parsed + AI-extracted)";

            return new ContentImportPreview
            {
                Rows = rows,
                DetectedFormat = formatLabel,
                DetectedContentType = new ContentTypeDetectionResult
                {
                    ContentType = effectiveContentType,
                    Confidence = classification?.Confidence ?? 1.0f,
                    Note = effectiveContentType == request.ContentType ? "Explicitly set by user" : $"Auto-detected ({classification?.Confidence:P0})"
                },
                Classification = classification,
                Warnings = warnings,
                SourceText = content
            };
        }

        // --- Vocabulary branch (default) ---
        // Wave 2: Format detection
        var (formatType, delimiter) = DetectFormat(content, request.DelimiterOverride, request.FormatHint);
        
        _logger.LogDebug("Detected format: {FormatType}, Delimiter: {Delimiter}", formatType, delimiter?.ToString() ?? "N/A");

        // Parse based on detected format
        switch (formatType)
        {
            case "CSV":
            case "TSV":
            case "Pipe":
                rows = ParseDelimitedContent(content, delimiter!.Value, request.HasHeaderRow);
                break;

            case "JSON":
                rows = ParseJsonContent(content, request.HasHeaderRow);
                break;

            case "FreeText":
                // Cap size for AI processing (50KB = roughly 12,500 tokens)
                if (content.Length > 50_000)
                {
                    warnings.Add($"Content is too large for free-text extraction ({content.Length} chars). Please provide structured data or split into smaller chunks.");
                    rows.Add(new ImportRow
                    {
                        RowNumber = 1,
                        Status = RowStatus.Error,
                        Error = "Content exceeds size limit for free-text extraction (50KB)."
                    });
                }
                else
                {
                    try
                    {
                        rows = await ParseFreeTextContentAsync(content, request.TargetLanguage, request.NativeLanguage, request.FormatHint, ct);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "AI free-text extraction failed");
                        warnings.Add($"AI extraction failed: {ex.Message}");
                        rows.Add(new ImportRow
                        {
                            RowNumber = 1,
                            Status = RowStatus.Error,
                            Error = $"AI extraction failed: {ex.Message}. Please check your content or provide a structured format."
                        });
                    }
                }
                break;

            default:
                throw new InvalidOperationException($"Unknown format type: {formatType}");
        }

        // Wave 2: Single-column translation
        var singleColumnRows = rows.Where(r => string.IsNullOrWhiteSpace(r.NativeLanguageTerm) && !string.IsNullOrWhiteSpace(r.TargetLanguageTerm)).ToList();
        if (singleColumnRows.Any())
        {
            _logger.LogInformation("Detected {Count} rows with missing native terms. Attempting AI translation...", singleColumnRows.Count);
            try
            {
                await TranslateMissingNativeTermsAsync(singleColumnRows, request.TargetLanguage, request.NativeLanguage, ct);
                // Mark AI-translated rows
                foreach (var row in singleColumnRows.Where(r => !string.IsNullOrWhiteSpace(r.NativeLanguageTerm)))
                {
                    row.IsAiTranslated = true;
                    if (row.Status == RowStatus.Warning && row.Error?.Contains("missing") == true)
                    {
                        row.Status = RowStatus.Ok;
                        row.Error = null;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AI translation failed for single-column import");
                warnings.Add($"AI translation failed: {ex.Message}. Please provide translations manually.");
                // Keep rows as warnings — user can manually fill in translations
            }
        }

        // Detect format description
        var detectedFormat = formatType switch
        {
            "TSV" => "Tab-delimited (TSV)",
            "CSV" => "Comma-delimited (CSV)",
            "Pipe" => "Pipe-delimited",
            "JSON" => "JSON",
            "FreeText" => "Free-form text (AI-extracted)",
            _ => "Unknown"
        };

        var detectedContentType = new ContentTypeDetectionResult
        {
            ContentType = effectiveContentType,
            Confidence = classification?.Confidence ?? 1.0f,
            Note = request.ContentType == ContentType.Auto
                ? $"Auto-detected as vocabulary ({classification?.Confidence:P0})"
                : "Explicitly set by user"
        };

        return new ContentImportPreview
        {
            Rows = rows,
            DetectedFormat = detectedFormat,
            DetectedContentType = detectedContentType,
            Classification = classification,
            Warnings = warnings,
            SourceText = content
        };
    }

    private (string formatType, char? delimiter) DetectFormat(string content, char? delimiterOverride, string? formatHint)
    {
        // If delimiter is explicitly provided, use it
        if (delimiterOverride.HasValue)
        {
            return (delimiterOverride.Value switch
            {
                '\t' => "TSV",
                ',' => "CSV",
                '|' => "Pipe",
                _ => "CSV"
            }, delimiterOverride.Value);
        }

        // Try JSON first (most specific)
        if (content.TrimStart().StartsWith("[") || content.TrimStart().StartsWith("{"))
        {
            try
            {
                using var doc = JsonDocument.Parse(content);
                return ("JSON", null);
            }
            catch (JsonException)
            {
                // Not JSON: delimiter detection follows.
            }
        }

        // Delimiter detection: count occurrences of comma, tab, pipe per line
        var lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Take(10).ToList();
        if (lines.Count == 0)
        {
            return ("FreeText", null);
        }

        // Count delimiter occurrences per line
        var commaCount = new List<int>();
        var tabCount = new List<int>();
        var pipeCount = new List<int>();

        foreach (var line in lines)
        {
            commaCount.Add(CountDelimiterOccurrences(line, ','));
            tabCount.Add(CountDelimiterOccurrences(line, '\t'));
            pipeCount.Add(CountDelimiterOccurrences(line, '|'));
        }

        // Check for consistency (same count across at least 60% of lines)
        var commaConsistent = IsConsistent(commaCount);
        var tabConsistent = IsConsistent(tabCount);
        var pipeConsistent = IsConsistent(pipeCount);

        // Prefer tab, then pipe, then comma (comma is most ambiguous)
        if (tabConsistent && tabCount.Any(c => c > 0))
        {
            return ("TSV", '\t');
        }
        if (pipeConsistent && pipeCount.Any(c => c > 0))
        {
            return ("Pipe", '|');
        }
        if (commaConsistent && commaCount.Any(c => c > 0))
        {
            return ("CSV", ',');
        }

        // No clear delimiter found — fall back to free-text AI extraction
        return ("FreeText", null);
    }

    private int CountDelimiterOccurrences(string line, char delimiter)
    {
        if (delimiter == ',')
        {
            // Simple CSV quote handling: don't count commas inside quotes
            int count = 0;
            bool inQuotes = false;
            foreach (char c in line)
            {
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (c == ',' && !inQuotes)
                {
                    count++;
                }
            }
            return count;
        }
        else
        {
            return line.Count(c => c == delimiter);
        }
    }

    private bool IsConsistent(List<int> counts)
    {
        if (counts.Count == 0)
            return false;

        // Get the most common count
        var grouped = counts.GroupBy(c => c).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (grouped == null || grouped.Key == 0)
            return false;

        // At least 60% of lines must have the same count
        return (double)grouped.Count() / counts.Count >= 0.6;
    }

    private List<ImportRow> ParseDelimitedContent(string content, char delimiter, bool hasHeaderRow)
    {
        var rows = new List<ImportRow>();
        var lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        // Skip header row if requested
        var dataLines = hasHeaderRow && lines.Length > 0
            ? lines.Skip(1).ToArray()
            : lines;

        for (int i = 0; i < dataLines.Length; i++)
        {
            var line = dataLines[i];
            var rowNumber = i + 1 + (hasHeaderRow ? 1 : 0); // Account for header in row numbering
            var parts = SplitLine(line, delimiter);

            if (parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0]))
            {
                // Skip empty rows
                continue;
            }

            string? targetTerm = parts.Length > 0 ? parts[0].Trim() : null;
            string? nativeTerm = parts.Length > 1 ? parts[1].Trim() : null;

            var rowStatus = RowStatus.Ok;
            string? error = null;

            if (string.IsNullOrEmpty(targetTerm))
            {
                rowStatus = RowStatus.Error;
                error = "Target language term is required.";
            }
            else if (string.IsNullOrEmpty(nativeTerm))
            {
                // Single-column case: AI translation will fill this in
                rowStatus = RowStatus.Warning;
                error = "Native language term missing (will use AI translation).";
            }

            rows.Add(new ImportRow
            {
                RowNumber = rowNumber,
                TargetLanguageTerm = targetTerm,
                NativeLanguageTerm = nativeTerm,
                Status = rowStatus,
                Error = error,
                IsSelected = rowStatus != RowStatus.Error, // Auto-deselect error rows
                LexicalUnitType = ResolveLexicalUnitType(LexicalUnitType.Word, targetTerm)
            });
        }

        return rows;
    }

    private string[] SplitLine(string line, char delimiter)
    {
        if (delimiter == ',')
        {
            // Simple CSV quote handling
            var parts = new List<string>();
            var currentPart = new System.Text.StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];

                if (c == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (c == ',' && !inQuotes)
                {
                    parts.Add(currentPart.ToString().Trim('"'));
                    currentPart.Clear();
                }
                else
                {
                    currentPart.Append(c);
                }
            }

            parts.Add(currentPart.ToString().Trim('"'));
            return parts.ToArray();
        }
        else
        {
            return line.Split(delimiter);
        }
    }

    private List<ImportRow> ParseJsonContent(string content, bool hasHeaderRow)
    {
        var rows = new List<ImportRow>();

        try
        {
            using var doc = JsonDocument.Parse(content);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Array)
            {
                int rowNumber = 0;
                foreach (var item in root.EnumerateArray())
                {
                    rowNumber++;

                    // Skip first item if it's a header indicator
                    if (hasHeaderRow && rowNumber == 1)
                        continue;

                    string? targetTerm = null;
                    string? nativeTerm = null;

                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        // JSON object: { "target": "...", "native": "..." }
                        // Try common property names
                        if (item.TryGetProperty("target", out var targetProp))
                            targetTerm = targetProp.GetString();
                        else if (item.TryGetProperty("targetLanguageTerm", out targetProp))
                            targetTerm = targetProp.GetString();
                        else if (item.TryGetProperty("korean", out targetProp))
                            targetTerm = targetProp.GetString();
                        else if (item.TryGetProperty("term", out targetProp))
                            targetTerm = targetProp.GetString();

                        if (item.TryGetProperty("native", out var nativeProp))
                            nativeTerm = nativeProp.GetString();
                        else if (item.TryGetProperty("nativeLanguageTerm", out nativeProp))
                            nativeTerm = nativeProp.GetString();
                        else if (item.TryGetProperty("english", out nativeProp))
                            nativeTerm = nativeProp.GetString();
                        else if (item.TryGetProperty("translation", out nativeProp))
                            nativeTerm = nativeProp.GetString();
                        else if (item.TryGetProperty("definition", out nativeProp))
                            nativeTerm = nativeProp.GetString();
                    }
                    else if (item.ValueKind == JsonValueKind.Array)
                    {
                        // JSON array: ["target", "native"]
                        var arr = item.EnumerateArray().ToArray();
                        if (arr.Length > 0)
                            targetTerm = arr[0].GetString();
                        if (arr.Length > 1)
                            nativeTerm = arr[1].GetString();
                    }

                    var rowStatus = RowStatus.Ok;
                    string? error = null;

                    if (string.IsNullOrEmpty(targetTerm))
                    {
                        rowStatus = RowStatus.Error;
                        error = "Target language term is required.";
                    }
                    else if (string.IsNullOrEmpty(nativeTerm))
                    {
                        rowStatus = RowStatus.Warning;
                        error = "Native language term missing (will use AI translation).";
                    }

                    rows.Add(new ImportRow
                    {
                        RowNumber = rowNumber,
                        TargetLanguageTerm = targetTerm,
                        NativeLanguageTerm = nativeTerm,
                        Status = rowStatus,
                        Error = error,
                        IsSelected = rowStatus != RowStatus.Error
                    });
                }
            }
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse JSON content");
            rows.Add(new ImportRow
            {
                RowNumber = 1,
                Status = RowStatus.Error,
                Error = $"Invalid JSON format: {ex.Message}"
            });
        }

        return rows;
    }

    private async Task<List<ImportRow>> ParseFreeTextContentAsync(string content, string targetLanguage, string nativeLanguage, string? formatHint, CancellationToken ct)
    {
        _logger.LogInformation("Extracting vocabulary from free-form text via AI ({Length} chars)...", content.Length);

        // Load Scriban template
        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("FreeTextToVocab.scriban-txt");
        using var reader = new StreamReader(templateStream);
        var templateContent = await reader.ReadToEndAsync(ct);
        var scribanTemplate = Template.Parse(templateContent);

        // Render prompt
        var prompt = scribanTemplate.Render(new
        {
            source_text = content,
            target_language = targetLanguage,
            native_language = nativeLanguage,
            format_hint = formatHint
        });

        // Call AI
        var response = await _aiService.SendPrompt<FreeTextVocabularyExtractionResponse>(prompt);

        if (response == null || response.Vocabulary == null || !response.Vocabulary.Any())
        {
            _logger.LogWarning("AI returned no vocabulary from free text");
            return new List<ImportRow>
            {
                new ImportRow
                {
                    RowNumber = 1,
                    Status = RowStatus.Warning,
                    Error = "No vocabulary extracted. Check language settings or provide structured data.",
                    IsSelected = false
                }
            };
        }

        // Convert to ImportRows with confidence mapping
        var rows = new List<ImportRow>();
        for (int i = 0; i < response.Vocabulary.Count; i++)
        {
            var item = response.Vocabulary[i];
            var status = item.Confidence.ToLowerInvariant() switch
            {
                "high" => RowStatus.Ok,
                "medium" => RowStatus.Warning,
                "low" => RowStatus.Error,
                _ => RowStatus.Warning
            };

            var error = status != RowStatus.Ok
                ? $"Confidence: {item.Confidence}" + (string.IsNullOrWhiteSpace(item.Notes) ? "" : $" — {item.Notes}")
                : null;

            rows.Add(new ImportRow
            {
                RowNumber = i + 1,
                TargetLanguageTerm = item.TargetLanguageTerm,
                NativeLanguageTerm = item.NativeLanguageTerm,
                SourceSentence = item.ExampleSentence,
                SourceSentenceTranslation = item.ExampleSentenceTranslation,
                Status = status,
                Error = error,
                IsSelected = status != RowStatus.Error, // Auto-deselect low-confidence rows
                IsAiTranslated = true, // Free-text extractions are always AI-generated
                LexicalUnitType = ResolveLexicalUnitType(item.LexicalUnitType, item.TargetLanguageTerm)
            });
        }

        _logger.LogInformation("Extracted {Count} vocabulary items from free text", rows.Count);
        return rows;
    }

    /// <inheritdoc/>
    public async Task<ContentImportPreview> ParseSharedTextAsync(string text, string targetLanguage, string nativeLanguage, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            _logger.LogWarning("ParseSharedTextAsync called with empty text — returning empty preview.");
            return new ContentImportPreview
            {
                Rows = Array.Empty<ImportRow>(),
                DetectedFormat = "Shared text",
                SourceText = text ?? string.Empty,
                DetectedContentType = new ContentTypeDetectionResult { ContentType = ContentType.Vocabulary, Confidence = 1f }
            };
        }

        _logger.LogInformation("ParseSharedTextAsync: extracting vocab from shared text ({Length} chars) via AI...", text.Length);

        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("ShareTextToVocab.scriban-txt");
        using var reader = new StreamReader(templateStream);
        var templateContent = await reader.ReadToEndAsync(ct);
        var scribanTemplate = Template.Parse(templateContent);

        var prompt = scribanTemplate.Render(new
        {
            source_text = text,
            target_language = targetLanguage,
            native_language = nativeLanguage
        });

        var response = await _aiService.SendPrompt<FreeTextVocabularyExtractionResponse>(prompt);

        if (response == null || response.Vocabulary == null || !response.Vocabulary.Any())
        {
            _logger.LogWarning("ParseSharedTextAsync: AI returned no vocabulary items.");
            return new ContentImportPreview
            {
                Rows = Array.Empty<ImportRow>(),
                DetectedFormat = "Shared text",
                SourceText = text,
                DetectedContentType = new ContentTypeDetectionResult { ContentType = ContentType.Vocabulary, Confidence = 1f }
            };
        }

        var rows = new List<ImportRow>();
        for (int i = 0; i < response.Vocabulary.Count; i++)
        {
            var item = response.Vocabulary[i];
            var status = item.Confidence.ToLowerInvariant() switch
            {
                "high" => RowStatus.Ok,
                "medium" => RowStatus.Warning,
                "low" => RowStatus.Error,
                _ => RowStatus.Warning
            };

            var error = status != RowStatus.Ok
                ? $"Confidence: {item.Confidence}" + (string.IsNullOrWhiteSpace(item.Notes) ? "" : $" — {item.Notes}")
                : null;

            rows.Add(new ImportRow
            {
                RowNumber = i + 1,
                TargetLanguageTerm = item.TargetLanguageTerm,
                ParsedTargetLanguageTerm = item.TargetLanguageTerm,
                NativeLanguageTerm = item.NativeLanguageTerm,
                SourceSentence = item.ExampleSentence,
                SourceSentenceTranslation = item.ExampleSentenceTranslation,
                Status = status,
                Error = error,
                IsSelected = status != RowStatus.Error,
                IsAiTranslated = true,
                LexicalUnitType = ResolveLexicalUnitType(item.LexicalUnitType, item.TargetLanguageTerm)
            });
        }

        _logger.LogInformation("ParseSharedTextAsync: extracted {Count} vocabulary items (whole-input + constituents).", rows.Count);

        return new ContentImportPreview
        {
            Rows = rows.AsReadOnly(),
            DetectedFormat = "Shared text",
            SourceText = text,
            DetectedContentType = new ContentTypeDetectionResult { ContentType = ContentType.Vocabulary, Confidence = 1f }
        };
    }

    private async Task TranslateMissingNativeTermsAsync(List<ImportRow> rows, string targetLanguage, string nativeLanguage, CancellationToken ct)
    {
        var termsToTranslate = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.TargetLanguageTerm))
            .Select(r => r.TargetLanguageTerm!)
            .ToList();

        if (!termsToTranslate.Any())
            return;

        _logger.LogInformation("Translating {Count} terms via AI...", termsToTranslate.Count);

        // Load Scriban template
        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("TranslateMissingNativeTerms.scriban-txt");
        using var reader = new StreamReader(templateStream);
        var templateContent = await reader.ReadToEndAsync();
        var scribanTemplate = Template.Parse(templateContent);

        // Render prompt
        var prompt = scribanTemplate.Render(new
        {
            terms = termsToTranslate,
            target_language = targetLanguage,
            native_language = nativeLanguage
        });

        // Call AI
        var response = await _aiService.SendPrompt<BulkTranslationResponse>(prompt);

        if (response == null || response.Translations == null || !response.Translations.Any())
        {
            _logger.LogWarning("AI returned no translations");
            return;
        }

        // Map translations back to rows
        var translationDict = response.Translations.ToDictionary(t => t.TargetLanguageTerm, t => t.NativeLanguageTerm, StringComparer.Ordinal);

        foreach (var row in rows)
        {
            if (!string.IsNullOrWhiteSpace(row.TargetLanguageTerm) && translationDict.TryGetValue(row.TargetLanguageTerm, out var translation))
            {
                if (translation != "[unknown]")
                {
                    row.NativeLanguageTerm = translation;
                }
                else
                {
                    row.Status = RowStatus.Error;
                    row.Error = "AI could not translate this term.";
                }
            }
        }

        _logger.LogInformation("Translation complete: {Count} terms filled", translationDict.Count(kv => kv.Value != "[unknown]"));
    }

    public async Task<ContentClassificationResult> ClassifyContentAsync(string content, string? formatHint, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Content cannot be empty.", nameof(content));

        // Cap the content sent to AI for classification (first 5KB is enough for signals)
        var classificationSample = content.Length > 5_000 ? content[..5_000] : content;

        try
        {
            // Load Scriban template
            using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("ClassifyImportContent.scriban-txt");
            using var reader = new StreamReader(templateStream);
            var templateContent = await reader.ReadToEndAsync(ct);
            var scribanTemplate = Template.Parse(templateContent);

            // Render prompt
            var prompt = scribanTemplate.Render(new
            {
                content = classificationSample,
                format_hint = formatHint
            });

            var response = await _aiService.SendPrompt<ContentClassificationAiResponse>(prompt);

            if (response == null)
            {
                _logger.LogWarning("AI classification returned null — defaulting to Vocabulary");
                return new ContentClassificationResult
                {
                    ContentType = ContentType.Vocabulary,
                    Confidence = 0.5f,
                    Reasoning = "AI classification failed; defaulting to Vocabulary.",
                    Signals = new List<string> { "classification_failed" }
                };
            }

            var contentType = response.Type?.ToLowerInvariant() switch
            {
                "vocabulary" => ContentType.Vocabulary,
                "phrases" => ContentType.Phrases,
                "sentences" => ContentType.Sentences,
                "transcript" => ContentType.Transcript,
                _ => ContentType.Vocabulary
            };

            return new ContentClassificationResult
            {
                ContentType = contentType,
                Confidence = Math.Clamp(response.Confidence, 0f, 1f),
                Reasoning = response.Reasoning ?? string.Empty,
                Signals = response.Signals ?? new List<string>()
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Content classification failed");
            return new ContentClassificationResult
            {
                ContentType = ContentType.Vocabulary,
                Confidence = 0.3f,
                Reasoning = $"Classification error: {ex.Message}. Defaulting to Vocabulary.",
                Signals = new List<string> { "error", ex.GetType().Name }
            };
        }
    }



    /// <summary>
    /// Extract vocabulary from transcript text using the ExtractVocabularyFromTranscript prompt.
    /// Word-biased extraction per Captain's D2 refinement.
    /// </summary>
    private async Task<List<ImportRow>> ExtractVocabularyFromTranscriptAsync(
        string transcript, string targetLanguage, string nativeLanguage, CancellationToken ct)
    {
        _logger.LogInformation("Extracting vocabulary from transcript via AI ({Length} chars)...", transcript.Length);

        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("ExtractVocabularyFromTranscript.scriban-txt");
        using var reader = new StreamReader(templateStream);
        var templateContent = await reader.ReadToEndAsync();
        var scribanTemplate = Template.Parse(templateContent);

        var prompt = await scribanTemplate.RenderAsync(new
        {
            native_language = nativeLanguage,
            target_language = targetLanguage,
            video_title = (string?)null,
            channel_name = (string?)null,
            transcript = transcript,
            existing_terms = new List<string>(),
            max_words = 50,
            proficiency_level = (string?)null
        });

        var result = await _aiService.SendPrompt<VocabularyExtractionResponse>(prompt);

        if (result?.Vocabulary == null || !result.Vocabulary.Any())
        {
            _logger.LogWarning("AI returned no vocabulary from transcript");
            return new List<ImportRow>();
        }

        var rows = new List<ImportRow>();
        for (int i = 0; i < result.Vocabulary.Count; i++)
        {
            var item = result.Vocabulary[i];
            rows.Add(new ImportRow
            {
                RowNumber = i + 1,
                TargetLanguageTerm = item.TargetLanguageTerm,
                NativeLanguageTerm = item.NativeLanguageTerm,
                SourceSentence = item.ExampleSentence,
                SourceSentenceTranslation = item.ExampleSentenceTranslation,
                Status = RowStatus.Ok,
                IsSelected = true,
                IsAiTranslated = true,
                LexicalUnitType = ResolveLexicalUnitType(item.LexicalUnitType, item.TargetLanguageTerm)
            });
        }

        _logger.LogInformation("Extracted {Count} vocabulary items from transcript", rows.Count);
        return rows;
    }

    /// <summary>
    /// Extract vocabulary from phrase/sentence content using River's dedicated
    /// ExtractVocabularyFromPhrases prompt. Returns BOTH phrase-level entries AND
    /// constituent word entries as classified by the AI.
    /// </summary>
    private async Task<List<ImportRow>> ExtractVocabularyFromPhrasesAsync(
        string content, string targetLanguage, string nativeLanguage, CancellationToken ct)
    {
        _logger.LogInformation("Extracting vocabulary from phrases via AI ({Length} chars)...", content.Length);

        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("ExtractVocabularyFromPhrases.scriban-txt");
        using var reader = new StreamReader(templateStream);
        var templateContent = await reader.ReadToEndAsync();
        var scribanTemplate = Template.Parse(templateContent);

        var prompt = await scribanTemplate.RenderAsync(new
        {
            native_language = nativeLanguage,
            target_language = targetLanguage,
            source_text = content,
            existing_terms = new List<string>(),
            topik_level = (string?)null
        });

        var result = await _aiService.SendPrompt<FreeTextVocabularyExtractionResponse>(prompt);

        if (result?.Vocabulary == null || !result.Vocabulary.Any())
        {
            _logger.LogWarning("AI returned no vocabulary from phrase extraction");
            return new List<ImportRow>();
        }

        var rows = new List<ImportRow>();
        for (int i = 0; i < result.Vocabulary.Count; i++)
        {
            var item = result.Vocabulary[i];
            var status = item.Confidence.ToLowerInvariant() switch
            {
                "high" => RowStatus.Ok,
                "medium" => RowStatus.Warning,
                "low" => RowStatus.Error,
                _ => RowStatus.Warning
            };

            var error = status != RowStatus.Ok
                ? $"Confidence: {item.Confidence}" + (string.IsNullOrWhiteSpace(item.Notes) ? "" : $" - {item.Notes}")
                : null;

            rows.Add(new ImportRow
            {
                RowNumber = i + 1,
                TargetLanguageTerm = item.TargetLanguageTerm,
                NativeLanguageTerm = item.NativeLanguageTerm,
                SourceSentence = item.ExampleSentence,
                SourceSentenceTranslation = item.ExampleSentenceTranslation,
                Status = status,
                Error = error,
                IsSelected = status != RowStatus.Error,
                IsAiTranslated = true,
                LexicalUnitType = ResolveLexicalUnitType(item.LexicalUnitType, item.TargetLanguageTerm)
            });
        }

        _logger.LogInformation("Extracted {Count} vocabulary items from phrases (phrase + word entries)", rows.Count);
        return rows;
    }

    /// <summary>
    /// Extract vocabulary from sentence content using the Sentences-specific AI prompt.
    /// Passes harvest flags to the Scriban template so the AI knows which entry types to produce.
    /// </summary>
    private async Task<List<ImportRow>> ExtractVocabularyFromSentencesAsync(
        string content, string targetLanguage, string nativeLanguage,
        bool harvestSentences, bool harvestPhrases, bool harvestWords,
        CancellationToken ct)
    {
        _logger.LogInformation("Extracting vocabulary from sentences via AI ({Length} chars)...", content.Length);

        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("ExtractVocabularyFromSentences.scriban-txt");
        using var reader = new StreamReader(templateStream);
        var templateContent = await reader.ReadToEndAsync();
        var scribanTemplate = Template.Parse(templateContent);

        var prompt = await scribanTemplate.RenderAsync(new
        {
            native_language = nativeLanguage,
            target_language = targetLanguage,
            source_text = content,
            existing_terms = new List<string>(),
            topik_level = (string?)null,
            harvest_sentences = harvestSentences,
            harvest_phrases = harvestPhrases,
            harvest_words = harvestWords
        });

        var result = await _aiService.SendPrompt<FreeTextVocabularyExtractionResponse>(prompt);

        if (result?.Vocabulary == null || !result.Vocabulary.Any())
        {
            _logger.LogWarning("AI returned no vocabulary from sentence extraction");
            return new List<ImportRow>();
        }

        var rows = new List<ImportRow>();
        for (int i = 0; i < result.Vocabulary.Count; i++)
        {
            var item = result.Vocabulary[i];
            var status = item.Confidence.ToLowerInvariant() switch
            {
                "high" => RowStatus.Ok,
                "medium" => RowStatus.Warning,
                "low" => RowStatus.Error,
                _ => RowStatus.Warning
            };

            var error = status != RowStatus.Ok
                ? $"Confidence: {item.Confidence}" + (string.IsNullOrWhiteSpace(item.Notes) ? "" : $" - {item.Notes}")
                : null;

            rows.Add(new ImportRow
            {
                RowNumber = i + 1,
                TargetLanguageTerm = item.TargetLanguageTerm,
                NativeLanguageTerm = item.NativeLanguageTerm,
                SourceSentence = item.ExampleSentence,
                SourceSentenceTranslation = item.ExampleSentenceTranslation,
                Status = status,
                Error = error,
                IsSelected = status != RowStatus.Error,
                IsAiTranslated = true,
                LexicalUnitType = ResolveLexicalUnitType(item.LexicalUnitType, item.TargetLanguageTerm)
            });
        }

        _logger.LogInformation("Extracted {Count} vocabulary items from sentences (sentence + phrase + word entries)", rows.Count);
        return rows;
    }

    /// <summary>
    /// Filter rows by harvest flags. Removes entries that don't match the requested harvest types.
    /// </summary>
    /// <summary>
    /// Resolve LexicalUnitType with a defensive space-based heuristic fallback.
    /// If the AI/caller classified as Phrase or Sentence AND the term is multi-token,
    /// trust the classification. Single-token terms are always Word regardless of hint.
    /// Captain's directive: user's content type is the strongest signal for multi-token terms.
    /// </summary>
    private static LexicalUnitType ResolveLexicalUnitType(LexicalUnitType aiClassification, string? targetTerm)
    {
        if (string.IsNullOrWhiteSpace(targetTerm))
            return aiClassification == LexicalUnitType.Unknown ? LexicalUnitType.Word : aiClassification;

        var trimmed = targetTerm.Trim();
        var hasWhitespace = trimmed.Contains(' ');

        // Single-token terms are always Word, regardless of caller hint.
        if (!hasWhitespace)
            return LexicalUnitType.Word;

        // Multi-token: trust Phrase/Sentence/Idiom classification from caller or AI.
        if (aiClassification == LexicalUnitType.Phrase || aiClassification == LexicalUnitType.Sentence
            || aiClassification == LexicalUnitType.Idiom)
            return aiClassification;

        // Multi-token term with Word/Unknown hint: use terminal punctuation heuristic.
        var lastChar = trimmed[^1];
        var isSentenceTerminal = lastChar is '.' or '!' or '?' or '。' or '！' or '？';

        if (isSentenceTerminal)
            return LexicalUnitType.Sentence;

        return LexicalUnitType.Phrase;
    }

    private static List<ImportRow> FilterRowsByHarvestFlags(
        List<ImportRow> rows, bool harvestWords, bool harvestPhrases,
        bool harvestSentences = false)
    {
        // Legacy callers pass only words+phrases; treat harvestSentences=false as "include
        // sentences under the harvestPhrases umbrella" for backward compatibility.
        if (harvestWords && harvestPhrases && !harvestSentences)
            return rows; // Harvest both — no filtering needed

        if (harvestWords && harvestPhrases && harvestSentences)
            return rows; // All three — no filtering needed

        return rows.Where(r =>
        {
            var type = r.LexicalUnitType;
            if (harvestWords && (type == LexicalUnitType.Word || type == LexicalUnitType.Unknown))
                return true;
            if (harvestPhrases && (type == LexicalUnitType.Phrase || type == LexicalUnitType.Idiom))
                return true;
            if (harvestSentences && type == LexicalUnitType.Sentence)
                return true;
            // Backward compat: when HarvestSentences is not explicitly set,
            // Sentence entries ride along with HarvestPhrases.
            if (!harvestSentences && harvestPhrases && type == LexicalUnitType.Sentence)
                return true;
            return false;
        }).ToList();
    }

    public async Task EnrichPreviewWithDuplicateInfoAsync(ContentImportPreview preview, CancellationToken ct = default)
    {
        if (preview == null) throw new ArgumentNullException(nameof(preview));
        if (preview.Rows.Count == 0) return;

        // Collect all non-empty, normalized target terms from the preview in one pass
        var termsByRow = new List<(ImportRow Row, string NormalizedTerm)>();
        var uniqueTerms = new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in preview.Rows)
        {
            var normalized = NormalizeTargetTerm(row.TargetLanguageTerm);
            if (string.IsNullOrEmpty(normalized)) continue;

            termsByRow.Add((row, normalized));
            uniqueTerms.Add(normalized);
        }

        if (uniqueTerms.Count == 0) return;

        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("Duplicate enrichment called without an active user — leaving rows unmarked to prevent cross-tenant lookup.");
            return;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var existingWords = await (
                from mapping in db.ResourceVocabularyMappings.AsNoTracking()
                join resource in db.LearningResources.AsNoTracking() on mapping.ResourceId equals resource.Id
                join word in db.VocabularyWords.AsNoTracking() on mapping.VocabularyWordId equals word.Id
                // Only the learner's own words (the one ownership rule).
                where resource.UserProfileId == userId && word.UserProfileId == userId
                select word)
            .Distinct()
            .ToListAsync(ct);

        var existingTermSet = new HashSet<string>(
            existingWords
                .Select(word => NormalizeTargetTerm(word.TargetLanguageTerm))
                .Where(term => uniqueTerms.Contains(term)),
            StringComparer.Ordinal);

        _logger.LogDebug("Duplicate enrichment: {PreviewTerms} unique terms, {ExistingMatches} existing in DB",
            uniqueTerms.Count, existingTermSet.Count);

        // Also detect intra-batch duplicates (same term appears multiple times in the preview)
        var seenInBatch = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (row, normalizedTerm) in termsByRow)
        {
            if (existingTermSet.Contains(normalizedTerm))
            {
                row.IsDuplicate = true;
                row.DuplicateReason = "AlreadyInVocabulary";
            }
            else if (!seenInBatch.Add(normalizedTerm))
            {
                // Second+ occurrence of the same term within this preview batch
                row.IsDuplicate = true;
                row.DuplicateReason = "DuplicateWithinBatch";
            }
            else
            {
                row.IsDuplicate = false;
                row.DuplicateReason = null;
            }
        }
    }

    public async Task<ContentImportResult> CommitImportAsync(ContentImportCommit commit, CancellationToken ct = default)
    {
        if (commit == null)
            throw new ArgumentNullException(nameof(commit));
        if (commit.Preview == null)
            throw new ArgumentNullException(nameof(commit.Preview));
        if (commit.Target == null)
            throw new ArgumentNullException(nameof(commit.Target));

        ct.ThrowIfCancellationRequested();

        // Validate harvest checkboxes — at least one must be true
        if (!commit.HarvestTranscript && !commit.HarvestPhrases && !commit.HarvestWords && !commit.HarvestSentences)
        {
            throw new ArgumentException("At least one harvest option must be selected (Transcript, Sentences, Phrases, or Words).", nameof(commit));
        }

        // BUG-2 fix: If the UI didn't set TranscriptText explicitly, fall back to
        // the SourceText that round-tripped through the preview.
        var transcriptText = !string.IsNullOrEmpty(commit.TranscriptText)
            ? commit.TranscriptText
            : commit.Preview?.SourceText;

        // BUG-1 fix: Resolve the active user so imported resources are scoped correctly.
        // Matches the pattern in LearningResourceRepository.SaveAsync (ActiveUserId from prefs).
        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("CommitImportAsync called without an active user — refusing import to prevent orphaned or cross-tenant data changes.");
            throw new InvalidOperationException("Cannot import content without an active user profile.");
        }

        // Chosen once, outside the retried unit (B76): every attempt builds the same resource and
        // links, so a commit whose acknowledgement was lost is recognized by them (verifySucceeded
        // below) instead of being written a second time.
        var newResourceId = Guid.NewGuid().ToString();
        var selectedRows = commit.Preview.Rows.Where(r => r.IsSelected && r.Status != RowStatus.Error).ToList();
        var mappingIds = selectedRows.Select(_ => Guid.NewGuid().ToString()).ToArray();

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var exampleSentenceRepository = scope.ServiceProvider.GetRequiredService<ExampleSentenceRepository>();
        ContentImportResult result;
        try
        {
            // The transaction belongs to the execution strategy: the Aspire Npgsql registration
            // (web, API) installs NpgsqlRetryingExecutionStrategy, which refuses one the code
            // begins itself, so on PostgreSQL every import failed at BeginTransactionAsync (B75).
            // Each attempt starts from the database and from empty results.
            result = await RetryableTransaction.ExecuteAsync(db, async token =>
            {
                var warnings = new List<string>(commit.Preview.Warnings);
                var items = new List<ContentImportItemResult>();
                int createdCount = 0;
                int skippedCount = 0;
                int updatedCount = 0;
                int failedCount = 0;
                bool isNewResource = false;

                // Step 1: Get or create the target resource
                LearningResource targetResource;

                if (commit.Target.Mode == ImportTargetMode.Existing)
                {
                    if (string.IsNullOrEmpty(commit.Target.ExistingResourceId))
                        throw new ArgumentException("ExistingResourceId is required when Mode is Existing.", nameof(commit.Target));

                    targetResource = await db.LearningResources
                        .Include(r => r.VocabularyMappings)
                        .FirstOrDefaultAsync(r => r.Id == commit.Target.ExistingResourceId && r.UserProfileId == userId, token);

                    if (targetResource == null)
                        throw new InvalidOperationException($"Resource with ID {commit.Target.ExistingResourceId} was not found for the active user.");

                    // If transcript harvest requested, store/overwrite transcript on existing resource
                    if (commit.HarvestTranscript && !string.IsNullOrEmpty(transcriptText))
                    {
                        targetResource.Transcript = transcriptText;
                        targetResource.MediaType = "Transcript";
                    }

                    _logger.LogInformation("Appending vocabulary to existing resource: {ResourceId} ({Title})",
                        targetResource.Id, targetResource.Title);
                }
                else // ImportTargetMode.New
                {
                    if (string.IsNullOrEmpty(commit.Target.NewResourceTitle))
                        throw new ArgumentException("NewResourceTitle is required when Mode is New.", nameof(commit.Target));

                    // Determine MediaType based on harvest checkboxes
                    var mediaType = commit.HarvestTranscript ? "Transcript" : "Vocabulary List";

                    targetResource = new LearningResource
                    {
                        Id = newResourceId,
                        Title = commit.Target.NewResourceTitle,
                        Description = commit.Target.NewResourceDescription ?? string.Empty,
                        MediaType = mediaType,
                        Transcript = commit.HarvestTranscript ? transcriptText : null,
                        Language = commit.Target.TargetLanguage,
                        Tags = "imported",
                        IsSmartResource = false,
                        UserProfileId = userId,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow,
                        VocabularyMappings = new List<ResourceVocabularyMapping>()
                    };

                    db.LearningResources.Add(targetResource);
                    isNewResource = true;
                    // ID is set via Guid.NewGuid().ToString() above — no DB save needed yet.
                    // EF will persist the resource + vocab + mappings atomically at line 1631.

                    _logger.LogInformation("Created new resource: {ResourceId} ({Title})", targetResource.Id, targetResource.Title);
                }

                var effectiveTargetLanguage = string.IsNullOrWhiteSpace(targetResource.Language)
                    ? commit.Target.TargetLanguage
                    : targetResource.Language;

                // Step 2: Get existing mappings for this resource to prevent duplicates
                var existingMappingWordIds = new HashSet<string>(
                    targetResource.VocabularyMappings.Select(m => m.VocabularyWordId),
                    StringComparer.Ordinal);

                var existingUserWords = string.IsNullOrEmpty(userId)
                    ? new List<VocabularyWord>()
                    : await (
                        from mapping in db.ResourceVocabularyMappings
                        join resource in db.LearningResources on mapping.ResourceId equals resource.Id
                        join word in db.VocabularyWords on mapping.VocabularyWordId equals word.Id
                        // Reuse only the learner's own words (the one ownership rule); any other
                        // term becomes a new word recorded to them.
                        where resource.UserProfileId == userId && word.UserProfileId == userId
                        select word)
                        .Distinct()
                        .ToListAsync(token);
                var existingUserWordIds = existingUserWords.Select(word => word.Id).ToList();
                var sharedUserWordIds = existingUserWordIds.Count == 0
                    ? new HashSet<string>(StringComparer.Ordinal)
                    : new HashSet<string>(
                        await (
                            from mapping in db.ResourceVocabularyMappings
                            join resource in db.LearningResources on mapping.ResourceId equals resource.Id
                            where existingUserWordIds.Contains(mapping.VocabularyWordId) && resource.UserProfileId != userId
                            select mapping.VocabularyWordId)
                        .Distinct()
                        .ToListAsync(token),
                        StringComparer.Ordinal);
                var phraseLinkedExistingWordIds = new HashSet<string>(StringComparer.Ordinal);
                if (existingUserWordIds.Count > 0)
                {
                    var otherUserProgressWordIds = await db.VocabularyProgresses
                        .Where(p => existingUserWordIds.Contains(p.VocabularyWordId) && p.UserId != userId)
                        .Select(p => p.VocabularyWordId)
                        .Distinct()
                        .ToListAsync(token);
                    sharedUserWordIds.UnionWith(otherUserProgressWordIds);

                    var otherUserPairWords = await db.MinimalPairs
                        .Where(p => p.UserId != userId && (existingUserWordIds.Contains(p.VocabularyWordAId) || existingUserWordIds.Contains(p.VocabularyWordBId)))
                        .Select(p => new { p.VocabularyWordAId, p.VocabularyWordBId })
                        .ToListAsync(token);
                    foreach (var pair in otherUserPairWords)
                    {
                        if (existingUserWordIds.Contains(pair.VocabularyWordAId))
                            sharedUserWordIds.Add(pair.VocabularyWordAId);
                        if (existingUserWordIds.Contains(pair.VocabularyWordBId))
                            sharedUserWordIds.Add(pair.VocabularyWordBId);
                    }

                    var otherUserAttemptWords = await db.MinimalPairAttempts
                        .Where(a => a.UserId != userId && (existingUserWordIds.Contains(a.PromptWordId) || existingUserWordIds.Contains(a.SelectedWordId)))
                        .Select(a => new { a.PromptWordId, a.SelectedWordId })
                        .ToListAsync(token);
                    foreach (var attempt in otherUserAttemptWords)
                    {
                        if (existingUserWordIds.Contains(attempt.PromptWordId))
                            sharedUserWordIds.Add(attempt.PromptWordId);
                        if (existingUserWordIds.Contains(attempt.SelectedWordId))
                            sharedUserWordIds.Add(attempt.SelectedWordId);
                    }

                    var phraseConstituentWords = await db.PhraseConstituents
                        .Where(pc => existingUserWordIds.Contains(pc.PhraseWordId) || (pc.ConstituentWordId != null && existingUserWordIds.Contains(pc.ConstituentWordId)))
                        .Select(pc => new { pc.PhraseWordId, pc.ConstituentWordId })
                        .ToListAsync(token);
                    foreach (var phraseConstituent in phraseConstituentWords)
                    {
                        if (existingUserWordIds.Contains(phraseConstituent.PhraseWordId))
                            phraseLinkedExistingWordIds.Add(phraseConstituent.PhraseWordId);
                        if (phraseConstituent.ConstituentWordId != null && existingUserWordIds.Contains(phraseConstituent.ConstituentWordId))
                            phraseLinkedExistingWordIds.Add(phraseConstituent.ConstituentWordId);
                    }

                    var exampleReferences = await db.ExampleSentences
                        .Where(example => existingUserWordIds.Contains(example.VocabularyWordId))
                        .Select(example => new { example.VocabularyWordId, example.LearningResourceId })
                        .ToListAsync(token);
                    var exampleResourceIds = exampleReferences
                        .Select(example => example.LearningResourceId)
                        .Where(id => id != null)
                        .Distinct(StringComparer.Ordinal)
                        .ToList();
                    var exampleResourceOwners = exampleResourceIds.Count == 0
                        ? new Dictionary<string, string?>(StringComparer.Ordinal)
                        : await db.LearningResources
                            .Where(resource => exampleResourceIds.Contains(resource.Id))
                            .ToDictionaryAsync(resource => resource.Id, resource => resource.UserProfileId, StringComparer.Ordinal, token);
                    foreach (var example in exampleReferences)
                    {
                        if (example.LearningResourceId == null ||
                            !exampleResourceOwners.TryGetValue(example.LearningResourceId, out var ownerId) ||
                            ownerId != userId)
                        {
                            sharedUserWordIds.Add(example.VocabularyWordId);
                        }
                    }
                }
                var existingUserWordsByImportKey = existingUserWords
                    .GroupBy(word => BuildImportDedupKey(word.TargetLanguageTerm, word.Language, word.LexicalUnitType), StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

                // In-batch dedup cache: tracks words created/reused during THIS commit so that
                // subsequent rows with the same duplicate-policy target key reuse the same VocabularyWord
                // instead of querying the DB (which can't see tracked-but-unsaved entities) and
                // accidentally creating duplicates within a single import. Honors DedupMode:
                // ImportAll bypasses this cache so it can intentionally create duplicates.
                var batchWordsByImportKey = new Dictionary<string, VocabularyWord>(StringComparer.Ordinal);
                var pendingExampleRows = new List<(VocabularyWord Word, ImportRow Row)>();

                // Step 3: Process selected rows with dedup logic
                // CRITICAL: Follow the SaveResourceAsync transaction pattern from LearningResourceRepository
                // - Detach nav props
                // - Dedup check (shared duplicate policy, active-user scoped)
                // - Save words first
                // - Create mappings
                // - Single SaveChanges

                for (var rowIndex = 0; rowIndex < selectedRows.Count; rowIndex++)
                {
                    var row = selectedRows[rowIndex];
                    token.ThrowIfCancellationRequested();

                    if (string.IsNullOrEmpty(row.TargetLanguageTerm))
                    {
                        failedCount++;
                        var reason = "Target language term is empty";
                        warnings.Add($"Row {row.RowNumber}: {reason}.");
                        items.Add(new ContentImportItemResult
                        {
                            VocabularyWordId = null,
                            Lemma = string.Empty,
                            NativeLanguageTerm = row.NativeLanguageTerm ?? string.Empty,
                            Type = row.LexicalUnitType,
                            Status = ImportItemStatus.Failed,
                            Reason = reason
                        });
                        _logger.LogError("Import row failed for lemma {Lemma} (type {Type}): {Reason}",
                            string.Empty, row.LexicalUnitType, reason);
                        continue;
                    }

                    // TODO (River, Wave 2): Handle single-column imports with AI translation here
                    if (string.IsNullOrEmpty(row.NativeLanguageTerm))
                    {
                        failedCount++;
                        var reason = "Native language term is empty (AI translation not yet implemented)";
                        warnings.Add($"Row {row.RowNumber}: {reason}.");
                        items.Add(new ContentImportItemResult
                        {
                            VocabularyWordId = null,
                            Lemma = row.TargetLanguageTerm?.Trim() ?? string.Empty,
                            NativeLanguageTerm = string.Empty,
                            Type = row.LexicalUnitType,
                            Status = ImportItemStatus.Failed,
                            Reason = reason
                        });
                        _logger.LogError("Import row failed for lemma {Lemma} (type {Type}): {Reason}",
                            row.TargetLanguageTerm?.Trim(), row.LexicalUnitType, reason);
                        continue;
                    }

                    var importKey = BuildImportDedupKey(row.TargetLanguageTerm, effectiveTargetLanguage, row.LexicalUnitType);
                    var trimmedTarget = row.TargetLanguageTerm?.Trim() ?? string.Empty;

                    VocabularyWord wordToMap;

                    // First, check the in-batch cache to avoid creating duplicates for same-term rows
                    // within this single import. ImportAll mode skips the cache so duplicates can be
                    // created intentionally (matching DB query bypass behavior).
                    if (commit.DedupMode != DedupMode.ImportAll &&
                        batchWordsByImportKey.TryGetValue(importKey, out var batchWord))
                    {
                        wordToMap = batchWord;

                        if (commit.DedupMode == DedupMode.Update)
                        {
                            // Apply the latest non-empty native term so the final saved value reflects
                            // the most recent row's translation, mirroring the "last write wins" semantics
                            // a user would expect from successive Update rows for the same term.
                            var trimmedNative = row.NativeLanguageTerm?.Trim();
                            if (!string.IsNullOrEmpty(trimmedNative))
                            {
                                wordToMap.NativeLanguageTerm = trimmedNative;
                                wordToMap.UpdatedAt = DateTime.UtcNow;
                            }
                        }

                        skippedCount++;
                        items.Add(new ContentImportItemResult
                        {
                            VocabularyWordId = wordToMap.Id,
                            Lemma = trimmedTarget,
                            NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                            Type = row.LexicalUnitType,
                            Status = ImportItemStatus.Skipped,
                            Reason = "Duplicate within batch"
                        });
                        _logger.LogDebug("In-batch duplicate reused for term: {TargetTerm}", trimmedTarget);
                    }
                    else
                    {
                        existingUserWordsByImportKey.TryGetValue(importKey, out var existingWord);
                        var cacheImportedWord = true;

                    if (existingWord != null)
                    {
                        // Word already exists in database
                        switch (commit.DedupMode)
                        {
                            case DedupMode.Skip:
                                // Reuse existing word
                                wordToMap = existingWord;
                                skippedCount++;
                                items.Add(new ContentImportItemResult
                                {
                                    VocabularyWordId = existingWord.Id,
                                    Lemma = trimmedTarget,
                                    NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                                    Type = row.LexicalUnitType,
                                    Status = ImportItemStatus.Skipped,
                                    Reason = "Already exists in resource"
                                });
                                _logger.LogDebug("Skipping duplicate word: {TargetTerm}", trimmedTarget);
                                break;

                            case DedupMode.Update:
                                if (phraseLinkedExistingWordIds.Contains(existingWord.Id))
                                {
                                    wordToMap = existingWord;
                                    skippedCount++;
                                    items.Add(new ContentImportItemResult
                                    {
                                        VocabularyWordId = existingWord.Id,
                                        Lemma = trimmedTarget,
                                        NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                                        Type = row.LexicalUnitType,
                                        Status = ImportItemStatus.Skipped,
                                        Reason = "Phrase-linked entries require manual edit"
                                    });
                                    _logger.LogWarning(
                                        "Skipping update for phrase-linked word {WordId} to avoid ownerless phrase graph changes.",
                                        existingWord.Id);
                                    cacheImportedWord = false;
                                    break;
                                }

                                if (sharedUserWordIds.Contains(existingWord.Id))
                                {
                                    // Memory aids belong to the word's owner; copy them only
                                    // when the importer owns the shared original.
                                    var ownsMemoryAids = !string.IsNullOrEmpty(userId)
                                        && existingWord.UserProfileId == userId;
                                    var clonedWord = new VocabularyWord
                                    {
                                        Id = Guid.NewGuid().ToString(),
                                        UserProfileId = userId,
                                        TargetLanguageTerm = trimmedTarget,
                                        NativeLanguageTerm = row.NativeLanguageTerm?.Trim(),
                                        Lemma = existingWord.Lemma,
                                        Language = effectiveTargetLanguage,
                                        Tags = existingWord.Tags,
                                        MnemonicText = ownsMemoryAids ? existingWord.MnemonicText : null,
                                        MnemonicImageUri = ownsMemoryAids ? existingWord.MnemonicImageUri : null,
                                        AudioPronunciationUri = existingWord.AudioPronunciationUri,
                                        LexicalUnitType = NormalizeImportLexicalUnitType(row.LexicalUnitType),
                                        CreatedAt = DateTime.UtcNow,
                                        UpdatedAt = DateTime.UtcNow
                                    };
                                    db.VocabularyWords.Add(clonedWord);

                                    var activeMappingsToReplace = await (
                                            from mapping in db.ResourceVocabularyMappings
                                            join resource in db.LearningResources on mapping.ResourceId equals resource.Id
                                            where mapping.VocabularyWordId == existingWord.Id && resource.UserProfileId == userId
                                            select mapping)
                                        .ToListAsync(token);
                                    foreach (var mapping in activeMappingsToReplace)
                                    {
                                        mapping.VocabularyWordId = clonedWord.Id;
                                        if (mapping.ResourceId == targetResource.Id)
                                        {
                                            existingMappingWordIds.Remove(existingWord.Id);
                                            existingMappingWordIds.Add(clonedWord.Id);
                                        }
                                    }

                                    await ReparentActiveUserDataToCloneAsync(db, existingWord.Id, clonedWord.Id, userId, token);

                                    wordToMap = clonedWord;
                                    _logger.LogWarning(
                                        "Cloned shared word {ExistingWordId} for active user {UserId} instead of mutating cross-tenant vocabulary.",
                                        existingWord.Id, userId);
                                }
                                else
                                {
                                    // Update existing word with new native term. Safe only when the word is not mapped to another tenant.
                                    existingWord.NativeLanguageTerm = row.NativeLanguageTerm?.Trim();
                                    existingWord.Language = effectiveTargetLanguage;
                                    existingWord.UpdatedAt = DateTime.UtcNow;

                                    // Detach navigation properties to prevent cascade issues
                                    if (existingWord.LearningResources?.Any() == true)
                                    {
                                        foreach (var resource in existingWord.LearningResources)
                                        {
                                            db.Entry(resource).State = EntityState.Detached;
                                        }
                                        existingWord.LearningResources.Clear();
                                    }

                                    if (existingWord.ResourceMappings?.Any() == true)
                                    {
                                        foreach (var mapping in existingWord.ResourceMappings)
                                        {
                                            db.Entry(mapping).State = EntityState.Detached;
                                        }
                                        existingWord.ResourceMappings.Clear();
                                    }

                                    db.VocabularyWords.Update(existingWord);
                                    wordToMap = existingWord;
                                }

                                updatedCount++;
                                items.Add(new ContentImportItemResult
                                {
                                    VocabularyWordId = wordToMap.Id,
                                    Lemma = trimmedTarget,
                                    NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                                    Type = row.LexicalUnitType,
                                    Status = ImportItemStatus.Updated,
                                    Reason = null
                                });
                                _logger.LogDebug("Updating existing word for active user import: {TargetTerm}", trimmedTarget);
                                break;

                            case DedupMode.ImportAll:
                                // Import as new word even if duplicate (creates duplicate entries)
                                var newDuplicate = new VocabularyWord
                                {
                                    Id = Guid.NewGuid().ToString(),
                                    UserProfileId = string.IsNullOrEmpty(userId) ? null : userId,
                                    TargetLanguageTerm = trimmedTarget,
                                    NativeLanguageTerm = row.NativeLanguageTerm?.Trim(),
                                    Language = effectiveTargetLanguage,
                                    LexicalUnitType = row.LexicalUnitType,
                                    CreatedAt = DateTime.UtcNow,
                                    UpdatedAt = DateTime.UtcNow
                                };
                                db.VocabularyWords.Add(newDuplicate);
                                wordToMap = newDuplicate;
                                createdCount++;
                                items.Add(new ContentImportItemResult
                                {
                                    VocabularyWordId = newDuplicate.Id,
                                    Lemma = trimmedTarget,
                                    NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                                    Type = row.LexicalUnitType,
                                    Status = ImportItemStatus.Created,
                                    Reason = null
                                });
                                _logger.LogDebug("Importing duplicate word as new entry: {TargetTerm}", trimmedTarget);
                                break;

                            default:
                                throw new InvalidOperationException($"Unknown DedupMode: {commit.DedupMode}");
                        }
                    }
                    else
                    {
                        // New word — create it
                        var newWord = new VocabularyWord
                        {
                            Id = Guid.NewGuid().ToString(),
                            UserProfileId = string.IsNullOrEmpty(userId) ? null : userId,
                            TargetLanguageTerm = trimmedTarget,
                            NativeLanguageTerm = row.NativeLanguageTerm?.Trim(),
                            Language = effectiveTargetLanguage,
                            LexicalUnitType = row.LexicalUnitType,
                            CreatedAt = DateTime.UtcNow,
                            UpdatedAt = DateTime.UtcNow
                        };

                        db.VocabularyWords.Add(newWord);
                        wordToMap = newWord;
                        createdCount++;
                        items.Add(new ContentImportItemResult
                        {
                            VocabularyWordId = newWord.Id,
                            Lemma = trimmedTarget,
                            NativeLanguageTerm = row.NativeLanguageTerm?.Trim() ?? string.Empty,
                            Type = row.LexicalUnitType,
                            Status = ImportItemStatus.Created,
                            Reason = null
                        });
                        _logger.LogDebug("Creating new word: {TargetTerm}", trimmedTarget);
                    }

                        // Cache for the rest of this batch (skip ImportAll so duplicates remain intentional).
                        if (commit.DedupMode != DedupMode.ImportAll && cacheImportedWord)
                        {
                            batchWordsByImportKey[importKey] = wordToMap;
                            existingUserWordsByImportKey[importKey] = wordToMap;
                        }
                    }

                    // Step 4: Create mapping if it doesn't already exist for this resource
                    if (!existingMappingWordIds.Contains(wordToMap.Id))
                    {
                        var mapping = new ResourceVocabularyMapping
                        {
                            Id = mappingIds[rowIndex],
                            ResourceId = targetResource.Id,
                            VocabularyWordId = wordToMap.Id
                        };

                        db.ResourceVocabularyMappings.Add(mapping);
                        existingMappingWordIds.Add(wordToMap.Id); // Prevent duplicate mappings within this import
                        _logger.LogDebug("Creating mapping: Resource {ResourceId} -> Word {WordId}", targetResource.Id, wordToMap.Id);
                    }
                    else
                    {
                        _logger.LogDebug("Mapping already exists for word {WordId} in resource {ResourceId}", wordToMap.Id, targetResource.Id);
                    }

                    if (!string.IsNullOrWhiteSpace(row.SourceSentence))
                    {
                        pendingExampleRows.Add((wordToMap, row));
                    }
                }

                // Step 5: Update resource timestamp
                targetResource.UpdatedAt = DateTime.UtcNow;
                // Only call Update for existing resources — new resources are already tracked via Add
                if (!isNewResource)
                {
                    db.LearningResources.Update(targetResource);
                }

                // Step 6: Single SaveChanges for the entire transaction
                await db.SaveChangesAsync(token);

                if (pendingExampleRows.Count > 0)
                {
                    var pendingWordIds = pendingExampleRows
                        .Select(pending => pending.Word.Id)
                        .Distinct(StringComparer.Ordinal)
                        .ToList();
                    var existingExamples = await db.ExampleSentences
                        .Where(example => pendingWordIds.Contains(example.VocabularyWordId))
                        .ToListAsync(token);
                    var existingExamplesByWordId = existingExamples
                        .GroupBy(example => example.VocabularyWordId)
                        .ToDictionary(group => group.Key, group => (IReadOnlyCollection<ExampleSentence>)group.ToList());

                    // Each kept row's source sentence becomes an example on its word (the learner's,
                    // linked to the target resource), unless the word already has that sentence
                    // ("If the vocab was part of a sentence then retaining that
                    // as an example sentence on the vocab entry should occur."). Only a real
                    // target-language sentence from the pasted text is kept: an example is a quiz
                    // hint, and a line such as "사과 - apple" would show the answer
                    // (ImportExampleSentencePolicy). In Korean the sentence must contain the word,
                    // conjugated or not, except on a row whose term the learner edited in a
                    // reviewed preview; an unattended import (share sheet, shared link) never skips
                    // that check.
                    var sourceText = commit.Preview.SourceText;
                    var examples = new List<ExampleSentenceRepository.ReadingExample>();
                    foreach (var (word, row) in pendingExampleRows)
                    {
                        if (!ImportExampleSentencePolicy.KeepsSentence(
                                row.SourceSentence, row.SourceSentenceTranslation, sourceText,
                                [row.TargetLanguageTerm, row.ParsedTargetLanguageTerm, word.TargetLanguageTerm, word.Lemma],
                                [row.NativeLanguageTerm, word.NativeLanguageTerm]))
                            continue;
                        examples.Add(new(word, row.SourceSentence!, row.SourceSentenceTranslation,
                            RequireTermInSentence: ImportExampleSentencePolicy.RequiresTerm(
                                word.Language ?? effectiveTargetLanguage,
                                commit.ReviewedByLearner && ImportExampleSentencePolicy.TermEdited(row))));
                    }
                    var keptExamples = await exampleSentenceRepository.CreateFromReadingIfNewAsync(
                        examples, targetResource.Id, existingExamplesByWordId,
                        status: ExampleSentenceStatus.Curated, ct: token);
                    _logger.LogInformation(
                        "Import kept {Kept} of {Offered} source sentences as examples",
                        keptExamples, pendingExampleRows.Count);
                }

                // Zero-vocab edge case: if transcript was stored but no vocab extracted,
                // persist the resource with a clear status message rather than failing silently.
                if (createdCount == 0 && skippedCount == 0 && updatedCount == 0 && commit.HarvestTranscript)
                {
                    warnings.Add("Transcript stored on resource, but no vocabulary was extracted or committed.");
                }
                else if (createdCount == 0 && skippedCount == 0 && updatedCount == 0)
                {
                    warnings.Add("No vocabulary entries were imported. Check content format or harvest settings.");
                }

                return new ContentImportResult
                {
                    ResourceId = targetResource.Id,
                    CreatedCount = createdCount,
                    SkippedCount = skippedCount,
                    UpdatedCount = updatedCount,
                    FailedCount = failedCount,
                    Items = items,
                    Warnings = warnings
                };
            },
            verifySucceeded: async token => commit.Target.Mode == ImportTargetMode.New
                ? await db.LearningResources.AsNoTracking().AnyAsync(r => r.Id == newResourceId, token)
                : mappingIds.Length > 0 && await db.ResourceVocabularyMappings.AsNoTracking()
                    .AnyAsync(m => mappingIds.Contains(m.Id), token),
            ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Once, for the commit's final failure (a retried transient error is the strategy's).
            _logger.LogError(ex, "Error during import commit");
            throw;
        }

        _logger.LogInformation("Import complete: {Created} created, {Skipped} skipped, {Updated} updated, {Failed} failed",
            result.CreatedCount, result.SkippedCount, result.UpdatedCount, result.FailedCount);

        // Trigger sync (fire-and-forget)
        var syncService = _serviceProvider.GetService<ISyncService>();
        syncService?.TriggerSyncAsync().ConfigureAwait(false);

        return result;
    }

    private static async Task ReparentActiveUserDataToCloneAsync(
        ApplicationDbContext db,
        string sourceWordId,
        string cloneWordId,
        string userId,
        CancellationToken ct)
    {
        var progressRows = await db.VocabularyProgresses
            .Where(p => p.UserId == userId && p.VocabularyWordId == sourceWordId)
            .ToListAsync(ct);
        foreach (var progress in progressRows)
            progress.VocabularyWordId = cloneWordId;

        var activeResourceIds = await db.LearningResources
            .Where(r => r.UserProfileId == userId)
            .Select(r => r.Id)
            .ToListAsync(ct);
        var examples = await db.ExampleSentences
            .Where(e => e.VocabularyWordId == sourceWordId && e.LearningResourceId != null && activeResourceIds.Contains(e.LearningResourceId))
            .ToListAsync(ct);
        foreach (var example in examples)
        {
            example.VocabularyWordId = cloneWordId;
            example.UpdatedAt = DateTime.UtcNow;
        }

        var attempts = await db.MinimalPairAttempts
            .Where(a => a.UserId == userId && (a.PromptWordId == sourceWordId || a.SelectedWordId == sourceWordId))
            .ToListAsync(ct);
        foreach (var attempt in attempts)
        {
            if (attempt.PromptWordId == sourceWordId)
                attempt.PromptWordId = cloneWordId;
            if (attempt.SelectedWordId == sourceWordId)
                attempt.SelectedWordId = cloneWordId;
        }

        var allUserPairs = await db.MinimalPairs
            .Where(p => p.UserId == userId)
            .ToListAsync(ct);
        var pairByKey = allUserPairs
            .ToDictionary(pair => BuildImportPairKey(pair.VocabularyWordAId, pair.VocabularyWordBId), StringComparer.Ordinal);
        var pairsToMove = allUserPairs
            .Where(p => p.VocabularyWordAId == sourceWordId || p.VocabularyWordBId == sourceWordId)
            .ToList();
        foreach (var pair in pairsToMove)
        {
            pairByKey.Remove(BuildImportPairKey(pair.VocabularyWordAId, pair.VocabularyWordBId));
            var wordAId = pair.VocabularyWordAId == sourceWordId ? cloneWordId : pair.VocabularyWordAId;
            var wordBId = pair.VocabularyWordBId == sourceWordId ? cloneWordId : pair.VocabularyWordBId;
            (wordAId, wordBId) = NormalizeImportPairOrder(wordAId, wordBId);
            var targetKey = BuildImportPairKey(wordAId, wordBId);

            if (pairByKey.TryGetValue(targetKey, out var existingPair))
            {
                var pairAttempts = await db.MinimalPairAttempts
                    .Where(a => a.PairId == pair.Id)
                    .ToListAsync(ct);
                foreach (var attempt in pairAttempts)
                    attempt.PairId = existingPair.Id;

                db.MinimalPairs.Remove(pair);
            }
            else
            {
                pair.VocabularyWordAId = wordAId;
                pair.VocabularyWordBId = wordBId;
                pair.UpdatedAt = DateTime.UtcNow;
                pairByKey[targetKey] = pair;
            }
        }
    }

    private static (string WordAId, string WordBId) NormalizeImportPairOrder(string wordAId, string wordBId) =>
        StringComparer.Ordinal.Compare(wordAId, wordBId) <= 0
            ? (wordAId, wordBId)
            : (wordBId, wordAId);

    private static string BuildImportPairKey(string wordAId, string wordBId)
    {
        (wordAId, wordBId) = NormalizeImportPairOrder(wordAId, wordBId);
        return $"{wordAId}\u001f{wordBId}";
    }
}

// ===========================
// DTOs
// ===========================

/// <summary>
/// Request to parse content for import preview.
/// </summary>
public class ContentImportRequest
{
    [Description("Raw text content to import (e.g., pasted CSV/TSV)")]
    public string? RawText { get; set; }

    [Description("File bytes for file-based imports")]
    public byte[]? FileBytes { get; set; }

    [Description("Original file name (for format detection hints)")]
    public string? FileName { get; set; }

    [Description("Optional user-provided format description (e.g., 'comma-separated vocabulary list')")]
    public string? FormatHint { get; set; }

    [Description("Content type to import: Vocabulary, Phrases, Transcript, or Auto-detect")]
    public ContentType ContentType { get; set; } = ContentType.Vocabulary;

    [Description("Delimiter character override (e.g., ',' or '\\t')")]
    public char? DelimiterOverride { get; set; }

    [Description("Whether the first row is a header row (skip during parsing)")]
    public bool HasHeaderRow { get; set; }

    [Description("Target language of the content being imported (e.g., 'Korean', 'Spanish')")]
    public string TargetLanguage { get; set; } = "Korean";

    [Description("Native language for translations (e.g., 'English')")]
    public string NativeLanguage { get; set; } = "English";

    // --- v1.1 checkbox harvest model ---

    [Description("Store full text on LearningResource.Transcript (MediaType='Transcript')")]
    public bool HarvestTranscript { get; set; }

    [Description("Extract Phrase-type entries (LexicalUnitType=Phrase)")]
    public bool HarvestPhrases { get; set; }

    [Description("Extract Word-type entries (LexicalUnitType=Word)")]
    public bool HarvestWords { get; set; } = true;

    [Description("Extract Sentence-type entries (LexicalUnitType=Sentence)")]
    public bool HarvestSentences { get; set; }
}

/// <summary>
/// Preview of parsed import rows before commit.
/// </summary>
public class ContentImportPreview
{
    [Description("Parsed rows with validation status")]
    public IReadOnlyList<ImportRow> Rows { get; set; } = Array.Empty<ImportRow>();

    [Description("Detected format description (e.g., 'CSV', 'TSV', 'Free-form text')")]
    public string DetectedFormat { get; set; } = string.Empty;

    [Description("Detected content type with confidence")]
    public ContentTypeDetectionResult DetectedContentType { get; set; } = new();

    [Description("Full AI classification result (null if not auto-detected)")]
    public ContentClassificationResult? Classification { get; set; }

    [Description("True if auto-detect confidence is below threshold and user must confirm")]
    public bool RequiresUserConfirmation { get; set; }

    [Description("Warnings encountered during parsing")]
    public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();

    [Description("Original source text carried through for transcript storage on commit")]
    public string? SourceText { get; set; }
}

/// <summary>
/// A single row in the import preview.
/// </summary>
public class ImportRow
{
    [Description("Row number in the source content (1-based)")]
    public int RowNumber { get; set; }

    [Description("Target language term (e.g., Korean word)")]
    public string? TargetLanguageTerm { get; set; }

    [Description("The target term as parsed, before any edit in the preview. Set by the parser; clients carry it unchanged so the commit can tell a learner's edit")]
    public string? ParsedTargetLanguageTerm { get; set; }

    [Description("Native language term (e.g., English translation)")]
    public string? NativeLanguageTerm { get; set; }

    [Description("The target-language sentence from the source text this term came from (kept as the word's example on commit when ImportExampleSentencePolicy allows)")]
    public string? SourceSentence { get; set; }

    [Description("Native-language translation of SourceSentence")]
    public string? SourceSentenceTranslation { get; set; }

    [Description("Row validation status: Ok, Warning, or Error")]
    public RowStatus Status { get; set; } = RowStatus.Ok;

    [Description("Validation error or warning message")]
    public string? Error { get; set; }

    [Description("Whether this row is selected for import (user can toggle)")]
    public bool IsSelected { get; set; } = true;

    [Description("Whether the native term was AI-translated (for UI badging)")]
    public bool IsAiTranslated { get; set; }

    [Description("Lexical unit classification for this entry")]
    public LexicalUnitType LexicalUnitType { get; set; } = LexicalUnitType.Word;

    [Description("True if this row matches an existing vocabulary word in the database (will be skipped on commit with DedupMode.Skip)")]
    public bool IsDuplicate { get; set; }

    [Description("Stable key describing the duplicate reason (e.g., 'AlreadyInVocabulary'). Null when IsDuplicate is false.")]
    public string? DuplicateReason { get; set; }
}

/// <summary>
/// Request to commit the parsed preview to the database.
/// </summary>
public class ContentImportCommit
{
    [Description("The preview to commit (with user edits and selections)")]
    public ContentImportPreview Preview { get; set; } = new();

    [Description("Target resource configuration (new or existing)")]
    public ImportTarget Target { get; set; } = new();

    [Description("Deduplication mode: Skip, Update, or ImportAll")]
    public DedupMode DedupMode { get; set; } = DedupMode.Skip;

    [Description("Store the full text as a transcript on the LearningResource")]
    public bool HarvestTranscript { get; set; }

    [Description("Extract phrase-level entries (LexicalUnitType=Phrase)")]
    public bool HarvestPhrases { get; set; }

    [Description("Extract word-level entries (LexicalUnitType=Word)")]
    public bool HarvestWords { get; set; } = true;

    [Description("Extract sentence-level entries (LexicalUnitType=Sentence)")]
    public bool HarvestSentences { get; set; }

    [Description("Raw transcript text to store on the resource (when HarvestTranscript is true)")]
    public string? TranscriptText { get; set; }

    [Description("True when a learner reviewed the rows in a preview page and could edit them (web, MAUI, native). An unattended import (share sheet, shared link) leaves it false, and then every kept example sentence must contain its word")]
    public bool ReviewedByLearner { get; set; }
}

/// <summary>
/// Target resource for the import (new or existing).
/// </summary>
public class ImportTarget
{
    [Description("Import target mode: New or Existing")]
    public ImportTargetMode Mode { get; set; } = ImportTargetMode.New;

    [Description("Existing resource ID (required if Mode is Existing)")]
    public string? ExistingResourceId { get; set; }

    [Description("New resource title (required if Mode is New)")]
    public string? NewResourceTitle { get; set; }

    [Description("New resource description (optional)")]
    public string? NewResourceDescription { get; set; }

    [Description("Target language for the resource (e.g., 'Korean')")]
    public string TargetLanguage { get; set; } = "Korean";

    [Description("Native language for the resource (e.g., 'English')")]
    public string NativeLanguage { get; set; } = "English";
}

/// <summary>
/// Status of an individual item after import commit.
/// </summary>
public enum ImportItemStatus
{
    [Description("New vocabulary word was created")]
    Created,

    [Description("Existing vocabulary word was updated with new data")]
    Updated,

    [Description("Row was skipped (duplicate or already exists)")]
    Skipped,

    [Description("Row failed to import due to an error")]
    Failed
}

/// <summary>
/// Per-row result from a committed import, providing detail for UI display.
/// </summary>
public class ContentImportItemResult
{
    [Description("ID of the vocabulary word (null only when Status=Failed and no row was created)")]
    public string? VocabularyWordId { get; set; }

    [Description("The target-language term (lemma or surface form)")]
    public string Lemma { get; set; } = string.Empty;

    [Description("Native language translation if available, empty string otherwise")]
    public string NativeLanguageTerm { get; set; } = string.Empty;

    [Description("Whether this entry is a single word, a phrase fragment, or a full sentence")]
    public LexicalUnitType Type { get; set; }

    [Description("Outcome status of this row: Created, Updated, Skipped, or Failed")]
    public ImportItemStatus Status { get; set; }

    [Description("User-facing reason (null for Created/Updated; populated for Skipped and Failed)")]
    public string? Reason { get; set; }
}

/// <summary>
/// Result of a committed import.
/// </summary>
public class ContentImportResult
{
    [Description("ID of the resource that was created or appended to")]
    public string ResourceId { get; set; } = string.Empty;

    [Description("Number of new vocabulary words created")]
    public int CreatedCount { get; set; }

    [Description("Number of existing words skipped (reused)")]
    public int SkippedCount { get; set; }

    [Description("Number of existing words updated")]
    public int UpdatedCount { get; set; }

    [Description("Number of rows that failed to import")]
    public int FailedCount { get; set; }

    [Description("Per-row detail for every item processed during import")]
    public IReadOnlyList<ContentImportItemResult> Items { get; set; } = Array.Empty<ContentImportItemResult>();

    [Description("Warnings encountered during commit")]
    public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();
}

/// <summary>
/// Content type detection result.
/// </summary>
public class ContentTypeDetectionResult
{
    [Description("Detected content type")]
    public ContentType ContentType { get; set; } = ContentType.Vocabulary;

    [Description("Confidence score (0.0 to 1.0)")]
    public float Confidence { get; set; }

    [Description("Additional note about the detection")]
    public string Note { get; set; } = string.Empty;
}

// ===========================
// Enums
// ===========================

/// <summary>
/// Content type for import.
/// </summary>
public enum ContentType
{
    [Description("Vocabulary words with translations")]
    Vocabulary,

    [Description("Phrases or sentence patterns")]
    Phrases,

    [Description("Complete sentences with translations")]
    Sentences,

    [Description("Transcript or free-form text")]
    Transcript,

    [Description("Auto-detect content type")]
    Auto
}

/// <summary>
/// Row validation status.
/// </summary>
public enum RowStatus
{
    [Description("Row is valid and ready to import")]
    Ok,

    [Description("Row has warnings but can be imported")]
    Warning,

    [Description("Row has errors and cannot be imported")]
    Error
}

/// <summary>
/// Import target mode (new or existing resource).
/// </summary>
public enum ImportTargetMode
{
    [Description("Create a new learning resource")]
    New,

    [Description("Append to an existing learning resource")]
    Existing
}

/// <summary>
/// Deduplication mode for vocabulary words.
/// </summary>
public enum DedupMode
{
    [Description("Skip duplicates and reuse existing words (safest, default)")]
    Skip,

    [Description("Update existing words with new native terms (WARNING: affects all resources using the word)")]
    Update,

    [Description("Import all as new entries, even if duplicates exist")]
    ImportAll
}

/// <summary>
/// Result from AI content classification (auto-detect).
/// </summary>
public class ContentClassificationResult
{
    [Description("Classified content type")]
    public ContentType ContentType { get; set; } = ContentType.Vocabulary;

    [Description("Confidence score from 0.0 to 1.0. USE THE FULL RANGE — do NOT cluster at 0.85+. >=0.85 = strong signals. 0.70-0.84 = mixed. <0.70 = ambiguous or noise.")]
    public float Confidence { get; set; }

    [Description("AI reasoning for the classification")]
    public string Reasoning { get; set; } = string.Empty;

    [Description("Signals the classifier identified (e.g., 'continuity', 'csv_structure', 'standalone_sentences')")]
    public List<string> Signals { get; set; } = new();
}

/// <summary>
/// AI response DTO for content classification prompt. Public so AppLib's source-generated
/// AI response context can list it.
/// </summary>
public class ContentClassificationAiResponse
{
    [Description("Classified type: vocabulary, phrases, or transcript")]
    public string? Type { get; set; }

    [Description("Confidence score 0.0-1.0. USE THE FULL RANGE — do NOT cluster at 0.85+. >=0.85 = strong signals. 0.70-0.84 = mixed. <0.70 = ambiguous or noise.")]
    public float Confidence { get; set; }

    [Description("Brief explanation of the classification")]
    public string? Reasoning { get; set; }

    [Description("Signal keywords that influenced the classification")]
    public List<string>? Signals { get; set; }
}
