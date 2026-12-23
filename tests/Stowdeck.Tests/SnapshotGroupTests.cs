using System.Text.Json;
using System.Text.Json.Nodes;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck.Tests;

/// <summary>Groups in snapshots: saving, names, both directions between 2.2 and 2.3, counts, and the clean-up warning.</summary>
public sealed class SnapshotGroupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-sgroup-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static string G(int n) => $"{n:x8}-0000-4000-8000-{n:x12}";
    private static readonly SnapshotGroup Apps = new() { Id = "abcd1234", Name = "Apps", Colour = "teal" }, Research = new() { Id = "wxyz9876", Name = "Research", Colour = "violet" },
        Paused = new() { Id = "paused01", Name = "Paused", Colour = "slate" };

    private Snapshot Example() => new()
    {
        Name = "Example", CreatedAt = T, Note = "whole note",
        Sessions = { new() { SessionId = G(1), ProjectDir = @"C:\a", Title = "One", Group = Apps, Note = "n1" }, new() { SessionId = G(2), ProjectDir = @"C:\b", Title = "Two" } },
        Terminals = new() { new() { Kind = "terminal", Label = "node", ProjectDir = @"C:\a", CommandLine = "\"C:\\n.exe\" dev", Group = Apps } },
    };

    // ------------------------------------------------------------ files, in both directions

    [Fact]
    public void AnOlderStowdeckReadsANewSnapshotAndKeepsItsGroups()
    {
        var path = new SnapshotStore(_dir).Save(Example());
        var old = JsonSerializer.Deserialize<V22.Snapshot>(File.ReadAllText(path), SnapshotStore.JsonOptions)!;
        Assert.Equal(("Example", 2), (old.Name, old.Sessions.Count));
        Assert.Equal((G(1), @"C:\a", "One", "n1"), (old.Sessions[0].SessionId, old.Sessions[0].ProjectDir, old.Sessions[0].Title, old.Sessions[0].Note));
        Assert.All(old.Sessions, s => Assert.False(s.IsOtherKind)); // it would restore them as sessions, as before
        Assert.Equal("node", Assert.Single(old.ValidTerminals).Label);

        old.Name = "Renamed in 2.2"; // it writes the whole file again
        File.WriteAllText(path, JsonSerializer.Serialize(old, SnapshotStore.JsonOptions));
        var back = Assert.Single(new SnapshotStore(_dir).List()).Snapshot!;
        Assert.Equal("Renamed in 2.2", back.Name);
        Assert.Equal(("abcd1234", "Apps", "teal"), (back.Sessions[0].Group!.Id, back.Sessions[0].Group!.Name, back.Sessions[0].Group!.Colour));
        Assert.Equal("Apps", back.ValidTerminals[0].Group!.Name);
        Assert.Null(back.Sessions[1].Group);
    }

    [Fact]
    public void AnOlderSnapshotIsAPlainListAndIsntChanged()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "old.json");
        var json = JsonSerializer.Serialize(new V22.Snapshot { Name = "Snapshot Sun 13 Dec 23:06", CreatedAt = T, Sessions = { new() { SessionId = G(1), ProjectDir = @"C:\a" }, new() { ProjectDir = @"C:\b" } } }, SnapshotStore.JsonOptions);
        File.WriteAllText(path, json);
        var snap = Assert.Single(new SnapshotStore(_dir).List()).Snapshot!;
        Assert.Equal("Snapshot Sun 13 Dec 23:06", snap.Name); // existing ones aren't renamed
        var rows = snap.Sessions.Select(s => (SnapshotRow)new SnapshotSessionRow { Session = s }).ToList();
        Assert.Equal(rows, SnapshotListing.Arrange(rows)); // no headings
        Assert.Equal(json, File.ReadAllText(path));
        Assert.Equal(json, JsonSerializer.Serialize(snap, SnapshotStore.JsonOptions)); // and saving it again adds nothing
    }

    [Theory]
    [InlineData("\"Apps\"")]
    [InlineData("""{ "id": 7, "name": [] }""")]
    [InlineData("""{ "id": "../../x", "name": "Odd id" }""")]
    [InlineData("""[1]""")]
    public void ABadlyEditedGroupIsIgnoredAndKept(string group)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "x.json"), $$"""{ "name": "X", "createdAt": "2026-12-01T00:00:00Z", "sessions": [ { "sessionId": "{{G(1)}}", "projectDir": "C:\\a", "group": {{group}} } ] }""");
        var store = new SnapshotStore(_dir);
        var file = Assert.Single(store.List());
        var row = new SnapshotSessionRow { Session = Assert.Single(file.Snapshot!.Sessions) };
        Assert.Null(row.Group);
        Assert.Null(row.ToLaunchItem()!.Group);
        var renamed = store.Rename(file, "Y");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(group), JsonNode.Parse(File.ReadAllText(renamed))!["sessions"]![0]!["group"]));
    }

    [Fact]
    public void AGroupsNameInASnapshotReachesNoLaunch()
    {
        var item = new SnapshotSessionRow { Session = new SnapshotSession { SessionId = G(1), ProjectDir = @"C:\a", Group = new SnapshotGroup { Id = "abcd1234", Name = "\"; calc & $(calc)", Colour = "x\" ; calc" } } }.ToLaunchItem()!;
        var (_, line, _) = Assert.Single(Launcher.BuildWtWindows(new[] { item }, "claude", "stowdeck-x"));
        Assert.StartsWith("-w stowdeck-g-abcd1234 new-tab ", line);
        Assert.Contains("--tabColor #8E99AB ", line);
        Assert.DoesNotContain("calc", line, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------ names

    [Fact]
    public void SnapshotsAreNamedAfterTheirGroups()
    {
        string Name(params SnapshotGroup?[] g) => SessionQueries.SuggestedSnapshotName(g, T);
        Assert.Equal("Apps", Name(Apps, Apps));
        Assert.Equal("Apps and 1 more", Name(Apps, null));
        Assert.Equal("Apps and Research", Name(Apps, Research, Apps));
        Assert.Equal("Apps, Research and 7 more", Name(Apps, Apps, Apps, Research, Research, null, null, null, null, null, Paused, Paused));
        Assert.Equal(SessionQueries.DefaultSnapshotName(T), Name(null, null));
        Assert.Equal(SessionQueries.DefaultSnapshotName(T), Name());
        Assert.Equal(SessionQueries.DefaultSnapshotName(T), Name(new SnapshotGroup { Id = "bad id", Name = "X" }));
        var longName = new SnapshotGroup { Id = "long0001", Name = new string('L', 40) };
        Assert.True(Name(longName, new SnapshotGroup { Id = "long0002", Name = new string('M', 40) }, null).Length <= 80);
    }

    [Fact]
    public void TheCommandLineSavesGroupsToo()
    {
        RunningEntry Entry(int n) => new(new RunningSession { Pid = n, SessionId = G(n), Cwd = @"C:\a", State = RunState.Idle, StartedAt = T },
            new SessionInfo { SessionId = G(n), FilePath = "f", ProjectDir = @"C:\a", LastActive = T, Started = T }, false);
        var data = new GroupData();
        GroupRules.Move(data, new[] { new GroupMember(G(1), @"C:\a", "t") }, GroupRules.Create(data, "Apps", "pink").Id, T);
        var (snap, _) = SessionQueries.BuildSnapshot(new[] { Entry(1), Entry(2) }, null, null, T, null, data);
        Assert.Equal("Apps and 1 more", snap.Name);
        Assert.Equal(("Apps", "pink"), (snap.Sessions[0].Group!.Name, snap.Sessions[0].Group!.Colour));
        Assert.Null(snap.Sessions[1].Group);
        Assert.Equal("Mine", SessionQueries.BuildSnapshot(new[] { Entry(1) }, "Mine", null, T, null, data).Snapshot.Name);
        Assert.Equal(SessionQueries.DefaultSnapshotName(T), SessionQueries.BuildSnapshot(new[] { Entry(1) }, null, null, T).Snapshot.Name);
    }

    // ------------------------------------------------------------ what's shown

    private static SnapshotSessionRow Row(int n, SnapshotGroup? g, bool open = false, bool gone = false) =>
        new() { Session = new SnapshotSession { SessionId = G(n), ProjectDir = @"C:\p" + n, Title = "Task number " + n, Group = g }, IsRunning = open, FileGone = gone };

    [Fact]
    public void RowsSitUnderTheirGroupsAndCountsLeaveOutWhatCantBeOpened()
    {
        var rows = new List<SnapshotRow> { Row(1, Apps, open: true), Row(2, Paused), Row(3, null), Row(4, Apps, open: true), Row(5, Paused, gone: true), Row(6, Paused, gone: true, open: true) };
        var list = SnapshotListing.Arrange(rows);
        Assert.Equal("[Apps 2 open] 1 4 [Paused 1 open, 2 closed] 2 5 6 [Not in a group 1 closed] 3",
            string.Join(" ", list.Select(r => r is SnapshotHeadingRow h ? $"[{h.Name} {h.CountText}]" : ((SnapshotRow)r).MainLabel[^1..])));
        var paused = list.OfType<SnapshotHeadingRow>().ElementAt(1);
        Assert.Equal("Open 1", paused.OpenText);                                                  // two closed, one of them can't be
        Assert.Equal("Open 1 closed", list.OfType<SnapshotHeadingRow>().Last().OpenText);
        Assert.Equal(System.Windows.Visibility.Collapsed, list.OfType<SnapshotHeadingRow>().First().OpenVisibility);
        Assert.Equal(("Open 2 closed", true), SnapshotListing.MainButton(rows));
        Assert.EndsWith(". 6 sessions in 2 groups: 3 open now, 2 closed, 1 can't be resumed.", SnapshotListing.Describe(T, rows));
        Assert.Equal(("Can't resume: its conversation file has gone", false, null), (rows[4].Problem, rows[4].CanPress, rows[4].ToLaunchItem()));
        Assert.Null(rows[5].Problem); // it's open, so there's no problem

        foreach (var r in rows) r.IsRunning = true;
        Assert.Equal(("All open", false), SnapshotListing.MainButton(rows));
        Assert.Equal(("Nothing to open", false), SnapshotListing.MainButton(new[] { Row(5, null, gone: true) }));
        Assert.Contains("It's empty", SnapshotListing.Describe(T, Array.Empty<SnapshotRow>()));
    }

    [Fact]
    public void SnapshotsAreFoundByNamesNotesSessionsAndGroups()
    {
        var item = new SnapshotListItem { File = new SnapshotFile { Path = "x.json", Snapshot = Example() } };
        bool Found(string text) => SessionSearch.Match(SearchQuery.Parse(text), item.SearchFields(id => id == G(2) ? "Nickname now" : null).ToList()).IsMatch;
        Assert.All(new[] { "example", "whole note", "one", "n1", "apps", "nickname", "node", "apps two" }, t => Assert.True(Found(t), t));
        Assert.False(Found("research"));
        Assert.Equal(new[] { "teal" }, item.Colours);
        Assert.Equal("2 sessions, 1 terminal", item.Counts);
    }

    // ------------------------------------------------------------ the clean-up warning

    [Theory]
    [InlineData(24.9, null)]
    [InlineData(25, "Claude Code may delete this conversation in 5 days")]
    [InlineData(27, "Claude Code may delete this conversation in 3 days")]
    [InlineData(29, "Claude Code may delete this conversation in 1 day")]
    [InlineData(29.9, "Claude Code may delete this conversation in 1 day")]
    [InlineData(30, "Claude Code may delete this conversation the next time it starts")]
    [InlineData(400, "Claude Code may delete this conversation the next time it starts")]
    public void TheWarningStartsFiveDaysBefore(double age, string? warning) => Assert.Equal(warning, CleanupNotice.For(T.AddDays(-age), 30, T));

    [Theory]
    [InlineData("""{ "cleanupPeriodDays": 365 }""", 365)]
    [InlineData("""{ "cleanupPeriodDays": 1, }""", 1)]
    [InlineData("""{ "cleanupPeriodDays": 0 }""", 30)]      // Claude Code refuses it
    [InlineData("""{ "cleanupPeriodDays": -3 }""", 30)]
    [InlineData("""{ "cleanupPeriodDays": "60" }""", 30)]
    [InlineData("""{ "model": "x" }""", 30)]
    [InlineData("[]", 30)]
    [InlineData("{ broken", 30)]
    [InlineData(null, 30)]
    public void TheSettingIsReadAndNeverWritten(string? settings, int days)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        if (settings != null) { File.WriteAllText(path, settings); File.SetAttributes(path, FileAttributes.ReadOnly); }
        Assert.Equal(days, CleanupNotice.ReadDays(path));
        if (settings == null) return;
        Assert.Equal(settings, File.ReadAllText(path));
        File.SetAttributes(path, FileAttributes.Normal);
    }

    [Fact]
    public void ClosedAndIdleSessionsInGroupsAreWarnedAbout()
    {
        var data = new GroupData();
        GroupRules.Move(data, new[] { 1, 2, 3 }.Select(n => new GroupMember(G(n), @"C:\a", "t")), GroupRules.Create(data, "Apps", "teal").Id, T);
        SessionInfo Info(int n) => new() { SessionId = G(n), FilePath = "file" + n, ProjectDir = @"C:\a", Title = "Task number " + n, LastActive = T };
        RunningEntry Entry(int n, RunState s) => new(new RunningSession { Pid = n, SessionId = G(n), State = s, Cwd = @"C:\a" }, Info(n), false);
        var rows = CurrentListing.Build(new CurrentListing.Inputs(data, new[] { Entry(1, RunState.Idle), Entry(2, RunState.Working), Entry(4, RunState.Idle) }, e => new(Info(3), true), Array.Empty<TerminalSession>(), _ => null, _ => true)
            { Cleanup = f => "warn " + f }).OfType<CurrentRow>().ToList();
        Assert.Equal(new[] { "warn file1", null, "warn file3", null }, rows.Select(r => r.CleanupWarning)); // idle, working, closed, not in a group
    }
}
