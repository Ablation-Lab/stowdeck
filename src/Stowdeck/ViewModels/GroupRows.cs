using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.ViewModels;

/// <summary>A group's heading on the Current tab, or "Not in a group".</summary>
public sealed class GroupHeadingRow : Observable, IListRow
{
    public const string NotInGroup = "Not in a group";
    private bool _searching, _found = true;
    private SearchQuery? _query;

    /// <summary>The group's id; null for "Not in a group".</summary>
    public string? Id { get; init; }
    public string Name { get; private set; } = "";
    public string ColourKey { get; private set; } = "";
    public bool IsFolded { get; private set; }
    public int Open { get; private set; }
    public int Closed { get; private set; }
    /// <summary>How many of the closed ones can be opened (their conversation file is still there).</summary>
    public int CanOpen { get; private set; }
    public int Working { get; private set; }
    public int NeedsYou { get; private set; }
    public string Names { get; private set; } = "";

    public string Key => "g:" + Id;

    public GroupHeadingRow Fill(string name, string colour, bool folded, IReadOnlyCollection<SessionRow> rows)
    {
        (Name, ColourKey, IsFolded) = (name, colour, folded);
        Open = rows.Count(r => r.IsOpen);
        Closed = rows.Count - Open;
        CanOpen = rows.Count(r => !r.IsOpen && r.CanOpen);
        Working = rows.Count(r => r is CurrentRow { Running.State: RunState.Working });
        NeedsYou = rows.Count(r => r.NeedsYou);
        Names = string.Join(", ", rows.Select(r => r.MainLabel));
        return this;
    }

    public void UpdateFrom(IListRow newer)
    {
        if (newer is not GroupHeadingRow n) return;
        (Name, ColourKey, IsFolded, Open, Closed, CanOpen, Working, NeedsYou, Names) = (n.Name, n.ColourKey, n.IsFolded, n.Open, n.Closed, n.CanOpen, n.Working, n.NeedsYou, n.Names);
        Raise(string.Empty);
    }

    public void SetFolded(bool folded)
    {
        IsFolded = folded;
        Raise(string.Empty);
    }

    /// <summary>While searching: a group is shown only if something in it matches, and then it's shown open, whatever its saved state.</summary>
    public void ShowSearch(SearchQuery? query, bool found)
    {
        if (_searching == (query != null) && _found == found && Equals(_query, query)) return;
        (_searching, _found, _query) = (query != null, found, query);
        Raise(string.Empty);
    }

    public bool IsListed => !_searching || _found;
    public SearchQuery? Query => Id == null ? null : _query;
    public bool IsUngrouped => Id == null;
    public bool ShowsRows => !IsFolded || _searching;
    /// <summary>Segoe Fluent Icons: ChevronDown when open, ChevronRight when folded.</summary>
    public string Chevron => ShowsRows ? "\uE70D" : "\uE76C";
    public string FoldTooltip => ShowsRows ? "Fold this group" : "Unfold this group";
    public string CountText => Id == null ? (Open + Closed).ToString()
        : Open + Closed == 0 ? "empty"
        : Closed == 0 ? $"{Open} open" : Open == 0 ? $"{Closed} closed" : $"{Open} open, {Closed} closed";
    public string WorkingText => Working > 0 ? $"{Working} working" : "";
    public string NeedsYouText => NeedsYou > 0 ? $"{NeedsYou} need{(NeedsYou == 1 ? "s" : "")} you" : "";
    public Visibility FoldedVisibility => ShowsRows ? Visibility.Collapsed : Visibility.Visible;
    public Visibility WorkingVisibility => !ShowsRows && Working > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NeedsYouVisibility => !ShowsRows && NeedsYou > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility GroupVisibility => Id == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility OpenVisibility => Id != null && CanOpen > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string OpenText => OpenLabel(CanOpen, Closed);
    /// <summary>"Open 2 closed", or just "Open 1" when some of the closed ones can't be.</summary>
    public static string OpenLabel(int canOpen, int closed) => canOpen == closed ? $"Open {canOpen} closed" : $"Open {canOpen}";
    public bool CanSave => Id != null && Open + CanOpen > 0;
    /// <summary>What a screen reader says for the heading.</summary>
    public override string ToString() => AccessibleName;
    public string AccessibleName => $"{(Id == null ? "" : "Group ")}{Name}, {CountText}{(ShowsRows ? "" : ", folded")}";
}

/// <summary>A terminal that's in a group, on the Current tab: running now, or closed and waiting to be opened again.</summary>
public sealed class GroupTerminalRow : SessionRow, IListRow, ITerminalRow
{
    private SnapshotTerminal _saved;
    private TerminalSession? _live;

    public GroupTerminalRow(SnapshotTerminal saved, TerminalSession? live, bool folderMissing)
    {
        (_saved, _live) = (saved, live);
        FolderMissing = folderMissing;
    }

    public string Key { get; set; } = "";
    /// <summary>The terminal as the group stores it.</summary>
    public SnapshotTerminal Saved => _saved;

    public void UpdateFrom(IListRow newer)
    {
        if (newer is not GroupTerminalRow n) return;
        (_saved, _live) = (n._saved, n._live);
        (GroupId, GroupName, Indent, GroupFolded, FolderMissing) = (n.GroupId, n.GroupName, n.Indent, n.GroupFolded, n.FolderMissing);
        Raise(string.Empty);
    }

    protected override SessionInfo? Session => null;
    protected override string? Title => NicknameStore.Clean(_saved.Label) ?? "Terminal";
    public override string? NameableSessionId => null;
    public override string? ProjectFolder => _saved.ProjectDir;
    public override string Summary => _saved.CommandLine != null ? TerminalCommands.Pretty(_saved.CommandLine) : (_saved.Shell ?? "Shell") + " at the prompt";
    public override string ModelText => "terminal";
    public override string StatusText => IsOpen ? "open" : "closed";
    public override string StatusDetail => _live?.StartedAt is { } s ? "up " + Fmt.Age(s).Replace(Fmt.JustNow, "<1m") : "";
    public override Brush StatusBrush => Brushes2.Other;
    public override Visibility DotVisibility => IsOpen ? Visibility.Visible : Visibility.Collapsed;
    public override bool IsDimmed => !IsOpen;
    public override bool IsOpen => _live != null;
    public override int? Pid => _live?.RootPid;
    public long? ProcessCreated => _live?.RootCreated;
    public override bool CanOpen => !string.IsNullOrWhiteSpace(_saved.ProjectDir) && !FolderMissing;
    public override string OpenTooltip => FolderMissing ? "Can't open: its folder has gone"
        : _saved.CommandLine == null ? "Open the shell in this folder" : "Open a shell in this folder; you'll see the exact command before anything runs";
    public override string ButtonTooltip => IsOpen ? "Bring this terminal's window to the front" : OpenTooltip;
    /// <summary>Terminals open through their own confirmation, never as a plain launch.</summary>
    public override LaunchItem? ToLaunchItem() => null;
    public override string Tooltip => new SnapshotTerminalRow { Terminal = _saved, FolderMissing = FolderMissing }.Tooltip;
}

/// <summary>
/// Puts the Current list together: each group's heading and rows in your order, then "Not in a group". With no groups
/// it's just the sessions. Rows never move because of a refresh: in a group they're in the order they were added, outside
/// one the newest start comes first, and processes without a session yet go last.
/// </summary>
public static class CurrentListing
{
    public static readonly GridLength GroupedIndent = new(22);

    /// <summary>What's known about a closed member: its transcript, and whether the file is there at all.</summary>
    public readonly record struct ClosedSession(SessionInfo? Info, bool FileExists);

    /// <summary>Everything the list is made from. Gathered, and the list built, off the UI thread.</summary>
    public sealed record Inputs(GroupData Groups, IReadOnlyList<RunningEntry> Running, Func<GroupSession, ClosedSession> Closed,
        IReadOnlyList<TerminalSession> Terminals, Func<string?, string?> Nickname, Func<string?, bool> FolderExists)
    {
        /// <summary>The clean-up warning for a transcript, if it's due one.</summary>
        public Func<string, string?> Cleanup { get; init; } = _ => null;
    }

    public static List<IListRow> Build(Inputs from)
    {
        var rows = new List<IListRow>();
        var placed = new HashSet<RunningEntry>(ReferenceEqualityComparer.Instance);
        var byId = from.Running.Where(e => e.Running.SessionId != null).ToLookup(e => e.Running.SessionId!, StringComparer.OrdinalIgnoreCase);
        CurrentRow OpenRow(RunningEntry e) => new(e.Running, e.Info, e.FolderMissing, from.Nickname(e.Running.SessionId));

        bool grouped = from.Groups.Groups.Count > 0;
        var terminals = GroupRules.MatchTerminals(from.Groups, from.Terminals, t => TerminalCommands.ToSnapshot(t)).ToLookup(m => m.Group);
        foreach (var group in from.Groups.InOrder)
        {
            var members = new List<SessionRow>();
            foreach (var entry in group.Sessions)
            {
                if (GroupRules.GroupOf(from.Groups, entry.Id) != group) continue; // a hand-edited file can list one twice
                var open = byId[entry.Id].OrderBy(e => e.Running.StartedAt).ToList();
                for (int i = 0; i < open.Count; i++) // more than one: second copies, straight after it
                {
                    placed.Add(open[i]);
                    var row = OpenRow(open[i]);
                    row.Key = "s:" + entry.Id.ToLowerInvariant() + (i == 0 ? "" : "#" + open[i].Running.Pid);
                    members.Add(row);
                }
                if (open.Count > 0) continue;
                var closed = from.Closed(entry);
                members.Add(new CurrentRow(entry, closed.Info, !closed.FileExists, (closed.Info?.ProjectDir ?? entry.Folder) is { } dir && !from.FolderExists(dir), from.Nickname(entry.Id))
                    { Key = "s:" + entry.Id.ToLowerInvariant() });
            }
            int n = 0;
            foreach (var (_, saved, live) in terminals[group])
                members.Add(new GroupTerminalRow(saved, live, !from.FolderExists(saved.ProjectDir)) { Key = $"t:{group.Id}:{n++}" });
            Add(new GroupHeadingRow { Id = group.Id }.Fill(group.Name, GroupColours.Resolve(group.Colour), group.Folded, members), members, group.Name, group.Folded);
        }

        var rest = from.Running.Where(e => !placed.Contains(e))
            .OrderBy(e => e.Confident ? 0 : 1)
            .ThenByDescending(e => e.Running.StartedAt ?? DateTimeOffset.MinValue).ThenBy(e => e.Running.Pid)
            .Select(e => { var r = OpenRow(e); r.Key = "p:" + e.Running.Pid; return (SessionRow)r; }).ToList();
        if (!grouped) rows.AddRange(rest.Cast<IListRow>());
        else if (rest.Count > 0) Add(new GroupHeadingRow().Fill(GroupHeadingRow.NotInGroup, "", from.Groups.NotInGroupFolded, rest), rest, null, from.Groups.NotInGroupFolded);
        return rows;

        void Add(GroupHeadingRow heading, List<SessionRow> members, string? name, bool folded)
        {
            rows.Add(heading);
            foreach (var m in members)
            {
                (m.GroupId, m.GroupName, m.GroupFolded, m.Indent) = (heading.Id, name, folded, GroupedIndent);
                if (heading.Id != null && m is CurrentRow { Info.FilePath: { } file } c && (!c.IsOpen || c.Running!.State == RunState.Idle)) m.CleanupWarning = from.Cleanup(file);
                rows.Add((IListRow)m);
            }
        }
    }

    /// <summary>Brings the shown list in line with a fresh one, keeping every row object whose key is still there.</summary>
    public static void Sync(ObservableCollection<IListRow> rows, IReadOnlyList<IListRow> fresh)
    {
        var keys = fresh.Select(r => r.Key).ToHashSet();
        for (int i = rows.Count - 1; i >= 0; i--)
            if (!keys.Contains(rows[i].Key)) rows.RemoveAt(i);
        for (int target = 0; target < fresh.Count; target++)
        {
            int existing = -1;
            for (int j = target; j < rows.Count; j++)
                if (rows[j].Key == fresh[target].Key) { existing = j; break; }
            if (existing < 0) { rows.Insert(target, fresh[target]); continue; }
            if (existing != target) rows.Move(existing, target);
            rows[target].UpdateFrom(fresh[target]);
        }
    }
}

/// <summary>Fills a shape with a group's colour from the theme in use, so it follows a light/dark switch.</summary>
public static class Swatch
{
    public static readonly DependencyProperty ColourProperty = DependencyProperty.RegisterAttached("Colour", typeof(string), typeof(Swatch),
        new PropertyMetadata(null, (d, e) =>
        {
            if (d is not Shape s) return;
            if (e.NewValue is string { Length: > 0 } key) s.SetResourceReference(Shape.FillProperty, GroupColours.BrushKey(key));
            else s.Fill = Brushes.Transparent;
        }));

    public static string? GetColour(DependencyObject d) => (string?)d.GetValue(ColourProperty);
    public static void SetColour(DependencyObject d, string? value) => d.SetValue(ColourProperty, value);
}
