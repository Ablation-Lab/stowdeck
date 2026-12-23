using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.ViewModels;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
    }
    protected void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal static class Fmt
{
    public static string Ago(DateTimeOffset? t)
    {
        if (t is not { } v) return "";
        var d = DateTimeOffset.Now - v;
        if (d < TimeSpan.FromSeconds(45)) return "just now";
        if (d < TimeSpan.FromMinutes(60)) return $"{Math.Max(1, (int)d.TotalMinutes)}m ago";
        if (d < TimeSpan.FromHours(24)) return $"{(int)d.TotalHours}h ago";
        if (d < TimeSpan.FromDays(7)) return $"{(int)d.TotalDays}d ago";
        return v.ToLocalTime().ToString("d MMM");
    }

    public const string JustNow = "just now";

    /// <summary>How long ago, for the status column: "9m", "2h", "1d", or "just now" in the first minute.</summary>
    public static string Age(DateTimeOffset? since)
    {
        if (since is not { } v) return "";
        var d = DateTimeOffset.Now - v;
        return d < TimeSpan.FromMinutes(1) ? JustNow
            : d < TimeSpan.FromHours(1) ? $"{(int)d.TotalMinutes}m"
            : d < TimeSpan.FromDays(1) ? $"{(int)d.TotalHours}h"
            : $"{(int)d.TotalDays}d";
    }

    public static string When(DateTimeOffset? t)
    {
        if (t is not { } v) return "";
        var local = v.ToLocalTime();
        var today = DateTime.Today;
        if (local.Date == today) return "Today " + local.ToString("HH:mm");
        if (local.Date == today.AddDays(-1)) return "Yesterday " + local.ToString("HH:mm");
        if (local.Date > today.AddDays(-7)) return local.ToString("ddd HH:mm");
        return local.ToString("d MMM HH:mm");
    }

    public static string Trim(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";
    }

    public static string FolderName(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return "(unknown folder)";
        var name = Path.GetFileName(dir.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? dir : name;
    }

    /// <summary>"45s", "12m", "2h 05m", "3d 4h".</summary>
    public static string Duration(TimeSpan d)
    {
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        if (d < TimeSpan.FromMinutes(1)) return $"{(int)d.TotalSeconds}s";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes}m";
        if (d < TimeSpan.FromDays(1)) return $"{(int)d.TotalHours}h {d.Minutes:00}m";
        return $"{(int)d.TotalDays}d {d.Hours}h";
    }

    public static string ShortId(string? id) => string.IsNullOrEmpty(id) ? "" : id.Length > 8 ? id[..8] : id;

    // Titles Claude Code generates for resumed or empty conversations; they don't identify anything.
    private static readonly System.Text.RegularExpressions.Regex GenericTitle = new(
        @"^(continu(e|es|ed|ing|ation)( of)?|resum(e|ed|es|ing)|previous|prior|new|untitled|empty)\b.*\b(session|conversation|chat|work)s?$|" +
        @"^(session|conversation|chat|untitled|new chat|claude code( session)?)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>True when a title is missing, generic ("Continuing previous session") or just the folder name.</summary>
    public static bool IsGenericTitle(string? title, string? dir = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return true;
        var t = title.Trim().TrimEnd('.', '!', '…').Trim();
        if (t.Length == 0 || GenericTitle.IsMatch(t)) return true;
        return dir != null && string.Equals(t, FolderName(dir), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The bold label: the session title, or the folder name when the title doesn't identify the session.</summary>
    public static string MainLabel(string? title, string? dir) => IsGenericTitle(title, dir) ? FolderName(dir) : title!.Trim();

    /// <summary>The grey text: the folder name, or its full path when the folder name is already the main label.</summary>
    public static string SecondaryText(string? title, string? dir) =>
        IsGenericTitle(title, dir) ? (string.IsNullOrEmpty(dir) ? "" : dir) : FolderName(dir);

    /// <summary>First tooltip lines: label, then the short session ID to tell look-alike rows apart.</summary>
    public static string TooltipHeader(string? title, string? dir, string? sessionId) => TooltipHeader(null, title, dir, sessionId);

    /// <summary>With a nickname: it's the bold label, the folder is the grey text, and the original title moves to the tooltip.</summary>
    public static string MainLabel(string? nickname, string? title, string? dir) => nickname ?? MainLabel(title, dir);

    public static string SecondaryText(string? nickname, string? title, string? dir) => nickname != null ? FolderName(dir) : SecondaryText(title, dir);

    public static string TooltipHeader(string? nickname, string? title, string? dir, string? sessionId)
    {
        var lines = new List<string> { MainLabel(nickname, title, dir) };
        if (nickname != null) lines.Add("Title: " + (string.IsNullOrWhiteSpace(title) ? "(none)" : title.Trim()));
        if (!string.IsNullOrEmpty(sessionId)) lines.Add("Session " + ShortId(sessionId) + "  (" + sessionId + ")");
        lines.Add(dir ?? "(folder unknown)");
        return string.Join("\n", lines);
    }
}

/// <summary>
/// A row the search box filters. Whether it matches decides, with its group's fold, if it's listed;
/// the rest is what the row shows of the search: highlighted words and a line saying where hidden matches were.
/// </summary>
public interface ISearchableRow
{
    string? SearchSessionId { get; }
    /// <summary>The Claude Code transcript, for "Search conversations" (null when there's none yet).</summary>
    string? TranscriptPath { get; }
    /// <summary>Name, folder, git branch and title. Notes from snapshots are added by the window.</summary>
    IEnumerable<SearchField> SearchFields();
    bool IsSearchMatch { get; }
    void ShowSearch(SearchQuery? query, SearchMatch match, bool inConversations);
}

/// <summary>A row's search state (shared by <see cref="CurrentRow"/> and <see cref="RecentRow"/>).</summary>
public sealed class RowSearch : Observable
{
    private bool _isMatch = true;
    private SearchQuery? _query, _summaryQuery;
    private string? _detail;

    public bool IsMatch => _isMatch;
    /// <summary>The words to highlight in the name and folder (null: no search).</summary>
    public SearchQuery? Query => _query;
    /// <summary>Also highlighted in the last message when conversations are searched (it's conversation text).</summary>
    public SearchQuery? SummaryQuery => _summaryQuery;
    public string? Detail => _detail;
    public Visibility DetailVisibility => _detail == null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Returns true when <see cref="IsMatch"/> changed (the row raises it for the live filter).</summary>
    public bool Apply(SearchQuery? query, SearchMatch match, bool inConversations)
    {
        bool matchChanged = _isMatch != match.IsMatch;
        _isMatch = match.IsMatch;
        if (!Equals(_query, query)) { _query = query; Raise(nameof(Query)); }
        var summary = inConversations ? query : null;
        if (!Equals(_summaryQuery, summary)) { _summaryQuery = summary; Raise(nameof(SummaryQuery)); }
        if (_detail != match.Detail) { _detail = match.Detail; Raise(nameof(Detail)); Raise(nameof(DetailVisibility)); }
        if (matchChanged) Raise(nameof(IsMatch));
        return matchChanged;
    }
}

internal static class SearchFieldsFor
{
    /// <summary>The fields every session row is searched by.</summary>
    public static IEnumerable<SearchField> Session(string mainLabel, string secondaryText, string? nickname, string? title,
        string? projectDir, string? transcriptBranch, GitBadge git)
    {
        yield return new SearchField("Name", mainLabel, Shown: true);
        yield return new SearchField("Folder", secondaryText, Shown: true);
        if (nickname != null) yield return new SearchField("Title", title, Shown: false); // the nickname hides the title
        yield return new SearchField("Folder", projectDir, Shown: false);
        yield return new SearchField("Branch", transcriptBranch, Shown: false);
        if (git.State?.Branch is { } now && !string.Equals(now, transcriptBranch, StringComparison.Ordinal))
            yield return new SearchField("Branch", now, Shown: false); // the folder's branch now, from the badge check
    }
}

/// <summary>A row that can carry a Stowdeck nickname (Current, Recent and snapshot rows).</summary>
public interface INameableRow
{
    /// <summary>The session the name belongs to, or null when the row has no session ID (can't be named).</summary>
    string? NameableSessionId { get; }
    string? Nickname { get; set; }
    /// <summary>What the row is called right now (used to pre-fill the Rename box).</summary>
    string MainLabel { get; }
}

/// <summary>
/// Status colours (Current tab dots and words, Terminals tab types), taken from the palette in use (the Status* keys
/// in Themes/Dark.xaml and Light.xaml). Frozen copies, so rows can be built on any thread; rows re-read them on
/// <see cref="CurrentRow.RefreshTheme"/> after a theme change.
/// </summary>
internal static class Brushes2
{
    private static readonly SolidColorBrush Fallback = Frozen(Colors.Gray);
    public static SolidColorBrush Working { get; private set; } = Fallback;
    public static SolidColorBrush Waiting { get; private set; } = Fallback;
    public static SolidColorBrush Idle { get; private set; } = Fallback;
    public static SolidColorBrush Other { get; private set; } = Fallback;
    public static SolidColorBrush Unmatched { get; private set; } = Fallback;

    public static void Use(ResourceDictionary palette)
    {
        SolidColorBrush Get(string key) => palette[key] is SolidColorBrush b ? Frozen(b.Color) : Fallback;
        Working = Get("StatusWorking");
        Waiting = Get("StatusWaiting");
        Idle = Get("StatusIdle");
        Other = Get("StatusOther");
        Unmatched = Get("StatusUnmatched");
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

/// <summary>
/// A session on the "Current" tab: one that's running, or a closed one that's in a group. Rows are updated in place on
/// each refresh, so tooltips, selection, scroll position and focus survive it, including when the session closes.
/// </summary>
public sealed class CurrentRow : SessionRow, IListRow
{
    private RunningSession? _running;
    private SessionInfo? _info;
    private GroupSession? _entry;
    private bool _fileGone;

    /// <summary>Build off the UI thread: <paramref name="folderMissing"/> comes from <see cref="Services.FolderProbe"/>.</summary>
    public CurrentRow(RunningSession running, SessionInfo? info, bool folderMissing, string? nickname = null)
    {
        _running = running;
        _info = info;
        FolderMissing = folderMissing;
        Nickname = nickname;
    }

    /// <summary>A closed session in a group. <paramref name="info"/> is null when it can't be resumed (<paramref name="fileGone"/> says why).</summary>
    public CurrentRow(GroupSession entry, SessionInfo? info, bool fileGone, bool folderMissing, string? nickname = null)
    {
        _entry = entry;
        _info = info;
        _fileGone = fileGone;
        FolderMissing = folderMissing;
        Nickname = nickname;
    }

    /// <summary>Set by <see cref="CurrentListing"/>.</summary>
    public string Key { get; set; } = "";

    public void UpdateFrom(IListRow newer)
    {
        if (newer is not CurrentRow n) return;
        (_running, _info, _entry, _fileGone) = (n._running, n._info, n._entry, n._fileGone);
        (GroupId, GroupName, Indent, GroupFolded, FolderMissing) = (n.GroupId, n.GroupName, n.Indent, n.GroupFolded, n.FolderMissing);
        Nickname = n.Nickname; // also refreshes every binding on this row
    }

    /// <summary>Null for a closed session.</summary>
    public RunningSession? Running => _running;
    public SessionInfo? Info => _info;
    public string? SessionId => _running != null ? _running.SessionId : _entry?.Id;
    public string? ProjectDir => Info?.ProjectDir ?? Running?.Cwd ?? _entry?.Folder;

    protected override SessionInfo? Session => _info;
    protected override string? Title => Running?.Name ?? Info?.Title ?? _entry?.Title;
    public override string? NameableSessionId => SessionStore.IsValidSessionId(SessionId) ? SessionId : null;
    public override string? ProjectFolder => ProjectDir;

    public override bool IsOpen => _running != null;
    public override int? Pid => _running?.Pid;
    public override bool IsDimmed => !IsOpen;
    /// <summary>Closed, and its conversation file isn't there any more: all that's left to do is take it out of the group.</summary>
    public bool FileGone => !IsOpen && _fileGone;

    /// <summary>Only a session with an ID and a conversation file can be resumed.</summary>
    public override bool CanOpen => ProjectDir != null && SessionId != null && Info != null;
    public override string OpenTooltip =>
        CanOpen ? IsOpen ? "Open this session in a new window (it's already running, so you'll be asked first)" : "Open this session in a new window"
        : FileGone ? "Can't open: its conversation file has gone"
        : Running?.State is RunState.Unmatched or RunState.Starting ? "Can't open: this process isn't matched to a session ID"
        : "Can't open: the session has no messages yet, so there's nothing to resume";
    public override LaunchItem? ToLaunchItem() => CanOpen ? new LaunchItem(ProjectDir!, SessionId, FolderName, Nickname) : null;

    public override string ButtonText => FileGone ? "Remove" : base.ButtonText;
    public override bool CanPress => FileGone || base.CanPress;
    public override string ButtonTooltip => FileGone ? "Remove it from the group. Its conversation file has already gone." : base.ButtonTooltip;

    public override string? Problem => FileGone ? "Can't resume: its conversation file has gone" : null;
    public override string Summary =>
        Running?.State == RunState.Unmatched ? "Unmatched: " + (Running.Cwd == null ? "folder unknown" : "not in Claude's session registry")
        : Running?.State == RunState.Starting ? "Starting…"
        : Info == null ? IsOpen ? "New session (no messages yet)" : "Closed before its first message, so there's nothing to resume"
        : Fmt.Trim(PromptText.Shown(Info.LastPrompt), 200);

    public DateTimeOffset? LastActive => Info?.LastActive ?? Running?.StatusUpdatedAt ?? Running?.StartedAt ?? _entry?.ClosedAt;

    public override string StatusText => Running?.State switch
    {
        null => "closed",
        RunState.Working => "working",
        RunState.Waiting => "needs you",
        RunState.Idle => "idle",
        RunState.Unmatched => "unmatched",
        RunState.Starting => "starting",
        _ => Running.RawStatus ?? "unknown",
    };

    /// <summary>Since the status last changed, where Claude Code says when; otherwise since the last message.</summary>
    public override string StatusDetail
    {
        get
        {
            if (Running == null) return Fmt.Ago(LastActive);
            var since = Running.State is RunState.Unmatched or RunState.Starting ? Running.StartedAt : Running.StatusUpdatedAt ?? LastActive;
            var age = Fmt.Age(since);
            return Running.State == RunState.Working && age.Length > 0 && age != Fmt.JustNow ? "for " + age : age;
        }
    }

    public override bool NeedsYou => Running?.State == RunState.Waiting;
    public override Visibility DotVisibility => IsOpen ? Visibility.Visible : Visibility.Collapsed;
    public override Brush DotFill => Running?.State is RunState.Working or RunState.Waiting ? StatusBrush : Brushes.Transparent;
    public override Brush StatusBrush => Running?.State switch
    {
        RunState.Working => Brushes2.Working,
        RunState.Waiting => Brushes2.Waiting,
        RunState.Idle => Brushes2.Idle,
        _ => Brushes2.Other,
    };

    public override string Tooltip
    {
        get
        {
            var lines = new List<string> { Fmt.TooltipHeader(Nickname, Title, ProjectDir, SessionId) };
            if (Running != null) lines.Add("PID: " + Running.Pid + (Running.StartedAt is { } s ? "   started " + Fmt.When(s) : ""));
            if (LastActive is { } la) lines.Add("Last active: " + Fmt.When(la));
            if (Info?.LastPrompt is { } lp) lines.Add("Last message: " + Fmt.Trim(lp, 300));
            if (Running?.Note != null) lines.Add(Running.Note);
            if (FileGone) lines.Add("Its conversation file has gone, so it can't be resumed. Claude Code deletes old ones (after 30 days unless you've changed cleanupPeriodDays).");
            if (FolderMissing) lines.Add("Folder no longer exists.");
            return string.Join("\n", lines);
        }
    }
}

/// <summary>A row on the "Recent" tab.</summary>
public sealed class RecentRow : SessionRow
{
    /// <summary>
    /// Brings <paramref name="rows"/> in line with <paramref name="fresh"/> in place (keyed by session ID), so the
    /// timed refresh doesn't reset scroll position or flicker. A row whose details haven't changed keeps its
    /// object (only the running badge and name are updated); a changed one is replaced, keeping its tick.
    /// Calls <paramref name="added"/>/<paramref name="removed"/> for every row object put in or taken out.
    /// </summary>
    public static void Sync(System.Collections.ObjectModel.ObservableCollection<RecentRow> rows, IReadOnlyList<RecentRow> fresh,
        Action<RecentRow> added, Action<RecentRow> removed)
    {
        var freshIds = fresh.Select(r => r.Info.SessionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = rows.Count - 1; i >= 0; i--)
            if (!freshIds.Contains(rows[i].Info.SessionId)) { removed(rows[i]); rows.RemoveAt(i); }

        for (int target = 0; target < fresh.Count; target++)
        {
            var row = fresh[target];
            int existing = -1;
            for (int j = target; j < rows.Count; j++)
                if (string.Equals(rows[j].Info.SessionId, row.Info.SessionId, StringComparison.OrdinalIgnoreCase)) { existing = j; break; }

            if (existing < 0) { rows.Insert(target, row); added(row); continue; }
            if (existing != target) rows.Move(existing, target);
            var old = rows[target];
            if (old.Info == row.Info && old.FolderMissing == row.FolderMissing)
            {
                old.IsRunning = row.IsRunning;
                if (old.Nickname != row.Nickname) old.Nickname = row.Nickname;
            }
            else
            {
                row.IsChecked = old.IsChecked;
                removed(old);
                rows[target] = row;
                added(row);
            }
        }
    }


    private bool _isChecked;
    private bool _isRunning;
    public required SessionInfo Info { get; init; }

    protected override SessionInfo? Session => Info;
    protected override string? Title => Info.Title;
    public override string? NameableSessionId => Info.SessionId;
    public override string? ProjectFolder => Info.ProjectDir;

    /// <summary>Updated in place by the 10-second refresh, so it's right soon after a session closes.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (_isRunning == value) return;
            _isRunning = value;
            Raise(string.Empty);
        }
    }

    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }

    public override Visibility TickVisibility => Visibility.Visible;
    public override string Summary => Fmt.Trim(PromptText.Shown(Info.LastPrompt ?? Info.FirstPrompt), 200);
    public override string StatusText => IsRunning ? "running" : "closed";
    public override string StatusDetail => Fmt.When(Info.LastActive);
    public override Brush StatusBrush => Brushes2.Other;
    public override bool IsOpen => IsRunning;
    public override bool CanOpen => Info.ProjectDir != null;
    public override string OpenTooltip => CanOpen ? "Open this session in a new window" : "Can't open: the session's folder isn't known";
    public override LaunchItem? ToLaunchItem() => CanOpen ? new LaunchItem(Info.ProjectDir!, Info.SessionId, FolderName, Nickname) : null;
    public bool IsToday => Info.LastActive.ToLocalTime().Date == DateTime.Today;

    public override string Tooltip
    {
        get
        {
            var lines = new List<string> { Fmt.TooltipHeader(Nickname, Info.Title, Info.ProjectDir, Info.SessionId) };
            if (Info.Started is { } s) lines.Add("Started: " + Fmt.When(s));
            lines.Add("Last active: " + Fmt.When(Info.LastActive));
            if (Info.FirstPrompt != null) lines.Add("First message: " + Fmt.Trim(Info.FirstPrompt, 300));
            if (Info.LastPrompt != null && Info.LastPrompt != Info.FirstPrompt) lines.Add("Last message: " + Fmt.Trim(Info.LastPrompt, 300));
            if (Info.ContinuedIn != null) lines.Add("Continued in session " + Info.ContinuedIn);
            if (IsRunning) lines.Add("Currently running.");
            if (FolderMissing) lines.Add("Folder no longer exists, so it can't be opened.");
            return string.Join("\n", lines);
        }
    }
}

public sealed class SnapshotListItem
{
    public required SnapshotFile File { get; init; }
    public string Name => File.Snapshot?.Name ?? Path.GetFileName(File.Path);
    public string Meta => File.Snapshot is { } s
        ? $"{Fmt.When(s.CreatedAt)}  ·  {s.Sessions.Count} session{(s.Sessions.Count == 1 ? "" : "s")}" +
          (s.ValidTerminals is { Count: > 0 } t ? $"  ·  {t.Count} terminal{(t.Count == 1 ? "" : "s")}" : "")
        : File.Error ?? "";
}

public sealed class SnapshotSessionRow : Observable, INameableRow, IProjectRow, IOpenableRow
{
    private bool _isRunning;
    private string? _liveNickname;
    public required SnapshotSession Session { get; init; }

    public string? NameableSessionId => SessionStore.IsValidSessionId(Session.SessionId) ? Session.SessionId : null;

    /// <summary>The session's current nickname, else the one saved in the snapshot.</summary>
    public string? Nickname
    {
        get => _liveNickname ?? NicknameStore.Clean(Session.Nickname);
        set
        {
            _liveNickname = value;
            Raise(nameof(Nickname)); Raise(nameof(MainLabel)); Raise(nameof(SecondaryText)); Raise(nameof(SecondaryVisibility)); Raise(nameof(Tooltip));
        }
    }

    /// <summary>Updated in place by the 10-second refresh while the Snapshots tab is showing.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (_isRunning == value) return;
            _isRunning = value;
            Raise(string.Empty);
        }
    }
    public string FolderName => Fmt.FolderName(Session.ProjectDir);
    /// <summary>Set off the UI thread via <see cref="Services.FolderProbe"/>.</summary>
    public bool FolderMissing { get; init; }
    public Visibility MissingVisibility => FolderMissing ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RunningVisibility => IsRunning ? Visibility.Visible : Visibility.Collapsed;
    public string MainLabel => Fmt.MainLabel(Nickname, Session.Title, Session.ProjectDir);
    public string SecondaryText => Fmt.SecondaryText(Nickname, Session.Title, Session.ProjectDir);
    public Visibility SecondaryVisibility => SecondaryText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Summary => Session.SessionId == null
        ? "New session in this folder"
        : Fmt.Trim(Session.Summary, 160); // the title is now the main label
    public bool CanOpen => !string.IsNullOrWhiteSpace(Session.ProjectDir);
    public bool IsOpen => IsRunning;
    public int? Pid => null;
    public string ButtonText => IsOpen ? "Show" : "Open";
    public bool CanPress => IsOpen || CanOpen;
    public string ButtonTooltip => IsOpen ? "Bring this session's window to the front" : OpenTooltip;
    public GitBadge Git { get; } = new();
    public string? ProjectFolder => Session.ProjectDir;
    public string OpenTooltip => !CanOpen ? "Can't open: no folder recorded"
        : Session.SessionId == null ? "Start a new Claude Code session in this folder (no session ID was saved)"
        : "Open this session in a new window";
    public LaunchItem? ToLaunchItem() => CanOpen
        ? new LaunchItem(Session.ProjectDir, Services.SessionStore.IsValidSessionId(Session.SessionId) ? Session.SessionId : null, FolderName, Nickname)
        : null;
    public string Note => Session.Note ?? "";
    public Visibility NoteVisibility => string.IsNullOrWhiteSpace(Session.Note) ? Visibility.Collapsed : Visibility.Visible;
    public string Tooltip => string.Join("\n", new[]
    {
        Fmt.TooltipHeader(Nickname, Session.Title, Session.ProjectDir, Session.SessionId),
        Session.SessionId != null ? null : "No session ID: restores as a fresh claude in this folder",
        Session.LastActive is { } la ? "Last active: " + Fmt.When(la) : null,
        FolderMissing ? "Folder no longer exists; will be skipped on restore." : null,
    }.Where(x => x != null));
}

/// <summary>A candidate row in the Save Snapshot dialog.</summary>
public sealed class SaveCandidate : Observable
{
    private bool _isChecked;
    private string _note = "";
    public string? SessionId { get; init; }
    public required string ProjectDir { get; init; }
    public string? Nickname { get; init; }
    public string? Title { get; init; }
    public string? Summary { get; init; }
    public DateTimeOffset? LastActive { get; init; }
    public bool IsRunning { get; init; }
    /// <summary>Set for a terminal session (saved to the snapshot's terminal list, not as a Claude session).</summary>
    public SnapshotTerminal? Terminal { get; init; }

    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }
    public string Note
    {
        get => _note;
        set { Set(ref _note, value); Raise(nameof(NotePlaceholderVisibility)); }
    }
    public Visibility NotePlaceholderVisibility => string.IsNullOrEmpty(_note) ? Visibility.Visible : Visibility.Collapsed;

    public string FolderName => Fmt.FolderName(ProjectDir);
    public string MainLabel => Terminal != null ? Terminal.Label : Fmt.MainLabel(Nickname, Title, ProjectDir);
    public string SecondaryText => Terminal != null ? FolderName : Fmt.SecondaryText(Nickname, Title, ProjectDir);
    public Visibility SecondaryVisibility => SecondaryText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    // The title is now the main label, so the detail line carries the last message instead.
    public string Detail => Terminal != null
        ? "terminal · " + (TerminalCommands.MayContainSecret(Terminal.CommandLine) ? "\u26A0 may contain a password or token · " : "") +
          (Terminal.CommandLine != null ? Fmt.Trim(TerminalCommands.Pretty(Terminal.CommandLine), 110) : Summary ?? (Terminal.Shell ?? "shell") + " at the prompt")
        : (IsRunning ? "running · " : "") + Fmt.When(LastActive) +
          (SessionId == null ? " · new session" : "") +
          (string.IsNullOrEmpty(Summary) ? "" : "  —  " + Fmt.Trim(Summary, 90));
    public string Tooltip => Terminal != null
        ? Terminal.Label + "  (terminal)\n" + ProjectDir + (Terminal.FolderIsStartFolder == true ? "  (start folder)" : "") + "\n" +
          (Terminal.CommandLine != null
              ? "Command: " + Fmt.Trim(Terminal.CommandLine, 400) + "\nReopening shows this command and asks before running it." +
                (TerminalCommands.MayContainSecret(Terminal.CommandLine) ? "\nIt looks like it contains a password or token, which would be stored in the snapshot file as plain text." : "")
              : "Shell only (nothing is re-run)")
        : Fmt.TooltipHeader(Nickname, Title, ProjectDir, SessionId) +
          (Summary != null ? "\nLast message: " + Fmt.Trim(Summary, 300) : "");
}
