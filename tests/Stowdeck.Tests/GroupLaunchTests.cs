using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck.Tests;

/// <summary>One Windows Terminal window per group, and what of a group may reach a command line: its id and one of six colours.</summary>
public sealed class GroupLaunchTests
{
    private static string G(int n) => $"{n:x8}-0000-4000-8000-{n:x12}";
    private static LaunchItem Item(int n, LaunchGroup? group = null, string? title = null) => new($@"C:\Projects\p{n}", G(n), "p" + n, title, Group: group);
    private static readonly LaunchGroup Apps = LaunchGroup.From("abcd1234", "teal")!, Research = LaunchGroup.From("wxyz9876", "violet")!;

    [Fact]
    public void EachGroupHasItsOwnWindowAndTheRestShareOne()
    {
        var windows = Launcher.BuildWtWindows(new[] { Item(1, Apps), Item(2), Item(3, Research), Item(4, Apps), Item(5) }, @"C:\Tools\claude.exe", "stowdeck-20261223-120000");
        Assert.Equal(new[] { "stowdeck-g-abcd1234", "stowdeck-20261223-120000", "stowdeck-g-wxyz9876" }, windows.Select(w => w.Window));
        Assert.Equal(new[] { "p1,p4", "p2,p5", "p3" }, windows.Select(w => string.Join(",", w.Items.Select(i => i.Label))));

        Assert.StartsWith("-w stowdeck-g-abcd1234 new-tab ", windows[0].CommandLine);
        Assert.Equal(2, Regex.Matches(windows[0].CommandLine, "new-tab ").Count);
        Assert.Equal(2, Regex.Matches(windows[0].CommandLine, " --tabColor #4FB0A5 ").Count); // every tab, in the group's colour
        Assert.DoesNotContain("--tabColor", windows[1].CommandLine);
        Assert.Contains(" --tabColor #A48AE0 ", windows[2].CommandLine);
    }

    [Fact]
    public void ALaterSessionGoesToTheSameWindow() =>
        Assert.Equal(Launcher.BuildWtWindows(new[] { Item(1, Apps) }, "claude", "a")[0].Window, Launcher.BuildWtWindows(new[] { Item(2, Apps) }, "claude", "b")[0].Window);

    [Fact]
    public void ALongGroupIsSplitButStaysInItsWindow()
    {
        var windows = Launcher.BuildWtWindows(Enumerable.Range(1, 200).Select(n => Item(n, n % 2 == 0 ? Apps : null)).ToList(), "claude", "stowdeck-x");
        Assert.True(windows.Count > 2);
        Assert.All(windows, w => Assert.True(w.CommandLine.Length < 32_000));
        Assert.All(windows, w => Assert.StartsWith("-w " + w.Window + " new-tab", w.CommandLine));
        Assert.Equal(100, windows.Where(w => w.Window == Apps.WindowName).Sum(w => w.Items.Count));
    }

    [Theory]
    [InlineData("abcd123")]
    [InlineData("ABCD1234")]
    [InlineData("a b;calc")]
    [InlineData("abcd123\"")]
    [InlineData("abcd1234 ; calc")]
    [InlineData("abcd123\n")]
    [InlineData(null)]
    public void AGroupWithAnyOtherIdNeverReachesALaunch(string? id)
    {
        Assert.Null(LaunchGroup.From(id, "teal"));
        Assert.Null(LaunchGroup.From(new SessionGroup { Id = id!, Colour = "teal" }));
    }

    [Theory]
    [InlineData("#FF0000")]
    [InlineData("teal\" ; calc")]
    [InlineData("%COMSPEC%")]
    [InlineData(null)]
    public void AnUnknownColourBecomesSlate(string? colour) =>
        Assert.Contains(" --tabColor #8E99AB ", Launcher.BuildTabArgs(Item(1, LaunchGroup.From("abcd1234", colour)), "claude"));

    [Fact]
    public void PowerShellWindowsAreTheSameWithOrWithoutAGroup() =>
        Assert.Equal(Launcher.BuildPowerShellWindowStart(Item(1), "claude").Arguments, Launcher.BuildPowerShellWindowStart(Item(1, Apps), "claude").Arguments);

    /// <summary>A launch has nowhere to put a group's name.</summary>
    [Fact]
    public void ALaunchOnlyKnowsTheIdAndColour() =>
        Assert.Equal(new[] { "ColourKey", "Id", "WindowName" }, typeof(LaunchGroup).GetProperties().Select(p => p.Name).Order());
}

/// <summary>
/// Opening through the real window, down to the exact processes that would start (none does: the start is faked after
/// every check has passed).
/// </summary>
[Collection(UiThread.Collection)]
public sealed class GroupOpenTests : IDisposable
{
    private const string Hostile = "\"; calc & $(calc)";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-gopen-" + Guid.NewGuid().ToString("N"));
    private readonly List<(ProcessStartInfo Psi, string? Action)> _started = new();
    private readonly List<int> _running = new();
    private readonly string? _settingsBefore = File.Exists(AppSettings.DefaultPath) ? File.ReadAllText(AppSettings.DefaultPath) : null;

    public GroupOpenTests()
    {
        Assert.StartsWith(TestData.Dir, AppSettings.DefaultPath); // never the real settings
        Launcher.WindowPause = TimeSpan.Zero;
        LaunchGuard.StartForTests = psi => { _started.Add((psi, LaunchGuard.CurrentAction)); return null; };
        for (int n = 1; n <= 4; n++)
        {
            var folder = Path.Combine(_dir, "work", "proj" + n);
            Directory.CreateDirectory(folder);
            var d = Path.Combine(_dir, "projects", SessionStore.EncodeProjectDir(folder));
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, G(n) + ".jsonl"), JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = "hi" }, timestamp = DateTime.UtcNow.ToString("o"), cwd = folder }) + "\n");
        }
        Directory.CreateDirectory(Path.Combine(_dir, "sessions"));
    }

    public void Dispose()
    {
        LaunchGuard.StartForTests = null;
        Launcher.WindowPause = TimeSpan.FromMilliseconds(1500);
        if (_settingsBefore == null) File.Delete(AppSettings.DefaultPath); else File.WriteAllText(AppSettings.DefaultPath, _settingsBefore);
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string G(int n) => $"{n:x8}-0000-4000-8000-{n:x12}";
    private string Folder(int n) => Path.Combine(_dir, "work", "proj" + n);
    private GroupStore Groups => new(Path.Combine(_dir, "groups.json"));
    private void Run(int n)
    {
        _running.Add(1000 + n);
        File.WriteAllText(Path.Combine(_dir, "sessions", 1000 + n + ".json"), JsonSerializer.Serialize(new { pid = 1000 + n, sessionId = G(n), cwd = Folder(n), status = "idle" }));
    }

    private async Task<MainWindow> Open()
    {
        var w = new MainWindow(new MainWindow.Sources
        {
            Store = new SessionStore(Path.Combine(_dir, "projects")),
            Scanner = new RunningScanner(Path.Combine(_dir, "sessions"), new RunningScanner.ProcessSource(() => _running.ToDictionary(p => p, _ => "claude"), _ => default, _ => null), null, _ => { }),
            Groups = Groups, Names = new NicknameStore(Path.Combine(_dir, "names.json")), Snapshots = new SnapshotStore(Path.Combine(_dir, "snapshots")), Marks = new OpenMarks(_dir),
            Terminals = new TerminalScanner(new TerminalScanner.Source(() => Array.Empty<Native.ProcEntry>(), () => Array.Empty<Native.ConsoleOwner>(), _ => default, _ => null, _ => null, _ => false, 1, null)),
        })
        { Answer = m => throw new Xunit.Sdk.XunitException("unexpected question: " + m.Heading + " " + m.Body) };
        await w.RefreshCurrentAgainAsync();
        return w;
    }

    /// <summary>Everything on a command line, with the encoded scripts decoded.</summary>
    private static string Visible(ProcessStartInfo psi) => psi.FileName + " " + Regex.Replace(psi.Arguments, @"-EncodedCommand (\S+)", m => "-EncodedCommand {" + Encoding.Unicode.GetString(Convert.FromBase64String(m.Groups[1].Value)) + "}");

    [SkippableTheory]
    [InlineData(OpenMode.WindowsTerminalTab)]
    [InlineData(OpenMode.PowerShellWindow)]
    public Task AHostileGroupNameReachesNoCommandLine(OpenMode mode) => UiThread.Run(async () =>
    {
        Skip.If(mode == OpenMode.WindowsTerminalTab && Launcher.FindWindowsTerminal() == null, "Windows Terminal isn't installed.");
        new AppSettings { OpenIn = mode }.Save();
        string id = "";
        Groups.Update(d =>
        {
            var g = GroupRules.Create(d, Hostile, "pink");
            id = g.Id;
            GroupRules.Move(d, new[] { 1, 2, 3 }.Select(n => new GroupMember(G(n), Folder(n), "t")), g.Id, DateTimeOffset.Now);
            return true;
        });
        Assert.Equal(Hostile, Groups.Current.Groups[0].Name); // kept as typed: it's a fine name
        Run(3);
        var w = await Open();
        await w.OpenGroupAsync(id); // Open 2 closed
        w.Close();

        var lines = _started.Select(s => Visible(s.Psi)).ToList();
        Assert.All(_started, s => Assert.Equal(LaunchGuard.OpenGroup, s.Action));
        Assert.All(_started, s => Assert.False(s.Psi.UseShellExecute));
        Assert.Equal(mode == OpenMode.WindowsTerminalTab ? 1 : 2, lines.Count);
        Assert.All(lines, l => Assert.DoesNotContain("calc", l, StringComparison.OrdinalIgnoreCase));
        var all = string.Join("\n", lines);
        Assert.Contains("--resume " + G(1), all);
        Assert.Contains("--resume " + G(2), all);
        Assert.DoesNotContain(G(3), all); // already open
        if (mode != OpenMode.WindowsTerminalTab) return;
        Assert.Contains($"wt.exe -w stowdeck-g-{id} new-tab ", lines[0]);
        Assert.Equal(2, Regex.Matches(lines[0], "--tabColor #D583AE ").Count);
    });

    [Fact]
    public Task OneAnotherAppIsOpeningAsksFirst() => UiThread.Run(async () =>
    {
        Groups.Update(d => { var g = GroupRules.Create(d, "Apps", "teal"); return GroupRules.Move(d, new[] { new GroupMember(G(1), Folder(1), "t") }, g.Id, DateTimeOffset.Now); });
        Assert.Null(new OpenMarks(_dir, "Stowdeck Building").Take(G(1)));
        var w = await Open();
        var asked = new List<Message>();
        int answer = 1;
        w.Answer = m => { asked.Add(m); return answer; };
        var row = w.CurrentList.Items.OfType<IOpenableRow>().Single();
        await w.OpenRowAsync(row);
        Assert.Empty(_started);
        Assert.Contains("Stowdeck Building", asked.Single().Body);
        answer = 0;
        await w.OpenRowAsync(row);
        Assert.Single(_started);
        w.Close();
    });

    [Fact]
    public Task ANewSessionHasItsNameFromTheStart() => UiThread.Run(async () =>
    {
        var w = await Open();
        var options = NewSessionOptions.Create("sonnet", "low");
        await w.StartNewSessionAsync(Folder(1), "Recipe app", options);
        Assert.Contains($"--session-id {options.Id} --model sonnet --effort low", Visible(Assert.Single(_started).Psi));
        var names = new NicknameStore(Path.Combine(_dir, "names.json"));
        Assert.Equal("Recipe app", names.Get(options.Id));
        w.LookForNewSessions(new[] { new RunningSession { Pid = Environment.ProcessId, SessionId = G(2), Cwd = Folder(1), StartedAt = DateTimeOffset.Now } }, DateTimeOffset.Now.AddSeconds(40));
        Assert.Null(names.Get(G(2))); // somebody else's, in the same folder
        w.Close();
    });

    [Fact]
    public Task TheNewSessionBoxOffersModelsAndEffort() => UiThread.Run(() =>
    {
        var box = new NewSessionWindow(new List<string>());
        System.Windows.Controls.RadioButton Button(System.Windows.Controls.Panel panel, string text) => panel.Children.OfType<System.Windows.Controls.RadioButton>().Single(b => (string)b.Content == text);
        Assert.Equal((null, null), (box.Options.Model, box.Options.Effort)); // Default
        Button(box.ModelChoices, "Haiku").IsChecked = true;
        Button(box.EffortChoices, "Max").IsChecked = true;
        Assert.Equal(("haiku", "max"), (box.Options.Model?.Key, box.Options.Effort?.Key));
        box.Close();

        var before = Environment.GetEnvironmentVariable("CLAUDE_CODE_EFFORT_LEVEL");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_EFFORT_LEVEL", "low");
        try
        {
            var told = new NewSessionWindow(new List<string>());
            Assert.Contains("CLAUDE_CODE_EFFORT_LEVEL", told.ChoiceNote.Text);
            told.Close();
        }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CODE_EFFORT_LEVEL", before); }
    });

    [Fact]
    public Task OpeningOneThatIsOpenAsksFirstAndEnterCancels() => UiThread.Run(async () =>
    {
        Run(1);
        var w = await Open();
        var asked = new List<Message>();
        int answer = 1;
        w.Answer = m => { asked.Add(m); return answer; };
        await w.OpenRowAsync(w.CurrentList.Items.OfType<CurrentRow>().Single());
        Assert.Empty(_started);
        Assert.Equal(new[] { "Open a second copy", "Cancel" }, asked[0].Buttons);
        Assert.Equal((1, 1), (asked[0].Default, asked[0].Cancel));
        answer = 0;
        await w.OpenRowAsync(w.CurrentList.Items.OfType<CurrentRow>().Single());
        Assert.Single(_started);

        var some = OpenQuestions.SomeAlreadyOpen(new[] { "Fix login" }, 3);
        Assert.Equal("1 of these 3 is already open", some.Heading);
        Assert.Equal(new[] { "Open the closed ones", "Open all anyway", "Cancel" }, some.Buttons);
        Assert.Equal((0, 2), (some.Default, some.Cancel));
        w.Close();
    });

    [SkippableFact]
    public Task ASnapshotOpensOneGroupOrEverythingThatsClosed() => UiThread.Run(async () =>
    {
        Skip.If(Launcher.FindWindowsTerminal() == null, "Windows Terminal isn't installed.");
        new AppSettings { OpenIn = OpenMode.WindowsTerminalTab }.Save();
        var store = new SnapshotStore(Path.Combine(_dir, "snapshots"));
        SnapshotGroup Group(string id, string name) => new() { Id = id, Name = name, Colour = "teal" };
        store.Save(new Snapshot { Name = "S", CreatedAt = DateTimeOffset.Now, Sessions =
        {
            new() { SessionId = G(1), ProjectDir = Folder(1), Group = Group("aaaa0001", Hostile) }, new() { SessionId = G(2), ProjectDir = Folder(2), Group = Group("bbbb0002", "Research") },
            new() { SessionId = G(3), ProjectDir = Folder(3), Group = Group("bbbb0002", "Research") }, new() { SessionId = G(4), ProjectDir = Folder(4) },
            new() { SessionId = G(99), ProjectDir = Folder(1), Group = Group("bbbb0002", "Research") }, // its file has gone
        } });
        Run(3);
        var w = await Open();
        await w.LoadSnapshotsAsync(refreshRunning: true);
        Assert.Contains("5 sessions in 2 groups: 1 open now, 3 closed, 1 can't be resumed.", w.SnapshotMeta.Text);
        Assert.Equal(("Open 3 closed", true), ((string)w.OpenSnapshotButton.Content, w.OpenSnapshotButton.IsEnabled));
        var research = w.SnapshotSessions.Items.OfType<SnapshotHeadingRow>().ElementAt(1);
        await w.OpenFromSnapshotAsync(research.Rows, "this group");
        var line = Visible(Assert.Single(_started).Psi);
        Assert.Equal(LaunchGuard.OpenSnapshot, _started[0].Action);
        Assert.Contains("-w stowdeck-g-bbbb0002 new-tab ", line);
        Assert.Contains("--resume " + G(2), line);
        Assert.DoesNotContain(G(3), line); // already open
        Assert.DoesNotContain(G(99), line);
        Assert.Equal("Open 2 closed", w.OpenSnapshotButton.Content); // the one just opened counts as open

        _started.Clear();
        await w.OpenFromSnapshotAsync(w.SnapshotSessions.Items.OfType<SnapshotRow>().ToList(), "this snapshot");
        Assert.Equal(2, _started.Count); // its group's window, and one for the session outside groups
        Assert.All(_started, x => Assert.DoesNotContain("calc", Visible(x.Psi), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(("Nothing to open", false), ((string)w.OpenSnapshotButton.Content, w.OpenSnapshotButton.IsEnabled)); // one of them can't be
        w.Close();
    });

    [SkippableFact]
    public Task ATerminalFromASnapshotOpensInItsGroupsWindowAfterItsCommandWasShown() => UiThread.Run(async () =>
    {
        Skip.If(Launcher.FindWindowsTerminal() == null, "Windows Terminal isn't installed.");
        new AppSettings { OpenIn = OpenMode.WindowsTerminalTab }.Save();
        var exe = Path.Combine(Environment.SystemDirectory, "where.exe");
        new SnapshotStore(Path.Combine(_dir, "snapshots")).Save(new Snapshot { Name = "S", CreatedAt = DateTimeOffset.Now, Terminals = new()
            { new() { Kind = "terminal", Label = "tool", ProjectDir = Folder(1), CommandLine = $"\"{exe}\" x", Group = new() { Id = "aaaa0001", Name = Hostile, Colour = "teal" } } } });
        var w = await Open();
        await w.LoadSnapshotsAsync(refreshRunning: true);
        int boxes = 0;
        w.ShowTerminalBox = box => { boxes++; Assert.Contains("where.exe", ((TerminalRunRow)box.List.Items[0]).CommandText); return false; };
        await w.OpenFromSnapshotAsync(w.SnapshotSessions.Items.OfType<SnapshotRow>().ToList(), "this snapshot");
        Assert.Equal((1, 0), (boxes, _started.Count)); // Cancel
        w.ShowTerminalBox = box => { boxes++; box.Items.AddRange(box.List.Items.Cast<TerminalRunRow>().Select(r => r.ToLaunchItem())); return true; };
        // Two clicks before the box is up: one box, one launch.
        var rows = w.SnapshotSessions.Items.OfType<SnapshotRow>().ToList();
        await Task.WhenAll(w.OpenFromSnapshotAsync(rows, "this snapshot"), w.OpenFromSnapshotAsync(rows, "this snapshot"));
        Assert.Equal(2, boxes);
        Assert.Contains("-w stowdeck-g-aaaa0001 new-tab ", Assert.Single(_started).Psi.Arguments);
        Assert.DoesNotContain("calc", Visible(_started[0].Psi), StringComparison.OrdinalIgnoreCase);
        w.Close();
    });

    [Fact]
    public Task OpeningOnlyTheClosedOnesAsksOnceAndThatsAll() => UiThread.Run(async () =>
    {
        Groups.Update(d => GroupRules.Move(d, new[] { 1, 2, 3 }.Select(n => new GroupMember(G(n), Folder(n), "t")), GroupRules.Create(d, "Apps", "teal").Id, DateTimeOffset.Now));
        var id = Groups.Current.Groups[0].Id;
        var w = await Open();
        var asked = new List<Message>();
        w.Answer = m => { asked.Add(m); return OpenQuestions.OpenClosed; };
        await w.OpenRowAsync(w.CurrentList.Items.OfType<CurrentRow>().First());
        await w.OpenGroupAsync(id); // straight away, before the first has registered as running
        Assert.Equal(3, _started.Count);
        Assert.Equal("1 of these 3 is already open", Assert.Single(asked).Heading); // and no second box to say it did as you asked
        Assert.Contains("left 1 that was already open", w.NoticeText.Text);
        w.Close();
    });

    [Fact]
    public Task ARowThatShowsAsOpenAlwaysAsksAndASessionListedTwiceOpensOnce() => UiThread.Run(async () =>
    {
        Run(1);
        var w = await Open();
        var row = w.CurrentList.Items.OfType<CurrentRow>().Single();
        _running.Clear(); // a scan that misses it
        int asked = 0;
        w.Answer = m => { asked++; return 1; };
        await w.OpenRowAsync(row);
        Assert.Equal((1, 0), (asked, _started.Count));

        new SnapshotStore(Path.Combine(_dir, "snapshots")).Save(new Snapshot { Name = "S", CreatedAt = DateTimeOffset.Now, Sessions =
            { new() { SessionId = G(2), ProjectDir = Folder(2) }, new() { SessionId = G(2).ToUpperInvariant(), ProjectDir = Folder(2) } } });
        await w.LoadSnapshotsAsync(refreshRunning: true);
        await w.OpenFromSnapshotAsync(w.SnapshotSessions.Items.OfType<SnapshotRow>().ToList(), "this snapshot");
        Assert.Single(_started);
        w.Close();
    });

    /// <summary>The app's windows ask in Stowdeck's own box. Only start-up errors and a last resort use Windows'.</summary>
    [Fact]
    public void NoWindowUsesTheWindowsMessageBox()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Stowdeck.sln"))) dir = dir.Parent;
        var using_ = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src", "Stowdeck"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\") && File.ReadAllText(f).Contains("MessageBox.Show")).Select(Path.GetFileName).Order();
        Assert.Equal(new[] { "App.xaml.cs", "Program.cs" }, using_);
    }

    [SkippableFact]
    public Task AHandEditedFileCantPutAnythingElseThere() => UiThread.Run(async () =>
    {
        Skip.If(Launcher.FindWindowsTerminal() == null, "Windows Terminal isn't installed.");
        new AppSettings { OpenIn = OpenMode.WindowsTerminalTab }.Save();
        File.WriteAllText(Groups.FilePath, $$"""
            { "groups": [
              { "id": "abcd1234", "name": "ok", "colour": "#000 ; calc", "sessions": [ { "id": "{{G(1)}}", "folder": "C:\\x\" ; calc", "title": "$(calc)" }, { "id": "{{G(2)}} & calc" } ] },
              { "id": "x\" ; calc", "name": "bad id", "sessions": [ { "id": "{{G(3)}}" } ] } ] }
            """);
        var w = await Open();
        await w.OpenGroupAsync("abcd1234");
        var line = Visible(Assert.Single(_started).Psi);
        Assert.DoesNotContain("calc", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("-w stowdeck-g-abcd1234 new-tab ", line);
        Assert.Contains("--tabColor #8E99AB ", line);
        Assert.Contains(Folder(1), line); // the folder comes from the conversation, not from the file
        await w.OpenGroupAsync("x\" ; calc");
        Assert.Single(_started);
        w.Close();
    });

    [SkippableFact]
    public Task OneMoreSessionJoinsItsGroupsWindow() => UiThread.Run(async () =>
    {
        Skip.If(Launcher.FindWindowsTerminal() == null, "Windows Terminal isn't installed.");
        new AppSettings { OpenIn = OpenMode.WindowsTerminalTab }.Save();
        Groups.Update(d => { GroupRules.Move(d, new[] { new GroupMember(G(1), Folder(1), "t") }, GroupRules.Create(d, "Apps", "teal").Id, DateTimeOffset.Now); return true; });
        var id = Groups.Current.Groups[0].Id;
        var w = await Open();
        await w.OpenRowAsync(w.CurrentList.Items.OfType<CurrentRow>().Single());
        Assert.Contains($"-w stowdeck-g-{id} new-tab ", _started[0].Psi.Arguments);
        Assert.Equal(LaunchGuard.Open, _started[0].Action);
        // From Recent as well, where the row itself doesn't know its group; and a session outside groups gets a new window.
        var store = new SessionStore(Path.Combine(_dir, "projects"));
        await w.OpenRowAsync(new RecentRow { Info = store.GetSession(G(2), Folder(2))! });
        Assert.Matches(@"^-w stowdeck-\d{8}-\d{6} new-tab ", _started[1].Psi.Arguments);
        Groups.Update(d => GroupRules.Move(d, new[] { new GroupMember(G(4), Folder(4), "t") }, id, DateTimeOffset.Now));
        await w.OpenRowAsync(new RecentRow { Info = store.GetSession(G(4), Folder(4))! });
        Assert.Contains($"-w stowdeck-g-{id} new-tab ", _started[2].Psi.Arguments);
        w.Close();
    });
}
