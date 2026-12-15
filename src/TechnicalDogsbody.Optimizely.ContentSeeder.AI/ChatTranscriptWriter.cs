using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TechnicalDogsbody.Optimizely.ContentSeeder.Providers.Ai;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.AI;

/// <summary>One chat with the AI service, as written to a transcript.</summary>
internal sealed record ChatTranscriptEntry(
    DateTimeOffset Timestamp,
    AiRequestKind Kind,
    string Provider,
    string? Model,
    string ContentType,
    string Language,
    string Outcome,
    double DurationSeconds,
    string? FinishReason,
    long? InputTokens,
    long? OutputTokens,
    string SystemPrompt,
    string UserPrompt,
    string JsonSchema,
    string? Response,
    string? Error);

/// <summary>
/// Appends chats to <c>content-seeder-chats-yyyy-MM-dd.jsonl</c> and <c>.txt</c>, one pair of files per day.
/// A new day's text file starts with an explainer, and the folder gets a README.txt describing both files.
/// Safe for parallel requests; a failure to write is logged and never fails the seed.
/// </summary>
internal sealed class ChatTranscriptWriter(ChatTranscriptOptions options, ILogger logger)
{
    // Requests run in parallel, and across scopes; one gate keeps entries whole.
    private static readonly SemaphoreSlim _gate = new(1, 1);

    private static readonly JsonSerializerOptions _json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // readable text; the file is never rendered as HTML
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    // No byte-order mark: JSON Lines readers reject one at the start of the first line.
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private const string Rule = "================================================================================";

    public async Task WriteAsync(ChatTranscriptEntry entry)
    {
        try
        {
            string directory = Path.GetFullPath(options.Directory);
            string stem = Path.Combine(directory, "content-seeder-chats-" + entry.Timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(directory);
                bool newDay = false;

                if (options.Format.HasFlag(ChatTranscriptFormat.Json))
                {
                    newDay |= !File.Exists(stem + ".jsonl");
                    await File.AppendAllTextAsync(stem + ".jsonl", ToJson(entry) + "\n", Utf8).ConfigureAwait(false);
                }

                if (options.Format.HasFlag(ChatTranscriptFormat.Text))
                {
                    string text = ToText(entry);
                    if (!File.Exists(stem + ".txt"))
                    {
                        newDay = true;
                        text = ChatTranscriptGuide.TextHeader(entry.Timestamp) + text;
                    }
                    await File.AppendAllTextAsync(stem + ".txt", text, Utf8).ConfigureAwait(false);
                }

                // Rewritten with each new day's files, so it always describes what this version writes.
                if (newDay)
                {
                    await File.WriteAllTextAsync(Path.Combine(directory, ChatTranscriptGuide.ReadmeFileName),
                        ChatTranscriptGuide.Readme, Utf8).ConfigureAwait(false);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not write the AI chat transcript to {Directory}.", options.Directory);
        }
    }

    private static string ToJson(ChatTranscriptEntry entry)
    {
        // The schema is embedded as JSON rather than as an escaped string, so it stays readable.
        object? schema;
        try
        {
            schema = JsonDocument.Parse(entry.JsonSchema).RootElement.Clone();
        }
        catch (JsonException)
        {
            schema = entry.JsonSchema;
        }

        return JsonSerializer.Serialize(new
        {
            entry.Timestamp,
            Kind = entry.Kind.ToString(),
            entry.Provider,
            entry.Model,
            entry.ContentType,
            entry.Language,
            entry.Outcome,
            DurationSeconds = Math.Round(entry.DurationSeconds, 2),
            entry.FinishReason,
            Usage = new { entry.InputTokens, entry.OutputTokens },
            Messages = new[]
            {
                new { Role = "system", Content = (string?)entry.SystemPrompt },
                new { Role = "user", Content = (string?)entry.UserPrompt },
                new { Role = "assistant", Content = entry.Response },
            }.Where(m => m.Content is not null),
            JsonSchema = schema,
            entry.Error,
        }, _json);
    }

    private static string ToText(ChatTranscriptEntry entry)
    {
        string model = string.IsNullOrWhiteSpace(entry.Model) ? entry.Provider : $"{entry.Provider} ({entry.Model})";

        var sb = new StringBuilder();
        sb.AppendLine(Rule);
        Heading(sb, "Started", entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
        Heading(sb, "Kind", ChatTranscriptGuide.Describe(entry.Kind));
        Heading(sb, "Item", $"{entry.ContentType}, {AiPromptBuilder.LanguageLabel(entry.Language)}");
        Heading(sb, "Model", model);
        Heading(sb, "Outcome", string.Create(CultureInfo.InvariantCulture, $"{entry.Outcome} in {entry.DurationSeconds:0.0}s"));
        if (entry.InputTokens is not null || entry.OutputTokens is not null)
            Heading(sb, "Tokens", $"{Count(entry.InputTokens)} in, {Count(entry.OutputTokens)} out");
        sb.AppendLine(Rule);
        sb.AppendLine();

        Section(sb, "SYSTEM PROMPT (sent to the model)", entry.SystemPrompt);
        Section(sb, "USER PROMPT (sent to the model)", entry.UserPrompt);
        if (entry.Response is not null)
            Section(sb, "MODEL REPLY (as received, before the seeder's checks)", entry.Response);
        if (entry.Error is not null)
            Section(sb, "ERROR", entry.Error);

        sb.AppendLine();
        return sb.ToString();
    }

    private static string Count(long? tokens) => tokens?.ToString(CultureInfo.InvariantCulture) ?? "?";

    private static void Heading(StringBuilder sb, string label, string value)
        => sb.Append(label.PadRight(11)).AppendLine(value);

    private static void Section(StringBuilder sb, string title, string body)
    {
        sb.AppendLine(CultureInfo.InvariantCulture, $"--- {title} ---");
        sb.AppendLine(body.TrimEnd());
        sb.AppendLine();
    }
}
