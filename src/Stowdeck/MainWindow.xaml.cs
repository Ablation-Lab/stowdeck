using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

public partial class MainWindow : Window
{
    private readonly SessionStore _store;
    private readonly RunningScanner _scanner;
    private readonly SnapshotStore _snapshots;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };

    /// <summary>The Current list: group headings, sessions (open ones, and closed ones in groups) and grouped terminals.</summary>
    private readonly ObservableCollection<IListRow> _currentItems = new();
    private IEnumerable<CurrentRow> OpenSessions => _currentItems.OfType<CurrentRow>().Where(r => r.IsOpen);
    private HashSet<string> _runningIds = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Sessions we just opened count as running until they register (see <see cref="LaunchGrace"/>).</summary>
    private readonly LaunchGrace _launchGrace = new();
    private readonly OpenMarks _marks;
    private readonly NameFollower _nameFollower;
    private string? _nameFollowProblem;
    /// <summary>Your names for sessions (Stowdeck's own file; Claude Code's files are never touched).</summary>
    private readonly NicknameStore _names;
    /// <summary>Sessions from the New session box that haven't shown up under Current yet.</summary>
    private readonly NewSessionWatch _newSessions = new();
    private bool _newSessionWatchRunning;
    private bool _badgeRefreshBusy;
    private readonly ObservableCollection<RecentRow> _recentRows = new();
    /// <summary>Terminal sessions that aren't Claude Code (Terminals tab). Read-only detection, like Current.</summary>
    private readonly TerminalScanner _terminalScanner;
    private readonly TabOrder _tabOrder;
    private readonly RowColumns _columns;
    private readonly ObservableCollection<TerminalRow> _terminalRows = new();
    private Task? _terminalRefresh;
    private string _terminalStatus = "";
    private bool _saving;
    private Task? _currentRefresh;
    private bool _recentLoaded, _recentLoading, _launching;
    private CancellationTokenSource? _recentCts;
    private string _recentStatus = "", _snapshotStatus = "";
    private DateTime _lastCurrentRefresh = DateTime.MinValue;

    /// <summary>Where the window's lists come from. Tests and previews pass their own; the app uses the real ones.</summary>
    internal sealed record Sources
    {
        public SessionStore Store { get; init; } = new();
        public RunningScanner Scanner { get; init; } = new();
        public SnapshotStore Snapshots { get; init; } = new();
        public NicknameStore Names { get; init; } = new();
        public TerminalScanner Terminals { get; init; } = new();
        public GroupStore Groups { get; init; } = new();
        public OpenMarks Marks { get; init; } = new();
        public TabOrder Tabs { get; init; } = new();
        /// <summary>Where the window was last time. Only the app itself remembers it.</summary>
        public WindowMemory? Memory { get; init; }
    }

    public MainWindow() : this(new Sources { Memory = new WindowMemory() }) { }

    internal MainWindow(Sources sources)
    {
        _store = sources.Store;
        _scanner = sources.Scanner;
        _snapshots = sources.Snapshots;
        _names = sources.Names;
        _terminalScanner = sources.Terminals;
        _tabOrder = sources.Tabs;
        _groups = sources.Groups;
        _marks = sources.Marks;
        _nameFollower = new NameFollower(_names, id => _store.GetSession(id, settle: true));
        _memory = sources.Memory;
        InitializeComponent();
        CurrentList.ItemsSource = _currentItems;
        RecentList.ItemsSource = _recentRows;
        TerminalList.ItemsSource = _terminalRows;
        InitSearch();
        InitTheme();
        _columns = (RowColumns)Resources["Columns"];
        SizeChanged += (_, e) => { _columns.Fit(e.NewSize.Width); UpdateStatus(); };
        _git.Updated += GitChecked;
        ShowVersion(BuildInfo.Current, null);
        ShowRuntime(DotNetRuntime.Current, null, null);
        _noticeTimer.Tick += (_, _) => HideNotice();
        RecallWindow();
        _timer.Tick += async (_, _) => await AutoRefreshAsync();
        Loaded += async (_, _) =>
        {
            _ = CheckForUpdatesAsync(); // background, once; never delays startup
            _ = CheckRuntimeAsync();    // likewise, in parallel
            _ = LoadNotesAsync();       // snapshot notes, for the search box
            ShowTab();                  // the one it was on last time
            await RefreshCurrentAsync();
            _timer.Start();
        };
        Activated += async (_, _) =>
        {
            if (DateTime.UtcNow - _lastCurrentRefresh <= TimeSpan.FromSeconds(3)) return;
            if (TabCurrent.IsChecked == true) await RefreshCurrentAsync();
            else if (TabRecent.IsChecked == true && _recentLoaded) await LoadRecentAsync(quiet: true);
            else if (TabTerminals.IsChecked == true) await RefreshTerminalsAsync();
            else await RefreshRunningBadgesAsync();
        };
        Closed += (_, _) => { _timer.Stop(); _noticeTimer.Stop(); _recentCts?.Cancel(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Theme.ApplyTitleBar(this);
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => new SettingsWindow { Owner = this }.ShowDialog();

    private void Help_Click(object sender, RoutedEventArgs e) => ShowHelp();

    // ============================================================ project tools (the row menu)

    /// <summary>When an npm tool was last started from here, per tool and folder: it takes a few seconds before it can be detected.</summary>
    private readonly Dictionary<string, DateTime> _npmStarted = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan NpmStartupGrace = TimeSpan.FromSeconds(30);

    private async Task RunToolAsync(ProjectTool tool, string dir, string? vsCode)
    {
        var name = Fmt.FolderName(dir);
        // The same folder checks as Open (a full, existing local path with nothing that can't be quoted),
        // plus Windows' normal form, so "demo." can't open "demo".
        if (await Task.Run(() => ProjectTools.CheckFolderPath(dir) ?? Launcher.Validate(new LaunchItem(dir, null, name))) is { } why)
        {
            Ask(Message.Note($"Couldn't open “{name}”", Sentence(why)));
            return;
        }
        switch (tool.Kind)
        {
            case ToolKind.OpenFolder:
                StartTool(LaunchGuard.OpenProjectFolder, () => ProjectTools.FolderStart(dir), "File Explorer: " + name, $"Opened {name} in File Explorer");
                break;
            case ToolKind.VSCode when vsCode != null:
                StartTool(LaunchGuard.OpenInVSCode, () =>
                {
                    var psi = ProjectTools.VSCodeStart(vsCode, dir);
                    Launcher.CleanEnvironment(psi); // its terminals shouldn't inherit a Claude session's variables
                    return psi;
                }, "VS Code: " + name, $"Opened {name} in VS Code");
                break;
            case ToolKind.GitHub when tool.Url != null:
                StartTool(LaunchGuard.OpenGitHub, () => ProjectTools.BrowserStart(tool.Url), "Browser: " + tool.Url, "Opened " + tool.Url);
                break;
            case ToolKind.RemotionStudio:
            case ToolKind.DevServer:
                await StartNpmToolAsync(dir, tool.Kind);
                break;
        }
    }

    /// <summary>One process start for a Tools item, inside its own user action; a failure is shown, never thrown.</summary>
    private void StartTool(string action, Func<System.Diagnostics.ProcessStartInfo> build, string purpose, string done)
    {
        try
        {
            using var scope = LaunchGuard.UserAction(action);
            using var _ = LaunchGuard.Start(build(), purpose);
            SetAllStatus(done);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Ask(Message.Note("Couldn't open it", ex.Message));
        }
    }

    /// <summary>How long ago this tool was started from here for this folder, if within the last 30 seconds.</summary>
    private TimeSpan? RecentlyStarted(ToolKind kind, string dir)
    {
        if (!_npmStarted.TryGetValue(kind + "|" + dir.TrimEnd('\\'), out var at)) return null;
        var ago = DateTime.UtcNow - at;
        return ago < NpmStartupGrace ? ago : null;
    }

    /// <summary>
    /// Starts Remotion Studio or the dev server for a project, unless one is already running there (then offers its
    /// address instead). Everything is checked again at this point, off the UI thread: package.json must still have
    /// what the menu showed, and the running check is fresh.
    /// </summary>
    private async Task StartNpmToolAsync(string dir, ToolKind kind)
    {
        if (_launching) { SetAllStatus("Still opening the previous sessions…"); return; }
        _launching = true;
        bool studio = kind == ToolKind.RemotionStudio;
        string what = studio ? "Remotion Studio" : "The dev server";
        var name = Fmt.FolderName(dir);
        try
        {
            var (fits, running, command, problem) = await Task.Run(() =>
            {
                var pkg = RemotionStudio.ReadPackage(dir);
                bool ok = studio ? pkg?.UsesRemotion == true : pkg?.DevScript != null;
                if (!ok) return (false, (RunningServer?)null, (NpmCommand?)null, (string?)null);
                var r = studio ? RemotionStudio.FindRunning(dir) : RemotionStudio.FindDevServer(dir);
                string? why = null;
                NpmCommand? c = null;
                if (r == null)
                    c = studio ? RemotionStudio.CommandFor(RemotionStudio.ReadProject(dir)!, RemotionStudio.FindTool, out why)
                               : RemotionStudio.DevServerCommand(dir, RemotionStudio.FindTool, out why);
                return (true, r, c, why);
            });
            if (!fits)
            {
                Ask(Message.Note("There's nothing to start", studio ? $"“{name}” no longer has a package.json that uses Remotion." : $"“{name}” no longer has a dev script in its package.json."));
                return;
            }

            if (running != null)
            {
                if (running.Port is { } port)
                {
                    if (Ask(Message.Confirm($"{what} is already running for “{name}”", $"It's at {RemotionStudio.AddressFor(port)}. A second copy won't be started.", "Open in browser")) == 0)
                        StartTool(LaunchGuard.OpenInBrowser, () => ProjectTools.BrowserStart(RemotionStudio.AddressFor(port)),
                            "Browser: " + RemotionStudio.AddressFor(port), "Opened " + RemotionStudio.AddressFor(port));
                    else SetAllStatus($"Not started: {what} is already running for {name}");
                }
                else
                {
                    Ask(Message.Note($"{what} is already running for “{name}”",
                        $"It isn't listening on a port yet (process {string.Join(", ", running.Pids)}), so its address isn't known. A second copy wasn't started. Try again in a moment."));
                    SetAllStatus($"Not started: {what} is already running for {name}");
                }
                return;
            }

            // Started from here moments ago but not detectable yet (npm takes a few seconds to start the server).
            if (RecentlyStarted(kind, dir) is { } ago)
            {
                if (Ask(Message.Confirm($"{what} may still be starting", $"It was started for “{name}” {Math.Max(1, (int)ago.TotalSeconds)} seconds ago.", "Start another copy", safe: true)) != 0)
                {
                    SetAllStatus($"Not started: {what} is still starting for {name}");
                    return;
                }
            }

            if (command == null)
            {
                Ask(Message.Note($"Couldn't start {(studio ? "Remotion Studio" : "the dev server")} for “{name}”", problem ?? ""));
                return;
            }

            var mode = (await Task.Run(() => AppSettings.Load())).OpenIn;
            var item = new LaunchItem(dir, null, name, (studio ? "Remotion Studio: " : "Dev server: ") + name, Npm: command);
            LaunchResult result;
            using (LaunchGuard.UserAction(studio ? LaunchGuard.RemotionStudio : LaunchGuard.DevServer))
                result = await Task.Run(() => Launcher.Launch(new[] { item }, mode));
            ReportLaunch(result, single: true);
            if (result.OpenedItems.Count > 0)
            {
                _npmStarted[kind + "|" + dir.TrimEnd('\\')] = DateTime.UtcNow;
                SetAllStatus($"Started {(studio ? "Remotion Studio" : "the dev server")} for {name} ({command.Display})");
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Ask(Message.Note("Couldn't start it", ex.Message));
        }
        finally
        {
            _launching = false;
        }
    }

    // ============================================================ "uncommitted changes" badge

    private readonly GitStatusCache _git = new();

    /// <summary>Every row on the Current, Recent and Snapshots lists that has a project folder.</summary>
    private IEnumerable<IProjectRow> ProjectRows()
    {
        foreach (var r in _currentItems.OfType<SessionRow>()) yield return r;
        foreach (var r in _recentRows) yield return r;
        foreach (var r in _snapshotRows) yield return r;
    }

    /// <summary>
    /// Shows what's known for each row straight away and asks for background checks of anything stale. Called after
    /// every list update; the checks run off the UI thread and report back through <see cref="GitChecked"/>.
    /// </summary>
    private void UpdateGitBadges()
    {
        var all = ProjectRows().ToList();
        foreach (var r in all.Where(r => string.IsNullOrWhiteSpace(r.ProjectFolder) || r.FolderMissing)) r.Git.State = null; // no stale badge
        var rows = all.Where(r => !string.IsNullOrWhiteSpace(r.ProjectFolder) && !r.FolderMissing).ToList();
        foreach (var r in rows) r.Git.State = _git.Get(r.ProjectFolder);
        _git.Request(rows.Select(r => r.ProjectFolder));
    }

    private void GitChecked(string folder) => Dispatcher.BeginInvoke(() =>
    {
        var state = _git.Get(folder);
        foreach (var r in ProjectRows())
            if (r.ProjectFolder != null && string.Equals(GitStatusCache.Key(r.ProjectFolder), folder, StringComparison.OrdinalIgnoreCase))
                r.Git.State = r.FolderMissing ? null : state;
        if (!_query.IsEmpty) EvaluateSearch(); // the folder's current branch is searchable
    });

    // ============================================================ version footer

    /// <summary>
    /// Compares this build with the source repository once, in the background. Read-only, with a short timeout.
    /// If the repo can't be found or checked, the footer simply stays grey.
    /// </summary>
    private async Task CheckForUpdatesAsync()
    {
        using var noLaunches = LaunchGuard.Background(); // git queries are not user launches
        try
        {
            var build = BuildInfo.Current;
            var settings = await Task.Run(() => AppSettings.Load());
            var status = await UpdateChecker.CheckAsync(build, UpdateChecker.DefaultSources(build, settings), TimeSpan.FromSeconds(8));
            ShowVersion(build, status);
        }
        catch (Exception ex)
        {
            App.Log(ex); // quiet: the footer keeps its grey build line
        }
    }

    /// <summary>
    /// Checks the running .NET version against Microsoft's release metadata once (cached 24 h), in the
    /// background. Offline or any failure: the .NET part simply stays grey.
    /// </summary>
    private async Task CheckRuntimeAsync()
    {
        try
        {
            var current = DotNetRuntime.Current;
            // Local and quick (folder listing only), but still off the UI thread.
            var installed = await Task.Run(() => InstalledRuntimes.Find());
            ShowRuntime(current, null, installed);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var status = await Task.Run(() => new DotNetReleaseCheck().CheckAsync(current, cts.Token), cts.Token);
            ShowRuntime(current, status, installed);
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Net.Http.HttpRequestException)
        {
            // offline or slow: stay grey
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    private void ShowRuntime(Version runtime, RuntimeStatus? status, InstalledRuntimes? installed)
    {
        bool outdated = status?.Outdated == true;
        RuntimeRun.Text = " · " + DotNetRuntime.FooterText(runtime, DotNetRuntime.IsSelfContained, installed);
        RuntimeRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, outdated ? "Warn" : "Faint");
        RuntimeRun.ToolTip = RuntimeTooltip.Build(runtime, DotNetRuntime.IsSelfContained, installed, status, $"{runtime.Major}.{runtime.Minor}");
    }

    private void ShowVersion(BuildInfo build, UpdateStatus? status)
    {
        bool update = status?.State == UpdateState.UpdateAvailable;
        VersionRun.Text = build.FooterText + (update ? " · update available" : "");
        VersionRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, update ? "Warn" : "Faint");

        var tip = new List<string> { $"Stowdeck {build.Version}" };
        if (build.Commit != null) tip.Add("Commit " + build.Commit + (build.SourceDirty ? " (built with uncommitted changes)" : ""));
        if (build.BuildDate is { } d) tip.Add("Built " + d.ToLocalTime().ToString("d MMM yyyy HH:mm"));
        if (status != null) tip.Add(status.Detail);
        VersionRun.ToolTip = string.Join("\n", tip);
    }

    /// <summary>Running session ids from a scan, plus sessions we just opened that haven't registered yet.</summary>
    private HashSet<string> WithRecentlyLaunched(IEnumerable<string> running) => _launchGrace.Apply(running);

    private async Task<HashSet<string>> ScanRunningIdsAsync() => WithRecentlyLaunched(await Task.Run(ScanIds));

    /// <summary>What's running now. Whatever is seen running needs no mark any more. Off the UI thread.</summary>
    private List<string> ScanIds()
    {
        var looked = DateTimeOffset.UtcNow;
        var ids = _scanner.Scan().Where(r => r.SessionId != null).Select(r => r.SessionId!).ToList();
        _marks.Seen(ids, looked);
        return ids;
    }

    /// <summary>A conversation that went on under a new ID keeps your name for it. Off the UI thread.</summary>
    private void KeepNamesInStep(IEnumerable<string> open)
    {
        try
        {
            _nameFollower.Follow(open.ToHashSet(StringComparer.OrdinalIgnoreCase));
            (_nameFollowProblem, _namesBusy) = (null, 0);
        }
        catch (NamesUnreadableException) { } // shown above the list (NicknameStore.Problem)
        catch (SharedFileBusyException ex) { if (++_namesBusy >= BusyForLong) _nameFollowProblem = ex.Message; } // the next refresh tries again
        catch (Exception ex)
        {
            if (_nameFollowProblem != ex.Message) App.Log(ex); // once, not every ten seconds
            _nameFollowProblem = ex.Message;
        }
    }

    // ============================================================ current

    private async Task AutoRefreshAsync()
    {
        // Only scan while the user can actually see the window.
        if (WindowState == WindowState.Minimized || !IsVisible) return;
        if (TabCurrent.IsChecked == true) await RefreshCurrentAsync();
        // Recent: new, changed and closed sessions appear in place (no "Loading…", ticks and scroll kept).
        else if (TabRecent.IsChecked == true && _recentLoaded) await LoadRecentAsync(quiet: true);
        else if (TabTerminals.IsChecked == true) await RefreshTerminalsAsync();
        else await RefreshRunningBadgesAsync(); // Snapshots: keep the "running" badges current
    }

    /// <summary>
    /// Re-checks which sessions are running and updates the "running" badges on the Recent tab and in the
    /// selected snapshot in place (no list reload, so selection, ticks and scroll position stay). Read-only.
    /// </summary>
    private async Task RefreshRunningBadgesAsync()
    {
        if (_badgeRefreshBusy) return;
        _badgeRefreshBusy = true;
        using var noLaunches = LaunchGuard.Background();
        try
        {
            var running = await ScanRunningIdsAsync();
            _runningIds = running;
            foreach (var row in _recentRows) row.IsRunning = running.Contains(row.Info.SessionId);
            await RefreshSnapshotStateAsync(running);
            _lastCurrentRefresh = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally
        {
            _badgeRefreshBusy = false;
        }
    }

    /// <summary>Starts a refresh, or returns the one already in flight so callers always await fresh rows.</summary>
    private Task RefreshCurrentAsync()
    {
        if (_currentRefresh is { IsCompleted: false }) return _currentRefresh;
        return _currentRefresh = RefreshCurrentCoreAsync();
    }

    private async Task RefreshCurrentCoreAsync()
    {
        using var noLaunches = LaunchGuard.Background(); // detection is read-only: it can never launch
        try
        {
            var (rows, running) = await Task.Run(GatherCurrent);

            CurrentListing.Sync(_currentItems, rows);
            UpdateGitBadges();
            SearchAfterRefresh();
            _runningIds = WithRecentlyLaunched(running.Where(r => r.Running.SessionId != null).Select(r => r.Running.SessionId!));
            CurrentEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SaveCurrentButton.IsEnabled = running.Any(r => r.ProjectDir != null);
            ShowGroupState();

            _running = running.Count;
            _working = running.Count(r => r.Running.State == RunState.Working);
            _needsYou = running.Count(r => r.Running.State == RunState.Waiting);
            _unmatched = running.Count(r => r.Running.State == RunState.Unmatched);
            _currentError = null;
            Updated(TabCurrent);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _currentError = "Couldn't refresh: " + ex.Message;
        }
        finally
        {
            _lastCurrentRefresh = DateTime.UtcNow;
            UpdateStatus();
        }
    }

    /// <summary>A refresh that starts now, not one already under way: for showing a change that was just made.</summary>
    internal async Task RefreshCurrentAgainAsync()
    {
        if (_currentRefresh is { IsCompleted: false } running) await running;
        await RefreshCurrentAsync();
        if (TabTerminals.IsChecked == true) await RefreshTerminalsAsync();
    }

    private async void SaveCurrent_Click(object sender, RoutedEventArgs e)
    {
        await RefreshCurrentAsync();
        await SaveSnapshotFromCurrentAsync();
    }

    // ============================================================ terminals

    /// <summary>Starts a terminal scan, or returns the one in flight. Read-only, a few milliseconds.</summary>
    internal Task RefreshTerminalsAsync()
    {
        if (_terminalRefresh is { IsCompleted: false }) return _terminalRefresh;
        return _terminalRefresh = RefreshTerminalsCoreAsync();
    }

    private async Task RefreshTerminalsCoreAsync()
    {
        using var noLaunches = LaunchGuard.Background(); // detection only: it can never launch
        try
        {
            var fresh = await Task.Run(() => _terminalScanner.Scan().Select(t => new TerminalRow(t)).ToList());
            TerminalRow.Sync(_terminalRows, fresh,
                added: r => r.PropertyChanged += TerminalRow_PropertyChanged,
                removed: r => r.PropertyChanged -= TerminalRow_PropertyChanged);
            var data = _groups.Current;
            var grouped = GroupRules.MatchTerminals(data, _terminalRows, r => TerminalCommands.ToSnapshot(r.Session)).Where(m => m.Live != null).ToDictionary(m => m.Live!, m => m.Group);
            foreach (var r in _terminalRows) r.SetGroup(grouped.GetValueOrDefault(r));
            TerminalsEmpty.Visibility = _terminalRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _terminalStatus = SnapshotListItem.Count(_terminalRows.Count, "terminal");
            Updated(TabTerminals);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _terminalStatus = "Couldn't refresh: " + ex.Message;
        }
        finally
        {
            UpdateTerminalSelection();
            UpdateStatus();
        }
    }

    private void TerminalRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TerminalRow.IsChecked)) UpdateTerminalSelection();
    }

    private void UpdateTerminalSelection()
    {
        int n = _terminalRows.Count(r => r.IsChecked && r.CanSave);
        SaveTerminalsButton.ToolTip = n == 0 ? "Save a snapshot of your running Claude Code sessions. Tick terminals to save them too." : $"Save a snapshot: {(n == 1 ? "the ticked terminal" : $"the {n} ticked terminals")}, and your running Claude Code sessions";
    }

    /// <summary>Space ticks the selected terminals, Enter shows the first one's window, Ctrl+C copies their names.</summary>
    private void TerminalList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (IsInside<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject)) return;
        var rows = InListOrder(TerminalList).OfType<TerminalRow>().ToList();
        if (rows.Count == 0) return;
        if (e.Key == Key.Space)
        {
            bool tick = !rows[0].IsChecked;
            foreach (var r in rows.Where(r => r.CanSave)) r.IsChecked = tick;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = ShowRowAsync(rows[0]);
        }
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            CopyNames(rows.Select(r => r.MainLabel).ToList());
        }
    }

    private async void SaveTerminals_Click(object sender, RoutedEventArgs e)
    {
        await RefreshCurrentAsync();
        await SaveSnapshotFromCurrentAsync(allTerminals: true);
    }

    /// <summary>
    /// Terminal candidates for the Save dialog. From the Terminals tab every terminal that can be saved is listed
    /// (the ticked ones pre-ticked); from the other tabs only the ones ticked on the Terminals tab.
    /// </summary>
    private async Task<List<SaveCandidate>> TerminalCandidatesAsync(bool all)
    {
        if (!all && !_terminalRows.Any(r => r.IsChecked)) return new();
        try { await RefreshTerminalsAsync(); }
        catch (Exception ex) { App.Log(ex); }
        return _terminalRows.Where(r => r.CanSave && (all || r.IsChecked)).Select(r =>
        {
            var entry = TerminalCommands.ToSnapshot(r.Session);
            return new SaveCandidate
            {
                ProjectDir = entry.ProjectDir,
                Title = entry.Label,
                // A running command whose program path couldn't be read is saved as the shell only: say so.
                Summary = r.Session.CommandLine != null && entry.CommandLine == null ? "its command can't be saved (program path unknown)" : null,
                Terminal = entry,
                IsRunning = true,
                Pid = r.Session.RootPid,
                StartedAt = r.Session.StartedAt,
                IsChecked = r.IsChecked,
                Group = GroupFor(r.GroupId),
            };
        }).ToList();
    }

    /// <summary>The live terminals as they'd be saved, to spot saved ones that are still running.</summary>
    private async Task<List<SnapshotTerminal>> LiveTerminalsAsync()
    {
        try { await RefreshTerminalsAsync(); }
        catch (Exception ex) { App.Log(ex); }
        return _terminalRows.Select(r => TerminalCommands.ToSnapshot(r.Session)).ToList();
    }

    private List<TerminalPlan> PlansFor(IEnumerable<SnapshotTerminal> saved, List<SnapshotTerminal> live) =>
        saved.Select(t => TerminalCommands.Plan(t) with { StillRunning = TerminalCommands.IsStillRunning(t, live) }).ToList();

    // ============================================================ recent

    private TimeSpan RecentWindow => TimeSpan.FromDays(Ranges.First(r => r.Range.IsChecked == true).Days);

    private void Window_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _ = LoadRecentAsync();
    }

    /// <summary>
    /// Loads the Recent list. <paramref name="quiet"/> is the timed refresh: it skips if a load is already
    /// running, shows no "Loading…", and leaves the list as it was if it fails.
    /// </summary>
    private async Task LoadRecentAsync(bool quiet = false)
    {
        if (quiet && _recentLoading) return;
        using var noLaunches = LaunchGuard.Background();
        _recentCts?.Cancel();
        var cts = new CancellationTokenSource();
        _recentCts = cts;
        _recentLoaded = true;
        _recentLoading = true;

        var since = DateTimeOffset.Now - RecentWindow;
        if (!quiet)
        {
            _recentStatus = "Loading…";
            UpdateStatus();
        }

        try
        {
            var (rows, running, names) = await Task.Run(() =>
            {
                var list = _store.GetRecent(since, cts.Token);
                var r = ScanIds();
                KeepNamesInStep(r);
                var missing = list.Select(i => !FolderProbe.Exists(i.ProjectDir)).ToList();
                return (list.Zip(missing).ToList(), r, _names.All);
            }, cts.Token);
            if (cts != _recentCts) return;

            var runningSet = WithRecentlyLaunched(running);
            _runningIds = runningSet;
            // Synced in place after the await, so boxes ticked while loading are kept.
            var fresh = rows.Select(x => new RecentRow
            {
                Info = x.First,
                FolderMissing = x.Second,
                IsRunning = runningSet.Contains(x.First.SessionId),
                Nickname = names.GetValueOrDefault(x.First.SessionId),
            }).ToList();
            RecentRow.Sync(_recentRows, fresh,
                added: r => r.PropertyChanged += RecentRow_PropertyChanged,
                removed: r => r.PropertyChanged -= RecentRow_PropertyChanged);
            UpdateGitBadges();
            SearchAfterRefresh();

            RecentEmpty.Visibility = _recentRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _recentStatus = SnapshotListItem.Count(_recentRows.Count, "session");
            Updated(TabRecent);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            if (!quiet)
            {
                _recentLoaded = false; // retry next time the tab is shown
                _recentStatus = "Couldn't load: " + ex.Message;
            }
        }
        finally
        {
            if (cts == _recentCts) _recentLoading = false; // a newer load still running keeps the flag
        }
        UpdateRecentSelection();
        UpdateStatus();
    }

    private void RecentRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecentRow.IsChecked)) UpdateRecentSelection();
    }

    private void UpdateRecentSelection()
    {
        int n = _recentRows.Count(r => r.IsChecked);
        int hidden = HiddenTicked();
        RecentSelectionText.Text = n == 0 ? "" : $"{n} ticked" + (hidden > 0 ? $", {hidden} hidden by the search" : "");
        OpenSelectedButton.IsEnabled = SaveRecentButton.IsEnabled = n > 0;
        OpenSelectedButton.Content = n > 0 ? $"Open selected ({n})" : "Open selected";
        OpenSelectedButton.ToolTip = SaveRecentButton.ToolTip = n > 0 ? null : "Tick sessions first";
    }

    private void SelectToday_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _recentRows) r.IsChecked = r.IsToday;
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _recentRows) r.IsChecked = false;
    }

    private async void OpenSelected_Click(object sender, RoutedEventArgs e)
    {
        var items = _recentRows.Where(r => r.IsChecked)
            .Select(r => new LaunchItem(r.Info.ProjectDir ?? "", r.Info.SessionId, r.FolderName, r.Nickname))
            .ToList();
        await ReopenAsync(items, LaunchGuard.OpenSelected);
    }

    private void SaveRecent_Click(object sender, RoutedEventArgs e)
    {
        var data = _groups.Current;
        var candidates = _recentRows.Where(r => r.IsChecked && r.Info.ProjectDir != null).Select(r => new SaveCandidate
        {
            SessionId = r.Info.SessionId,
            ProjectDir = r.Info.ProjectDir!,
            Nickname = r.Nickname,
            Title = r.Info.Title,
            Summary = r.Info.LastPrompt ?? r.Info.FirstPrompt,
            LastActive = r.Info.LastActive,
            IsRunning = r.IsRunning,
            IsChecked = true,
            Group = SnapshotGroup.From(GroupRules.GroupOf(data, r.Info.SessionId)),
        }).ToList();
        ShowSaveDialog(candidates);
    }

    // ============================================================ save dialog

    private async Task SaveSnapshotFromCurrentAsync(bool allTerminals = false)
    {
        if (_saving) return; // a second click while the first is still gathering candidates
        _saving = true;
        try { await SaveSnapshotFromCurrentCoreAsync(allTerminals); }
        finally { _saving = false; }
    }

    private async Task SaveSnapshotFromCurrentCoreAsync(bool allTerminals)
    {
        // Running sessions pre-ticked, plus the last 24h of other sessions unticked.
        var candidates = new List<SaveCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in OpenSessions.ToList())
        {
            if (row.ProjectDir == null) continue;
            var id = row.Info != null ? row.SessionId : null; // no transcript yet => it opens as a fresh session
            if (id != null && !seen.Add(id)) continue;
            // Unmatched and starting rows have no session ID, so opening them later would start a *new* conversation:
            // they're left for you to tick deliberately.
            candidates.Add(CandidateFor(row, tick: row.Running!.State is not (RunState.Unmatched or RunState.Starting)));
        }

        try
        {
            var recent = await Task.Run(() => _store.GetRecent(DateTimeOffset.Now - TimeSpan.FromHours(24)));
            var data = _groups.Current;
            foreach (var info in recent)
            {
                if (info.ProjectDir == null || !seen.Add(info.SessionId)) continue;
                candidates.Add(new SaveCandidate
                {
                    SessionId = info.SessionId,
                    ProjectDir = info.ProjectDir,
                    Nickname = _names.Get(info.SessionId),
                    Title = info.Title,
                    Summary = info.LastPrompt ?? info.FirstPrompt,
                    LastActive = info.LastActive,
                    Group = SnapshotGroup.From(GroupRules.GroupOf(data, info.SessionId)),
                });
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        candidates.AddRange(await TerminalCandidatesAsync(allTerminals));
        ShowSaveDialog(candidates);
    }

    private async void ShowSaveDialog(List<SaveCandidate> candidates)
    {
        if (candidates.Count == 0)
        {
            Ask(Message.Note("There are no sessions to save"));
            return;
        }
        var dlg = new SaveSnapshotWindow(candidates, InTabOrderAsync) { Owner = this };
        dlg.ShowDialog();
        if (dlg.Result == null) return; // not what ShowDialog says: when the app exits while it's saving, that's false
        try
        {
            var path = _snapshots.Save(dlg.Result);
            TabSnapshots.IsChecked = true; // switches tab
            await LoadSnapshotsAsync(path);
            SetAllStatus($"Saved “{dlg.Result.Name}”");
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Ask(Message.Note("Couldn't save the snapshot", ex.Message));
        }
    }

    private async Task<List<SaveCandidate>> InTabOrderAsync(List<SaveCandidate> picked)
    {
        using var noLaunches = LaunchGuard.Background();
        return await Task.Run(() => SnapshotSaving.InTabOrder(picked, _tabOrder, () => SessionQueries.GetRunning(_scanner, _store)));
    }

    // ============================================================ reopen

    /// <summary>
    /// The only path that opens sessions (Open, Open selected, Open closed on a group, a snapshot). <paramref name="userAction"/> names
    /// the button that triggered it; it opens the launch scope that <see cref="LaunchGuard"/> requires, so
    /// nothing else can launch. Sessions open as PowerShell windows or Windows Terminal tabs per Settings.
    /// </summary>
    /// <param name="shownOpen">The row it came from shows the session as open: ask about a second copy whatever the scan says.</param>
    private async Task<LaunchResult?> ReopenAsync(List<LaunchItem> items, string userAction, bool shownOpen = false)
    {
        if (items.Count == 0 || _launching) return null;
        items = InGroupWindows(items.DistinctBy(i => i.SessionId?.ToLowerInvariant() ?? (object)i)); // the same session listed twice opens once
        _launching = true;
        bool single = items.Count == 1;
        try
        {
            // Opened by another app, or by the connector, and not running yet as far as anybody can see. Marks first: one that
            // goes meanwhile was seen running, and then the scan has it.
            var marked = await Task.Run(() => items.Select(i => (Id: i.SessionId, Mark: _marks.Find(i.SessionId))).Where(x => x.Mark != null).ToList());
            var running = await ScanRunningIdsAsync();
            var starting = marked.Where(x => !running.Contains(x.Id!)).ToDictionary(x => x.Id!, x => x.Mark!.By, StringComparer.OrdinalIgnoreCase);
            var preSkipped = new List<string>();
            int leftOpen = 0;

            var already = items.Where(i => i.SessionId != null && (shownOpen || running.Contains(i.SessionId) || starting.ContainsKey(i.SessionId))).ToList();
            string? By(LaunchItem i) => starting.GetValueOrDefault(i.SessionId!);
            if (already.Count > 0 && single)
            {
                var name = already[0].Title ?? already[0].Label;
                if (Ask(By(already[0]) is { } by ? OpenQuestions.BeingOpened(name, by) : OpenQuestions.SecondCopy(name)) != 0)
                {
                    SetAllStatus(By(already[0]) == null ? "Not opened: that session is already open" : "Not opened: that session is probably still starting");
                    return null;
                }
            }
            else if (already.Count > 0)
            {
                var answer = Ask(OpenQuestions.SomeAlreadyOpen(already.Select(a => (a.Title ?? a.Label) + (By(a) is { } by ? $" (opened moments ago by {by})" : "")).ToList(), items.Count));
                if (answer == OpenQuestions.Cancel) return null;
                if (answer == OpenQuestions.OpenClosed)
                {
                    items = items.Except(already).ToList();
                    leftOpen = already.Count; // as you asked, so it isn't reported as a problem
                }
            }

            items = items.Select(i => already.Contains(i) ? i with { Again = true } : i).ToList(); // you were asked

            // Off the UI thread (folder checks can block on network paths): the folder must still exist, and
            // the transcript must still exist and belong to this folder, or `claude --resume` would fail
            // (or resume in the wrong place).
            var checks = await Task.Run(() => items.Select(it =>
            {
                if (string.IsNullOrWhiteSpace(it.ProjectDir)) return (it, (string?)"no folder recorded");
                if (!FolderProbe.Exists(it.ProjectDir)) return (it, $"the folder no longer exists ({it.ProjectDir})");
                if (it.SessionId == null) return (it, null);
                var file = _store.FindFile(it.SessionId, it.ProjectDir);
                if (file == null) return (it, "its conversation file was not found, so it can't be resumed");
                var info = _store.GetSessionFromFile(file);
                if (info?.ProjectDir != null && !string.Equals(info.ProjectDir.TrimEnd('\\'), it.ProjectDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return (it, "the conversation belongs to a different folder (" + info.ProjectDir + ")");
                return (it, null);
            }).ToList());
            var ready = new List<LaunchItem>();
            foreach (var (it, why) in checks)
            {
                if (why != null) preSkipped.Add(it.Label + ": " + why);
                else ready.Add(it);
            }

            var mode = AppSettings.Load().OpenIn;
            var kind = mode == OpenMode.WindowsTerminalTab ? "Windows Terminal tabs" : "PowerShell windows";
            if (ready.Count > 10 && Ask(Message.Confirm($"Open {ready.Count} {kind}?", "", $"Open {ready.Count}")) != 0) return null;

            // The launch scope covers only the launch itself: no dialogs (and so no nested message loop that
            // could run a timer tick inside the scope) happen while it is open.
            LaunchResult result;
            if (ready.Count > 0)
            {
                using (LaunchGuard.UserAction(userAction))
                    result = await Task.Run(() => Launcher.Launch(ready, mode, _marks, () => _scanner.Scan().Select(r => r.SessionId).OfType<string>()));
            }
            else result = new LaunchResult();
            foreach (var it in result.OpenedItems.Where(r => r.OpensId != null))
                _launchGrace.Launched(it.OpensId!);
            result.Skipped.InsertRange(0, preSkipped);
            ReportLaunch(result, single, leftOpen);

            if (TabRecent.IsChecked == true) await LoadRecentAsync(); // show "running" badges straight away
            return result;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Ask(Message.Note("Couldn't open the sessions", ex.Message));
            return null;
        }
        finally
        {
            _launching = false;
        }
    }

    /// <summary>Asks a question or shows a message, in Stowdeck's own box. Tests answer it themselves.</summary>
    internal Func<Message, int>? Answer { get; set; }
    private int Ask(Message message) => Answer?.Invoke(message) ?? MessageWindow.Ask(this, message);

    /// <summary>"the folder has gone" → "The folder has gone."; "Can't open: no folder recorded" → "No folder recorded."</summary>
    internal static string Sentence(string why)
    {
        const string prefix = "Can't open: ";
        if (why.StartsWith(prefix, StringComparison.Ordinal)) why = why[prefix.Length..];
        why = why.Trim().TrimEnd('.');
        return why.Length == 0 ? "" : char.ToUpperInvariant(why[0]) + why[1..] + ".";
    }

    private void ReportLaunch(LaunchResult r, bool single, int leftOpen = 0)
    {
        var where = r.UsedPowerShellWindows ? "PowerShell window" : "Windows Terminal tab";
        int n = r.OpenedItems.Count;
        var opened = n == 0 ? "Nothing opened" : $"Opened {n} {where}{(n == 1 ? "" : "s")}";
        SetAllStatus(opened + (r.Skipped.Count > 0 ? $", skipped {r.Skipped.Count}" : "") + (leftOpen > 0 ? $", left {leftOpen} that {(leftOpen == 1 ? "was" : "were")} already open" : ""));

        // One session that couldn't be opened: say exactly why.
        if (single && n == 0 && r.Error == null && r.Skipped.Count == 1)
        {
            var (what, why) = r.Skipped[0].Split(": ", 2) is [var a, var b] ? (a, b) : (r.Skipped[0], "");
            Ask(Message.Note($"Couldn't open “{what}”", Sentence(why)));
            return;
        }

        var lines = new List<string>();
        if (r.Error != null) lines.Add("Error: " + r.Error);
        if (r.Skipped.Count > 0) lines.Add("Skipped:\n" + string.Join("\n", r.Skipped.Select(s => "  \u2022 " + s)));
        if (r.ClaudeNotFound && n > 0) lines.Add("Note: claude.exe was not found in the usual places, so \"claude\" is run from PATH.");
        if (r.TerminalMissing && n > 0) lines.Add("Windows Terminal isn't installed, so PowerShell windows were used instead.");
        if (lines.Count > 0)
            Ask(Message.Note(opened, string.Join("\n\n", lines)));
    }

    // ============================================================ open one row

    /// <summary>Double-click on a row = its button, Show or Open (but not when double-clicking its checkbox or button).</summary>
    private async void Row_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || IsInside<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject))
            return;
        if (sender is System.Windows.Controls.ListBoxItem { DataContext: { } row })
        {
            e.Handled = true;
            if (row is GroupHeadingRow heading) Fold(heading);
            else await RowActionAsync(row);
        }
    }

    /// <summary>Enter shows or opens the selected row; Space ticks it on the Recent tab; Ctrl+C copies its name.</summary>
    private async void SessionList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not System.Windows.Controls.ListBox list) return;
        // With several rows selected, the one with the keyboard focus is the one meant.
        if (((e.OriginalSource as FrameworkElement)?.DataContext is { } focused && list.Items.Contains(focused) ? focused : list.SelectedItem) is not { } row) return;
        bool onButton = IsInside<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject);
        if (row is GroupHeadingRow heading)
        {
            if (!onButton && Keyboard.Modifiers == ModifierKeys.None && HeadingKey(heading, e.Key)) e.Handled = true;
            return;
        }
        if (e.Key == Key.Space && row is RecentRow recent && !onButton)
        {
            bool tick = !recent.IsChecked;
            foreach (var r in list.SelectedItems.OfType<RecentRow>().Append(recent)) r.IsChecked = tick;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !onButton)
        {
            e.Handled = true;
            await RowActionAsync(row);
        }
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            CopyNames(InListOrder(list).OfType<IOpenableRow>().Select(r => r.MainLabel).ToList());
        }
        else if (e.Key == Key.F2)
        {
            e.Handled = true;
            RenameRow(row);
        }
    }

    /// <summary>The selected rows from top to bottom (SelectedItems has them in the order they were clicked).</summary>
    private static List<object> InListOrder(System.Windows.Controls.ListBox list) =>
        list.SelectedItems.Cast<object>().OrderBy(list.Items.IndexOf).ToList();

    internal async Task OpenRowAsync(object row)
    {
        if (row is SnapshotTerminalRow or GroupTerminalRow)
        {
            await OpenTerminalEntryAsync((IOpenableRow)row, row is GroupTerminalRow g ? g.Saved : ((SnapshotTerminalRow)row).Terminal);
            return;
        }
        var openable = row as IOpenableRow;
        var item = openable?.ToLaunchItem();
        var reason = openable?.OpenTooltip ?? "Can't open this row";
        if (item == null)
        {
            Ask(Message.Note("This can't be opened", Sentence(reason)));
            return;
        }
        await ReopenAsync(new List<LaunchItem> { item }, LaunchGuard.Open, shownOpen: openable is { IsOpen: true });
    }

    /// <summary>
    /// Opens one saved terminal. A plain shell opens straight away; anything that would run a command is shown in
    /// the confirmation first, with the exact text.
    /// </summary>
    private async Task OpenTerminalEntryAsync(IOpenableRow row, SnapshotTerminal terminal)
    {
        if (!row.CanOpen)
        {
            Ask(Message.Note("This can't be opened", Sentence(row.OpenTooltip)));
            return;
        }
        if (_launching) { SetAllStatus("Still opening the previous sessions\u2026"); return; }
        var plan = PlansFor(new[] { terminal }, await LiveTerminalsAsync())[0];
        List<LaunchItem> items;
        if (plan.IsPlainShell && !plan.StillRunning) items = new List<LaunchItem> { new TerminalRunRow(plan).ToLaunchItem() };
        else
        {
            if (await ConfirmTerminalsAsync(new[] { terminal }, 0, "") is not { Count: > 0 } confirmed) return;
            items = confirmed;
        }
        if (row is GroupTerminalRow { GroupId: { } groupId }) items = InGroup(items, _groups.Current.Find(groupId));
        await ReopenAsync(items, LaunchGuard.Open);
    }

    // ============================================================ names (right-click > Rename / F2)

    /// <summary>Asks for a name; replaced in tests.</summary>
    internal Func<InputDialog, bool> ShowNameBox { get; set; } = w => w.ShowDialog() == true;

    /// <summary>Asks for a new name; an empty name goes back to the session's own title.</summary>
    private void RenameRow(object row)
    {
        if (row is SnapshotTerminalRow or GroupTerminalRow or TerminalRow)
        {
            SetAllStatus("Terminals keep the label they were saved with"); // only Claude sessions can be named
            return;
        }
        if (row is not INameableRow n || n.NameableSessionId is not { } id)
        {
            Ask(Message.Note("This session can't be named yet", "It has no session ID. A new or unmatched session gets one once Claude Code registers it."));
            return;
        }
        var before = _names.Get(id);
        var shown = before ?? n.MainLabel; // the row itself may change while the box is open
        var dlg = new InputDialog("Rename session", "Name (leave empty to go back to the session's own title):", shown, mayBeEmpty: true);
        if (IsVisible) dlg.Owner = this;
        if (!ShowNameBox(dlg)) return;
        if (dlg.Value == shown && _names.Get(id) != before)
        {
            SetAllStatus("Not renamed: it got another name in the meantime"); // and you didn't type one
            return;
        }
        SetNickname(id, dlg.Value);
    }

    private void SetNickname(string sessionId, string? name, bool say = true)
    {
        string? stored;
        try
        {
            stored = _names.Set(sessionId, name);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Ask(Message.Note("Couldn't save the name", ex.Message));
            return;
        }
        ApplyNickname(sessionId, stored);
        if (say) SetAllStatus(stored != null ? $"Named the session \u201C{stored}\u201D" : "Name cleared");
    }

    /// <summary>Updates every visible row for that session (Current, Recent and the open snapshot) in place.</summary>
    private void ApplyNickname(string sessionId, string? name)
    {
        bool Same(string? id) => string.Equals(id, sessionId, StringComparison.OrdinalIgnoreCase);
        foreach (var r in _currentItems.OfType<CurrentRow>().Where(r => Same(r.NameableSessionId))) r.Nickname = name;
        foreach (var r in _recentRows.Where(r => Same(r.NameableSessionId))) r.Nickname = name;
        foreach (var r in _snapshotRows.OfType<SnapshotSessionRow>().Where(r => Same(r.NameableSessionId))) r.Nickname = name;
        if (!_query.IsEmpty) EvaluateSearch(); // names are searchable
    }

    // ============================================================ new session

    private async void NewSession_Click(object sender, RoutedEventArgs e)
    {
        List<string> folders;
        try
        {
            var runningFolders = OpenSessions.Select(r => r.ProjectDir).ToList(); // read on the UI thread
            folders = await Task.Run(() => RecentProjectFolders(runningFolders));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            folders = new List<string>();
        }
        var dlg = new NewSessionWindow(folders) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Folder is not { } folder) return;

        await StartNewSessionAsync(folder, dlg.SessionName, dlg.Options);
    }

    /// <summary>Starts it with an ID made here, so its name can be saved for that ID without waiting for the session to show up.</summary>
    internal async Task StartNewSessionAsync(string folder, string? name, NewSessionOptions options)
    {
        var at = DateTimeOffset.Now;
        var result = await ReopenAsync(new List<LaunchItem> { new(folder, null, Fmt.FolderName(folder), name, New: options) }, LaunchGuard.NewSession);
        if (result is not { OpenedItems.Count: > 0 }) return;
        if (name != null) SetNickname(options.Id, name, say: false);
        _newSessions.Add(new NewSessionWatch.Started(options.Id, folder, at, name));
        _ = WatchNewSessionsAsync();
    }

    /// <summary>Folders of running sessions, then of sessions active in the last 30 days, that still exist.</summary>
    private List<string> RecentProjectFolders(IReadOnlyList<string?> runningFolders)
    {
        var recent = _store.GetRecent(DateTimeOffset.Now.AddDays(-30)).Select(s => s.ProjectDir);
        return runningFolders.Concat(recent)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d!.TrimEnd('\\', '/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(d => FolderProbe.Exists(d))
            .Take(25)
            .ToList();
    }

    /// <summary>After a New session, looks for it every few seconds (read-only scans) until it shows up, for at most five minutes.</summary>
    private async Task WatchNewSessionsAsync()
    {
        if (_newSessionWatchRunning) return;
        _newSessionWatchRunning = true;
        using var noLaunches = LaunchGuard.Background();
        try
        {
            while (_newSessions.Any)
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                var running = await Task.Run(() => _scanner.Scan());
                LookForNewSessions(running, DateTimeOffset.Now);
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally
        {
            _newSessionWatchRunning = false;
        }
    }

    internal void LookForNewSessions(IReadOnlyList<RunningSession> running, DateTimeOffset now)
    {
        foreach (var (session, id) in _newSessions.Look(running, now))
        {
            // Not there: its name is kept, for when you answer what it asks later on.
            if (id == null) SetAllStatus($"The new session in {Fmt.FolderName(session.Folder)} hasn't shown up in five minutes. If its window is still open, it may be waiting for an answer.");
            else if (session.Name != null && !string.Equals(id, session.Id, StringComparison.OrdinalIgnoreCase) && _names.Get(id) == null) SetNickname(id, session.Name);
        }
    }

    private static bool IsInside<T>(DependencyObject? d) where T : DependencyObject
    {
        for (; d != null; d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                 ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T) return true;
        return false;
    }
}
