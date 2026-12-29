using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck.Tests;

/// <summary>
/// Every window must use the app's palette, in dark and in light mode, and follow a switch while open. An implicit
/// TargetType="Window" style silently doesn't apply to Window subclasses, which once left all windows white with
/// near-invisible light text. Only one WPF Application can exist per process, so the windows are checked in one test.
/// </summary>
[Collection(UiThread.Collection)]
public sealed class ThemeTests
{
    [Fact]
    public async Task AllWindowsFollowTheThemeLive()
    {
        var results = new List<string>();
        await UiThread.Run(() =>
        {
                var app = Application.Current;
                var windows = new Window[]
                {
                    new MainWindow(),
                    new SettingsWindow(),
                    new InputDialog("t", "p", "v"),
                    new SaveSnapshotWindow(new List<SaveCandidate> { new() { ProjectDir = @"C:\x" } }, Task.FromResult),
                    new NewSessionWindow(new List<string> { @"C:\Projects\demo" }),
                    new HelpWindow(HelpContent.Terminals),
                    new GroupWindow(null, new List<GroupCandidate>(), "teal", _ => null),
                    new MessageWindow(Message.Note("Heading", "Body")),
                    new TerminalRunWindow(new[] { Services.TerminalCommands.Plan(new Models.SnapshotTerminal
                        { Kind = "terminal", Label = "t", ProjectDir = @"C:\x", CommandLine = "\"C:\\Tools\\x.exe\" a" }) }, 1, "Restore"),
                };
                foreach (var dark in new[] { true, false, true })
                {
                    Theme.Apply(dark);
                    var bg = ((SolidColorBrush)app.Resources["Bg"]).Color;
                    var fg = ((SolidColorBrush)app.Resources["Text"]).Color;
                    if (bg != Palette(dark)["Bg"]) results.Add($"dark={dark}: the app's Bg is {bg}");
                    foreach (var w in windows)
                    {
                        var wbg = (w.Background as SolidColorBrush)?.Color;
                        var wfg = (w.Foreground as SolidColorBrush)?.Color;
                        if (wbg != bg || wfg != fg) results.Add($"dark={dark} {w.GetType().Name}: background {wbg}, foreground {wfg}");
                    }
                    if (Brushes2.Idle.Color != Palette(dark)["StatusIdle"]) results.Add($"dark={dark}: status colours not switched");
                    if (Environment.GetEnvironmentVariable("STOWDECK_SHOTS") is { Length: > 0 } dir)
                    {
                        foreach (var w in windows) Render(w, Path.Combine(dir, $"{(dark ? "dark" : "light")}-{w.GetType().Name}.png"));
                        var tip = new System.Windows.Controls.ToolTip { Content = "Switch to light mode\nSettings also has System, which follows Windows." };
                        RenderElement(tip, 300, Path.Combine(dir, $"{(dark ? "dark" : "light")}-ToolTip.png"), null);
                    }

                    // The tray menu (Windows Forms) gets the same palette.
                    using var menu = new System.Windows.Forms.ContextMenuStrip();
                    menu.Items.Add("Open Stowdeck");
                    menu.Items.Add("Exit");
                    TrayMenu.Apply(menu, TrayMenu.From(app.Resources.MergedDictionaries[0]));
                    var raised = Palette(dark)["Raised"];
                    if (menu.BackColor.ToArgb() != System.Drawing.Color.FromArgb(raised.R, raised.G, raised.B).ToArgb() || menu.ShowImageMargin)
                        results.Add($"dark={dark}: tray menu colours not applied");
                    if (Environment.GetEnvironmentVariable("STOWDECK_SHOTS") is { Length: > 0 } shots)
                    {
                        menu.Size = menu.GetPreferredSize(System.Drawing.Size.Empty);
                        using var bmp = new System.Drawing.Bitmap(menu.Width, menu.Height);
                        menu.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, menu.Width, menu.Height));
                        bmp.Save(Path.Combine(shots, $"tray-{(dark ? "dark" : "light")}.png"));
                    }
                }
                foreach (var w in windows) w.Close();

                // Keyboard focus must be visible, but clicked controls must not keep an outline: focus is shown only
                // through FocusVisualStyle (keyboard focus), never by an IsKeyboardFocused template trigger.
                foreach (var (key, ringKey) in new (object, string)[] { (typeof(System.Windows.Controls.Button), "KeyboardFocusRing"),
                         (typeof(System.Windows.Controls.CheckBox), "KeyboardFocusRing"), (typeof(System.Windows.Controls.RadioButton), "KeyboardFocusRing"),
                         ("TabButton", "KeyboardFocusRing"), (typeof(System.Windows.Controls.ListBoxItem), "ItemFocusRing") })
                {
                    var style = (Style)app.Resources[key];
                    var focusStyle = style.Setters.OfType<Setter>().FirstOrDefault(s => s.Property == FrameworkElement.FocusVisualStyleProperty)?.Value;
                    if (!ReferenceEquals(focusStyle, app.Resources[ringKey])) results.Add($"{key}: not using the keyboard-only {ringKey}");
                    var template = style.Setters.OfType<Setter>().FirstOrDefault(s => s.Property == System.Windows.Controls.Control.TemplateProperty)?.Value
                        as System.Windows.Controls.ControlTemplate;
                    if (template?.Triggers.OfType<Trigger>().Any(t => t.Property == UIElement.IsKeyboardFocusedProperty) == true)
                        results.Add($"{key}: has a sticky IsKeyboardFocused trigger");
                }
        });
        Assert.Empty(results);
    }

    /// <summary>Off-screen picture of a window's content on its background (only with STOWDECK_SHOTS, for reviewing the themes).</summary>
    private static void Render(Window w, string path)
    {
        if (w.Content is not FrameworkElement content) return;
        double width = double.IsNaN(w.Width) ? 640 : w.Width;
        RenderElement(content, width, path, w.Background, double.IsNaN(w.Height) ? null : w.Height);
    }

    private static void RenderElement(FrameworkElement e, double width, string path, Brush? background, double? height = null)
    {
        e.Measure(new Size(width, height ?? double.PositiveInfinity));
        var size = new Size(width, height ?? Math.Min(e.DesiredSize.Height, 900));
        e.Arrange(new Rect(size));
        e.UpdateLayout();
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width, (int)Math.Max(1, size.Height), 96, 96, PixelFormats.Pbgra32);
        if (background != null)
        {
            var bg = new DrawingVisual();
            using (var dc = bg.RenderOpen()) dc.DrawRectangle(background, null, new Rect(size));
            bmp.Render(bg);
        }
        bmp.Render(e);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        png.Save(f);
    }

    // ------------------------------------------------------------ the palettes themselves

    private static string ThemeFile(bool dark)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Stowdeck.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "Stowdeck", "Themes", dark ? "Dark.xaml" : "Light.xaml");
    }

    internal static Dictionary<string, Color> Palette(bool dark) =>
        Regex.Matches(File.ReadAllText(ThemeFile(dark)), @"x:Key=""(\w+)"" Color=""(#[0-9A-Fa-f]{6})""")
            .ToDictionary(m => m.Groups[1].Value, m => (Color)ColorConverter.ConvertFromString(m.Groups[2].Value));

    [Fact]
    public void BothThemesDefineTheSameColours() =>
        Assert.Equal(Palette(true).Keys.Order(), Palette(false).Keys.Order());

    private static double Luminance(Color c)
    {
        static double Ch(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }

    private static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Every text colour, on every background it's drawn on, meets WCAG AA for normal text (4.5:1).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TextIsReadableInBothThemes(bool dark)
    {
        var p = Palette(dark);
        var rows = new[] { "Bg", "Panel", "Raised", "Hover", "Selected" };
        var pairs = new List<(string Fore, string Back)>();
        foreach (var fore in new[] { "Text", "Muted", "Faint" }) pairs.AddRange(rows.Select(b => (fore, b)));
        foreach (var fore in new[] { "Note", "Warn", "StatusWorking", "StatusWaiting" }) pairs.AddRange(new[] { "Bg", "Panel", "Hover", "Selected" }.Select(b => (fore, b)));
        foreach (var status in new[] { "StatusWorking", "StatusWaiting", "StatusIdle", "StatusOther" })
            pairs.AddRange(new[] { "Panel", "Hover", "Selected" }.Select(b => (status, b)));
        pairs.AddRange(new[] { "Accent" }.Select(fill => ("AccentText", fill))); // primary button, ticks
        pairs.Add(("SearchHitText", "SearchHit"));

        var low = pairs.Select(x => (x.Fore, x.Back, Ratio: Contrast(p[x.Fore], p[x.Back]))).Where(x => x.Ratio < 4.5)
            .Select(x => $"{x.Fore} on {x.Back}: {x.Ratio:F2}").ToList();
        Assert.Empty(low);
    }

    /// <summary>Group colours can be told from every background they're drawn on (3:1), in lists, menus and the group box.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GroupColoursStandOutInBothThemes(bool dark)
    {
        var p = Palette(dark);
        var low = GroupColours.Keys.Select(GroupColours.BrushKey).SelectMany(c => new[] { "Bg", "Panel", "Raised", "Hover", "Selected" }.Select(b => (c, b, r: Contrast(p[c], p[b]))))
            .Where(x => x.r < 3).Select(x => $"{x.c} on {x.b}: {x.r:F2}").ToList();
        Assert.Empty(low);
        if (dark) // the tab colours for Windows Terminal are the dark theme's
            Assert.All(GroupColours.Keys, k => Assert.Equal((Color)ColorConverter.ConvertFromString(GroupColours.TabColour(k)), p[GroupColours.BrushKey(k)]));
    }

    /// <summary>Focus rings, the focused text box border and the scrollbar thumb stand out (3:1, WCAG non-text contrast).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FocusAndControlsAreVisibleInBothThemes(bool dark)
    {
        var p = Palette(dark);
        foreach (var back in new[] { "Bg", "Panel", "Raised", "Hover", "Selected" })
            Assert.True(Contrast(p["Accent"], p[back]) >= 3, $"Accent on {back}: {Contrast(p["Accent"], p[back]):F2}");
        Assert.True(Contrast(p["Faint"], p["Panel"]) >= 3, "unticked checkbox border");
    }

    // ------------------------------------------------------------ the choice

    [Theory]
    [InlineData(ThemeChoice.Dark, null, true)]
    [InlineData(ThemeChoice.Dark, true, true)]
    [InlineData(ThemeChoice.Light, false, false)]
    [InlineData(ThemeChoice.System, false, true)]   // Windows app mode: dark
    [InlineData(ThemeChoice.System, true, false)]   // Windows app mode: light
    [InlineData(ThemeChoice.System, null, false)]   // unknown: Windows' own default, light
    public void ChoiceResolvesToDarkOrLight(ThemeChoice choice, bool? windowsLight, bool dark) =>
        Assert.Equal(dark, Theme.Resolve(choice, windowsLight));

    [Fact]
    public void TheChoiceIsRememberedAndDefaultsToSystem()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stowdeck-theme-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        try
        {
            Assert.Equal(ThemeChoice.System, AppSettings.Load(path).Theme); // no file yet
            var s = AppSettings.Load(path);
            s.Theme = ThemeChoice.Light;
            s.Save(path);
            Assert.Equal(ThemeChoice.Light, AppSettings.Load(path).Theme);
            Assert.Contains("\"theme\": \"Light\"", File.ReadAllText(path));
            File.WriteAllText(path, """{ "openIn": "WindowsTerminalTab", "theme": 7 }""");
            Assert.Equal(ThemeChoice.System, AppSettings.Load(path).Theme); // nonsense value: the default
            Assert.Equal(OpenMode.WindowsTerminalTab, AppSettings.Load(path).OpenIn); // and the rest is kept
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
