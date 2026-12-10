using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Stowdeck.Services;

namespace Stowdeck;

/// <summary>
/// Light and dark mode. The palette lives in Themes/Dark.xaml and Themes/Light.xaml (same keys), merged into the
/// app's resources and referenced with DynamicResource, so swapping the dictionary restyles every open window.
/// "System" follows Windows' app mode (Settings > Personalisation > Colours) and changes live when Windows does.
/// </summary>
public static class Theme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static Application? _app;
    private static bool _listening;

    public static ThemeChoice Choice { get; private set; } = ThemeChoice.System;

    /// <summary>The palette in use (dark until the first Apply, which is what App.xaml merges).</summary>
    public static bool IsDark { get; private set; } = true;

    /// <summary>Raised on the UI thread after the palette changed (rows, the tray menu and the toggle button follow it).</summary>
    public static event Action? Changed;

    /// <summary>Dark or light for a choice. <paramref name="windowsAppsUseLight"/>: Windows' AppsUseLightTheme (null when unknown).</summary>
    public static bool Resolve(ThemeChoice choice, bool? windowsAppsUseLight) => choice switch
    {
        ThemeChoice.Dark => true,
        ThemeChoice.Light => false,
        _ => windowsAppsUseLight == false, // Windows' own default is light, so an unset value means light
    };

    /// <summary>Windows' "app mode": AppsUseLightTheme is 1 for light, 0 for dark. Read-only; null if it can't be read.</summary>
    public static bool? WindowsAppsUseLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int v ? v != 0 : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Applies the saved choice at startup and starts following Windows' app mode.</summary>
    public static void Start(Application app, ThemeChoice choice)
    {
        _app = app;
        if (!_listening)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _listening = true;
        }
        Set(choice);
    }

    public static void Stop()
    {
        if (_listening) SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _listening = false;
    }

    /// <summary>Changes the choice (from Settings or the top-bar button) and applies it. Saving it is the caller's job.</summary>
    public static void Set(ThemeChoice choice)
    {
        Choice = Enum.IsDefined(choice) ? choice : ThemeChoice.System;
        Apply(Resolve(Choice, Choice == ThemeChoice.System ? WindowsAppsUseLight() : null));
    }

    /// <summary>Windows changed a preference (from its own thread): re-check the app mode when following the system.</summary>
    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || _app == null) return;
        _app.Dispatcher.BeginInvoke(() => { if (Choice == ThemeChoice.System) Set(ThemeChoice.System); });
    }

    /// <summary>Swaps the palette (if it changed) and sets every window's title bar to match.</summary>
    public static void Apply(bool dark)
    {
        var app = _app ?? Application.Current;
        if (app == null) return;
        bool changed = dark != IsDark;
        if (changed)
        {
            var palette = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Stowdeck;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute),
            };
            var merged = app.Resources.MergedDictionaries;
            if (merged.Count > 0) merged[0] = palette;
            else merged.Add(palette);
            IsDark = dark;
        }
        if (app.Resources.MergedDictionaries.Count > 0) ViewModels.Brushes2.Use(app.Resources.MergedDictionaries[0]);
        foreach (Window w in app.Windows) ApplyTitleBar(w);
        if (changed) Changed?.Invoke();
    }

    /// <summary>The standard Windows title bar, dark or light to match (call from OnSourceInitialized too).</summary>
    public static void ApplyTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero) Native.SetTitleBarTheme(hwnd, IsDark);
    }
}
