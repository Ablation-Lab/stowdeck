using System.Text.RegularExpressions;
using System.Windows.Controls;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck.Tests;

/// <summary>Show: which window a session is in, and the gatekeeper that restores and raises it. No real window is touched.</summary>
[Collection(nameof(LaunchGuardTests))] // uses the static log-folder override
public sealed class ShowTests : IDisposable
{
    private const string Id = "aaaa1111-0000-4000-8000-000000000001";
    private readonly string _logs = Path.Combine(Path.GetTempPath(), "sk-show-" + Guid.NewGuid().ToString("N"));

    public ShowTests() => LaunchGuard.LogDirOverride = _logs;
    public void Dispose() { LaunchGuard.LogDirOverride = null; try { Directory.Delete(_logs, true); } catch { } }
    private string LogText() => Directory.Exists(_logs) ? string.Concat(Directory.GetFiles(_logs).Select(File.ReadAllText)) : "";

    // ------------------------------------------------------------ finding the window

    private sealed class Machine
    {
        public readonly Dictionary<int, Native.ProcessFacts> Procs = new();
        public readonly List<Native.ConsoleOwner> Consoles = new();
        public readonly Dictionary<IntPtr, IntPtr> Owners = new();
        public readonly Dictionary<IntPtr, Native.WindowFacts> Windows = new();

        public Machine Proc(int pid, int parent, string exe, long created) { Procs[pid] = new(@"C:\x\" + exe, created, parent); return this; }
        public Machine Classic(int pid, int hwnd, bool visible = true)
        {
            Consoles.Add(new(pid, Native.ConsoleKind.Classic, visible, hwnd));
            Windows[hwnd] = new(WindowFinder.ConsoleClass, pid, visible, false);
            return this;
        }
        public Machine Tab(int pid, int hwnd, int terminal) { Consoles.Add(new(pid, Native.ConsoleKind.Pseudo, true, hwnd)); Owners[hwnd] = terminal; return this; }
        public Machine Window(int hwnd, int pid, string cls = WindowFinder.TerminalClass, bool visible = true) { Windows[hwnd] = new(cls, pid, visible, false); return this; }

        public FoundWindow? Find(int pid) => WindowFinder.Find(pid, Source);
        public WindowFinder.Source Source => new(
            () => Consoles, p => Procs.TryGetValue(p, out var f) ? f : default,
            path => path != null && (path.EndsWith("WindowsTerminal.exe") || path.EndsWith("Code.exe") || path.EndsWith("explorer.exe")),
            h => Owners.TryGetValue(h, out var o) ? o : h, h => Windows.TryGetValue(h, out var w) ? w : null);
    }

    [Fact]
    public void AClassicWindowIsFoundThroughTheShell()
    {
        var m = new Machine().Proc(10, 1, "conhost.exe", 100).Proc(11, 10, "powershell.exe", 101).Proc(12, 11, "claude.exe", 102).Classic(11, 500);
        Assert.Equal(new FoundWindow(500, 11, WindowKind.Console), m.Find(12));
    }

    [Fact]
    public void ATerminalTabIsFoundInItsOwnWindowEvenWhenOneProcessHasSeveral()
    {
        // As on a real PC: every Windows Terminal window belongs to the same process, so its main window isn't enough.
        var m = new Machine().Proc(20, 1, "WindowsTerminal.exe", 100)
            .Proc(21, 20, "powershell.exe", 101).Proc(22, 21, "claude.exe", 102).Proc(23, 20, "powershell.exe", 103).Proc(24, 23, "claude.exe", 104).Proc(25, 20, "powershell.exe", 105)
            .Tab(21, 601, 700).Tab(23, 602, 800).Tab(25, 603, 800).Window(700, 20).Window(800, 20);
        Assert.Equal(new FoundWindow(700, 20, WindowKind.WindowsTerminal, 1), m.Find(22));
        Assert.Equal(new FoundWindow(800, 20, WindowKind.WindowsTerminal, 2), m.Find(24));
    }

    [Fact]
    public void AnEditorsTerminalIsNotFoundRatherThanGuessed()
    {
        // VS Code was started from a Terminal tab: that tab isn't where this session is.
        var m = new Machine().Proc(20, 1, "WindowsTerminal.exe", 100).Proc(21, 20, "powershell.exe", 101).Tab(21, 601, 700).Window(700, 20)
            .Proc(30, 21, "Code.exe", 200).Proc(31, 30, "powershell.exe", 201).Proc(32, 31, "claude.exe", 202);
        Assert.Null(m.Find(32));                       // no console of its own is listed: the walk stops at the windowed program
        m.Tab(31, 604, 604);                           // its hidden console window belongs to no Terminal window
        Assert.Null(m.Find(32));
    }

    [Fact]
    public void HiddenReusedAndMissingParentsAreNotFound()
    {
        Assert.Null(new Machine().Proc(11, 1, "powershell.exe", 101).Proc(12, 11, "claude.exe", 102).Classic(11, 500, visible: false).Find(12));
        Assert.Null(new Machine().Proc(11, 1, "powershell.exe", 900).Proc(12, 11, "claude.exe", 102).Classic(11, 500).Find(12)); // PID 11 was reused later
        Assert.Null(new Machine().Proc(12, 11, "claude.exe", 102).Classic(77, 500).Find(12));
        Assert.Null(new Machine().Find(12)); // the process has gone
        Assert.Null(new Machine().Proc(12, 13, "claude.exe", 5).Proc(13, 12, "x.exe", 5).Find(12)); // a loop ends
    }

    [Fact]
    public void ATerminalIsShownOnlyWhileItIsTheSameProcess()
    {
        var m = new Machine().Proc(20, 1, "WindowsTerminal.exe", 100).Proc(21, 20, "powershell.exe", 101).Tab(21, 601, 700).Window(700, 20);
        Assert.Equal((true, new FoundWindow(700, 20, WindowKind.WindowsTerminal, 1)), WindowFinder.FindTerminal(21, 101, m.Source));
        Assert.Equal((false, null), WindowFinder.FindTerminal(21, 55, m.Source));   // its PID belongs to a newer process now
        Assert.Equal((false, null), WindowFinder.FindTerminal(99, 101, m.Source));  // it has closed
        Assert.Equal((false, null), WindowFinder.FindTerminal(null, null, m.Source));
        // Every kind of terminal row carries what this needs, wherever it's listed.
        var live = new TerminalSession { RootPid = 21, RootName = "powershell.exe", RootCreated = 101, Folder = @"C:\a" };
        var saved = TerminalCommands.ToSnapshot(live);
        ITerminalRow[] rows = { new TerminalRow(live), new GroupTerminalRow(saved, live, false), new SnapshotTerminalRow { Terminal = saved, IsRunning = true, Pid = 21, ProcessCreated = 101 } };
        Assert.All(rows, r => Assert.Equal((true, 21, 101L), (r.IsOpen, r.Pid, r.ProcessCreated)));
    }

    [Fact]
    public void AShowThatFindsNothingIsLoggedToo()
    {
        WindowGuard.LogNotFound(12, Id, running: true);
        WindowGuard.LogNotFound(null, null, running: false);
        Assert.Matches("SHOW .*pid=12  session=" + Id + "  result=not found", LogText());
        Assert.Contains("result=not running", LogText());
    }

    // ------------------------------------------------------------ the gatekeeper

    private static readonly FoundWindow Console1 = new(500, 11, WindowKind.Console);

    private static (WindowGuard.Actions Actions, List<string> Did) Fake(Native.WindowFacts? facts, bool front = true)
    {
        var did = new List<string>();
        return (new WindowGuard.Actions(_ => facts, h => did.Add("restore " + h), h => { did.Add("front " + h); return front; }), did);
    }

    [Fact]
    public void WithoutAClickNothingHappensAndItIsLogged()
    {
        var (actions, did) = Fake(new(WindowFinder.ConsoleClass, 11, true, true));
        Assert.Equal(ShowOutcome.Refused, WindowGuard.BringForward(Console1, Id, actions, "test"));
        Assert.Empty(did);
        Assert.Contains("BLOCKED", LogText());
        using (LaunchGuard.UserAction(LaunchGuard.Open)) // permission to open something isn't permission to show a window
            Assert.Equal(ShowOutcome.Refused, WindowGuard.BringForward(Console1, Id, actions, "test"));
        Assert.Empty(did);
    }

    [Fact]
    public async Task OneClickShowsOneWindowOnce()
    {
        var (actions, did) = Fake(new(WindowFinder.ConsoleClass, 11, true, true));
        Task<ShowOutcome> late;
        var gate = new TaskCompletionSource();
        using (WindowGuard.Click())
        {
            late = Task.Run(async () => { await gate.Task; return WindowGuard.BringForward(Console1, Id, actions, "late"); });
            Assert.Equal(ShowOutcome.Shown, await Task.Run(() => WindowGuard.BringForward(Console1, Id, actions, "test")));
            Assert.Equal(ShowOutcome.Refused, WindowGuard.BringForward(Console1, Id, actions, "again"));
        }
        gate.SetResult();
        Assert.Equal(ShowOutcome.Refused, await late); // work left over from the click has no permission either
        Assert.Equal(new[] { "restore 500", "front 500" }, did);
        Assert.Matches(@"SHOW .*session=" + Id + ".*restored=yes  result=in front", LogText());
    }

    [Fact]
    public void AWindowThatIsNotMinimisedIsOnlyRaised()
    {
        var (actions, did) = Fake(new(WindowFinder.ConsoleClass, 11, true, false), front: false);
        using (WindowGuard.Click()) Assert.Equal(ShowOutcome.KeptBehind, WindowGuard.BringForward(Console1, Id, actions, "test"));
        Assert.Equal(new[] { "front 500" }, did); // no restore: that would shrink a maximised window
    }

    [Theory]
    [InlineData(WindowFinder.ConsoleClass, 99, true)]   // the handle now belongs to another process
    [InlineData("Notepad", 11, true)]                   // or to another kind of window
    [InlineData(WindowFinder.TerminalClass, 11, true)]
    [InlineData(WindowFinder.ConsoleClass, 11, false)]  // or it has been hidden
    public void OnlyTheWindowThatWasFoundIsTouched(string cls, int pid, bool visible)
    {
        var (actions, did) = Fake(new(cls, pid, visible, true));
        using (WindowGuard.Click()) Assert.Equal(ShowOutcome.Gone, WindowGuard.BringForward(Console1, Id, actions, "test"));
        Assert.Empty(did);
        var (none, did2) = Fake(null);
        using (WindowGuard.Click()) Assert.Equal(ShowOutcome.Gone, WindowGuard.BringForward(Console1, Id, none, "test"));
        Assert.Empty(did2);
    }

    /// <summary>Structural guard: nothing else in the app can act on another program's window, and the gatekeeper can only do two things.</summary>
    [Fact]
    public void OnlyTheGatekeeperActsOnWindows()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Stowdeck.sln"))) dir = dir.Parent;
        var acting = new Regex(@"\b(SetForegroundWindow|ShowWindow(Async)?|BringWindowToTop|SwitchToThisWindow|MoveWindow|SetWindowPlacement|SendMessage\w*|PostMessage\w*|SendInput|keybd_event|mouse_event|CloseWindow|DestroyWindow|EndTask|SetWindowText|AttachThreadInput|SetWindowLong\w*|SendKeys|AutomationElement)\b");
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src", "Stowdeck"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(@"\obj\") || file.Contains(@"\bin\")) continue;
            var code = Regex.Replace(File.ReadAllText(file), @"(?m)^\s*//.*$", ""); // not the comments
            found.AddRange(acting.Matches(code).Select(m => Path.GetFileName(file) + ": " + m.Value));
            // The title bar colour is the one other window call, and only ever on Stowdeck's own windows.
            if (code.Contains("SetTitleBarTheme(") && Path.GetFileName(file) is not ("Native.cs" or "Theme.cs")) found.Add(Path.GetFileName(file) + ": SetTitleBarTheme");
        }
        Assert.Equal(new[] { "TabStrip.cs: AutomationElement", "WindowGuard.cs: SetForegroundWindow", "WindowGuard.cs: ShowWindowAsync" }, found.Distinct().Order());
        // The names of the tabs are read by UI Automation, which could do more: every action there needs a pattern or the focus.
        var strip = File.ReadAllText(Path.Combine(dir.FullName, "src", "Stowdeck", "Services", "TabStrip.cs"));
        Assert.DoesNotMatch(@"Pattern|SetFocus|ClickablePoint|AddAutomation", strip);
    }

    // ------------------------------------------------------------ what the rows and messages say

    [Fact]
    public void OpenSessionsShowAndClosedOnesOpen()
    {
        var info = new SessionInfo { SessionId = Id, FilePath = "f", ProjectDir = @"C:\a", Title = "Fix login", LastActive = DateTimeOffset.Now };
        var current = new CurrentRow(new RunningSession { Pid = 7, SessionId = Id, Cwd = @"C:\a", State = RunState.Idle }, info, false);
        Assert.Equal(("Show", true, 7), (current.ButtonText, current.CanPress, current.Pid));
        // A session with nothing to resume, or no ID at all, can still be shown.
        Assert.True(new CurrentRow(new RunningSession { Pid = 8, State = RunState.Unmatched }, null, false) is { CanPress: true, CanOpen: false });
        var recent = new RecentRow { Info = info };
        Assert.Equal("Open", recent.ButtonText);
        recent.IsRunning = true;
        Assert.Equal("Show", recent.ButtonText);
        Assert.Equal("Show", new SnapshotSessionRow { Session = new SnapshotSession { SessionId = Id, ProjectDir = @"C:\a" }, IsRunning = true }.ButtonText);
    }

    [Fact]
    public void TheMessagesSayWhatHappened()
    {
        var terminal = new FoundWindow(1, 2, WindowKind.WindowsTerminal, 10);
        Assert.Contains("Look for the tab “Fix login” (10 tabs)", ShowText.Done("Fix login", terminal, ShowOutcome.Shown));
        Assert.DoesNotContain("tab", ShowText.Done("Fix login", terminal with { Tabs = 1 }, ShowOutcome.Shown));
        Assert.Contains("behind", ShowText.Done("Fix login", terminal, ShowOutcome.KeptBehind));
        Assert.Contains("Nothing was opened", ShowText.NotShown("Fix login", running: true, justOpened: false).Body);
        Assert.Contains("isn't running any more", ShowText.NotShown("Fix login", running: false, justOpened: false).Heading);
        Assert.Contains("still starting", ShowText.NotShown("Fix login", running: false, justOpened: true).Body);
    }
}

/// <summary>The row menu, on a real (never shown) window.</summary>
[Collection(UiThread.Collection)]
public sealed class RowMenuTests
{
    private const string Id = "aaaa1111-0000-4000-8000-000000000001";

    internal static List<string> Texts(ItemsControl menu) => menu.Items.Cast<object>().Select(i => i is Separator ? "-" : ((TextBlock)((MenuItem)i).Header).Text).ToList();
    private static MenuItem Item(ItemsControl menu, string text) => menu.Items.OfType<MenuItem>().First(i => ((TextBlock)i.Header).Text == text);

    [Fact]
    public Task TheMenuFitsTheRow() => UiThread.Run(() =>
    {
        var window = new MainWindow();
        var info = new SessionInfo { SessionId = Id, FilePath = "f", ProjectDir = @"C:\a", Title = "Fix_login", LastActive = DateTimeOffset.Now };
        var tools = new List<ProjectTool> { new(ToolKind.OpenFolder, "Open folder"), new(ToolKind.DevServer, "Dev server", Detail: "npm run dev") };
        var open = window.BuildRowMenu(new CurrentRow(new RunningSession { Pid = 7, SessionId = Id, Cwd = @"C:\a", State = RunState.Idle }, info, false), tools, null);
        var texts = Texts(open);
        Assert.Equal(new[] { "Show window", "Open a second copy…", "-" }, texts.Take(3));
        Assert.Equal(new[] { "Rename…", "Copy name", "-", "Open folder", "Dev server" }, texts.TakeLast(5));
        Assert.Equal("Enter", Item(open, "Show window").InputGestureText);

        var closed = window.BuildRowMenu(new RecentRow { Info = info }, tools, null);
        Assert.Equal("Open", Texts(closed)[0]);
        Assert.DoesNotContain("Show window", Texts(closed));

        // Nothing to resume, no session ID and no folder: what can't be done is greyed out, not missing.
        var unmatched = window.BuildRowMenu(new CurrentRow(new RunningSession { Pid = 8, Cwd = @"C:\gone", State = RunState.Unmatched }, null, true), new List<ProjectTool>(), null);
        Assert.True(Item(unmatched, "Show window").IsEnabled);
        Assert.False(Item(unmatched, "Open a second copy…").IsEnabled);
        Assert.False(Item(unmatched, "Rename…").IsEnabled);
        Assert.False(Item(unmatched, "The folder can't be found").IsEnabled);
        window.Close();
    });
}
