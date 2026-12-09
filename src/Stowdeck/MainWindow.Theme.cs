using System.Windows;
using System.Windows.Automation;
using Stowdeck.Services;

namespace Stowdeck;

/// <summary>The sun/moon button in the top bar, and keeping rows' status colours in step with the theme.</summary>
public partial class MainWindow
{
    private const string SunGlyph = "", MoonGlyph = ""; // Segoe Fluent Icons / MDL2: Brightness, QuietHours

    private void InitTheme()
    {
        ShowThemeButton();
        Theme.Changed += OnThemeChanged;
        Closed += (_, _) => Theme.Changed -= OnThemeChanged;
    }

    private void OnThemeChanged()
    {
        ShowThemeButton();
        // Status dots and words are bound to brushes, not resources: ask the rows to read them again.
        foreach (var r in _currentRows) r.RefreshTheme();
        foreach (var r in _terminalRows) r.RefreshTheme();
    }

    /// <summary>Sun in dark mode, moon in light mode; the tooltip says what a click switches to.</summary>
    private void ShowThemeButton()
    {
        bool dark = Theme.IsDark;
        var action = dark ? "Switch to light mode" : "Switch to dark mode";
        ThemeButton.Content = dark ? SunGlyph : MoonGlyph;
        ThemeButton.ToolTip = action + "\nSettings also has System, which follows Windows.";
        AutomationProperties.SetName(ThemeButton, action);
    }

    /// <summary>One click: the other mode, remembered (this sets Light or Dark, so it stops following Windows).</summary>
    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        var choice = Theme.IsDark ? ThemeChoice.Light : ThemeChoice.Dark;
        Theme.Set(choice);
        SaveTheme(choice);
    }

    /// <summary>Remembers the choice in settings.json. If that fails, the switch still holds until the app closes.</summary>
    internal static void SaveTheme(ThemeChoice choice)
    {
        try
        {
            var s = AppSettings.Load();
            s.Theme = choice;
            s.Save();
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }
}
