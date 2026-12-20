using System.Windows;
using Microsoft.Win32;

namespace AgentLine;

/// <summary>
/// Follows Windows' light/dark mode, or the one picked in the settings window: loads
/// Themes/Light.xaml or Themes/Dark.xaml into the app's resources and swaps them when the
/// mode or the choice changes, and picks the widget's solid or see-through fill (Widget
/// background setting, or Windows' Transparency effects). The box, flyout and logo tint pick up the
/// new colours by themselves, because they refer to the palette's keys with DynamicResource.
/// </summary>
// It follows the mode of the taskbar ("Choose your default Windows mode"), not the one for
// apps: the box sits on the taskbar, and the flyout belongs with it, like the tray's own flyouts.
public static class Theme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static ResourceDictionary? _palette;   // the one currently merged into App.Resources
    private static bool _light;
    private static bool _seeThrough;

    // The greys each palette also has a Neutral... copy of (Themes/*.xaml).
    private static readonly string[] NeutralKeys =
    {
        "BoxBrush", "RaisedBrush", "HoverBrush", "DividerBrush",
        "PrimaryTextBrush", "SecondaryTextBrush", "IdleBrush",
    };

    /// <summary>True while the light palette is in use.</summary>
    public static bool IsLight => _light;

    /// <summary>The palette in use, for what isn't part of a window (the menus, AppMenu).</summary>
    public static ResourceDictionary? Palette => _palette;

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
        bool seeThrough = Settings.Current.WidgetBackground switch
        {
            WidgetBackground.SeeThrough => true,
            WidgetBackground.Solid => false,
            _ => TransparencyIsOn(),
        };
        // A see-through widget has no background of its own: its text must suit the taskbar's
        // colour. With Theme set against the taskbar's mode (Dark on a light taskbar, say), the
        // palette's text would vanish into the taskbar, so the widget stays solid then.
        if (light != TaskbarIsLight())
            seeThrough = false;
        if (_palette != null && light == _light && seeThrough == _seeThrough)
            return;
        bool lightChanged = _palette != null && light != _light;
        _light = light;
        _seeThrough = seeThrough;

        var palette = new ResourceDictionary
        {
            Source = new Uri(light ? "Themes/Light.xaml" : "Themes/Dark.xaml", UriKind.Relative),
        };
        // The widget's fill, tile and edge point at the solid or the see-through keys of the palette.
        // Only the widget uses these three keys: the hover panel and menu float over other
        // windows, so they stay solid (BoxBrush). The see-through pair is a faint wash rather
        // than a dimmed grey: the widget is a child window of the taskbar, so what shows
        // through it is the taskbar's own blurred, tinted material (Windows gives its blur
        // only to top-level windows, so the widget can't have its own).
        palette["WidgetBrush"] = palette[seeThrough ? "SeeThroughBrush" : "BoxBrush"];
        palette["WidgetTileBrush"] = palette[seeThrough ? "SeeThroughTileBrush" : "TileBrush"];
        palette["WidgetEdgeBrush"] = palette[seeThrough ? "SeeThroughEdgeBrush" : "BoxEdgeBrush"];
        // With a see-through widget the greys drop their warm tint (hover panel, menu, the
        // widget's text), so nothing warm sits next to the taskbar's tinted material.
        if (seeThrough)
        {
            foreach (string key in NeutralKeys)
                palette[key] = palette["Neutral" + key];
        }
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        if (_palette != null)
            dictionaries.Remove(_palette);
        dictionaries.Add(palette);
        _palette = palette;
        if (lightChanged)
            Changed?.Invoke();
    }

    // EnableTransparency is Settings > Personalization > Colors > Transparency effects:
    // 1 = on (the taskbar is see-through). Missing: on, the Windows 11 default.
    private static bool TransparencyIsOn()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("EnableTransparency") is not int value || value != 0;
    }

    // SystemUsesLightTheme is 1 for a light taskbar and Start menu. Missing (older Windows,
    // or never set): dark, the Windows 11 default for the taskbar.
    private static bool TaskbarIsLight()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
    }
}
