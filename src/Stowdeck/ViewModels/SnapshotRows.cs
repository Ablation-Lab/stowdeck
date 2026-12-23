using System.IO;
using System.Windows;
using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.ViewModels;

/// <summary>A snapshot in the list on the left.</summary>
public sealed class SnapshotListItem : Observable
{
    private SearchQuery? _query;
    public required SnapshotFile File { get; init; }

    public string Name => File.Snapshot?.Name ?? Path.GetFileName(File.Path);
    public string When => File.Snapshot is { } s ? Fmt.SavedWhen(s.CreatedAt) : "Can't be read";
    public string Counts => File.Snapshot is { } s ? Count(s.Sessions.Count, "session") + (s.ValidTerminals.Count > 0 ? ", " + Count(s.ValidTerminals.Count, "terminal") : "") : File.Error ?? "";
    /// <summary>The colours of the groups in it, in the order they come (at most six squares).</summary>
    public IReadOnlyList<string> Colours => File.Snapshot is not { } s ? Array.Empty<string>()
        : s.Sessions.Select(x => x.Group).Concat(s.ValidTerminals.Select(t => t.Group)).Select(g => g?.Usable).OfType<SnapshotGroup>()
            .DistinctBy(g => g.Id).Take(6).Select(g => GroupColours.Resolve(g.Colour)).ToList();
    public override string ToString() => $"{Name}, {When}, {Counts}";
    public string Tooltip => File.Path + (string.IsNullOrWhiteSpace(File.Snapshot?.Note) ? "" : "\n" + Fmt.Trim(File.Snapshot!.Note, 500));

    public SearchQuery? Query => _query;
    public void ShowSearch(SearchQuery? query) { if (Equals(_query, query)) return; _query = query; Raise(nameof(Query)); }

    /// <summary>Everything a snapshot is found by: its name and note, and the names, folders, notes and groups of what's in it.</summary>
    public IEnumerable<SearchField> SearchFields(Func<string?, string?> nickname)
    {
        yield return new SearchField("Name", Name, Shown: true);
        if (File.Snapshot is not { } s) yield break;
        yield return new SearchField("Note", s.Note, Shown: false);
        foreach (var x in s.Sessions)
        {
            foreach (var text in new[] { nickname(x.SessionId), x.Nickname, x.Title, x.ProjectDir }) yield return new SearchField("Session", text, Shown: false);
            yield return new SearchField("Note", x.Note, Shown: false);
            yield return new SearchField("Group", x.Group?.Usable?.DisplayName, Shown: false);
        }
        foreach (var t in s.ValidTerminals)
        {
            foreach (var text in new[] { t.Label, t.ProjectDir, t.CommandLine }) yield return new SearchField("Terminal", text, Shown: false);
            yield return new SearchField("Note", t.Note, Shown: false);
            yield return new SearchField("Group", t.Group?.Usable?.DisplayName, Shown: false);
        }
    }

    internal static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";
}

/// <summary>A group's heading inside a snapshot, with what's open and closed now.</summary>
public sealed class SnapshotHeadingRow : Observable
{
    /// <summary>Null for the ones that weren't in a group.</summary>
    public SnapshotGroup? Group { get; init; }
    public required IReadOnlyList<SnapshotRow> Rows { get; init; }
    public string Name => Group?.DisplayName ?? GroupHeadingRow.NotInGroup;
    public string ColourKey => Group == null ? "" : GroupColours.Resolve(Group.Colour);
    private SearchQuery? _query;
    public SearchQuery? Query => _query;
    public void ShowSearch(SearchQuery? query) { _query = query; Raise(nameof(Query)); }

    private int Open => Rows.Count(r => r.IsOpen);
    private int Closed => Rows.Count - Open;
    private int WillOpen => Rows.Count(r => r.WillOpen);
    public string CountText => Closed == 0 ? $"{Open} open" : Open == 0 ? $"{Closed} closed" : $"{Open} open, {Closed} closed";
    public override string ToString() => $"{(Group == null ? "" : "Group ")}{Name}, {CountText}";
    public string OpenText => GroupHeadingRow.OpenLabel(WillOpen, Closed);
    public Visibility OpenVisibility => WillOpen > 0 ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>After something in it opened or closed.</summary>
    public void Refresh() => Raise(string.Empty);
}

/// <summary>A session or terminal in the selected snapshot.</summary>
public abstract class SnapshotRow : Observable, IProjectRow, IOpenableRow
{
    private bool _isRunning;
    private SearchQuery? _query;

    public abstract SnapshotGroup? Group { get; }
    public abstract string MainLabel { get; }
    public abstract string? ProjectFolder { get; }
    public abstract string Note { get; }
    /// <summary>What a terminal runs, or null.</summary>
    public virtual string? Command => null;
    public virtual string? NameableSessionId => null;
    public int? Pid { get; set; }

    /// <summary>Checked off the UI thread, through <see cref="Services.FolderProbe"/>.</summary>
    public bool FolderMissing { get; init; }
    /// <summary>The conversation file isn't there any more, so there's nothing to resume.</summary>
    public bool FileGone { get; init; }
    public string? CleanupWarning { get; init; }
    public GitBadge Git { get; } = new();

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

    public bool IsOpen => IsRunning;
    public string FolderName => Fmt.FolderName(ProjectFolder);
    public string StateText => IsOpen ? "open" : "closed";
    public override string ToString() => string.Join(", ", new[] { MainLabel, StateText, Problem, Note, "in " + FolderName }.Where(x => !string.IsNullOrWhiteSpace(x)));
    public bool IsDimmed => !IsOpen;
    public string? Problem => IsOpen ? null : FileGone ? "Can't resume: its conversation file has gone" : FolderMissing ? "Can't open: its folder has gone" : null;
    public Visibility ProblemVisibility => Problem == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CleanupVisibility => CleanupWarning == null || Problem != null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility NoteVisibility => string.IsNullOrWhiteSpace(Note) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CommandVisibility => Command == null ? Visibility.Collapsed : Visibility.Visible;

    public bool CanOpen => !string.IsNullOrWhiteSpace(ProjectFolder) && !FileGone && !FolderMissing;
    /// <summary>Counted by, and opened with, "Open n closed".</summary>
    public bool WillOpen => !IsOpen && CanOpen;
    public abstract string OpenTooltip { get; }
    public string ButtonText => IsOpen ? "Show" : "Open";
    public bool CanPress => IsOpen || CanOpen;
    public string ButtonTooltip => IsOpen ? "Bring its window to the front" : OpenTooltip;
    public abstract LaunchItem? ToLaunchItem();
    public abstract string Tooltip { get; }

    public SearchQuery? Query => _query;
    public void ShowSearch(SearchQuery? query) { if (Equals(_query, query)) return; _query = query; Raise(nameof(Query)); }
}

public sealed class SnapshotSessionRow : SnapshotRow, INameableRow
{
    private string? _liveNickname;
    public required SnapshotSession Session { get; init; }

    public override SnapshotGroup? Group => Session.Group?.Usable;
    public override string? NameableSessionId => SessionStore.IsValidSessionId(Session.SessionId) ? Session.SessionId : null;

    /// <summary>The session's current nickname, else the one saved in the snapshot.</summary>
    public string? Nickname
    {
        get => _liveNickname ?? NicknameStore.Clean(Session.Nickname);
        set { _liveNickname = value; Raise(string.Empty); }
    }

    public override string MainLabel => Fmt.MainLabel(Nickname, Session.Title, Session.ProjectDir);
    public override string? ProjectFolder => Session.ProjectDir;
    public string Summary => Session.SessionId == null ? "New session in this folder" : Fmt.Trim(PromptText.Shown(Session.Summary), 160);
    public override string Note => Session.Note ?? "";
    public override string OpenTooltip => Problem ?? (!CanOpen ? "Can't open: no folder recorded"
        : Session.SessionId == null ? "Start a new Claude Code session in this folder (no session ID was saved)"
        : "Open this session in a new window");
    public override LaunchItem? ToLaunchItem() => CanOpen
        ? new LaunchItem(Session.ProjectDir, NameableSessionId, FolderName, Nickname, Group: LaunchGroup.From(Group?.Id, Group?.Colour))
        : null;
    public override string Tooltip => string.Join("\n", new[]
    {
        Fmt.TooltipHeader(Nickname, Session.Title, Session.ProjectDir, Session.SessionId),
        Session.SessionId != null ? null : "No session ID: opens as a fresh claude in this folder",
        Session.LastActive is { } la ? "Last active: " + Fmt.When(la) : null,
        string.IsNullOrEmpty(Session.Summary) ? null : "Last message: " + Fmt.Trim(Session.Summary, 300),
        Problem,
        CleanupWarning,
    }.Where(x => x != null));
}

/// <summary>A terminal in a snapshot, listed with the Claude sessions of its group.</summary>
public sealed class SnapshotTerminalRow : SnapshotRow, ITerminalRow
{
    public long? ProcessCreated { get; set; }
    public required SnapshotTerminal Terminal { get; init; }

    public override SnapshotGroup? Group => Terminal.Group?.Usable;
    /// <summary>Cleaned of control and invisible characters (the file may have been edited), at most 80 characters.</summary>
    public override string MainLabel => NicknameStore.Clean(Terminal.Label) ?? "Terminal";
    public override string? ProjectFolder => Terminal.ProjectDir;
    public override string Note => Fmt.Trim(Terminal.Note, 1000);
    public override string? Command => "terminal · " + (Terminal.CommandLine != null ? TerminalCommands.Pretty(Terminal.CommandLine) : (Terminal.Shell ?? "Shell") + " at the prompt");
    public override string OpenTooltip => Problem ?? (!CanOpen ? "Can't open: no folder recorded"
        : Terminal.CommandLine == null ? "Open the shell in this folder"
        : "Open a shell in this folder; you'll see the exact command before anything runs");
    /// <summary>Terminals open through their own confirmation, never as a plain launch.</summary>
    public override LaunchItem? ToLaunchItem() => null;
    public override string Tooltip => string.Join("\n", new[]
    {
        MainLabel + "  (terminal)",
        Terminal.Agent != null ? "Agent: " + Terminal.Agent : null,
        Terminal.Shell != null ? "Shell: " + Terminal.Shell : null,
        string.IsNullOrWhiteSpace(Terminal.ProjectDir) ? "(folder unknown)" : Terminal.ProjectDir,
        Terminal.FolderIsStartFolder == true ? "(the folder the shell started in; it may have moved on with cd)" : null,
        Terminal.CommandLine != null ? "Command: " + Fmt.Trim(Terminal.CommandLine, 400) : "No command: opens the shell only",
        Problem,
    }.Where(x => x != null));
}

/// <summary>The selected snapshot: its rows under their groups, and the sums the header and main button show.</summary>
public static class SnapshotListing
{
    /// <summary>Headings and rows. A snapshot without groups (any from before 2.3) is a plain list.</summary>
    public static List<object> Arrange(IReadOnlyList<SnapshotRow> rows)
    {
        if (rows.All(r => r.Group == null)) return rows.ToList<object>();
        var list = new List<object>();
        foreach (var g in rows.Where(r => r.Group != null).GroupBy(r => r.Group!.Id).Concat<IEnumerable<SnapshotRow>>(new[] { rows.Where(r => r.Group == null) }))
        {
            var members = g.ToList();
            if (members.Count == 0) continue;
            list.Add(new SnapshotHeadingRow { Group = members[0].Group, Rows = members });
            list.AddRange(members);
        }
        return list;
    }

    /// <summary>"Saved today 00:10. 8 sessions in 3 groups: 5 open now, 2 closed, 1 can't be resumed."</summary>
    public static string Describe(DateTimeOffset saved, IReadOnlyList<SnapshotRow> rows)
    {
        var when = Fmt.SavedWhen(saved);
        when = when.StartsWith("Today", StringComparison.Ordinal) || when.StartsWith("Yesterday", StringComparison.Ordinal) ? char.ToLowerInvariant(when[0]) + when[1..] : when;
        int terminals = rows.Count(r => r is SnapshotTerminalRow), sessions = rows.Count - terminals;
        var what = string.Join(" and ", new[] { sessions > 0 ? SnapshotListItem.Count(sessions, "session") : null, terminals > 0 ? SnapshotListItem.Count(terminals, "terminal") : null }.Where(x => x != null));
        if (what.Length == 0) return $"Saved {when}. It's empty.";
        int groups = rows.Select(r => r.Group?.Id).OfType<string>().Distinct().Count();
        int open = rows.Count(r => r.IsOpen), will = rows.Count(r => r.WillOpen), cant = rows.Count - open - will;
        var states = new[] { open > 0 ? $"{open} open now" : null, will > 0 ? $"{will} closed" : null, cant > 0 ? $"{cant} can't be {(terminals == 0 ? "resumed" : "opened")}" : null }.Where(x => x != null);
        return $"Saved {when}. {what}{(groups > 0 ? " in " + SnapshotListItem.Count(groups, "group") : "")}: {string.Join(", ", states)}.";
    }

    /// <summary>The main button: "Open 2 closed", or why there's nothing to press.</summary>
    public static (string Text, bool Enabled) MainButton(IReadOnlyList<SnapshotRow> rows)
    {
        int will = rows.Count(r => r.WillOpen);
        if (will > 0) return ($"Open {will} closed", true);
        return (rows.Count > 0 && rows.All(r => r.IsOpen) ? "All open" : "Nothing to open", false);
    }
}
