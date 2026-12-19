using System.Windows.Threading;

namespace AgentLine;

/// <summary>
/// Sends a Windows notification when a session starts waiting for the user, or finishes a
/// turn, unless that session's window is the one in front (the user is already looking).
/// Each kind can be turned off in the settings, and the sound is off unless chosen.
/// Clicking the notification brings that session's window to the front.
/// </summary>
// It watches the state folder with a SessionStore of its own, apart from the box's, so it
// keeps working while the widget is hidden or being rebuilt (Explorer restart). It only
// compares each session's state with the one seen before: nothing is sent for what was
// already so when AgentLine started.
public sealed class Notifier : IDisposable
{
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(5);

    private readonly TrayIcon _tray;
    private readonly SessionStore _store = new();
    private readonly DispatcherTimer _poll = new() { Interval = PollEvery };

    // What each session (by id) looked like at the last reload; null before the first one.
    private Dictionary<string, Seen>? _seen;
    private sealed record Seen(string State, DateTimeOffset? NeedsYouSince, DateTimeOffset? UpdatedAt);

    public Notifier(TrayIcon tray)
    {
        _tray = tray;
        _store.Changed += OnChanged;
        _poll.Tick += (_, _) => _store.Poll();
        _poll.Start();
        _store.Poll();
    }

    private void OnChanged()
    {
        var now = DateTimeOffset.UtcNow;
        var seen = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        foreach (SessionState s in _store.Sessions)
        {
            seen[s.SessionId] = new Seen(s.State, s.NeedsYouSince, s.UpdatedAt);
            if (_seen != null && _seen.TryGetValue(s.SessionId, out Seen? before))
                Compare(before, s, now);
        }
        _seen = seen;
    }

    private void Compare(Seen before, SessionState s, DateTimeOffset now)
    {
        if (s.UpdatedAt == before.UpdatedAt || s.GetDisplayState(now) == DisplayState.Quiet)
            return;   // nothing new (a re-scan), or an old file come back into view
        Settings settings = Settings.Current;
        string project = s.Project.Length > 0 ? s.Project : s.AgentName;
        // With sessions from more than one agent open, say which agent it is
        // ("Codex · weather-cli needs you"); with one agent, as before.
        if (s.Project.Length > 0
            && _store.Sessions.Where(x => !x.IsStale(now)).Select(x => x.Agent).Distinct().Count() > 1)
            project = $"{s.AgentName} \u00b7 {project}";

        // Started waiting: a new needs_you, or a new wait right after the last one (the hook
        // keeps needs_you_since while one wait goes on, so a change means a new wait).
        bool newWait = s.State == "needs_you"
            && (before.State != "needs_you" || (s.NeedsYouSince != null && s.NeedsYouSince != before.NeedsYouSince));
        if (newWait && settings.NotifyNeedsYou)
        {
            Send(s, $"{project} needs you", s.Action);
            return;
        }

        // Finished a turn: Stop sets idle + "Done". A turn the user ended (Esc, a denied
        // prompt) sends nothing: Claude Code fires no hook then, and Codex's Interrupt writes
        // "Stopped", not "Done".
        bool finished = s.State == "idle" && s.Action == "Done" && (before.State is "working" or "needs_you");
        if (finished && settings.NotifyFinished)
        {
            string text = s.TurnStartedAt is DateTimeOffset started && s.UpdatedAt is DateTimeOffset ended
                ? $"Finished in {SessionRow.FormatElapsed(ended - started)}"
                : "Finished";
            // What it did, as on the widget: "Finished in 2m 04s · Edited invoice.py +1".
            string summary = s.ActionWithSummary();
            if (summary.Length > s.Action.Length)
                text += summary[s.Action.Length..];
            Send(s, $"{project} is done", text);
        }
    }

    private void Send(SessionState s, string title, string text)
    {
        if (TerminalWindow.IsInFront(s))
            return;   // the user is looking at it already
        string sessionId = s.SessionId;
        _tray.ShowNotification(title, text, Settings.Current.NotifySound, () => OnClicked(sessionId));
    }

    // A click on the notification: bring its session's window to the front. Windows lets us,
    // as the click was on our notification.
    private void OnClicked(string sessionId)
    {
        SessionState? s = _store.Sessions.FirstOrDefault(x =>
            string.Equals(x.SessionId, sessionId, StringComparison.OrdinalIgnoreCase));
        if (s != null)
            TerminalWindow.Focus(s);
    }

    public void Dispose()
    {
        _poll.Stop();
        _store.Dispose();
    }
}
