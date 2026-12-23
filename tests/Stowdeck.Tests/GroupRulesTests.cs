using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.Tests;

/// <summary>Which group a session is in.</summary>
public sealed class GroupRulesTests
{
    private const string A = "aaaa1111-0000-4000-8000-000000000001", B = "bbbb2222-0000-4000-8000-000000000002", C = "cccc3333-0000-4000-8000-000000000003";
    private static readonly DateTimeOffset T = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly GroupData _data = new();
    private readonly Dictionary<string, SessionInfo> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);

    private SessionGroup Group(string name, params string[] folders)
    {
        var g = GroupRules.Create(_data, name, "teal");
        if (folders.Length > 0) GroupRules.SetFolders(_data, g, folders, T);
        return g;
    }

    private void File(string id, string folder = @"C:\a", string? continuedIn = null, DateTimeOffset? last = null) =>
        _files[id] = new SessionInfo { SessionId = id, FilePath = "f", ProjectDir = folder, Title = "T " + id[..4], ContinuedIn = continuedIn, LastActive = last ?? T };

    private static GroupMember Open(string id, string folder = @"C:\a", double startedHours = 1) => new(id, folder, "title", T.AddHours(startedHours));

    private bool Maintain(DateTimeOffset now, params GroupMember[] open) => GroupRules.Maintain(_data, open, (id, _) => _files.GetValueOrDefault(id), _seen, now);

    private string? Where(string id) => GroupRules.GroupOf(_data, id)?.Name;

    [Fact]
    public void AFolderRuleAddsNewSessionsInExactlyThatFolder()
    {
        Group("Apps", @"C:\Projects\app\");
        Assert.True(Maintain(T.AddHours(2), Open(A, @"c:\projects\APP"), Open(B, @"C:\Projects\app\src"), Open(C, @"C:\Projects\app", startedHours: -1)));
        Assert.Equal("Apps", Where(A));
        Assert.Null(Where(B)); // a folder inside it
        Assert.Null(Where(C)); // was there before the rule
        Assert.Equal("folder", _data.Groups[0].Sessions[0].AddedBy);
        Assert.False(Maintain(T.AddHours(3), Open(A, @"C:\Projects\app"))); // nothing new: nothing to save
        Assert.Null(GroupRules.RuleFor(_data, new GroupMember(B, @"C:\Projects\app", null, Started: null))); // start unknown: don't guess
    }

    [Fact]
    public void AChoiceByHandBeatsAFolderRule()
    {
        Group("Apps", @"C:\a");
        var other = Group("Other");
        GroupRules.Move(_data, new[] { Open(A) }, other.Id, T);
        Maintain(T.AddHours(2), Open(A));
        Assert.Equal("Other", Where(A));

        // Moved out of the rule's own group by hand, too.
        Maintain(T.AddHours(2), Open(A), Open(B));
        Assert.Equal("Apps", Where(B));
        GroupRules.Move(_data, new[] { Open(B) }, other.Id, T);
        Maintain(T.AddHours(3), Open(A), Open(B));
        Assert.Equal("Other", Where(B));
        Assert.Single(_data.Groups.SelectMany(g => g.Sessions), s => s.Id == B); // one group at most
    }

    [Fact]
    public void ASessionTakenOutIsNotAddedBack()
    {
        Group("Apps", @"C:\a");
        Maintain(T.AddHours(2), Open(A));
        Assert.True(GroupRules.Move(_data, new[] { Open(A) }, null, T));
        Assert.Null(Where(A));
        Maintain(T.AddHours(3), Open(A));
        Assert.Null(Where(A));

        // Nor is the conversation it continues in.
        File(A, continuedIn: B);
        File(B);
        Maintain(T.AddHours(4), Open(B));
        Assert.Null(Where(B));
    }

    [Fact]
    public void MovingWithinTheSameGroupKeepsThePlaceAndMakesItByHand()
    {
        var g = Group("Apps", @"C:\a");
        Maintain(T.AddHours(2), Open(A), Open(B));
        GroupRules.Move(_data, new[] { Open(A) }, g.Id, T);
        Assert.Equal(new[] { A, B }, g.Sessions.Select(s => s.Id));
        Assert.Equal(new[] { "hand", "folder" }, g.Sessions.Select(s => s.AddedBy));
        Assert.False(GroupRules.Move(_data, new[] { Open(C), new GroupMember("nonsense", null, null) }, "zzzzzzzz", T)); // that group has gone
        Assert.Null(Where(C));
    }

    [Fact]
    public void AContinuedSessionsNewIdTakesItsPlace()
    {
        var g = Group("Apps");
        GroupRules.Move(_data, new[] { Open(A), Open(B) }, g.Id, T);
        File(A, continuedIn: C);
        File(B);
        Maintain(T.AddHours(1), Open(B));
        Assert.Equal(new[] { A, B }, g.Sessions.Select(s => s.Id)); // the new conversation isn't there yet: nothing is dropped
        File(C);
        Assert.True(Maintain(T.AddHours(1), Open(B), Open(C)));
        Assert.Equal(new[] { C, B }, g.Sessions.Select(s => s.Id));  // same place
        Assert.Equal("hand", g.Sessions[0].AddedBy);
        Assert.Null(g.Sessions[0].ClosedAt);
    }

    [Fact]
    public void ContinuationsAreFollowedToTheEndWithoutLooping()
    {
        const string D = "dddd4444-0000-4000-8000-000000000004";
        var g = Group("Apps");
        GroupRules.Move(_data, new[] { Open(A) }, g.Id, T);
        File(A, continuedIn: B); File(B, continuedIn: C); File(C);
        Maintain(T, Open(C));
        Assert.Equal(C, g.Sessions[0].Id);
        File(C, continuedIn: D); File(D, continuedIn: C); // a circle
        Maintain(T);
        Assert.Contains(g.Sessions.Single().Id, new[] { C, D });
        File(D, continuedIn: "../evil");
        Maintain(T);
        Assert.True(SessionStore.IsValidSessionId(g.Sessions.Single().Id));
    }

    [Fact]
    public void AContinuationThatAlreadyHasAPlaceKeepsIt()
    {
        var one = Group("One");
        var two = Group("Two");
        GroupRules.Move(_data, new[] { Open(A) }, one.Id, T);
        GroupRules.Move(_data, new[] { Open(B) }, two.Id, T);
        File(A, continuedIn: B); File(B);
        Maintain(T, Open(B));
        Assert.Empty(one.Sessions);
        Assert.Equal("Two", Where(B));
    }

    [Fact]
    public void ClosedSessionsStayIfAddedByHandAndLeaveAfterAWeekIfARuleAddedThem()
    {
        var g = Group("Apps", @"C:\a");
        GroupRules.Move(_data, new[] { Open(A, @"C:\z") }, g.Id, T);
        Maintain(T.AddHours(2), Open(A, @"C:\z"), Open(B));
        File(A, @"C:\z"); File(B);
        var closed = T.AddHours(3);
        Assert.True(Maintain(closed));                                // both windows closed
        Assert.All(g.Sessions, s => Assert.Equal(closed, s.ClosedAt)); // seen to close now, not at its last message
        Assert.Equal("T bbbb", g.Sessions[1].Title);                   // remembered in case the file goes
        Assert.False(Maintain(closed.AddDays(7)));
        Assert.Equal(2, g.Sessions.Count);
        Assert.True(Maintain(closed.AddDays(7).AddMinutes(1)));
        Assert.Equal(A, Assert.Single(g.Sessions).Id);
        Assert.False(Maintain(closed.AddYears(1)));                    // added by hand: stays

        // Opened again within the week: the clock starts over.
        Maintain(T, Open(C));
        Maintain(closed);
        Maintain(closed.AddDays(6), Open(C));
        Assert.Null(g.Sessions.Single(s => s.Id == C).ClosedAt);
        Maintain(closed.AddDays(8));
        Assert.Equal(2, g.Sessions.Count);
    }

    [Fact]
    public void ASessionThatClosedWhileStowdeckWasAwayCountsFromItsLastMessage()
    {
        var g = Group("Apps", @"C:\a");
        g.Sessions.Add(new GroupSession { Id = A, AddedBy = "folder", AddedAt = T });
        File(A, last: T.AddDays(-9));
        Assert.True(Maintain(T));
        Assert.Empty(g.Sessions);
    }

    [Fact]
    public void AFolderHasOneRuleAndKeepsItsStartDate()
    {
        var one = Group("One", @"C:\a", @"C:\b");
        var two = Group("Two");
        GroupRules.SetFolders(_data, two, new[] { @"C:\B\", @"C:\c" }, T.AddDays(1));
        Assert.Equal(@"C:\a", Assert.Single(one.Folders).Path);
        GroupRules.SetFolders(_data, one, new[] { @"c:\A" }, T.AddDays(2));
        Assert.Equal(T, Assert.Single(one.Folders).Since);
        GroupRules.SetFolders(_data, one, Array.Empty<string>(), T);
        Assert.Empty(one.Folders);
    }

    [Fact]
    public void DeletingAGroupLeavesTheOthersAndOrderCanChange()
    {
        var (a, b, c) = (Group("A"), Group("B"), Group("C"));
        Assert.True(GroupRules.Shift(_data, c.Id, -1));
        Assert.Equal("A C B", string.Join(" ", _data.InOrder.Select(g => g.Name)));
        Assert.False(GroupRules.Shift(_data, a.Id, -1));
        Assert.False(GroupRules.Shift(_data, b.Id, 1));
        _data.Groups.Remove(c);
        Assert.Equal("A B", string.Join(" ", _data.InOrder.Select(g => g.Name)));
        Assert.Equal("D", GroupRules.Create(_data, "D", "x").Name);
        Assert.Equal("A B D", string.Join(" ", _data.InOrder.Select(g => g.Name)));
    }

    [Fact]
    public void WithNoGroupsNothingIsWritten() => Assert.False(Maintain(T, Open(A)));

    // ------------------------------------------------------------ terminals

    private static SnapshotTerminal Terminal(string folder, string? command, string? agent = null, string label = "node", string shell = "PowerShell") =>
        new() { Kind = "terminal", Label = label, ProjectDir = folder, CommandLine = command, Agent = agent, Shell = shell };

    [Fact]
    public void GroupedTerminalsAreMatchedToRunningOnes()
    {
        var g = Group("Apps");
        var (dev, shell, gone) = (Terminal(@"C:\a", "\"C:\\n.exe\" dev"), Terminal(@"C:\a", null, label: "PowerShell"), Terminal(@"C:\b", "\"C:\\n.exe\" dev"));
        GroupRules.MoveTerminals(_data, new[] { dev, shell, gone }, g.Id);
        var live = new[] { Terminal(@"C:\A\", null, label: "PowerShell"), Terminal(@"c:\a", "\"c:\\N.exe\" dev") };
        var matched = GroupRules.MatchTerminals(_data, live, l => l);
        Assert.Same(live[1], matched[0].Live);
        Assert.Same(live[0], matched[1].Live); // an idle shell, which IsStillRunning alone never counts
        Assert.Null(matched[2].Live);

        // Two the same, one running: only one of them is open.
        GroupRules.MoveTerminals(_data, new[] { Terminal(@"C:\a", "\"C:\\n.exe\" dev", label: "second") }, g.Id);
        Assert.Equal(1, GroupRules.MatchTerminals(_data, live, l => l).Count(m => m.Saved.CommandLine != null && m.Live != null));
    }

    [Fact]
    public void ATerminalIsInOneGroupAtMost()
    {
        var (one, two) = (Group("One"), Group("Two"));
        var t = Terminal(@"C:\a", "\"C:\\n.exe\" dev");
        Assert.True(GroupRules.MoveTerminals(_data, new[] { t }, one.Id));
        Assert.False(GroupRules.MoveTerminals(_data, new[] { t }, one.Id));
        Assert.True(GroupRules.MoveTerminals(_data, new[] { t }, two.Id));
        Assert.Empty(one.Terminals);
        Assert.Single(two.Terminals);
        Assert.True(GroupRules.MoveTerminals(_data, new[] { t }, null));
        Assert.Empty(two.Terminals);
    }
}
