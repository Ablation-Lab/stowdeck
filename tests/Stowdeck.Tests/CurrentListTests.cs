using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Input;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck.Tests;

/// <summary>The Current list: headings, rows, and an order that no refresh changes.</summary>
public sealed class CurrentListingTests
{
    private static string G(int n) => $"{n:x8}-0000-4000-8000-{n:x12}";
    private static readonly DateTimeOffset T = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static RunningEntry Entry(int n, RunState state = RunState.Idle, double started = 0, int? pid = null, DateTimeOffset? active = null) =>
        new(new RunningSession { Pid = pid ?? n, SessionId = state is RunState.Unmatched or RunState.Starting ? null : G(n), Cwd = $@"C:\p{n}", State = state, StartedAt = T.AddHours(started) },
            state is RunState.Unmatched or RunState.Starting ? null : Info(n, active), false);

    private static SessionInfo Info(int n, DateTimeOffset? active = null) => new() { SessionId = G(n), FilePath = "f" + n, ProjectDir = $@"C:\p{n}", Title = "Session number " + n, LastActive = active ?? T };

    private static List<IListRow> Build(GroupData data, IEnumerable<RunningEntry> running, Func<string, CurrentListing.ClosedSession>? closed = null, params TerminalSession[] terminals) =>
        CurrentListing.Build(new CurrentListing.Inputs(data, running.ToList(), e => closed?.Invoke(e.Id) ?? new(new SessionInfo { SessionId = e.Id, FilePath = "f", ProjectDir = @"C:\x", Title = "Closed one", LastActive = T }, true),
            terminals, _ => null, _ => true));

    private static string Show(IEnumerable<IListRow> rows) => string.Join(" | ", rows.Select(r => r switch
    {
        GroupHeadingRow h => $"[{h.Name}: {h.CountText}]",
        CurrentRow c => (c.IsOpen ? "" : "closed ") + (c.SessionId == null ? c.StatusText + " " + c.Pid : int.Parse(c.SessionId[..8], System.Globalization.NumberStyles.HexNumber).ToString()),
        GroupTerminalRow t => (t.IsOpen ? "" : "closed ") + "terminal " + t.MainLabel,
        _ => "?",
    }));

    private static GroupData Groups(params (string Name, int[] Sessions)[] groups)
    {
        var d = new GroupData();
        foreach (var (name, sessions) in groups)
            GroupRules.Move(d, sessions.Select(n => new GroupMember(G(n), $@"C:\p{n}", "t")), GroupRules.Create(d, name, "teal").Id, T);
        return d;
    }

    [Fact]
    public void WithoutGroupsItIsAPlainListNewestStartFirst()
    {
        var rows = Build(new GroupData(), new[] { Entry(1, started: 1), Entry(2, RunState.Unmatched, 9), Entry(3, started: 3), Entry(4, RunState.Starting, 8), Entry(5, started: 2) });
        Assert.Equal("3 | 5 | 1 | unmatched 2 | starting 4", Show(rows));
        Assert.All(rows.OfType<SessionRow>(), r => Assert.Equal(0, r.Indent.Value));
    }

    [Fact]
    public void GroupsComeInYourOrderThenTheRest()
    {
        var d = Groups(("Apps", new[] { 2, 1 }), ("Research", new[] { 3, 9 }), ("Empty", Array.Empty<int>()));
        var rows = Build(d, new[] { Entry(1, started: 5), Entry(2), Entry(3), Entry(4), Entry(5, RunState.Unmatched) });
        Assert.Equal("[Apps: 2 open] | 2 | 1 | [Research: 1 open, 1 closed] | 3 | closed 9 | [Empty: empty] | [Not in a group: 2] | 4 | unmatched 5", Show(rows)); // in a group: the order they were added
        GroupRules.Shift(d, d.Groups[1].Id, -1);
        Assert.StartsWith("[Research", Show(Build(d, Array.Empty<RunningEntry>())));
        Assert.DoesNotContain("Not in a group", Show(Build(d, new[] { Entry(1) })));
    }

    [Fact]
    public void RowsNeverMoveOnARefresh()
    {
        var d = Groups(("Apps", new[] { 1, 2, 3 }));
        var rows = new ObservableCollection<IListRow>();
        RunningEntry[] At(int minute, params RunState[] states) => Enumerable.Range(1, 6).Select(n => Entry(n, states[(n + minute) % states.Length], started: n, active: T.AddMinutes(minute * 7 % (n + 3)))).ToArray();
        CurrentListing.Sync(rows, Build(d, At(0, RunState.Idle)));
        var before = Show(rows);
        var objects = rows.ToList();
        int moves = 0;
        rows.CollectionChanged += (_, _) => moves++;
        for (int minute = 1; minute < 20; minute++)
        {
            var fresh = At(minute, RunState.Working, RunState.Idle, RunState.Waiting);
            Random.Shared.Shuffle(fresh); // the scan's own order means nothing
            CurrentListing.Sync(rows, Build(d, fresh));
        }
        Assert.Equal(before, Show(rows));
        Assert.Equal(0, moves);
        Assert.Equal(objects, rows); // the same row objects: selection, focus and scrolling stay put
    }

    [Fact]
    public void ClosingAndReopeningKeepsTheRowAndItsPlace()
    {
        var d = Groups(("Apps", new[] { 1, 2, 3 }));
        var rows = new ObservableCollection<IListRow>();
        CurrentListing.Sync(rows, Build(d, new[] { Entry(1), Entry(2), Entry(3) }));
        var second = rows[2];
        CurrentListing.Sync(rows, Build(d, new[] { Entry(1), Entry(3) }));
        Assert.Equal("[Apps: 2 open, 1 closed] | 1 | closed 2 | 3", Show(rows));
        Assert.Same(second, rows[2]);
        CurrentListing.Sync(rows, Build(d, new[] { Entry(3), Entry(2, pid: 77), Entry(1) }));
        Assert.Equal("[Apps: 3 open] | 1 | 2 | 3", Show(rows));
        Assert.Same(second, rows[2]);
        Assert.Equal(77, ((CurrentRow)rows[2]).Pid);
    }

    [Fact]
    public void SecondCopiesHaveTheirOwnRowsAndKeysAreUnique()
    {
        var d = Groups(("Apps", new[] { 1 }));
        var rows = Build(d, new[] { Entry(1, pid: 10, started: 1), Entry(1, pid: 11, started: 2), Entry(4, pid: 12), Entry(4, pid: 13) });
        Assert.Equal("[Apps: 2 open] | 1 | 1 | [Not in a group: 2] | 4 | 4", Show(rows));
        Assert.Equal(rows.Count, rows.Select(r => r.Key).Distinct().Count());
    }

    [Fact]
    public void ASessionListedInTwoGroupsShowsInTheFirst()
    {
        var d = Groups(("One", new[] { 1 }), ("Two", new[] { 2 }));
        d.Groups[1].Sessions.Add(new GroupSession { Id = G(1).ToUpperInvariant() }); // only a hand-edited file could
        Assert.Equal("[One: 1 open] | 1 | [Two: 1 closed] | closed 2", Show(Build(d, new[] { Entry(1) })));
    }

    [Fact]
    public void AClosedSessionWhoseFileHasGoneSaysSo()
    {
        var d = Groups(("Apps", new[] { 1, 2, 3 }));
        d.Groups[0].Sessions[0].Title = "Remembered title";
        var rows = Build(d, Array.Empty<RunningEntry>(), id => id == G(1) ? new(null, false) : id == G(2) ? new(null, true) : new(Info(3), true));
        var (heading, gone, empty, fine) = ((GroupHeadingRow)rows[0], (CurrentRow)rows[1], (CurrentRow)rows[2], (CurrentRow)rows[3]);
        Assert.Equal(("Remembered title", "Can't resume: its conversation file has gone", "Remove"), (gone.MainLabel, gone.Problem, gone.ButtonText));
        Assert.Equal((false, true), (gone.CanOpen, gone.CanPress));
        Assert.Null(gone.ToLaunchItem());
        Assert.Equal((null, "Open", false), (empty.Problem, empty.ButtonText, empty.CanPress)); // the file is there, but nothing was said in it
        Assert.Equal(("Open", true, true), (fine.ButtonText, fine.CanPress, fine.IsDimmed));
        Assert.Equal(("3 closed", "Open 1"), (heading.CountText, heading.OpenText)); // only what can be opened is counted
        Assert.Equal(System.Windows.Visibility.Visible, heading.OpenVisibility);
        var none = (GroupHeadingRow)Build(d, new[] { Entry(3) }, _ => new(null, false))[0];
        Assert.Equal(System.Windows.Visibility.Collapsed, none.OpenVisibility);
    }

    [Fact]
    public void AFoldedHeadingNamesItsSessionsAndSaysWhatNeedsYou()
    {
        var d = Groups(("Paused", new[] { 1, 2, 3 }));
        d.Groups[0].Folded = true;
        var rows = Build(d, new[] { Entry(1, RunState.Working), Entry(2, RunState.Waiting), Entry(3) });
        var h = (GroupHeadingRow)rows[0];
        Assert.Equal(("Session number 1, Session number 2, Session number 3", "1 working", "1 needs you"), (h.Names, h.WorkingText, h.NeedsYouText));
        Assert.Equal(System.Windows.Visibility.Visible, h.FoldedVisibility);
        Assert.All(rows.Skip(1), r => Assert.False(r.IsListed));
    }

    [Fact]
    public void GroupedTerminalsShowUnderTheirHeading()
    {
        var d = Groups(("Apps", new[] { 1 }));
        TerminalSession Live(int pid, string? command) => new() { RootPid = pid, RootName = "powershell.exe", ShellName = "PowerShell", CommandPath = command == null ? null : @"C:\n.exe", CommandLine = command, Folder = @"C:\a", StartedAt = T };
        GroupRules.MoveTerminals(d, new[] { Live(5, "n.exe dev"), Live(5, "n.exe other") }.Select(t => (TerminalCommands.ToSnapshot(t), (string?)null)), d.Groups[0].Id);
        var rows = Build(d, new[] { Entry(1) }, null, Live(50, "n.exe dev"), Live(51, "n.exe unrelated"));
        Assert.Equal("[Apps: 2 open, 1 closed] | 1 | terminal PowerShell | closed terminal PowerShell", Show(rows));
        var (open, closed) = ((GroupTerminalRow)rows[2], (GroupTerminalRow)rows[3]);
        Assert.Equal((50, "Show", null), (open.Pid, open.ButtonText, open.ToLaunchItem()));
        Assert.Equal(("Open", null), (closed.ButtonText, closed.ToLaunchItem())); // never a plain launch: its command is shown first
        Assert.Contains("exact command", closed.OpenTooltip);
        Assert.Equal(1, ((GroupHeadingRow)rows[0]).CanOpen);
    }
}

/// <summary>A list item is read out as its row's text, so no row may fall back to its class name.</summary>
public sealed class ScreenReaderTests
{
    [Fact]
    public void EveryRowSaysWhatItIs()
    {
        const string id = "aaaa1111-0000-4000-8000-000000000001";
        var info = new SessionInfo { SessionId = id, FilePath = "f", ProjectDir = @"C:\work\app", Title = "Fix login", LastActive = DateTimeOffset.Now };
        var open = new CurrentRow(new RunningSession { Pid = 1, SessionId = id, State = RunState.Waiting, StatusUpdatedAt = DateTimeOffset.Now.AddMinutes(-2) }, info, false);
        Assert.Equal("Fix login, needs you 2m, in app", open.ToString());
        Assert.Contains("Can't resume", new CurrentRow(new GroupSession { Id = id, Title = "Fix login" }, null, true, false).ToString());
        var live = new TerminalSession { RootPid = 1, RootName = "cmd.exe", ShellName = "Command Prompt", Folder = @"C:\work\app" };
        var saved = TerminalCommands.ToSnapshot(live);
        var snapshot = new SnapshotSessionRow { Session = new SnapshotSession { SessionId = id, ProjectDir = @"C:\work\app", Title = "Fix login", Note = "nearly done" } };
        Assert.Equal("Fix login, closed, nearly done, in app", snapshot.ToString());
        object[] rows =
        {
            open, new RecentRow { Info = info }, new GroupHeadingRow { Id = "abcd1234" }.Fill("Apps", "teal", false, new[] { open }), new GroupTerminalRow(saved, live, false), new TerminalRow(live),
            snapshot, new SnapshotTerminalRow { Terminal = saved }, new SnapshotHeadingRow { Rows = new[] { snapshot } }, new SnapshotListItem { File = new SnapshotFile { Path = "x.json", Error = "bad" } },
            new TerminalRunRow(TerminalCommands.Plan(saved)), new SaveCandidate { ProjectDir = @"C:\work\app", Title = "Fix login" }, new GroupCandidate { Member = new GroupMember(id, @"C:\work\app", null), Label = "Fix login" },
            new NewSessionWindow.FolderChoice(@"C:\work\app", "app"),
        };
        Assert.All(rows, r => Assert.DoesNotContain("Stowdeck.", r.ToString()));
        Assert.All(rows, r => Assert.False(string.IsNullOrWhiteSpace(r.ToString())));
    }
}

/// <summary>Groups on a real window (never shown), with its own fake sessions and files.</summary>
[Collection(UiThread.Collection)]
public sealed class GroupWindowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-gui-" + Guid.NewGuid().ToString("N"));
    private readonly List<int> _running = new();
    private readonly List<Message> _asked = new();
    private int _answer;
    private readonly List<Native.ProcEntry> _procs = new();
    private readonly List<Native.ConsoleOwner> _consoles = new();

    private void Shell(int pid, bool codex = false)
    {
        if (_procs.Count == 0) _procs.Add(new(5, 1, "WindowsTerminal.exe"));
        _procs.Add(new(pid, 5, "cmd.exe"));
        if (codex) _procs.Add(new(pid + 1, pid, "codex.exe"));
        _consoles.Add(new(pid, Native.ConsoleKind.Pseudo));
    }

    public GroupWindowTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sessions"));
        for (int n = 1; n <= 5; n++) Session(n, running: n != 5);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static string G(int n) => $"{n:x8}-0000-4000-8000-{n:x12}";
    private string Folder(int n) => Path.Combine(_dir, "work", "proj" + n);

    private void Session(int n, bool running)
    {
        Directory.CreateDirectory(Folder(n));
        var d = Path.Combine(_dir, "projects", SessionStore.EncodeProjectDir(Folder(n)));
        Directory.CreateDirectory(d);
        File.WriteAllLines(Path.Combine(d, G(n) + ".jsonl"), new[]
        {
            JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = "do the thing " + n }, timestamp = "2026-12-01T10:00:00Z", cwd = Folder(n) }),
            JsonSerializer.Serialize(new { type = "ai-title", aiTitle = "Task number " + n }),
        });
        if (!running) return;
        _running.Add(1000 + n);
        File.WriteAllText(Path.Combine(_dir, "sessions", 1000 + n + ".json"), JsonSerializer.Serialize(new { pid = 1000 + n, sessionId = G(n), cwd = Folder(n), status = "idle", startedAt = 1_760_000_000_000 + n }));
    }

    private GroupStore Groups => new(Path.Combine(_dir, "groups.json"));

    private async Task<MainWindow> Open()
    {
        var window = new MainWindow(new MainWindow.Sources
        {
            Store = new SessionStore(Path.Combine(_dir, "projects")),
            Scanner = new RunningScanner(Path.Combine(_dir, "sessions"), new RunningScanner.ProcessSource(() => _running.ToDictionary(p => p, _ => "claude"), _ => default, _ => null), null, _ => { }),
            Groups = Groups,
            Names = new NicknameStore(Path.Combine(_dir, "names.json")),
            Snapshots = new SnapshotStore(Path.Combine(_dir, "snapshots")),
            Marks = new OpenMarks(_dir),
            Terminals = new TerminalScanner(new TerminalScanner.Source(() => _procs, () => _consoles, p => new Native.ProcessFacts(@"C:\Tools\" + _procs.FirstOrDefault(x => x.Pid == p).ExeName, 1000 + p, null),
                p => p % 10 == 1 ? "codex.exe" : "cmd.exe", _ => Folder(1), _ => false, 1, null)),
        });
        window.Answer = m => { _asked.Add(m); return _answer; };
        await window.RefreshCurrentAgainAsync();
        return window;
    }

    private static string Listed(MainWindow w) => string.Join(" | ", w.CurrentList.Items.Cast<object>().Select(r => r is GroupHeadingRow h ? $"[{h.Name}{(h.ShowsRows ? "" : " folded")}]" : ((SessionRow)r).MainLabel.Replace("Task number ", "")));
    private static void Select(MainWindow w, params int[] numbers)
    {
        w.CurrentList.SelectedItems.Clear();
        foreach (var r in w.CurrentList.Items.OfType<CurrentRow>().Where(r => numbers.Contains(int.Parse(r.MainLabel[^1..])))) w.CurrentList.SelectedItems.Add(r);
    }

    private static async Task Settle(MainWindow w)
    {
        await w.RefreshCurrentAgainAsync();
        await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static MenuItem Item(ItemsControl menu, string text) => menu.Items.OfType<MenuItem>().First(i => ((TextBlock)i.Header).Text == text);
    private static void Click(MenuItem item) => item.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
    private static readonly List<ProjectTool> NoTools = new();

    [Fact]
    public Task MakingAGroupFromSelectedRowsThenMovingAndTakingOut() => UiThread.Run(async () =>
    {
        var w = await Open();
        Assert.Equal("4 | 3 | 2 | 1", Listed(w));
        Assert.Equal(System.Windows.Visibility.Visible, w.GroupHint.Visibility);

        Select(w, 1, 3);
        w.ShowGroupBox = box =>
        {
            Assert.Equal(new[] { "Task number 3", "Task number 1" }, box.Ticked.Select(c => c.Label)); // the selected rows start ticked
            Assert.False(box.RuleBox.IsChecked);                                                        // the rule is off until you tick it
            Assert.Empty(box.Folders);
            Assert.False(box.SaveButton.IsEnabled);                                                     // no name yet
            box.NameBox.Text = "  Apps ";
            Assert.True(box.SaveButton.IsEnabled);
            Assert.Equal("When they start in proj3 or proj1", box.RuleText.Text);
            return true;
        };
        w.NewGroupButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Settle(w);
        Assert.Equal("[Apps] | 3 | 1 | [Not in a group] | 4 | 2", Listed(w));
        Assert.Equal(System.Windows.Visibility.Collapsed, w.GroupHint.Visibility);

        // Move to group works on every selected row, from any of them.
        Select(w, 4, 2);
        var rows = w.CurrentList.SelectedItems.Cast<object>().ToList();
        var menu = w.BuildRowMenu(rows[0], NoTools, null, rows);
        Assert.Equal(new[] { "Move 2 to group", "Copy 2 names" }, RowMenuTests.Texts(menu));
        Click(Item(Item(menu, "Move 2 to group"), "Apps"));
        await Settle(w);
        Assert.Equal("[Apps] | 3 | 1 | 4 | 2", Listed(w));

        var one = w.CurrentList.Items.OfType<CurrentRow>().First(r => r.MainLabel.EndsWith('1'));
        var move = Item(w.BuildRowMenu(one, NoTools, null, new[] { one }), "Move to group");
        Assert.True(Item(move, "Apps").IsChecked);
        Click(Item(move, "Take out of group"));
        await Settle(w);
        Assert.Equal("[Apps] | 3 | 4 | 2 | [Not in a group] | 1", Listed(w));
        Assert.Empty(_asked);
        w.Close();
    });

    [Fact]
    public Task EditingKeepsWhatItDoesNotChange() => UiThread.Run(async () =>
    {
        var store = Groups;
        store.Update(d =>
        {
            var g = GroupRules.Create(d, "Apps", "violet");
            GroupRules.Move(d, new[] { new GroupMember(G(1), Folder(1), "t") }, g.Id, DateTimeOffset.Now);
            g.Sessions.Add(new GroupSession { Id = G(2), AddedBy = "folder", AddedAt = DateTimeOffset.Now });
            GroupRules.SetFolders(d, g, new[] { Folder(2) }, DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
            return true;
        });
        var w = await Open();
        var id = Groups.Current.Groups[0].Id;
        w.ShowGroupBox = box =>
        {
            Assert.Equal(("Apps", "violet"), (box.GroupName, box.Colour));
            Assert.Equal(new[] { Folder(2) }, box.Folders); // not proj1 as well, though its session is ticked
            box.SessionList.Items.Cast<GroupCandidate>().First(c => c.Label.EndsWith('3')).IsChecked = true;
            Assert.Equal(new[] { Folder(2), Folder(3) }, box.Folders); // and the text says so
            Assert.Equal("When they start in proj2 or proj3", box.RuleText.Text);
            box.SessionList.Items.Cast<GroupCandidate>().First(c => c.Label.EndsWith('1')).IsChecked = false;
            box.NameBox.Text = "Renamed";
            return true;
        };
        Click(Item(w.BuildGroupMenu(w.CurrentList.Items.OfType<GroupHeadingRow>().First()), "Rename and edit…"));
        await Settle(w);
        var g = Groups.Current.Find(id)!;
        Assert.Equal("Renamed", g.Name);
        Assert.Equal(new[] { (G(2), "folder"), (G(3), "hand") }, g.Sessions.Select(s => (s.Id, s.AddedBy)));
        Assert.Equal(DateTimeOffset.Parse("2026-01-01T00:00:00Z"), g.Folders[0].Since);

        w.ShowGroupBox = box => // the other app changes the group while the box is open
        {
            Groups.Update(d => { var o = GroupRules.Create(d, "Other", "teal"); d.Find(id)!.Name = "Billing"; return GroupRules.Move(d, new[] { new GroupMember(G(3), Folder(3), "t") }, o.Id, DateTimeOffset.Now); });
            box.ColourList.Items.Cast<GroupWindow.ColourChoice>().ToList().ForEach(c => c.IsChecked = c.Key == "amber");
            return true;
        };
        Click(Item(w.BuildGroupMenu(w.CurrentList.Items.OfType<GroupHeadingRow>().First()), "Rename and edit…"));
        await Settle(w);
        Assert.Equal(("Billing", "amber", "Other"), (Groups.Current.Find(id)!.Name, Groups.Current.Find(id)!.Colour, GroupRules.GroupOf(Groups.Current, G(3))?.Name));

        w.ShowGroupBox = _ => false; // Cancel
        var before = File.ReadAllText(Groups.FilePath);
        Click(Item(w.BuildGroupMenu(w.CurrentList.Items.OfType<GroupHeadingRow>().First()), "Rename and edit…"));
        await Settle(w);
        Assert.Equal(before, File.ReadAllText(Groups.FilePath));
        w.Close();
    });

    [Fact]
    public Task DeletingAsksFirstAndTouchesNoSession() => UiThread.Run(async () =>
    {
        Groups.Update(d => { GroupRules.Move(d, new[] { new GroupMember(G(1), Folder(1), "t"), new GroupMember(G(5), Folder(5), "t") }, GroupRules.Create(d, "Apps", "teal").Id, DateTimeOffset.Now); return true; });
        var w = await Open();
        var files = Directory.GetFiles(Path.Combine(_dir, "projects"), "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
        Assert.Equal("[Apps] | 1 | 5 | [Not in a group] | 4 | 3 | 2", Listed(w));
        _answer = 1; // Cancel
        Click(Item(w.BuildGroupMenu(w.CurrentList.Items.OfType<GroupHeadingRow>().First()), "Delete group…"));
        await Settle(w);
        var asked = Assert.Single(_asked);
        Assert.Contains("aren't touched", asked.Body);
        Assert.Equal(new[] { "Delete group", "Cancel" }, asked.Buttons);
        Assert.Equal((1, 1), (asked.Default, asked.Cancel)); // Enter cancels
        Assert.Single(Groups.Current.Groups);

        _answer = 0;
        Click(Item(w.BuildGroupMenu(w.CurrentList.Items.OfType<GroupHeadingRow>().First()), "Delete group…"));
        await Settle(w);
        Assert.Equal("4 | 3 | 2 | 1", Listed(w)); // the open one is still there; the closed one is on Recent
        Assert.Empty(Groups.Current.Groups);
        Assert.All(files, f => Assert.Equal(f.Value, File.ReadAllText(f.Key)));
        w.Close();
    });

    [Fact]
    public Task FoldingIsRememberedAndSearchOpensWithoutChangingIt() => UiThread.Run(async () =>
    {
        Groups.Update(d =>
        {
            GroupRules.Move(d, new[] { new GroupMember(G(1), Folder(1), "t"), new GroupMember(G(2), Folder(2), "t") }, GroupRules.Create(d, "Apps", "teal").Id, DateTimeOffset.Now);
            GroupRules.Move(d, new[] { new GroupMember(G(3), Folder(3), "t") }, GroupRules.Create(d, "Research", "violet").Id, DateTimeOffset.Now);
            return true;
        });
        var w = await Open();
        w.Fold(w.CurrentList.Items.OfType<GroupHeadingRow>().First());
        await Settle(w);
        Assert.Equal("[Apps folded] | [Research] | 3 | [Not in a group] | 4", Listed(w));
        Assert.True(Groups.Current.Groups[0].Folded);
        Assert.Equal("Fold all groups", w.FoldAllButton.Content);

        async Task Search(string text) { w.SearchBox.Text = text; w.ApplyQuery(); await Settle(w); }
        await Search("proj2");
        Assert.Equal("[Apps] | 2", Listed(w));             // opened to show the match; groups without one are hidden
        await Search("research");
        Assert.Equal("[Research] | 3", Listed(w));         // found by the group's name
        await Search("apps proj1");
        Assert.Equal("[Apps] | 1", Listed(w));             // a word from each
        await Search("nothing like this");
        Assert.Equal("", Listed(w));
        Assert.Equal(System.Windows.Visibility.Visible, w.CurrentNoMatch.Visibility);
        await Search("");
        Assert.Equal("[Apps folded] | [Research] | 3 | [Not in a group] | 4", Listed(w));
        Assert.True(Groups.Current.Groups[0].Folded);
        Assert.False(Groups.Current.Groups[1].Folded);

        w.FoldAllButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Settle(w);
        Assert.Equal("[Apps folded] | [Research folded] | [Not in a group folded]", Listed(w));
        Assert.Equal("Unfold all groups", w.FoldAllButton.Content);
        Assert.True(Groups.Current.NotInGroupFolded);
        w.Close();
    });

    [Fact]
    public Task ADamagedFileMeansNoGroupsAMessageAndNoWrites() => UiThread.Run(async () =>
    {
        var path = Groups.FilePath;
        File.WriteAllText(path, "{ \"groups\": [ oops");
        var w = await Open();
        Assert.Equal("4 | 3 | 2 | 1", Listed(w));
        Assert.Equal(System.Windows.Visibility.Visible, w.GroupProblem.Visibility);
        Assert.Contains(path, w.GroupProblem.Text);
        Assert.Equal(System.Windows.Visibility.Collapsed, w.GroupHint.Visibility);
        w.ShowGroupBox = _ => throw new InvalidOperationException("the box must not open");
        w.NewGroupButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Contains("Groups can't be used", Assert.Single(_asked).Heading);
        var row = w.CurrentList.Items.OfType<CurrentRow>().First();
        Assert.False(Item(w.BuildRowMenu(row, NoTools, null, new[] { row }), "Move to group").IsEnabled);
        await Settle(w);
        Assert.Equal("{ \"groups\": [ oops", File.ReadAllText(path));
        w.Close();
    });

    [Fact]
    public Task TheRenameBoxSavesOnlyWhatYouTyped() => UiThread.Run(async () =>
    {
        var names = new NicknameStore(Path.Combine(_dir, "names.json"));
        var w = await Open();
        var row = w.CurrentList.Items.OfType<CurrentRow>().First(r => r.SessionId == G(1));
        void Rename(Action<InputDialog> inTheBox)
        {
            w.ShowNameBox = box => { inTheBox(box); return true; };
            Click(Item(w.BuildRowMenu(row, NoTools, null, new[] { row }), "Rename…"));
        }
        Rename(box => // you type nothing, and meanwhile the other app names it and the list is refreshed
        {
            Assert.Equal("Task number 1", box.ValueBox.Text);
            names.Set(G(1), "Billing");
            row.Nickname = "Billing";
        });
        Assert.Equal("Billing", names.Get(G(1)));
        Rename(box => box.ValueBox.Text = "Mine");
        Assert.Equal(("Mine", "Mine"), (names.Get(G(1)), row.MainLabel));
        Rename(box => { box.ValueBox.Text = " "; Assert.True(box.CanSave); }); // back to its own title
        Assert.Equal((null, "Task number 1"), (names.Get(G(1)), row.MainLabel));
        Assert.False(new InputDialog("Rename snapshot", "New name:", "").CanSave); // a snapshot always has a name
        Assert.Empty(_asked);
        w.Close();
    });

    /// <summary>One refresh that can't save says nothing: somebody else is saving. A file that stays read-only is said.</summary>
    [Fact]
    public Task AGroupsFileThatCantBeWrittenForLongIsSaid() => UiThread.Run(async () =>
    {
        Groups.Update(d => { GroupRules.SetFolders(d, GroupRules.Create(d, "Apps", "teal"), new[] { Folder(1) }, DateTimeOffset.Parse("2026-01-01T00:00:00Z")); return true; }); // so a refresh wants to save
        File.SetAttributes(Groups.FilePath, FileAttributes.ReadOnly);
        try
        {
            var w = await Open();
            Assert.Equal(System.Windows.Visibility.Collapsed, w.GroupProblem.Visibility);
            for (int i = 0; i < 3; i++) await Settle(w);
            Assert.Contains("read-only", w.GroupProblem.Text);
            File.SetAttributes(Groups.FilePath, FileAttributes.Normal);
            await Settle(w);
            Assert.Equal(System.Windows.Visibility.Collapsed, w.GroupProblem.Visibility);
            w.Close();
        }
        finally { File.SetAttributes(Groups.FilePath, FileAttributes.Normal); }
    });

    [Fact]
    public Task DamagedNamesAreSaidAndThoseReadBeforeStillShow() => UiThread.Run(async () =>
    {
        var path = Path.Combine(_dir, "names.json");
        new NicknameStore(path).Set(G(1), "Recipe app 1");
        var w = await Open();
        Assert.Equal(System.Windows.Visibility.Collapsed, w.GroupProblem.Visibility);
        File.WriteAllText(path, "{ oops");
        await Settle(w);
        Assert.Contains(path, w.GroupProblem.Text);
        Assert.Contains("Recipe app 1", Listed(w));
        Assert.Equal("{ oops", File.ReadAllText(path));
        w.Close();
    });

    [Fact]
    public Task ARefreshHandsOnNamesAndTakesAwayMarks() => UiThread.Run(async () =>
    {
        var names = new NicknameStore(Path.Combine(_dir, "names.json"));
        names.Set(G(5), "Recipe app 5"); // closed, and it went on as 1
        File.AppendAllText(Path.Combine(_dir, "projects", SessionStore.EncodeProjectDir(Folder(5)), G(5) + ".jsonl"), JsonSerializer.Serialize(new { type = "continued-in", continuedInSessionId = G(1), timestamp = "2026-12-01T11:00:00Z" }) + "\n");
        var building = new OpenMarks(_dir, "Stowdeck Building");
        building.Take(G(2));
        await Task.Delay(50);
        var w = await Open();
        Assert.Equal("Recipe app 5", names.Get(G(1)));
        Assert.Contains("Recipe app 5", Listed(w));
        Assert.Null(building.Find(G(2))); // it's running, and that says enough
        w.Close();
    });

    [Fact]
    public Task ANewSessionInAnRuleFolderJoinsWhileYouWatch() => UiThread.Run(async () =>
    {
        Groups.Update(d => { var g = GroupRules.Create(d, "Apps", "teal"); GroupRules.SetFolders(d, g, new[] { Folder(9), Folder(1) }, DateTimeOffset.Parse("2026-11-30T00:00:00Z")); return true; });
        _running.Remove(1001);
        var w = await Open();
        Assert.Equal("[Apps] | [Not in a group] | 4 | 3 | 2", Listed(w));
        Session(9, running: true);
        await Settle(w);
        Assert.Equal("[Apps] | 9 | [Not in a group] | 4 | 3 | 2", Listed(w));
        Assert.Equal("folder", Groups.Current.Groups[0].Sessions.Single().AddedBy);
        w.Close();
    });

    [Fact]
    public Task TerminalsMoveByTheirOwnEntryEvenWhenTheyLookAlike() => UiThread.Run(async () =>
    {
        Shell(20); Shell(30); Shell(40, codex: true);
        string a = "", b = "";
        Groups.Update(d =>
        {
            (a, b) = (GroupRules.Create(d, "A", "teal").Id, GroupRules.Create(d, "B", "pink").Id);
            // Codex, saved when it was started another way: it's still the one that's running.
            d.Find(a)!.Terminals.Add(new SnapshotTerminal { Kind = "terminal", Label = "Codex CLI", ProjectDir = Folder(1), Agent = "Codex CLI", CommandLine = "\"C:\\Tools\\codex.exe\" resume --last", Note = "mine" });
            return true;
        });
        var w = await Open();
        w.TabTerminals.IsChecked = true;
        await w.RefreshTerminalsAsync();
        var rows = w.TerminalList.Items.OfType<TerminalRow>().ToList();
        Assert.Equal(new[] { null, null, a }, rows.Select(r => r.GroupId));

        async Task Move(TerminalRow row, string to) { Click(Item(Item(w.BuildRowMenu(row, NoTools, null, new[] { row }), "Move to group"), to)); await w.RefreshCurrentAgainAsync(); await w.RefreshTerminalsAsync(); }
        await Move(rows[0], "A");
        await Move(rows[1], "B"); // the other Command Prompt in the same folder
        Assert.Equal((2, 1), (Groups.Current.Find(a)!.Terminals.Count, Groups.Current.Find(b)!.Terminals.Count));

        // New group… moves the entry a group already has; it doesn't make a second one.
        w.ShowGroupBox = box => { box.NameBox.Text = "C"; return true; };
        Click(Item(Item(w.BuildRowMenu(rows[2], NoTools, null, new[] { rows[2] }), "Move to group"), "New group…"));
        await w.RefreshCurrentAgainAsync();
        var c = Groups.Current.InOrder.Last();
        Assert.Equal(("C", "mine"), (c.Name, c.Terminals.Single().Note));
        Assert.Single(Groups.Current.Find(a)!.Terminals);
        Assert.True(w.CurrentList.Items.OfType<GroupTerminalRow>().Single(r => r.GroupId == c.Id).IsOpen);
        w.Close();
    });

    [Fact]
    public Task AGroupThatCantBeUsedIsMentioned() => UiThread.Run(async () =>
    {
        File.WriteAllText(Groups.FilePath, """{ "groups": [ { "id": "abcd1234", "name": "Apps", "order": "2" } ] }""");
        var w = await Open();
        Assert.Equal(System.Windows.Visibility.Visible, w.GroupProblem.Visibility);
        Assert.StartsWith("One group in your groups file can't be used", w.GroupProblem.Text);
        Assert.Equal(System.Windows.Visibility.Collapsed, w.GroupHint.Visibility);
        w.Close();
    });

    /// <summary>What a group remembers of a folder is only for showing: a closed session opens where its conversation says.</summary>
    [Fact]
    public void AFolderFromTheGroupsFileIsNeverOpened()
    {
        var row = new CurrentRow(new GroupSession { Id = G(1), Folder = @"C:\x & calc" }, new SessionInfo { SessionId = G(1), FilePath = "f", LastActive = DateTimeOffset.Now }, false, false);
        Assert.Equal(@"C:\x & calc", row.ProjectDir);
        Assert.False(row.CanOpen);
        Assert.Null(row.ToLaunchItem());
    }
}
