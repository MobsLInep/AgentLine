namespace AgentLine;

/// <summary>
/// The coding agents AgentLine knows, by the name their hook writes in the state file's
/// "agent" field (hooks/README.md). Everything the app shows differently per agent lives here:
/// its name for people and its logo. A file with an unknown agent shows as Claude Code's, the
/// only agent before the field existed.
/// </summary>
public static class Agents
{
    public const string ClaudeCode = "claude-code";
    public const string Codex = "codex";

    /// <summary>The agent's name in notifications, e.g. "Codex".</summary>
    public static string DisplayName(string agent) => agent switch
    {
        Codex => "Codex",
        _ => "Claude Code",
    };

    /// <summary>
    /// The resource key of the agent's logo (a Geometry in Assets/, merged in App.xaml). Every
    /// logo is drawn in the same 14 DIP square and tinted with the state colour.
    /// </summary>
    public static string LogoKey(string agent) => agent switch
    {
        Codex => "OpenAILogo",
        _ => "ClaudeLogo",
    };
}
