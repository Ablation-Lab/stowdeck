using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Stowdeck.Services;

/// <summary>
/// The order a snapshot saves its sessions in, which is also the order their tabs open in again. Every way of saving uses it. The rule:
///
/// 1. It goes window by window, the one with the oldest shell first, and a window's tabs stay together. A session that isn't in a
///    Windows Terminal window stands on its own, by when its shell was started.
/// 2. In a window, a name that's on one tab and belongs to one terminal gives that terminal the tab's place. When several tabs have the
///    same name and just as many terminals could be called that, those places are theirs, oldest shell first: nobody can say which is which.
/// 3. The rest is unmatched: a tab you renamed, a name that can't be read, a plain shell. If as many tabs are left as terminals, they take
///    those places, oldest shell first. If not (a tab with two panes, a Settings tab), each goes right after the one that was opened just
///    before it. Either way the matched ones stay in the order of their tabs.
///
/// So without any names it's the order the shells were started in, which is the order the tabs were opened in. It's never the order of last use.
///
/// It only reads, and has a time limit: when Windows Terminal doesn't answer, or anything goes wrong, saving goes on with the names it has by then.
/// </summary>
internal sealed class TabOrder(TabOrder.Source? source = null, TimeSpan? limit = null)
{
    /// <summary>Where the facts come from: the live system, or fakes in tests.</summary>
    /// <param name="Tabs">The names of a Terminal window's tabs in their order, null for one that can't be read. Null when none of them can.</param>
    internal sealed record Source(WindowFinder.Source Windows, Func<int, string?> CommandLine, Func<IntPtr, IReadOnlyList<string?>?> Tabs)
    {
        public static readonly Source Live = new(WindowFinder.Source.Live, Native.TryGetCommandLine, TabStrip.Read);
    }

    private readonly Source _source = source ?? Source.Live;
    private readonly TimeSpan _limit = limit ?? TimeSpan.FromSeconds(1.5);

    /// <summary>A tab, pane or console window. Its start is its shell's. The window is only set in Windows Terminal.</summary>
    internal sealed class Terminal(IntPtr window, int pid, long started)
    {
        public IntPtr Window => window;
        public int Pid => pid;
        public long Started => started;
        /// <summary>What its tab may be called, as <see cref="Plain"/> has it.</summary>
        public HashSet<string> Names { get; init; } = new();
        public IReadOnlyList<RunningEntry> Sessions { get; init; } = Array.Empty<RunningEntry>();
    }

    /// <summary>
    /// Where everything that's open goes. Waits for it, so call it off the UI thread. It never takes longer than the limit and never throws.
    /// </summary>
    /// <param name="running">Every running session, not only the ones to save: another one may have the same name.</param>
    public Places Read(Func<IReadOnlyList<RunningEntry>> running)
    {
        var clock = Stopwatch.StartNew();
        Places? known = null;
        var result = "took too long";
        // A thread of its own: one that hangs in a window that doesn't answer is left behind, and ends with the app at the latest
        var look = Task.Factory.StartNew(() =>
        {
            try
            {
                var all = Terminals(running());
                var tabs = new Dictionary<IntPtr, IReadOnlyList<string?>?>();
                Volatile.Write(ref known, new Places(Arrange(all, tabs)));
                foreach (var window in all.Select(t => t.Window).Where(w => w != IntPtr.Zero).Distinct())
                {
                    if (clock.Elapsed >= _limit) return;
                    try { tabs[window] = _source.Tabs(window); }
                    catch (Exception) { tabs[window] = null; } // it's closing, or belongs to an administrator: only this window goes without
                    Volatile.Write(ref known, new Places(Arrange(all, tabs))); // one that hangs doesn't cost those before it their names
                }
                result = $"windows={tabs.Count}  unread={tabs.Values.Count(t => t == null)}  tabs={tabs.Values.Sum(t => t?.Count ?? 0)}  terminals={all.Count(t => t.Window != IntPtr.Zero)}";
            }
            catch (Exception) { result = "failed"; } // what's known so far is used
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        look.Wait(_limit);
        LaunchGuard.LogEvent("DEBUG", "tab order for a snapshot: " + result); // never a name: those are made from what you typed
        return Volatile.Read(ref known) ?? new Places(Array.Empty<Terminal>());
    }

    private List<Terminal> Terminals(IReadOnlyList<RunningEntry> running)
    {
        var src = _source.Windows;
        var owners = src.ConsoleOwners();
        var inside = running.ToLookup(e => WindowFinder.Consoles(e.Running.Pid, owners, src).Select(o => o.Hwnd).FirstOrDefault());
        var list = owners.Where(o => o.Hwnd != IntPtr.Zero).Select(o =>
        {
            var sessions = inside[o.Hwnd].ToList();
            var window = o.Kind == Native.ConsoleKind.Pseudo ? src.RootOwner(o.Hwnd) : IntPtr.Zero;
            if (window != IntPtr.Zero && src.Window(window) is not { ClassName: WindowFinder.TerminalClass, Visible: true }) window = IntPtr.Zero;
            return new Terminal(window, o.Pid, src.Query(o.Pid).CreationFileTimeUtc ?? long.MaxValue) { Sessions = sessions, Names = window == IntPtr.Zero ? new() : NamesOf(o.Pid, sessions) };
        }).ToList();
        // No console was found for these, so there's no shell to go by either
        list.AddRange(inside[IntPtr.Zero].Select(e => new Terminal(IntPtr.Zero, e.Running.Pid, e.Running.StartedAt is { } s ? s.UtcTicks - FileTimeZero : long.MaxValue) { Sessions = new[] { e } }));
        return list;
    }

    private static readonly long FileTimeZero = new DateTime(1601, 1, 1).Ticks;

    /// <summary>A tab opened with a name keeps it for good, whatever the session is called today. Otherwise Claude Code writes the title.</summary>
    private HashSet<string> NamesOf(int shell, IEnumerable<RunningEntry> sessions)
    {
        var names = Launcher.KeptTitle(_source.CommandLine(shell)) is { } kept ? new[] { kept } : sessions.SelectMany(e => new[] { e.Running.Name, e.Info?.Title });
        return names.Select(Plain).OfType<string>().ToHashSet();
    }

    // ------------------------------------------------------------ the rule (pure)

    internal static List<Terminal> Arrange(IEnumerable<Terminal> terminals, IReadOnlyDictionary<IntPtr, IReadOnlyList<string?>?> tabs) =>
        terminals.OrderBy(t => t.Started).ThenBy(t => t.Pid)
            .GroupBy(t => t.Window == IntPtr.Zero ? (object)t : t.Window) // groups come in the order of their first one, so of their oldest
            .SelectMany(w => InWindow(w.ToList(), tabs.GetValueOrDefault(w.First().Window) ?? Array.Empty<string?>()))
            .ToList();

    /// <param name="terminals">Oldest first.</param>
    private static List<Terminal> InWindow(List<Terminal> terminals, IReadOnlyList<string?> tabs)
    {
        var names = tabs.Select(Plain).ToList();
        var at = new Terminal?[names.Count];
        foreach (var same in Enumerable.Range(0, at.Length).Where(i => names[i] != null).GroupBy(i => names[i]!))
        {
            var called = terminals.Where(t => t.Names.Contains(same.Key)).ToList();
            // One that has two names, each on another tab, could be either
            if (called.Count != same.Count() || called.Any(t => t.Names.Count(names.Contains) > 1)) continue;
            foreach (var (i, t) in same.Zip(called)) at[i] = t;
        }
        var left = terminals.Except(at.OfType<Terminal>()).ToList();
        if (left.Count == at.Count(t => t == null))
        {
            var next = new Queue<Terminal>(left);
            return at.Select(t => t ?? next.Dequeue()).ToList();
        }
        var order = at.OfType<Terminal>().ToList();
        foreach (var t in left) // oldest first, so the one before it has its place by now
        {
            int n = terminals.IndexOf(t);
            order.Insert(n == 0 ? 0 : order.IndexOf(terminals[n - 1]) + 1, t);
        }
        return order;
    }

    /// <summary>
    /// A name without what can't be seen, double spaces and the sign for its state that Claude Code puts in front (✳, or one that turns while
    /// it works). Null for one that says nothing about whose tab it is: an empty one, or what Claude Code calls every new session.
    /// </summary>
    internal static string? Plain(string? name)
    {
        var sb = new StringBuilder();
        foreach (var c in name ?? "")
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) { if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' '); }
            else if (c != '\uFFFD' && c != '\uFE0F' && char.GetUnicodeCategory(c) != UnicodeCategory.Format) sb.Append(c);
        }
        var s = sb.ToString().TrimEnd();
        if (s.Length > 2 && s[1] == ' ' && (char.GetUnicodeCategory(s[0]) is UnicodeCategory.OtherSymbol or UnicodeCategory.MathSymbol || s[0] is '*' or '·' or '•')) s = s[2..];
        return s is "" or "Claude Code" or "claude" ? null : s;
    }

    // ------------------------------------------------------------ using it

    internal sealed class Places
    {
        private readonly Dictionary<string, int> _sessions = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, int> _processes = new();

        internal Places(IReadOnlyList<Terminal> inOrder)
        {
            for (int i = 0; i < inOrder.Count; i++)
            {
                _processes.TryAdd(inOrder[i].Pid, i);
                foreach (var e in inOrder[i].Sessions)
                {
                    _processes.TryAdd(e.Running.Pid, i);
                    if (e.Running.SessionId is { } id) _sessions.TryAdd(id, i); // open twice: where its first tab is
                }
            }
        }

        /// <summary>
        /// Puts what's to be saved in order. What has no place goes behind it: first what's open, by its start, and then what's closed, which
        /// has no tab and no shell, as it was listed.
        /// </summary>
        /// <param name="of">Its session, its process (for a terminal: the shell) and when that started, as far as they're known.</param>
        public List<T> Sort<T>(IEnumerable<T> items, Func<T, (string? SessionId, int? Pid, DateTimeOffset? Started)> of) =>
            items.Select(item => (Item: item, Of: of(item)))
                .OrderBy(x => PlaceOf(x.Of.SessionId, x.Of.Pid) ?? int.MaxValue)
                .ThenBy(x => x.Of.Started ?? DateTimeOffset.MaxValue)
                .Select(x => x.Item).ToList();

        private int? PlaceOf(string? id, int? pid) =>
            id != null && _sessions.TryGetValue(id, out var s) ? s : pid is { } p && _processes.TryGetValue(p, out var i) ? i : null;

        /// <summary>Running sessions, for <see cref="SessionQueries.BuildSnapshot"/>.</summary>
        public List<RunningEntry> Sort(IEnumerable<RunningEntry> running) => Sort(running, e => (e.Info != null ? e.Running.SessionId : null, e.Running.Pid, e.Running.StartedAt));
    }
}
