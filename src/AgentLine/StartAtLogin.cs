using Microsoft.Win32;

namespace AgentLine;

/// <summary>
/// Whether AgentLine starts when you log in to Windows. The installer adds the login entry (a
/// "Run" registry value); turning it off and on here works the way Task Manager's Startup apps
/// page does, by marking that entry disabled or enabled, so the menu, Task Manager and a
/// reinstall all agree.
/// </summary>
public static class StartAtLogin
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Task Manager's on/off switch for each Run entry: 12 bytes, the first byte odd when
    // disabled (03), even when enabled (02). A missing value counts as enabled.
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "AgentLine";

    /// <summary>True if the login entry exists and isn't disabled.</summary>
    public static bool IsOn
    {
        get
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue(Name) is not string)
                return false;
            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return approved?.GetValue(Name) is not byte[] flags || flags.Length == 0 || flags[0] % 2 == 0;
        }
    }

    public static void Set(bool on)
    {
        if (on)
        {
            // No login entry at all (e.g. removed by hand): add one for this exe, as
            // the installer does. --startup makes it wait a little at login (see App).
            using RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (run.GetValue(Name) is not string && Environment.ProcessPath is string exe)
                run.SetValue(Name, $"\"{exe}\" --startup");
        }

        // Enabled: 02 and zeros. Disabled: 03, three zeros, then when it was turned off.
        var flags = new byte[12];
        flags[0] = on ? (byte)2 : (byte)3;
        if (!on)
            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(flags, 4);
        using RegistryKey approved = Registry.CurrentUser.CreateSubKey(ApprovedKey);
        approved.SetValue(Name, flags, RegistryValueKind.Binary);
    }
}
