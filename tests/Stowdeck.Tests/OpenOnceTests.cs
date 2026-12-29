using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.Tests;

/// <summary>For tests that put something in place of starting a program: nothing else runs beside them.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FakeStarts { public const string Name = "FakeStarts"; }

/// <summary>Everything Stowdeck opens is marked first, in one place. Nothing is really started here.</summary>
[Collection(FakeStarts.Name)]
public sealed class OpenOnceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-once-" + Guid.NewGuid().ToString("N"));
    private readonly List<ProcessStartInfo> _started = new();
    private readonly string? _configBefore = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
    private Func<int, bool> _fails = _ => false;
    private readonly OpenMarks _stowdeck, _building;

    public OpenOnceTests()
    {
        Directory.CreateDirectory(_dir);
        (_stowdeck, _building) = (new OpenMarks(_dir), new OpenMarks(_dir, "Stowdeck Building"));
        LaunchGuard.StartForTests = psi =>
        {
            _started.Add(psi);
            return _fails(_started.Count) ? throw new IOException("no such program") : null;
        };
    }

    public void Dispose()
    {
        LaunchGuard.StartForTests = null;
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", _configBefore);
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string G(int n) => $"{n:x8}-0000-4000-8000-{n:x12}";
    private LaunchItem Item(int n, bool again = false) => new(_dir, G(n), "session " + n, Again: again);
    private LaunchResult Launch(params LaunchItem[] items)
    {
        using var _ = LaunchGuard.UserAction(LaunchGuard.Open);
        return Launcher.Launch(items, OpenMode.PowerShellWindow, _stowdeck);
    }
    private static string Script(ProcessStartInfo psi) => Encoding.Unicode.GetString(Convert.FromBase64String(Regex.Match(psi.Arguments, @"-EncodedCommand (\S+)").Groups[1].Value));

    [Fact]
    public void WhatAnotherAppIsOpeningIsLeftOutAndTheRestOpens()
    {
        Assert.Null(_building.Take(G(2)));
        var result = Launch(Item(1), Item(2), Item(3));
        Assert.Equal(new[] { "session 1", "session 3" }, result.Opened);
        Assert.StartsWith("session 2: Stowdeck Building opened it less than a minute ago", Assert.Single(result.Skipped));
        Assert.Equal(2, _started.Count);
        Assert.NotNull(_building.Take(G(1))); // and the other way round

        Assert.Empty(Launch(Item(1)).OpenedItems); // nor twice from here
        Assert.Single(Launch(Item(2, again: true)).OpenedItems); // you were asked, and wanted it
    }

    [Fact]
    public void WhatDidntOpenCanBeTriedAgainAtOnce()
    {
        _fails = n => n == 2;
        var result = Launch(Item(1), Item(2), Item(3));
        Assert.Equal(("no such program", 1), (result.Error, result.OpenedItems.Count));
        Assert.NotNull(_stowdeck.Find(G(1)));
        Assert.Null(_stowdeck.Find(G(2)));
        Assert.Null(_stowdeck.Find(G(3)));

        var blocked = Launcher.Launch(new[] { Item(4) }, OpenMode.PowerShellWindow, _stowdeck); // no button was pressed
        Assert.Contains("Launch blocked", blocked.Error);
        Assert.Null(_stowdeck.Find(G(4)));
        Assert.Contains("folder missing", Assert.Single(Launch(Item(5) with { ProjectDir = Path.Combine(_dir, "gone") }).Skipped));
        Assert.Null(_stowdeck.Find(G(5)));
    }

    [Fact]
    public void WhileTheFilesAreBusyNothingOpensAndNobodyWaitsForEach()
    {
        using var held = DataLock.TryTake(_dir);
        var took = Stopwatch.StartNew();
        var result = Launch(Enumerable.Range(1, 12).Select(n => Item(n)).ToArray());
        Assert.True(took.Elapsed < TimeSpan.FromSeconds(6), $"waited {took.Elapsed}"); // for all of them together
        Assert.Equal((0, 12, 0), (result.OpenedItems.Count, result.Skipped.Count, _started.Count));
        Assert.Contains("Try again", result.Skipped[0]);
        Assert.Single(Launch(new LaunchItem(_dir, null, "a new one")).OpenedItems); // has no ID, so nothing to mark
        Assert.Single(Launch(new LaunchItem(_dir, null, "with an ID", New: NewSessionOptions.Create())).OpenedItems); // made a moment ago, so nobody else has it
    }

    [Fact]
    public void WhatWasOpenedSinceYouLookedIsLeftOut()
    {
        // The other app opened 1, it was seen running, and its mark has gone: all between your look and your click.
        Assert.Null(_building.Take(G(1)));
        _building.Seen(new[] { G(1) }, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Null(_stowdeck.Find(G(1)));
        using var _ = LaunchGuard.UserAction(LaunchGuard.Open);
        LaunchResult Go(params LaunchItem[] items) => Launcher.Launch(items, OpenMode.PowerShellWindow, _stowdeck, () =>
        {
            Assert.NotNull(_building.Find(G(2))); // looked for only once they're marked, so nobody slips in between
            return new[] { G(1).ToUpperInvariant() };
        });
        var result = Go(Item(1), Item(2));
        Assert.Equal(new[] { "session 2" }, result.Opened);
        Assert.Equal("session 1: it's been opened in the meantime", Assert.Single(result.Skipped));
        Assert.Null(_stowdeck.Find(G(1)));
        Assert.Equal(2, Go(Item(1, again: true), Item(2, again: true)).OpenedItems.Count); // you were asked

        var broken = Launcher.Launch(new[] { Item(3) }, OpenMode.PowerShellWindow, _stowdeck, () => throw new IOException("can't look"));
        Assert.Equal(("can't look", 0), (broken.Error, broken.OpenedItems.Count));
        Assert.Null(_stowdeck.Find(G(3)));
    }

    [Fact]
    public void OneThatsListedTwiceOpensOnce()
    {
        var result = Launch(Item(1), Item(1) with { SessionId = G(1).ToUpperInvariant() }, new LaunchItem(_dir, null, "plain"), new LaunchItem(_dir, null, "plain"));
        Assert.Equal((3, 1), (_started.Count, result.Skipped.Count)); // the two without an ID are two
    }

    [Fact]
    public void ANewSessionStartsWithItsOwnIdModelAndEffort()
    {
        var options = NewSessionOptions.Create("opus", "xhigh");
        var item = new LaunchItem(_dir, null, "demo", "Recipe app", New: options);
        Assert.Single(Launch(item).OpenedItems);
        Assert.EndsWith($" --session-id {options.Id} --model opus --effort xhigh", Script(_started[0]));
        Assert.Equal("Stowdeck", _building.Find(options.Id)?.By); // so the other app knows whose it is
        Assert.NotNull(Launcher.Validate(item with { SessionId = G(1) }));
        Assert.NotNull(Launcher.Validate(item with { Terminal = new TerminalCommand(null, "", "", false) }));
    }

    [Fact]
    public void TheConnectorLeavesASessionAloneThatIsBeingOpened()
    {
        var folder = Path.Combine(_dir, "work");
        Directory.CreateDirectory(folder);
        var projects = Path.Combine(_dir, "claude", "projects", SessionStore.EncodeProjectDir(folder));
        Directory.CreateDirectory(projects);
        foreach (var n in new[] { 71, 72 })
            File.WriteAllText(Path.Combine(projects, G(n) + ".jsonl"), JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = "hi" }, timestamp = "2026-12-01T10:00:00Z", cwd = folder }) + "\n");
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", Path.Combine(_dir, "claude"));

        Assert.Null(new OpenMarks(by: "Stowdeck Building").Take(G(71))); // in the test run's own data folder
        var (text, ok) = new McpServer.LiveActions().OpenSession(G(71));
        Assert.False(ok);
        Assert.Contains("by Stowdeck Building", text);
        Assert.Empty(_started);

        Assert.True(new McpServer.LiveActions().OpenSession(G(72)).Item2);
        Assert.Contains("--resume " + G(72), Script(Assert.Single(_started)));
        Assert.Equal("Claude (through Stowdeck)", new OpenMarks().Find(G(72))?.By);
        Assert.False(new McpServer.LiveActions().OpenSession(G(72)).Item2);
        Assert.Single(_started);
    }
}

public sealed class NewSessionTests
{
    private const string Mine = "aaaa1111-0000-4000-8000-000000000001", Other = "bbbb2222-0000-4000-8000-000000000002";
    private const string Folder = @"C:\Projects\demo";
    private static readonly DateTimeOffset At = new(2026, 12, 28, 19, 0, 0, TimeSpan.Zero);
    private static RunningSession Running(string id, int pid, int after = 5) => new() { Pid = pid, SessionId = id, Cwd = Folder, StartedAt = At.AddSeconds(after), State = RunState.Idle };
    private static NewSessionWatch Watch(params string[] ids)
    {
        var watch = new NewSessionWatch(pid => pid == 7 ? $"\"C:\\Tools\\claude.exe\" --session-id {Mine} --model opus" : pid == 9 ? null : "claude.exe --resume " + Other);
        foreach (var id in ids) watch.Add(new NewSessionWatch.Started(id, Folder, At, "Recipe app"));
        return watch;
    }

    [Fact]
    public void OnlyWordsFromTheListsReachTheCommandLine()
    {
        Assert.All(NewSessionOptions.Models.Concat(NewSessionOptions.Efforts), c => Assert.Matches("^[a-z]+$", c.Key));
        Assert.Throws<ArgumentException>(() => NewSessionOptions.Create("opus; calc"));
        Assert.Throws<ArgumentException>(() => NewSessionOptions.Create("Opus"));
        Assert.Throws<ArgumentException>(() => NewSessionOptions.Create(null, ""));
        var plain = NewSessionOptions.Create();
        Assert.True(SessionStore.IsValidSessionId(plain.Id));
        Assert.Equal(" --session-id " + plain.Id, plain.Arguments); // nothing chosen, nothing said
        Assert.NotEqual(plain.Id, NewSessionOptions.Create().Id);
    }

    [Fact]
    public void ItsFoundByItsOwnIdAndNoStrangerIsTakenForIt()
    {
        var watch = Watch(Mine);
        for (int seconds = 3; seconds < 290; seconds += 30) // the other app's, or one you typed yourself, in the same folder
            Assert.Empty(watch.Look(new[] { Running(Other, 8), Running(Other, 9) }, At.AddSeconds(seconds)));
        Assert.Equal((Mine, Mine), Assert.Single(watch.Look(new[] { Running(Other, 8), Running(Mine.ToUpperInvariant(), 7) }, At.AddSeconds(291)).Select(o => (o.Session.Id, o.Id!.ToLowerInvariant()))));
        Assert.False(watch.Any);
    }

    [Fact]
    public void UnderAnotherIdItsKnownByItsCommandLine()
    {
        var watch = Watch(Mine, "cccc3333-0000-4000-8000-000000000003");
        Assert.Empty(watch.Look(new[] { Running(Other, 7, after: -60) }, At.AddSeconds(4))); // that process is older: its number was used again
        Assert.Equal((Mine, Other), Assert.Single(watch.Look(new[] { Running(Other, 7) }, At.AddSeconds(4)).Select(o => (o.Session.Id, o.Id))));
        Assert.True(watch.Any); // the second one is still awaited
    }

    [Fact]
    public void OneThatNeverShowsUpIsSaidOnce()
    {
        var watch = Watch(Mine);
        Assert.Empty(watch.Look(Array.Empty<RunningSession>(), At.AddMinutes(4.9)));
        Assert.Null(Assert.Single(watch.Look(Array.Empty<RunningSession>(), At.AddMinutes(5))).Id);
        Assert.Empty(watch.Look(Array.Empty<RunningSession>(), At.AddMinutes(6)));
    }
}

/// <summary>Names of conversations that go on under a new ID, with made-up transcripts.</summary>
public sealed class NameFollowerTests : IDisposable
{
    private const string A = "aaaa1111-0000-4000-8000-000000000001", B = "bbbb2222-0000-4000-8000-000000000002", C = "cccc3333-0000-4000-8000-000000000003", D = "dddd4444-0000-4000-8000-000000000004";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-follow-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _sessions = new(); // ID → the ID it went on under
    private readonly NicknameStore _names;
    private DateTimeOffset _now = new(2026, 12, 28, 19, 0, 0, TimeSpan.Zero);
    private int _looks;

    public NameFollowerTests() { Directory.CreateDirectory(_dir); _names = new NicknameStore(Path.Combine(_dir, "nicknames.json")); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private NameFollower Follower(TimeSpan? budget = null) => new(_names, id =>
    {
        _looks++;
        return _sessions.TryGetValue(id, out var next) ? new SessionInfo { SessionId = id, FilePath = id, ContinuedIn = next } : null;
    }, () => _now) { Budget = budget ?? TimeSpan.FromSeconds(30) };
    private static HashSet<string> Open(params string[] ids) => new(ids, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void TheNameGoesOnToTheLastOneAndOnlyOnce()
    {
        var follower = Follower();
        _names.Set(A, "Recipe app");
        _sessions[A] = B;
        Assert.Equal(0, follower.Follow(Open())); // the new one isn't there yet
        Assert.Equal(0, follower.Follow(Open(A, B))); // you're still in the old one
        _sessions[B] = C;
        _sessions[C] = null;
        Assert.Equal(1, follower.Follow(Open(C)));
        Assert.Equal(("Recipe app", null, "Recipe app"), (_names.Get(A), _names.Get(B), _names.Get(C)));

        _names.Set(C, "Recipes");
        _sessions[C] = D;
        _sessions[D] = null;
        for (int i = 0; i < 5; i++) follower.Follow(Open(D));
        Assert.Equal("Recipes", _names.Get(D)); // the newest name, not the first one's
        _names.Clear(D);
        for (int i = 0; i < 5; i++) Follower().Follow(Open(D)); // also after a restart
        Assert.Null(_names.Get(D));
    }

    /// <summary>For one look the end of the chain can't be found, and then it's there again.</summary>
    [Fact]
    public void AClearedNameDoesntComeBackByAnotherStep()
    {
        _names.Set(A, "Recipe app");
        (_sessions[A], _sessions[B], _sessions[C]) = (B, C, null);
        Follower().Follow(Open());
        Assert.Equal("Recipe app", _names.Get(C));
        _names.Clear(C);
        _sessions.Remove(C);
        for (int i = 0; i < 3; i++) Follower().Follow(Open());
        _sessions[C] = null;
        for (int i = 0; i < 3; i++) Follower().Follow(Open());
        Assert.Equal((null, null), (_names.Get(B), _names.Get(C)));
    }

    [Fact]
    public void ANameOfItsOwnStaysAndCirclesLeadNowhere()
    {
        _names.Set(A, "Old");
        _names.Set(B, "My own");
        (_sessions[A], _sessions[B]) = (B, null);
        Follower().Follow(Open(B));
        Assert.Equal("My own", _names.Get(B));
        (_sessions[C], _sessions[D]) = (D, C);
        _names.Set(C, "Round");
        Assert.Equal(0, Follower().Follow(Open()));
        Assert.Null(_names.Get(D));
    }

    [Fact]
    public void ManyNamesTakeTurnsAndLostOnesAreLeftAlone()
    {
        for (int i = 1; i <= 30; i++) _names.Set($"{i:x8}-0000-4000-8000-000000000009", "Gone " + i);
        _names.Set(A, "Recipe app");
        (_sessions[A], _sessions[B]) = (B, null);
        var follower = Follower(TimeSpan.FromTicks(1)); // hardly any time: at least it gets round
        for (int i = 0; i < 400 && _names.Get(B) == null; i++) follower.Follow(Open(B));
        Assert.Equal("Recipe app", _names.Get(B));

        var calm = Follower();
        calm.Follow(Open(B));
        _looks = 0;
        calm.Follow(Open(B));
        Assert.InRange(_looks, 0, 4); // not the thirty again…
        _now += NameFollower.MissingAgainAfter;
        calm.Follow(Open(B));
        Assert.InRange(_looks, 30, 60); // …until some time has passed
    }

    [Fact]
    public void WhenItCantBeSavedNowItIsLater()
    {
        _names.Set(A, "Recipe app");
        (_sessions[A], _sessions[B]) = (B, null);
        var follower = Follower();
        using (DataLock.TryTake(_dir)) Assert.Throws<SharedFileBusyException>(() => follower.Follow(Open(B)));
        Assert.Equal(1, follower.Follow(Open(B)));
    }
}
