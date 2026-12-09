using System.Windows;
using Microsoft.Win32;

namespace AgentLine;

/// <summary>
/// Follows Windows' light/dark mode, or the one picked in the settings window: loads
/// Themes/Light.xaml or Themes/Dark.xaml into the app's resources and swaps them when the
/// mode or the choice changes. The box, flyout and logo tint pick up the
/// new colours by themselves, because they refer to the palette's keys with DynamicResource.
/// </summary>
// It follows the mode of the taskbar ("Choose your default Windows mode"), not the one for
// apps: the box sits on the taskbar, and the flyout belongs with it, like the tray's own flyouts.
public static class Theme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static ResourceDictionary? _palette;   // the one currently merged into App.Resources
    private static bool _light;

    /// <summary>True while the light palette is in use.</summary>
    public static bool IsLight => _light;

    /// <summary>
    /// Raised on the UI thread after the palette changed, for what can't follow it by itself
    /// (the tray icon is a picture, not a WPF element).
    /// </summary>
    public static event Action? Changed;

    /// <summary>Applies the current mode and keeps following it. Call once, on the UI thread.</summary>
    public static void Follow()
    {
        Apply();

        // Windows broadcasts a setting change when the mode is switched. SystemEvents listens
        // for it (with a hidden window of its own; the box can't, as a taskbar child window
        // doesn't get broadcasts) and raises this on the UI thread. Any change triggers a
        // re-read of the registry; Apply does nothing if the mode is the same.
        // The choice in the settings window (follow Windows, dark, light).
        Settings.Changed += Apply;

        SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            // Raised from inside a window message, where an error would skip the app's safety
            // net (App.CatchErrors). If anything goes wrong, keep the old colours and log it.
            try
            {
                Apply();
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Switching light/dark colours", ex);
            }
        };
    }

    private static void Apply()
    {
        bool light = Settings.Current.Theme switch
        {
            ThemeChoice.Light => true,
            ThemeChoice.Dark => false,
            _ => TaskbarIsLight(),
        };
        if (_palette != null && light == _light)
            return;
        _light = light;

        var palette = new ResourceDictionary
        {
            Source = new Uri(light ? "Themes/Light.xaml" : "Themes/Dark.xaml", UriKind.Relative),
        };
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        if (_palette != null)
            dictionaries.Remove(_palette);
        dictionaries.Add(palette);
        bool first = _palette == null;
        _palette = palette;
        if (!first)
            Changed?.Invoke();
    }

    // SystemUsesLightTheme is 1 for a light taskbar and Start menu. Missing (older Windows,
    // or never set): dark, the Windows 11 default for the taskbar.
    private static bool TaskbarIsLight()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
    }
}
