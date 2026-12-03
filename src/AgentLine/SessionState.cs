using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentLine;

/// <summary>
/// One session's state file, as written by the hook. Format: hooks/README.md.
/// [JsonPropertyName] maps the snake_case JSON names to C# property names.
/// </summary>
public sealed class SessionState
{
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = "";
    [JsonPropertyName("state")] public string State { get; set; } = "idle";
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("project")] public string Project { get; set; } = "";
    [JsonPropertyName("turn_started_at")] public DateTimeOffset? TurnStartedAt { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }

    public static string FolderPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AgentLine", "state");

    /// <summary>
    /// Returns the most recently updated session, or null if there are none.
    /// Files that can't be read or parsed are skipped.
    /// </summary>
    public static SessionState? LoadLatest()
    {
        if (!Directory.Exists(FolderPath))
            return null;

        SessionState? latest = null;
        foreach (string file in Directory.EnumerateFiles(FolderPath, "*.json"))
        {
            SessionState? s = TryLoad(file);
            if (s == null)
                continue;
            if (latest == null || (s.UpdatedAt ?? DateTimeOffset.MinValue) > (latest.UpdatedAt ?? DateTimeOffset.MinValue))
                latest = s;
        }
        return latest;
    }

    private static SessionState? TryLoad(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<SessionState>(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The hook replaces files whole, but a file can vanish between listing and reading.
            return null;
        }
    }
}
