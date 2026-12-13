using System.Runtime.InteropServices;

namespace AgentLine;

/// <summary>
/// Asks Windows whether a session's agent process (Claude Code, Codex) is still running. Only looks up the
/// process by id and reads its start time and exit status; nothing else about it.
/// </summary>
public static class ProcessCheck
{
    /// <summary>
    /// False only when the process is certainly gone: no process with that id, it has exited,
    /// or the id now belongs to a newer process (Windows reuses ids). When Windows won't say
    /// (e.g. access denied), it counts as running, so a live session is never thrown away.
    /// </summary>
    public static bool IsRunning(int pid, DateTimeOffset startedAt)
    {
        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
        {
            // "Invalid parameter" is Windows' answer for an id no process has.
            return Marshal.GetLastWin32Error() != ERROR_INVALID_PARAMETER;
        }

        try
        {
            // A process that has ended can still be opened while anyone holds a handle to it.
            if (GetExitCodeProcess(handle, out uint exitCode) && exitCode != STILL_ACTIVE)
                return false;

            if (!GetProcessTimes(handle, out long created, out _, out _, out _))
                return true;

            // The hook stores the exact start time; allow a hair for rounding.
            DateTime started = DateTime.FromFileTimeUtc(created);
            return Math.Abs((started - startedAt.UtcDateTime).TotalMilliseconds) < 1;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    // ---- Win32 ----

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int ERROR_INVALID_PARAMETER = 87;
    private const uint STILL_ACTIVE = 259;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit,
        out long kernel, out long user);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
