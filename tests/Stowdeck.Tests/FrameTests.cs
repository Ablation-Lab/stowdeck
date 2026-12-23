using System.Windows;
using System.Windows.Input;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck.Tests;

/// <summary>Remembering the window, and what the command line says about models and groups.</summary>
public sealed class WindowMemoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-memory-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly Rect Main = new(0, 0, 1920, 1040), Left = new(-1280, 100, 1280, 984);
    private static readonly Size Normal = new(980, 640), Smallest = new(560, 380);
    private static (Point? Position, Size Size) Place(double? x, double? y, double? w = 980, double? h = 640, params Rect[] screens) =>
        WindowMemory.Place(new WindowMemory.State { Left = x, Top = y, Width = w, Height = h }, screens.Length == 0 ? new[] { Main } : screens, Normal, Smallest);

    [Fact]
    public void ASavedPositionIsUsedWhileItsOnAScreen()
    {
        Assert.Equal((new Point(100, 80), new Size(1200, 700)), Place(100, 80, 1200, 700));
        Assert.Equal(new Point(-900, 200), Place(-900, 200, screens: new[] { Main, Left }).Position); // on the second screen
        Assert.Equal(new Point(-800, 0), Place(-800, 0).Position);  // hanging off the side, but there's enough to grab
    }

    [Theory]
    [InlineData(-1200.0, 200.0)]     // the second screen isn't connected any more
    [InlineData(1900.0, 100.0)]      // 20 pixels showing
    [InlineData(100.0, 1035.0)]      // only below the bottom edge
    [InlineData(100.0, -400.0)]      // its title bar is above the top
    [InlineData(double.NaN, 5.0)]
    [InlineData(1e12, 5.0)]
    [InlineData(null, null)]
    public void OffEveryScreenItIsCentredAtItsSavedSize(double? x, double? y)
    {
        var (position, size) = Place(x, y, 1100, 700);
        Assert.Null(position);
        Assert.Equal(new Size(1100, 700), size);
    }

    [Fact]
    public void TheSizeFitsTheScreenAndIsNeverTooSmall()
    {
        Assert.Equal(new Size(1920, 1040), Place(0, 0, 5000, 4000).Size);
        Assert.Equal(Smallest, Place(0, 0, 10, 10).Size);
        Assert.Equal(Normal, Place(0, 0, null, null).Size);
        Assert.Equal(Normal, Place(0, 0, -5, double.NaN).Size);
        Assert.Equal(Normal, WindowMemory.Place(new WindowMemory.State(), Array.Empty<Rect>(), Normal, Smallest).Size);
    }

    [Fact]
    public void ItRoundTripsAndADamagedFileMeansTheDefaults()
    {
        var path = Path.Combine(_dir, "window.json");
        var memory = new WindowMemory(path);
        Assert.Equal(new WindowMemory.State(), memory.Load());
        var state = new WindowMemory.State { Left = -5, Top = 7, Width = 900, Height = 600, Maximised = true, Tab = "recent", RecentDays = 30 };
        memory.Save(state);
        Assert.Equal(state, memory.Load());
        File.WriteAllText(path, "{ nope");
        Assert.Equal(new WindowMemory.State(), memory.Load());
    }

    // ------------------------------------------------------------ command line

    [Fact]
    public void TheListsSayTheModelAndGroup()
    {
        var model = new ModelInfo("claude-opus-5-6-20261101", "high", 5, null);
        var group = new SessionGroup { Id = "abcd1234", Name = "Apps" };
        Assert.Equal("Opus 5.6 · high  ·  group: Apps", Cli.ModelAndGroup(model, group));
        Assert.Equal("Opus 5.6", Cli.ModelAndGroup(model with { Effort = null }, null));
        Assert.Equal("group: Apps", Cli.ModelAndGroup(null, group));
        Assert.Null(Cli.ModelAndGroup(null, null));
    }

    /// <summary>The real commands against a made-up Claude folder: every field from before is still there, and the new ones are added.</summary>
    [Fact]
    public void JsonKeepsEveryFieldAndAddsTheNewOnes()
    {
        const string id = "aaaa1111-0000-4000-8000-000000000001";
        var folder = Path.Combine(_dir, "work");
        var projects = Path.Combine(_dir, "claude", "projects", SessionStore.EncodeProjectDir(folder));
        Directory.CreateDirectory(projects);
        Directory.CreateDirectory(folder);
        var now = DateTime.UtcNow.ToString("o");
        File.WriteAllText(Path.Combine(projects, id + ".jsonl"), string.Join("\n",
            System.Text.Json.JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = "hi" }, timestamp = now, cwd = folder }),
            System.Text.Json.JsonSerializer.Serialize(new { type = "assistant", effort = "xhigh", message = new { role = "assistant", model = "claude-opus-5-6", usage = new { input_tokens = 1 } }, timestamp = now, cwd = folder })) + "\n");
        var data = Path.Combine(_dir, "data");
        new GroupStore(Path.Combine(data, "groups.json")).Update(d => GroupRules.Move(d, new[] { new GroupMember(id, folder, "t") }, GroupRules.Create(d, "\"; calc & $(calc)", "teal").Id, DateTimeOffset.Now));
        var groupsBefore = File.ReadAllText(Path.Combine(data, "groups.json"));

        var env = new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = Path.Combine(_dir, "claude"), [AppPaths.DataDirVariable] = data };
        using var json = System.Text.Json.JsonDocument.Parse(CliTests.RunExe(env, "--recent", "--json").Out);
        var s = json.RootElement[0];
        foreach (var field in new[] { "sessionId", "folder", "firstMessage", "lastMessage", "lastActive", "running" }) Assert.True(s.TryGetProperty(field, out _), field);
        Assert.Equal(("claude-opus-5-6", "xhigh", "\"; calc & $(calc)"), (s.GetProperty("model").GetString(), s.GetProperty("effort").GetString(), s.GetProperty("group").GetString()));
        Assert.Contains("Opus 5.6 · xhigh  ·  group: ", CliTests.RunExe(env, "--recent").Out);
        using var list = System.Text.Json.JsonDocument.Parse(CliTests.RunExe(env, "--list", "--json").Out);
        foreach (var e in list.RootElement.EnumerateArray())
            foreach (var field in new[] { "pid", "status", "folderMissing" }) Assert.True(e.TryGetProperty(field, out _), field);
        Assert.Equal(groupsBefore, File.ReadAllText(Path.Combine(data, "groups.json"))); // the lists never write it
    }
}

/// <summary>Tabs, keys and memory on a real window that's never shown.</summary>
[Collection(UiThread.Collection)]
public sealed class FrameTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-frame-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private MainWindow Window() => new(new MainWindow.Sources
    {
        Memory = new WindowMemory(Path.Combine(_dir, "window.json")),
        Store = new SessionStore(Path.Combine(_dir, "projects")),
        Scanner = new RunningScanner(Path.Combine(_dir, "sessions"), new RunningScanner.ProcessSource(() => new(), _ => default, _ => null), null, _ => { }),
        Groups = new GroupStore(Path.Combine(_dir, "groups.json")), Snapshots = new SnapshotStore(Path.Combine(_dir, "snapshots")), Names = new NicknameStore(Path.Combine(_dir, "names.json")),
    });

    [Fact]
    public Task KeysSwitchTabsAndTheTabAndRangeAreRemembered() => UiThread.Run(() =>
    {
        var w = Window();
        Assert.Equal((980.0, 640.0), (w.Width, w.Height)); // the default size
        Assert.True(w.TabCurrent.IsChecked);
        Assert.True(w.WindowKey(Key.D3, ModifierKeys.Control));
        Assert.True(w.TabSnapshots.IsChecked);
        Assert.True(w.WindowKey(Key.NumPad4, ModifierKeys.Control));
        Assert.True(w.TabTerminals.IsChecked);
        Assert.True(w.WindowKey(Key.D2, ModifierKeys.Control));
        Assert.True(w.TabRecent.IsChecked);
        Assert.False(w.WindowKey(Key.D5, ModifierKeys.Control));
        Assert.False(w.WindowKey(Key.D1, ModifierKeys.None));                          // a digit typed in the search box
        Assert.False(w.WindowKey(Key.D1, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(w.WindowKey(Key.F5, ModifierKeys.None));
        Assert.True(w.WindowKey(Key.F, ModifierKeys.Control));
        w.Win7d.IsChecked = true;
        w.Close();

        var again = Window();
        Assert.True(again.TabRecent.IsChecked);
        Assert.True(again.Win7d.IsChecked);
        again.Close();
        var plain = new MainWindow(new MainWindow.Sources { Groups = new GroupStore(Path.Combine(_dir, "groups.json")) });
        Assert.True(plain.TabCurrent.IsChecked);
        plain.Close();
    });

    [Fact]
    public Task TheWordsAreTheSameEverywhere() => UiThread.Run(() =>
    {
        var w = Window();
        var buttons = new[] { w.BarCurrent, w.BarRecent, w.BarSnapshots, w.BarTerminals }.SelectMany(p => p.Children.OfType<System.Windows.Controls.Button>()).Select(b => (string)b.Content).ToList();
        Assert.Equal(4, buttons.Count(b => b == "Save snapshot…"));
        Assert.DoesNotContain(buttons, b => b.Contains("Restore") || b.Contains("Reopen") || b.Contains("Refresh"));
        w.Close();
    });
}
