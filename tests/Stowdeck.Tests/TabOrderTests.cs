using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck.Tests;

/// <summary>
/// A snapshot keeps the order of the tabs: the rule, the time limit, and all three ways of saving. Every process, window and tab here is
/// made up. No window is opened or read, and nothing is started: opening again goes as far as the command line.
/// </summary>
public sealed class TabOrderTests : IDisposable
{
    private const int Home = 700, Other = 800;
    private static readonly DateTimeOffset T = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-tabs-" + Guid.NewGuid().ToString("N"));

    private readonly Dictionary<int, Native.ProcessFacts> _procs = new() { [20] = new(@"C:\x\WindowsTerminal.exe", T.ToFileTime(), 1) };
    private readonly List<Native.ConsoleOwner> _consoles = new();
    private readonly Dictionary<IntPtr, IntPtr> _owners = new();
    private readonly Dictionary<int, string> _commandLines = new();
    private readonly List<RunningEntry> _entries = new();
    private readonly Dictionary<IntPtr, Func<IReadOnlyList<string?>?>> _strips = new();

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static string G(int n) => $"{n:x8}-0000-4000-8000-{n:x12}";
    private string Folder(int n) => Path.Combine(_dir, "work", "proj" + n);

    /// <summary>A shell in a tab or pane of a Terminal window, or in a console window of its own (0). It starts at minute n unless told otherwise.</summary>
    private void Shell(int n, int window = Home, string exe = "powershell.exe", int? started = null)
    {
        _procs[100 + n] = new(@"C:\x\" + exe, T.AddMinutes(started ?? n).ToFileTime(), window == 0 ? 1 : 20);
        _consoles.Add(new(100 + n, window == 0 ? Native.ConsoleKind.Classic : Native.ConsoleKind.Pseudo, true, 600 + n));
        if (window != 0) _owners[600 + n] = window;
    }

    /// <summary>Claude Code in such a shell. It was used last in the opposite order, so an order of last use would show.</summary>
    /// <param name="kept">Opened by Stowdeck with this name, which its tab keeps.</param>
    private void Claude(int n, string? title = null, int window = Home, string? kept = null, int? started = null, int? session = null)
    {
        Shell(n, window, started: started);
        if (kept != null) _commandLines[100 + n] = Regex.Match(Launcher.BuildTabArgs(new LaunchItem(@"C:\a", G(n), "a", kept), "claude"), "\"[^\"]*powershell.*$").Value;
        InShell(n, 1000 + n, 100 + n, title, session);
    }

    private void InShell(int n, int pid, int parent, string? title, int? session = null)
    {
        _procs[pid] = new(@"C:\x\claude.exe", T.AddHours(10).AddMinutes(-n).ToFileTime(), parent); // Claude itself was started again later, in another order
        var id = G(session ?? n);
        _entries.Add(new(new RunningSession { Pid = pid, SessionId = id, Cwd = Folder(n), State = RunState.Idle, StartedAt = T.AddHours(10).AddMinutes(-n) },
            new SessionInfo { SessionId = id, FilePath = "f", ProjectDir = Folder(n), Title = title, LastActive = T.AddHours(20).AddMinutes(-n) }, false));
    }

    private void Tabs(int window, params string?[] names) => _strips[window] = () => names;

    private TabOrder Order(int limit = 5000) => new(new TabOrder.Source(
        new WindowFinder.Source(() => _consoles, p => _procs.GetValueOrDefault(p), path => path?.EndsWith("WindowsTerminal.exe") == true || path?.EndsWith("Code.exe") == true,
            h => _owners.GetValueOrDefault(h, h), h => _owners.ContainsValue(h) ? new(WindowFinder.TerminalClass, 20, true, false) : new("other", 1, true, false)),
        p => _commandLines.GetValueOrDefault(p), w => _strips.TryGetValue(w, out var read) ? read() : null), TimeSpan.FromMilliseconds(limit));

    /// <summary>The numbers of the sessions in the order they're saved in. They go in as they're listed, last used first.</summary>
    private string Saved(int limit = 5000)
    {
        var listed = _entries.OrderByDescending(e => e.LastActive).ToList();
        return string.Join(" ", Order(limit).Read(() => listed).Sort(listed).Select(e => e.Running.Pid - 1000));
    }

    // ------------------------------------------------------------ the rule

    [Fact]
    public void TabsThatWereMovedKeepTheirPlaces()
    {
        for (int n = 1; n <= 5; n++) Claude(n, "Task " + n, kept: n == 3 ? "Harbour; \"mine\" ‘now’ (it's)" : null);
        Tabs(Home, "✳ Task 4", "Harbour mine now (it's)", "⠂ Task 1", "Task  5", "✳\uFE0F Task 2");
        Assert.Equal("4 3 1 5 2", Saved());
    }

    [Fact]
    public void ANameThatIsntTheTabsIsUnmatchedAndTheRestStaysRight()
    {
        for (int n = 1; n <= 5; n++) Claude(n, "Task " + n);
        Tabs(Home, "Task 5", "Renamed by hand", "Task 1", "Task 4", "Task 3"); // one is left, and one place
        Assert.Equal("5 2 1 4 3", Saved());
        Tabs(Home, "Task 5", null, "Task 1", " ", "✳ Claude Code");            // several are: oldest first in the places left
        Assert.Equal("5 2 1 3 4", Saved());
        Tabs(Home, null, null, null, null, null);
        Assert.Equal("1 2 3 4 5", Saved());
        _strips.Clear();                                                       // no row of tabs at all
        Assert.Equal("1 2 3 4 5", Saved());
    }

    [Fact]
    public void TwoWithTheSameNameShareTheirPlacesAndNothingIsLost()
    {
        Claude(1, "Same"); Claude(2, "Two"); Claude(3, "Three"); Claude(4, "Same"); Shell(5, exe: "cmd.exe");
        Tabs(Home, "Command Prompt", "Three", "✳ Same", "Two", "Same");
        Assert.Equal("3 1 2 4", Saved());
        Tabs(Home, "Command Prompt", "Three", "✳ Same", "Two", "Something else"); // which of the two it is isn't guessed: both take what's left
        Assert.Equal("1 3 4 2", Saved());
        Claude(6, "Six");
        Tabs(Home, "Six", "Three", "Same", "Same", "Same", "Two");               // three tabs and two that are called that
        Assert.Equal("6 3 1 4 2", Saved());
    }

    [Fact]
    public void OneThatCouldBeEitherOfTwoTabsIsUnmatched()
    {
        Claude(1, "Title"); Claude(2, "Two"); Claude(3, "Three");
        _entries[0] = _entries[0] with { Running = _entries[0].Running with { Name = "Name" } };
        Tabs(Home, "Three", "Title", "Two");
        Assert.Equal("3 1 2", Saved());
        Shell(4, started: 0);
        Tabs(Home, "Name", "Three", "Title", "Two"); // it's in one of these two and the older shell in the other, so they go by their start
        Assert.Equal("3 1 2", Saved());
        // A name that a tab keeps is the only one that counts, whatever Claude Code calls the session
        _entries.Clear(); _consoles.Clear();
        Claude(1, "Two", kept: "Kept"); Claude(2, "Two"); Claude(3, "Three");
        Tabs(Home, "Three", "Two", "Kept");
        Assert.Equal("3 2 1", Saved());
    }

    [Fact]
    public void WithTwoPanesOrASettingsTabTheUnmatchedFollowTheOneOpenedBefore()
    {
        for (int n = 1; n <= 5; n++) Claude(n, "Task " + n);
        Tabs(Home, "Task 5", "Task 2", "Task 1", "Task 4");                       // 3 is in a pane beside one of these
        Assert.Equal("5 2 3 1 4", Saved());
        Tabs(Home, "Settings", "Task 5", "What's this", "Task 2", "Something", "Task 4"); // 1 and 3 are in two of three
        Assert.Equal("1 5 2 3 4", Saved());
    }

    [Fact]
    public void WindowsComeOneByOneTheOldestFirst()
    {
        Claude(1, "A", Other); Claude(2, "B"); Claude(3, "C", Other); Claude(4, "D"); Claude(5, "E", 0); Claude(6, "B", Other); Claude(7, "F", 900);
        Tabs(Home, "D", "B"); Tabs(Other, "B", "C", "A");                         // the same name in another window is no problem
        Assert.Equal("6 3 1 4 2 5 7", Saved());                                   // 5 is in a PowerShell window, and nothing can be read of 7's
        _strips[Other] = () => throw new InvalidOperationException("closing");    // only that window goes without
        Assert.Equal("1 3 6 4 2 5 7", Saved());
    }

    [Fact]
    public void OutsideWindowsTerminalItsWhenTheShellStarted()
    {
        Claude(9, "Nine", 0, started: 3); Claude(1, "One"); Claude(5, "Five");
        // An editor's terminal has a hidden console window that's in no Terminal window; the last one has none at all, so only its own start is known
        Shell(2, window: 604); _owners.Remove(602); InShell(2, 1002, 102, "Two");
        InShell(7, 1007, 4444, "Seven");
        Tabs(Home, "Five", "One");
        Assert.Equal("5 1 2 9 7", Saved());
    }

    [Fact]
    public void OneOpenTwiceGoesWhereItsFirstTabIs()
    {
        Claude(1, "Task 1"); Claude(2, "Twice", session: 2); Claude(3, "Twice", session: 2);
        Tabs(Home, "Twice", "Task 1", "Twice");
        var listed = _entries.OrderByDescending(e => e.LastActive).ToList();
        Assert.Equal(new[] { G(2), G(1) }, SessionQueries.BuildSnapshot(Order().Read(() => listed).Sort(listed), "n", null, T).Snapshot.Sessions.Select(s => s.SessionId));
    }

    [Theory]
    [InlineData("✳ Fix the roof", "Fix the roof")]
    [InlineData("⠐ Fix  the\troof ", "Fix the roof")]
    [InlineData("* Fix the roof", "Fix the roof")]
    [InlineData("- Fix the roof", "- Fix the roof")]
    [InlineData("A roof", "A roof")]
    [InlineData("✳", "✳")]
    [InlineData("✳ Claude Code", null)]
    [InlineData("claude", null)]
    [InlineData("\u200B ", null)]
    [InlineData(null, null)]
    public void ATabsNameIsReadWithoutTheSignInFront(string? tab, string? name) => Assert.Equal(name, TabOrder.Plain(tab));

    [Fact]
    public void OnlyAShellStowdeckOpenedWithANameHasAKeptTitle()
    {
        static string Line(LaunchItem it, string? config = null) => Regex.Match(Launcher.BuildTabArgs(it, "claude", config), "\"[^\"]*powershell.*$").Value;
        var long1 = new string('L', 70);
        foreach (var name in new[] { "Harbour", "It's ‘here’; \"100%\"", "' } catch { }; x", "-x", long1 })
            Assert.Equal(Launcher.SafeTitle(name), Launcher.KeptTitle(Line(new LaunchItem(@"C:\a", G(1), "a", name), @"D:\it's")));
        Assert.Null(Launcher.KeptTitle(Line(new LaunchItem(@"C:\a", G(1), "a"))));                                               // Claude Code writes that title
        Assert.Null(Launcher.KeptTitle(Line(new LaunchItem(@"C:\a", null, "a", "Dev", new TerminalCommand(null, "", "", true)))));         // the program in it may
        Assert.All(new[] { null, "", "powershell.exe", "powershell.exe -NoLogo -NoExit -EncodedCommand !!", "powershell.exe -NoLogo -NoExit -EncodedCommand abc", "cmd.exe /c x" }, l => Assert.Null(Launcher.KeptTitle(l)));
    }

    // ------------------------------------------------------------ the time limit

    [Fact]
    public void AWindowThatDoesntAnswerHoldsNothingUp()
    {
        using var answer = new ManualResetEventSlim();
        using var ended = new ManualResetEventSlim();
        Claude(1, "A", Other); Claude(2, "B"); Claude(3, "C", Other); Claude(4, "D");
        Tabs(Other, "C", "A");
        _strips[Home] = () => { answer.Wait(TimeSpan.FromSeconds(20)); ended.Set(); return new[] { "D", "B" }; };
        var clock = Stopwatch.StartNew();
        Assert.Equal("3 1 2 4", Saved(limit: 300)); // that window by the start of its shells, and the one that was read before it by its tabs
        Assert.InRange(clock.ElapsedMilliseconds, 250, 5000);
        answer.Set();
        Assert.True(ended.Wait(TimeSpan.FromSeconds(20)));
        Assert.Equal("3 1 4 2", Saved());
    }

    [Fact]
    public void WhateverGoesWrongItsStillSavedByStart()
    {
        for (int n = 1; n <= 3; n++) Claude(n, "Task " + n);
        var picked = _entries.Select(e => Candidate(e)).ToList();
        var broken = Order().Read(() => throw new IOException("made up"));
        Assert.Equal("3 2 1", string.Join(" ", broken.Sort(_entries).Select(e => e.Running.Pid - 1000)));                          // only Claude's own start is known then
        Assert.Equal(new[] { G(3), G(2), G(1) }, SnapshotSaving.InTabOrder(picked, Order(), () => throw new IOException("made up")).Select(c => c.SessionId));
        using var stop = new ManualResetEventSlim();
        var clock = Stopwatch.StartNew();
        Assert.Equal(3, SnapshotSaving.InTabOrder(picked, Order(200), () => { stop.Wait(TimeSpan.FromSeconds(20)); return _entries; }).Count);
        Assert.InRange(clock.ElapsedMilliseconds, 150, 5000);
        stop.Set();
    }

    // ------------------------------------------------------------ the ways of saving

    private static SaveCandidate Candidate(RunningEntry e, SnapshotGroup? group = null) => SnapshotSaving.Candidate(new CurrentRow(e.Running, e.Info, false), group, tick: true);

    /// <summary>The same sessions as files, for what reads them itself.</summary>
    private Cli.SaveSources OnDisk(string snapshots, GroupStore groups)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sessions"));
        foreach (var e in _entries)
        {
            var d = Path.Combine(_dir, "projects", SessionStore.EncodeProjectDir(e.ProjectDir!));
            Directory.CreateDirectory(d);
            File.WriteAllLines(Path.Combine(d, e.Running.SessionId + ".jsonl"), new[]
            {
                JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = "hi" }, timestamp = e.LastActive!.Value.UtcDateTime.ToString("o"), cwd = e.ProjectDir }),
                JsonSerializer.Serialize(new { type = "ai-title", aiTitle = e.Info!.Title }),
            });
            File.WriteAllText(Path.Combine(_dir, "sessions", e.Running.Pid + ".json"), JsonSerializer.Serialize(new
                { pid = e.Running.Pid, sessionId = e.Running.SessionId, cwd = e.ProjectDir, status = "idle", startedAt = e.Running.StartedAt!.Value.ToUnixTimeMilliseconds() }));
        }
        var scanner = new RunningScanner(Path.Combine(_dir, "sessions"), new RunningScanner.ProcessSource(() => _entries.ToDictionary(e => e.Running.Pid, _ => "claude"), p => _procs.GetValueOrDefault(p), _ => null), null, _ => { });
        return new(scanner, new SessionStore(Path.Combine(_dir, "projects")), Order(), new NicknameStore(Path.Combine(_dir, "names.json")), groups, new SnapshotStore(Path.Combine(_dir, snapshots)));
    }

    private static Snapshot Only(Cli.SaveSources s) => Assert.Single(s.Snapshots.List()).Snapshot!;
    private static string Numbers(IEnumerable<string?> ids) => string.Join(" ", ids.Select(id => Convert.ToInt32(id![..8], 16)));

    [Fact]
    public void AllThreeWaysOfSavingGiveTheSameOrderAndItOpensInThatOrder()
    {
        // Two windows of thirteen and one group's, the tabs moved about; one is renamed, two are called the same and one isn't Claude
        for (int n = 1; n <= 12; n++) Claude(n, n is 4 or 9 ? "Same" : "Task " + n);
        Shell(13, exe: "cmd.exe");
        for (int n = 14; n <= 16; n++) Claude(n, "Task " + n, Other);
        Claude(17, "Task 17", 0);
        Tabs(Home, "Task 12", "Task 2", "Same", "Mine", "Task 1", "Task 6", "Command Prompt", "Task 8", "Same", "Task 11", "Task 5", "Task 10", "Task 3");
        Tabs(Other, "Task 16", "Task 14", "Task 15");
        const string Expected = "12 2 4 7 1 6 8 9 11 5 10 3 16 14 15 17";

        var groups = new GroupStore(Path.Combine(_dir, "groups.json"));
        string group = "";
        groups.Update(d =>
        {
            group = GroupRules.Create(d, "Apps", "teal").Id;
            GroupRules.Move(d, new[] { 14, 15, 16 }.Select(n => new GroupMember(G(n), Folder(n), "t")), group, T);
            return true;
        });

        // The command line, which the plugin runs too
        var cli = OnDisk("cli", groups);
        Assert.Equal(0, Cli.SaveSnapshot(new StringWriter(), new StringWriter(), new CliOptions("--snapshot"), cli));
        Assert.Equal(Expected, Numbers(Only(cli).Sessions.Select(s => s.SessionId)));

        // The connector's save_snapshot
        var mcp = OnDisk("mcp", groups);
        var reply = new McpServer.Handler(new McpServer.LiveActions(mcp)).HandleLine("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"save_snapshot","arguments":{}}}""");
        Assert.NotEqual(true, JsonNode.Parse(reply!)!["result"]!["isError"]?.GetValue<bool>());
        Assert.Equal(Expected, Numbers(Only(mcp).Sessions.Select(s => s.SessionId)));

        // The Save box: what it lists stays last started first, with a closed one, and only what's saved is in the order of the tabs
        var app = OnDisk("app", groups);
        var running = SessionQueries.GetRunning(app.Scanner, app.Store);
        Assert.Equal("1 2 3", Numbers(running.Take(3).Select(e => e.Running.SessionId))); // the last used first, as before
        var rows = CurrentListing.Build(new CurrentListing.Inputs(groups.Current, running, _ => new(null, false), Array.Empty<TerminalSession>(), _ => null, _ => true)).OfType<CurrentRow>().ToList();
        var picked = rows.Select(r => SnapshotSaving.Candidate(r, SnapshotGroup.From(groups.Current.Find(r.GroupId)), true)).ToList();
        picked.Insert(3, new SaveCandidate { SessionId = G(99), ProjectDir = Folder(99) });
        var before = picked.ToList();
        var shell = new SaveCandidate { ProjectDir = @"C:\t", Pid = 113, IsRunning = true, Terminal = new() { Kind = "terminal", Label = "in a tab", ProjectDir = @"C:\t" } };
        var closed = new SaveCandidate { ProjectDir = @"C:\t", Terminal = new() { Kind = "terminal", Label = "closed", ProjectDir = @"C:\t" } };
        picked.InsertRange(0, new[] { closed, shell });
        app.Snapshots.Save(SnapshotSaving.Build("n", null, SnapshotSaving.InTabOrder(picked, app.Tabs, () => SessionQueries.GetRunning(app.Scanner, app.Store)), T));
        Assert.Equal(before, picked.Skip(2));
        Assert.Equal(Expected + " 99", Numbers(Only(app).Sessions.Select(s => s.SessionId)));
        Assert.Equal(new[] { "in a tab", "closed" }, Only(app).ValidTerminals.Select(t => t.Label));

        // The same file for an older version
        var old = JsonSerializer.Deserialize<V22.Snapshot>(File.ReadAllText(Directory.GetFiles(cli.Snapshots.Dir).Single()), SnapshotStore.JsonOptions)!;
        Assert.Equal(Expected, Numbers(old.Sessions.Select(s => s.SessionId)));
        Assert.Null(old.Extra);
        Assert.All(old.Sessions, s => Assert.Equal(s.Extra?.Keys.Where(k => k != "group") ?? Array.Empty<string>(), Array.Empty<string>()));

        // What would be started to open it: the group in its own window, and every tab in order
        var items = Only(cli).Sessions.Select(s => new SnapshotSessionRow { Session = s }.ToLaunchItem()!).ToList();
        var windows = Launcher.BuildWtWindows(items, "claude", "stowdeck-new");
        Assert.Equal(new[] { "stowdeck-new", "stowdeck-g-" + group }, windows.Select(w => w.Window).Distinct());
        string Opens(string window) => Numbers(windows.Where(w => w.Window == window)
            .SelectMany(w => Regex.Matches(w.CommandLine, @"-EncodedCommand (\S+)").Select(m => Encoding.Unicode.GetString(Convert.FromBase64String(m.Groups[1].Value))[^36..])));
        Assert.Equal("12 2 4 7 1 6 8 9 11 5 10 3 17", Opens("stowdeck-new"));
        Assert.Equal("16 14 15", Opens("stowdeck-g-" + group));
    }

    [Fact]
    public void WithNothingOpenNoWindowIsLookedAt()
    {
        var picked = new List<SaveCandidate> { new() { SessionId = G(2), ProjectDir = @"C:\b" }, new() { SessionId = G(1), ProjectDir = @"C:\a" } };
        Assert.Same(picked, SnapshotSaving.InTabOrder(picked, Order(), () => throw new Xunit.Sdk.XunitException("looked")));
    }

    // ------------------------------------------------------------ the Save button

    /// <summary>Presses Save on 1, 2 and 3 ticked, and does with it what the main window does once the box has closed.</summary>
    private sealed class Box
    {
        public readonly TaskCompletionSource<List<SaveCandidate>> Order = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly List<Exception> Logged = new();
        public readonly List<SaveCandidate> Picked = Enumerable.Range(1, 3).Select(n => new SaveCandidate { SessionId = G(n), ProjectDir = @"C:\a", Note = "n" + n }).ToList();
        public readonly SavePress Press;
        private readonly SnapshotStore _store;
        public int Asked;

        public Box(string dir, Func<Task<List<SaveCandidate>>>? order = null, int limit = 20_000)
        {
            _store = new SnapshotStore(dir);
            Press = new SavePress(_ => { Asked++; return order?.Invoke() ?? Order.Task; }, Logged.Add, TimeSpan.FromMilliseconds(limit));
        }

        public Task<bool> Save() => Press.PressAsync("Mine", " why ", Picked);
        public List<SaveCandidate> Turned => Enumerable.Reverse(Picked).ToList();

        public string Saved()
        {
            if (Press.Result is { } result) _store.Save(result);
            var s = Assert.Single(_store.List()).Snapshot!;
            Assert.Equal(("Mine", "why"), (s.Name, s.Note));
            Assert.All(s.Sessions, x => Assert.Equal("n" + Numbers(new[] { x.SessionId }), x.Note));
            return Numbers(s.Sessions.Select(x => x.SessionId));
        }
    }

    [Fact]
    public async Task SaveWaitsForTheOrderAndPressingItTwiceSavesOnce()
    {
        var box = new Box(_dir);
        Assert.False(box.Press.Saving);
        var first = box.Save();
        Assert.True(box.Press.Saving); // so the box stays, and nothing in it can be pressed
        Assert.Null(box.Press.Result);
        Assert.False(await box.Save());
        box.Order.SetResult(box.Turned);
        Assert.True(await first);
        Assert.False(box.Press.Saving);
        Assert.False(await box.Save()); // nor afterwards
        Assert.Equal((1, "3 2 1"), (box.Asked, box.Saved()));
        Assert.Empty(box.Logged);
    }

    [Fact]
    public async Task ABoxThatsClosedWhileSavingIsSavedAsItWasListed()
    {
        var box = new Box(_dir);
        var press = box.Save();
        box.Press.Closed(); // the app exits, say, and doesn't ask
        var result = box.Press.Result;
        Assert.NotNull(result);
        Assert.False(box.Press.Saving);
        box.Order.SetResult(box.Turned); // too late: it may have been saved already
        Assert.True(await press);
        Assert.Same(result, box.Press.Result);
        Assert.Equal("1 2 3", box.Saved());

        var cancelled = new Box(_dir);
        cancelled.Press.Closed();
        Assert.Null(cancelled.Press.Result); // Save was never pressed
    }

    [Fact]
    public async Task WhenTheOrderFailsItsLoggedAndSavedAsItWasListed()
    {
        var made = new IOException("made up");
        foreach (var (name, order) in new (string, Func<Task<List<SaveCandidate>>>)[] { ("at once", () => throw made), ("later", async () => { await Task.Yield(); throw made; }) })
        {
            var box = new Box(Path.Combine(_dir, name), order);
            Assert.True(await box.Save());
            Assert.Equal((false, "1 2 3"), (box.Press.Saving, box.Saved()));
            Assert.Same(made, Assert.Single(box.Logged));
        }
        var late = new Box(Path.Combine(_dir, "never"), limit: 100); // it never comes
        Assert.True(await late.Save().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal((false, "1 2 3"), (late.Press.Saving, late.Saved()));
        Assert.IsType<TimeoutException>(Assert.Single(late.Logged));
    }

    /// <summary>Structural guard, as the windows themselves can't be opened here: the main window gives the box the order of the tabs, and the box uses it.</summary>
    [Fact]
    public void TheMainWindowGivesTheSaveBoxTheOrderOfTheTabs()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Stowdeck.sln"))) dir = dir.Parent;
        string Code(string file) => Regex.Replace(File.ReadAllText(Path.Combine(dir!.FullName, "src", "Stowdeck", file)), @"(?m)//.*$", ""); // not the comments
        var main = Code("MainWindow.xaml.cs");
        Assert.Single(Regex.Matches(main, @"new SaveSnapshotWindow\("));
        Assert.Contains("new SaveSnapshotWindow(candidates, InTabOrderAsync)", main);
        Assert.Matches(@"InTabOrderAsync\(List<SaveCandidate> picked\)\s*\{[^}]*return await Task\.Run\(\(\) => SnapshotSaving\.InTabOrder\(picked, _tabOrder, ", main);
        Assert.Contains("_tabOrder = sources.Tabs;", main);
        Assert.Matches(@"dlg\.ShowDialog\(\);\s*if \(dlg\.Result == null\) return;", main); // not by ShowDialog's answer: it's false when the app exits meanwhile
        var box = Code("SaveSnapshotWindow.xaml.cs");
        Assert.Contains("new SavePress(inOrder, App.Log)", box);
        Assert.Matches(@"OnClosing\([^)]*\)\s*\{\s*if \(_press\.Saving\) e\.Cancel = true;", box);
        Assert.Matches(@"OnClosed\([^)]*\)\s*\{[^}]*_press\.Closed\(\);", box);
        Assert.DoesNotContain("IsVisible", box);
        Assert.Contains("Body.IsEnabled = false;", box); // nothing changes after the press
        Assert.Contains("if (await press && !_closed) DialogResult = true;", box); // a closed box takes no answer any more
    }
}
