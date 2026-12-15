namespace TechnicalDogsbody.Optimizely.ContentSeeder.AI;

/// <summary>Which transcript files to write.</summary>
[Flags]
public enum ChatTranscriptFormat
{
    /// <summary>JSON Lines (<c>.jsonl</c>): one JSON object per chat, for tools and scripts.</summary>
    Json = 1,

    /// <summary>Plain text (<c>.txt</c>): each chat laid out for a person to read.</summary>
    Text = 2,

    /// <summary>Both files.</summary>
    Both = Json | Text,
}

/// <summary>
/// Records every chat with the AI service (prompts, reply, outcome, timing and token usage) to
/// date-stamped transcript files, for review or for sharing with a support team. Off by default.
/// </summary>
public sealed class ChatTranscriptOptions
{
    /// <summary>Turns transcripts on. Default: false.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The folder the files are written to, created if missing. A relative path is resolved against the
    /// app's current directory (the content root in ASP.NET Core). Default: <c>App_Data/ContentSeeder/Transcripts</c>.
    /// </summary>
    public string Directory { get; set; } = "App_Data/ContentSeeder/Transcripts";

    /// <summary>JSON, text or both. Default: <see cref="ChatTranscriptFormat.Both"/>.</summary>
    public ChatTranscriptFormat Format { get; set; } = ChatTranscriptFormat.Both;
}
