using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.Tests;

/// <summary>Names and groups with two programs at them: nothing is lost, and a file that can't be read isn't an empty one.</summary>
public sealed class SharedFileTests : IDisposable
{
    private const string A = "aaaa1111-0000-4000-8000-000000000001", B = "bbbb2222-0000-4000-8000-000000000002", C = "cccc3333-0000-4000-8000-000000000003";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-shared-" + Guid.NewGuid().ToString("N"));
    private string NamesPath => Path.Combine(_dir, "nicknames.json");
    private string GroupsPath => Path.Combine(_dir, "groups.json");

    public SharedFileTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static string Id(int n) => $"{n:x8}-0000-4000-8000-000000000009";
    private static bool Wait(Func<bool> until) => SpinWait.SpinUntil(until, TimeSpan.FromSeconds(5));

    // ------------------------------------------------------------------ names

    [Fact]
    public void ANameGivenInTheOtherAppShowsAndSurvivesTheNextRename()
    {
        var (stowdeck, building) = (new NicknameStore(NamesPath), new NicknameStore(NamesPath));
        stowdeck.Set(A, "Recipe app");
        Assert.Equal("Recipe app", building.Get(A));
        building.Set(B, "Map tiles");
        building.Set(A, "Recipes");
        Assert.True(Wait(() => stowdeck.Get(B) == "Map tiles" && stowdeck.Get(A) == "Recipes")); // so the rename box offers the new one
        stowdeck.Set(C, "Weather widget");
        Assert.Equal(new[] { "Recipes", "Map tiles", "Weather widget" }, new[] { A, B, C }.Select(id => new NicknameStore(NamesPath).Get(id)));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "aaaa1111-0000-4000-8000-000000000001": { "name": "One" }, "aaaa1111-0000-4000-8000-000000000001": { "name": "Two" } }""")]
    [InlineData("""{ "aaaa1111-0000-4000-8000-000000000001": { "name": "One" } /* mine */ }""")]
    public void ADamagedNamesFileIsNeverWrittenOver(string damaged)
    {
        File.WriteAllText(NamesPath, damaged);
        var store = new NicknameStore(NamesPath);
        Assert.Null(store.Get(A));
        Assert.Contains(NamesPath, store.Problem);
        Assert.Contains(NamesPath, Assert.Throws<NamesUnreadableException>(() => store.Set(B, "New")).Message);
        Assert.Throws<NamesUnreadableException>(() => store.HandOn(A, B));
        Assert.Equal(damaged, File.ReadAllText(NamesPath));

        File.WriteAllText(NamesPath, $$"""{ "{{A}}": { "name": "Mended", "setAt": "2026-12-01T10:00:00+00:00" } }"""); // no restart needed
        Assert.Equal("Mended", store.Get(A));
        Assert.Null(store.Problem);
        store.Set(B, "New");
        Assert.Equal(2, new NicknameStore(NamesPath).Count);
    }

    [Fact]
    public void DamagedWhileInUseTheNamesStillShowAndNothingIsWritten()
    {
        var store = new NicknameStore(NamesPath);
        store.Set(A, "Recipe app");
        File.WriteAllText(NamesPath, "{ \"aaaa1111");
        Assert.Equal("Recipe app", store.Get(A));
        Assert.Contains("with the ones read before", store.Problem);
        Assert.Contains("without it", new NicknameStore(NamesPath).Problem);
        Assert.Throws<NamesUnreadableException>(() => store.Set(B, "New"));
        Assert.Equal("{ \"aaaa1111", File.ReadAllText(NamesPath));

        File.Move(NamesPath, NamesPath + ".aside"); // as the message says: then it goes on with what it had
        store.Set(B, "New");
        Assert.Equal(("Recipe app", "New"), (new NicknameStore(NamesPath).Get(A), new NicknameStore(NamesPath).Get(B)));
    }

    [Fact]
    public void ABusyFileAtTheStartIsNotAnEmptyOne()
    {
        new NicknameStore(NamesPath).Set(A, "Recipe app");
        var store = new NicknameStore(NamesPath);
        using (new FileStream(NamesPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(store.Get(A)); // not known yet…
            Assert.NotNull(store.Problem);
            var took = Stopwatch.StartNew();
            Assert.Contains("nicknames.json open", Assert.Throws<SharedFileBusyException>(() => store.Set(B, "New")).Message);
            Assert.InRange(took.Elapsed.TotalSeconds, 1.5, 4);
        }
        Assert.Equal("Recipe app", store.Get(A)); // …and there as soon as it can be read
        store.Set(B, "New");
        Assert.Equal(2, new NicknameStore(NamesPath).Count);
    }

    [Fact]
    public async Task AFileThatsBusyForAMomentIsWaitedFor()
    {
        new NicknameStore(NamesPath).Set(A, "Recipe app");
        var store = new NicknameStore(NamesPath);
        var other = new FileStream(NamesPath, FileMode.Open, FileAccess.Read, FileShare.Read); // can be read, can't be replaced
        var change = Task.Run(() => store.Set(B, "New"));
        await Task.Delay(300);
        Assert.False(change.IsCompleted);
        other.Dispose();
        Assert.Equal("New", await change);
        Assert.Equal(2, new NicknameStore(NamesPath).Count);
    }

    [Fact]
    public void AFileThatCantBeReplacedIsSaidInPlainWords()
    {
        var store = new NicknameStore(NamesPath);
        store.Set(A, "Recipe app");
        using (new FileStream(NamesPath, FileMode.Open, FileAccess.Read, FileShare.Read)) // open in another program
        {
            var took = Stopwatch.StartNew();
            Assert.Contains("nicknames.json open", Assert.Throws<SharedFileBusyException>(() => store.Set(B, "New")).Message);
            Assert.InRange(took.Elapsed.TotalSeconds, 1.5, 4);
        }
        File.SetAttributes(NamesPath, FileAttributes.ReadOnly);
        Assert.Contains("read-only", Assert.Throws<SharedFileBusyException>(() => store.Set(B, "New")).Message);
        File.SetAttributes(NamesPath, FileAttributes.Normal);
        Assert.Equal(1, new NicknameStore(NamesPath).Count);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        File.Delete(Path.Combine(_dir, DataLock.FileName));
        Directory.CreateDirectory(Path.Combine(_dir, DataLock.FileName)); // the lock can't be made at all
        Assert.Contains(_dir, Assert.Throws<SharedFileBusyException>(() => store.Set(B, "New")).Message);
    }

    /// <summary>Some editors save in two steps: the old file goes, and a moment later the new one is there.</summary>
    [Fact]
    public async Task AFileThatsGoneForAMomentIsNotAnEmptyOne()
    {
        new NicknameStore(NamesPath).Set(A, "Recipe app");
        File.Move(NamesPath, NamesPath + ".editor");
        var change = Task.Run(() => new NicknameStore(NamesPath).Set(B, "New")); // the first thing this program does
        await Task.Delay(40);
        File.Move(NamesPath + ".editor", NamesPath);
        await change;
        Assert.Equal(2, new NicknameStore(NamesPath).Count);
    }

    [Fact]
    public void NobodyWaitsWhileSessionsAreLookedUp()
    {
        var store = new GroupStore(GroupsPath);
        store.Update(d => GroupRules.Move(d, new[] { new GroupMember(A, @"C:\made-up", "t"), new GroupMember(B, @"C:\made-up", "t") }, GroupRules.Create(d, "Apps", "teal").Id, DateTimeOffset.Now));
        var looked = new List<string>();
        SessionInfo? Lookup(string id, string? folder)
        {
            looked.Add(id);
            using var free = DataLock.TryTake(_dir, TimeSpan.Zero);
            Assert.NotNull(free); // a slow disk here keeps nobody from renaming
            return new SessionInfo { SessionId = id, FilePath = id, ContinuedIn = id == A ? C : null };
        }
        Assert.True(store.KeepInStep(Array.Empty<GroupMember>(), Lookup, DateTimeOffset.Now));
        Assert.Equal(new[] { C, B }, store.Current.Groups[0].Sessions.Select(s => s.Id));
        Assert.Equal(looked.Count, looked.Distinct().Count()); // each is looked up once
        using (DataLock.TryTake(_dir)) Assert.False(store.KeepInStep(Array.Empty<GroupMember>(), (id, _) => new SessionInfo { SessionId = id, FilePath = id }, DateTimeOffset.Now)); // nothing to change: no waiting
    }

    [Fact]
    public void AVanishedFileIsWrittenAgainWithEverythingItHad()
    {
        var names = new NicknameStore(NamesPath);
        names.Set(A, "Recipe app");
        var groups = new GroupStore(GroupsPath);
        groups.Update(d => { GroupRules.Create(d, "Apps", "teal"); return true; });
        File.Delete(NamesPath);
        File.Delete(GroupsPath);
        Assert.Equal("Recipe app", names.Get(A));
        Assert.Single(groups.Current.Groups);
        Assert.False(File.Exists(NamesPath)); // looking makes no file
        names.Set(B, "Map tiles");
        groups.Update(d => { GroupRules.Create(d, "Research", "violet"); return true; });
        Assert.Equal(2, new NicknameStore(NamesPath).Count);
        Assert.Equal(new[] { "Apps", "Research" }, new GroupStore(GroupsPath).Current.InOrder.Select(g => g.Name));
    }

    [Fact]
    public void WhatIsntUnderstoodIsWrittenBack()
    {
        File.WriteAllText(NamesPath, $$"""
            { "{{A.ToUpperInvariant()}}": { "name": "Recipe app", "setAt": "nonsense", "pinned": true }, "not-an-id": { "name": "keep me" },
              "{{B}}": "just text", "{{C}}": { "name": "   " }, "version": 7 }
            """);
        var store = new NicknameStore(NamesPath);
        Assert.Equal(("Recipe app", null, null, 1), (store.Get(A), store.Get(B), store.Get(C), store.Count));
        store.Set(A, "Recipes");
        store.Set(Id(1), "Another");
        var disk = JsonNode.Parse(File.ReadAllText(NamesPath))!.AsObject();
        Assert.Equal(("Recipes", true), ((string?)disk[A.ToUpperInvariant()]!["name"], (bool)disk[A.ToUpperInvariant()]!["pinned"]!));
        Assert.False(disk.ContainsKey(A)); // one entry, however the ID is written
        Assert.Equal(("keep me", "just text", 7), ((string?)disk["not-an-id"]!["name"], (string?)disk[B], (int)disk["version"]!));
        store.Set(B, "Named after all");
        Assert.Equal("Named after all", new NicknameStore(NamesPath).Get(B));
    }

    [Fact]
    public void ReadingMakesNothingAndAFileInAnotherEncodingIsLeftAlone()
    {
        var never = Path.Combine(_dir, "never", "there");
        var store = new NicknameStore(Path.Combine(never, "nicknames.json"));
        Assert.Null(store.Get(A));
        Assert.Null(store.Problem);
        Assert.False(Directory.Exists(never));
        store.Set(A, "First"); // the first name makes the folder
        Assert.Equal("First", new NicknameStore(store.FilePath).Get(A));

        var ansi = Encoding.Latin1.GetBytes($$"""{ "{{A}}": { "name": "Café" } }""");
        File.WriteAllBytes(NamesPath, ansi);
        var odd = new NicknameStore(NamesPath);
        Assert.Contains("UTF-8", odd.Problem);
        Assert.Throws<NamesUnreadableException>(() => odd.Set(B, "New"));
        Assert.Equal(ansi, File.ReadAllBytes(NamesPath));
    }

    [Fact]
    public void ANameNeverEndsInHalfAnEmoji()
    {
        Assert.Equal(new string('x', 79), NicknameStore.Clean(new string('x', 79) + "😀"));
        Assert.Equal("a😀b", NicknameStore.Clean("a😀\ud83db"));
        var store = new NicknameStore(NamesPath);
        store.Set(A, new string('x', 79) + "😀");
        store.Set(B, "😀 fine");
        Assert.Equal("😀 fine", new NicknameStore(NamesPath).Get(B));
    }

    // ------------------------------------------------------------------ both at the same moment

    [Fact]
    public async Task ManyAtOnceLoseNothing()
    {
        const int Writers = 4, Each = 40;
        new GroupStore(GroupsPath).Update(d => { GroupRules.Create(d, "Apps", "teal"); return true; });
        using var stop = new CancellationTokenSource();
        int empty = 0;
        new NicknameStore(NamesPath).Set(Id(999_999), "There from the start");
        var reader = Task.Run(() =>
        {
            var (names, groups) = (new NicknameStore(NamesPath), new GroupStore(GroupsPath));
            while (!stop.IsCancellationRequested)
                if (names.Get(Id(999_999)) == null || groups.Current.Groups.Count == 0) Interlocked.Increment(ref empty);
        });
        await Task.WhenAll(Enumerable.Range(0, Writers).Select(w => Task.Factory.StartNew(() =>
        {
            var (names, groups) = (new NicknameStore(NamesPath), new GroupStore(GroupsPath)); // stores of its own, like another program
            for (int i = 0; i < Each; i++)
            {
                int n = w * 1000 + i;
                Patiently(() => names.Set(Id(n), "Name " + n));
                Patiently(() => groups.Update(d => GroupRules.Move(d, new[] { new GroupMember(Id(n), @"C:\made-up", "t") }, d.Groups[0].Id, DateTimeOffset.Now)));
            }
        }, TaskCreationOptions.LongRunning)));
        stop.Cancel();
        await reader;

        Assert.Equal(0, empty); // never a moment without them
        var all = Enumerable.Range(0, Writers).SelectMany(w => Enumerable.Range(0, Each).Select(i => w * 1000 + i)).ToList();
        var fresh = new NicknameStore(NamesPath);
        Assert.All(all, n => Assert.Equal("Name " + n, fresh.Get(Id(n))));
        Assert.Equal(all.Count, new GroupStore(GroupsPath).Current.Groups[0].Sessions.Count);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    /// <summary>Four writers without a pause can keep one waiting for longer than it waits. It says so, and tries again.</summary>
    private static void Patiently(Action change)
    {
        for (int i = 0; ; i++)
            try { change(); return; }
            catch (SharedFileBusyException) when (i < 20) { }
    }

    [Fact]
    public void WhileSomebodyHoldsTheLockNothingChangesAndNobodyWaitsForEver()
    {
        var names = new NicknameStore(NamesPath);
        names.Set(A, "Recipe app");
        var before = File.ReadAllText(NamesPath);
        using (DataLock.TryTake(_dir))
        {
            Assert.Equal("Recipe app", names.Get(A)); // reading goes on
            var took = Stopwatch.StartNew();
            Assert.Throws<SharedFileBusyException>(() => names.Set(A, "Other"));
            Assert.InRange(took.Elapsed.TotalSeconds, 1.5, 4);
            Assert.Null(DataLock.TryTake(_dir + "\\", TimeSpan.Zero)); // the same folder, spelt differently
            Assert.Null(DataLock.TryTake(Path.Combine(_dir, "..", Path.GetFileName(_dir).ToUpperInvariant()), TimeSpan.Zero));
        }
        Assert.Equal(before, File.ReadAllText(NamesPath));
        names.Set(A, "Other"); // free again
        Assert.Equal("Other", names.Get(A));
    }

    [Fact]
    public void AReasonNotToIsAskedUnderTheLockBeforeEveryChange()
    {
        string? why = "an older Stowdeck is running";
        int asked = 0;
        string? WhyNot()
        {
            asked++;
            Assert.Null(DataLock.TryTake(_dir, TimeSpan.Zero)); // it's held
            return why;
        }
        var (names, groups) = (new NicknameStore(NamesPath, WhyNot), new GroupStore(GroupsPath, WhyNot));
        Assert.Contains(why, Assert.Throws<InvalidOperationException>(() => names.Set(A, "x")).Message);
        Assert.Contains(why, Assert.Throws<InvalidOperationException>(() => groups.Update(_ => true)).Message);
        Assert.False(File.Exists(NamesPath));
        why = null;
        names.Set(A, "x");
        Assert.Equal((4, "x"), (asked, names.Get(A))); // before the change, and right before it's written
        Assert.Contains("started meanwhile", Assert.Throws<InvalidOperationException>(() => groups.Update(_ => { why = "it started meanwhile"; return true; })).Message);
        Assert.False(File.Exists(GroupsPath));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void WhatACrashLeftIsClearedAndOtherFilesAreNot()
    {
        var names = new NicknameStore(NamesPath);
        names.Set(A, "Recipe app");
        File.WriteAllText(NamesPath + ".1234-abcdef01.tmp", "half");
        File.WriteAllText(NamesPath + ".tmp", "an older Stowdeck's");
        File.WriteAllText(GroupsPath + ".1234-abcdef01.tmp", "the other file's");
        names.Set(B, "Map tiles");
        Assert.Equal(new[] { "groups.json.1234-abcdef01.tmp", "nicknames.json.tmp" }, Directory.GetFiles(_dir, "*.tmp").Select(Path.GetFileName).Order());
    }

    // ------------------------------------------------------------------ a conversation under a new ID

    [Fact]
    public void ANameIsHandedOnOnce()
    {
        var store = new NicknameStore(NamesPath);
        store.Set(A, "Recipe app");
        Assert.True(store.HandOn(A, B));
        Assert.Equal(("Recipe app", "Recipe app"), (store.Get(A), store.Get(B)));
        store.Clear(B); // you didn't want it there: it doesn't come back
        Assert.False(store.HandOn(A, B));
        Assert.Null(store.Get(B));
        store.Set(A, "Recipes"); // nor does renaming the old one bring it back
        Assert.False(store.HandOn(A, B));

        Assert.False(store.HandOn(A, C)); // nor by way of a later step
        Assert.False(store.HandOn(B, C)); // nothing to hand on
        Assert.False(store.HandOn(A, A));
        Assert.Equal((A, B), Assert.Single(store.Named()));
    }

    [Fact]
    public void ANameOfItsOwnStaysWhenAnotherWouldBeHandedOn()
    {
        var store = new NicknameStore(NamesPath);
        store.Set(A, "Recipe app");
        store.Set(C, "Named by you");
        Assert.False(store.HandOn(A, C));
        Assert.Equal("Named by you", store.Get(C));
        store.Clear(C);
        Assert.False(store.HandOn(A, C));
        Assert.Null(store.Get(C));
    }

    /// <summary>A went on as B and then as C. One app goes to the end at once, the other step by step, and you clear a name in between.</summary>
    [Fact]
    public void AClearedNameStaysClearedWhicheverAppHandsOnAndInWhichOrder()
    {
        foreach (var steps in new[] { "AC -C AB BC", "AB -B AC AB BC", "AB BC -C AC AB BC", "AC -C AC AB" })
        {
            File.Delete(NamesPath);
            var (stowdeck, building) = (new NicknameStore(NamesPath), new NicknameStore(NamesPath));
            string Id(char c) => c == 'A' ? A : c == 'B' ? B : C;
            stowdeck.Set(A, "Recipe app");
            char cleared = ' ';
            int turn = 0;
            foreach (var step in steps.Split(' '))
            {
                var store = turn++ % 2 == 0 ? stowdeck : building;
                if (step[0] == '-') { Assert.Equal("Recipe app", store.Get(Id(cleared = step[1]))); store.Clear(Id(cleared)); }
                else store.HandOn(Id(step[0]), Id(step[1]));
                if (cleared != ' ') Assert.True(store.Get(Id(cleared)) == null && (cleared == 'B' ? store.Get(C) == null : true), steps + " at " + step);
            }
            Assert.Equal("Recipe app", stowdeck.Get(A));
        }
    }

    // ------------------------------------------------------------------ the move from the old name

    [Fact]
    public void TheMoveWaitsForTheLockAndNeverWritesOverADamagedFile()
    {
        var (old, data) = (Path.Combine(_dir, RenameMigration.OldName), Path.Combine(_dir, AppPaths.DataFolderName));
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "nicknames.json"), $$"""{ "{{A}}": { "name": "Old" }, "{{C}}": { "name": "Only there" } }""");
        var names = new NicknameStore(Path.Combine(data, "nicknames.json"));
        names.Set(A, "New");
        using (DataLock.TryTake(data))
            Assert.Equal(RenameMigration.Outcome.Failed, RenameMigration.MoveDataFolder(_dir).Outcome); // tried again next time
        Assert.True(Directory.Exists(old));
        Assert.Equal(RenameMigration.Outcome.Moved, RenameMigration.MoveDataFolder(_dir).Outcome);
        Assert.True(Wait(() => names.Get(C) == "Only there"));
        Assert.Equal("New", names.Get(A));

        var ansi = Encoding.Latin1.GetBytes($$"""{ "{{A}}": { "name": "Café" } }""");
        File.WriteAllBytes(NamesPath, ansi);
        File.WriteAllText(NamesPath + ".old", $$"""{ "{{B}}": { "name": "x" } }""");
        Assert.False(RenameMigration.TryMergeJson(NamesPath + ".old", NamesPath, "nicknames.json"));
        Assert.Equal(ansi, File.ReadAllBytes(NamesPath));
    }
}

public sealed class RunningSignTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-sign-" + Guid.NewGuid().ToString("N"));
    private readonly string _sign = @"Local\Stowdeck.Test." + Guid.NewGuid().ToString("N"), _instance = @"Local\Stowdeck.Test." + Guid.NewGuid().ToString("N");
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private RunningSign.State Look(string? dir = null) => RunningSign.Look(dir ?? _dir, _sign, _instance, TimeSpan.FromMilliseconds(50));

    [Fact]
    public async Task OneThatsJustStartingIsNotTakenForAnOldOne()
    {
        using var mutex = new Mutex(true, _instance);
        var looking = Task.Run(() => RunningSign.Look(_dir, _sign, _instance)); // as Stowdeck Building does
        await Task.Delay(300); // the slowest start in the trial
        using var sign = RunningSign.Show(_dir, "2.4.0", _sign);
        Assert.Equal(RunningSign.State.SharesThisFolder, await looking);
    }

    [Fact]
    public void TheSameFolderByAnotherWayIsTheSameFolder()
    {
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(_dir + "-other");
        var link = _dir + "-link";
        try
        {
            using var sign = RunningSign.Show(_dir, "2.4.0", _sign);
            using (var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{_dir}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!) made.WaitForExit();
            Assert.True(Directory.Exists(link));
            Assert.Equal(RunningSign.State.SharesThisFolder, Look(link));
            Assert.Equal(RunningSign.State.SharesThisFolder, Look(@"\\?\" + _dir));
            Assert.Equal(RunningSign.State.AnotherFolder, Look(_dir + "-other"));
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link); // the link only
            Directory.Delete(_dir + "-other");
        }
    }

    [Fact]
    public void ItSaysWhetherStowdeckRunsAndWithWhichFolder()
    {
        Assert.Equal(RunningSign.State.NotRunning, Look());
        using (var mutex = new Mutex(true, _instance))
        {
            Assert.Equal(RunningSign.State.Older, Look()); // it runs, and says nothing
            using (RunningSign.Show(_dir + "\\", "2.4.0", _sign))
            {
                Assert.Equal(RunningSign.State.SharesThisFolder, Look());
                Assert.Equal(RunningSign.State.SharesThisFolder, Look(_dir.ToUpperInvariant()));
                Assert.Equal(RunningSign.State.AnotherFolder, Look(_dir + "-other"));
            }
            Assert.Equal(RunningSign.State.Older, Look()); // the sign goes with the program that showed it
        }
        Assert.Equal(RunningSign.State.NotRunning, Look());
    }

    [Fact]
    public void ASignThatIsntUnderstoodIsNotTakenForASafeOne()
    {
        using var odd = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(_sign, 4096);
        Assert.Equal(RunningSign.State.Unclear, Look()); // nothing in it yet
        using (var view = odd.CreateViewAccessor())
        {
            var text = System.Text.Encoding.UTF8.GetBytes("""{"version":"9.0.0","shares":2,"folder":"x"}""");
            view.WriteArray(4, text, 0, text.Length);
            view.Write(0, text.Length);
        }
        Assert.Equal(RunningSign.State.Unclear, Look()); // a later way of sharing
        using var again = RunningSign.Show(_dir, "2.4.0", _sign); // left by the one before, still being read
        Assert.Equal(RunningSign.State.SharesThisFolder, Look());
    }

    /// <summary>Without it the other app would change nothing while Stowdeck runs, and no other test would notice.</summary>
    [Fact]
    public void StowdeckShowsItBeforeItsWindowOpens()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Stowdeck.sln"))) dir = dir.Parent;
        var program = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Stowdeck", "Program.cs"));
        int sign = program.IndexOf("using var sign = RunningSign.Show(AppPaths.DataDir", StringComparison.Ordinal), app = program.IndexOf("new App", StringComparison.Ordinal);
        Assert.InRange(sign, 1, app);
    }

    [Fact]
    public void OnlyTwoStatesLetTheOtherAppWrite()
    {
        foreach (var state in Enum.GetValues<RunningSign.State>())
            Assert.Equal(state is RunningSign.State.NotRunning or RunningSign.State.SharesThisFolder, RunningSign.WhyNot(state) == null);
    }
}

public sealed class OpenMarksTests : IDisposable
{
    private const string A = "aaaa1111-0000-4000-8000-000000000001", B = "bbbb2222-0000-4000-8000-000000000002";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-marks-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 28, 19, 0, 0, TimeSpan.Zero);
    private OpenMarks By(string who) => new(_dir, who, () => _now);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void OnlyOneOfTwoOpensItWithinAMinute()
    {
        var (stowdeck, building) = (By("Stowdeck"), By("Stowdeck Building"));
        Assert.Null(stowdeck.Find(A));
        Assert.False(Directory.Exists(_dir)); // looking makes nothing
        Assert.Null(building.Take(A));
        Assert.Contains("Stowdeck Building", stowdeck.Take(A.ToUpperInvariant()));
        Assert.Equal("Stowdeck Building", stowdeck.Find(A)?.By);
        Assert.Null(stowdeck.Take(B)); // another one is fine
        Assert.Null(stowdeck.Take(A, again: true)); // you were asked
        _now += TimeSpan.FromSeconds(59);
        Assert.NotNull(building.Take(A));
        _now += TimeSpan.FromSeconds(2);
        Assert.Null(building.Find(A));
        Assert.Null(building.Take(A));
        Assert.Single(Directory.GetFiles(Path.Combine(_dir, OpenMarks.FolderName))); // the old ones are cleared
        _now -= TimeSpan.FromSeconds(3); // the clock was set right by a little
        Assert.NotNull(stowdeck.Find(A));
        _now -= TimeSpan.FromSeconds(30); // it was put back
        Assert.Null(stowdeck.Take(A));
        Assert.Throws<ArgumentException>(() => stowdeck.Take(@"..\..\x"));
    }

    [Fact]
    public async Task AtTheSameMomentExactlyOneGetsIt()
    {
        for (int round = 0; round < 20; round++)
        {
            var id = $"{round:x8}-0000-4000-8000-000000000001";
            using var go = new Barrier(4);
            var got = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Task.Factory.StartNew(() => { var marks = By("App " + i); go.SignalAndWait(); return marks.Take(id); }, TaskCreationOptions.LongRunning)));
            Assert.Single(got, reason => reason == null);
        }
    }

    [Fact]
    public void ItGoesWhenItDidntOpenOrWasSeenRunning()
    {
        var (stowdeck, building) = (By("Stowdeck"), By("Stowdeck Building"));
        stowdeck.Take(A);
        stowdeck.Release(A);
        Assert.Null(building.Take(A));
        _now += TimeSpan.FromSeconds(1);
        stowdeck.Release(A); // took none this time
        Assert.Equal("Stowdeck Building", stowdeck.Find(A)?.By);
        Assert.Null(stowdeck.Take(A, again: true)); // a second one, which doesn't open
        stowdeck.Release(A);
        Assert.Equal(("Stowdeck Building", _now.AddSeconds(-1)), (stowdeck.Find(A)?.By, stowdeck.Find(A)?.At)); // the first one still is
        building.Release(A);
        Assert.Null(stowdeck.Take(A));

        var looked = _now;
        _now += TimeSpan.FromSeconds(5);
        stowdeck.Seen(new[] { A, B }, looked.AddSeconds(-1)); // looked before it was marked: that's an earlier one
        Assert.NotNull(stowdeck.Find(A));
        stowdeck.Seen(new[] { A, B }, _now);
        Assert.Null(stowdeck.Find(A)); // running: closing it lets it be opened again at once
    }

    [Fact]
    public void AMarkThatCantBeReadStillCountsAndAFolderThatCantBeUsedDoesntStopYou()
    {
        var folder = Path.Combine(_dir, OpenMarks.FolderName);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, A + ".json"), "{ \"by\":");
        _now = DateTimeOffset.UtcNow;
        Assert.NotNull(By("Stowdeck").Take(A));

        var blocked = Path.Combine(_dir, "a file, not a folder");
        File.WriteAllText(blocked, "");
        var marks = new OpenMarks(blocked);
        Assert.Null(marks.Take(B));
        Assert.NotNull(new OpenMarks(blocked).Take(B)); // this program at least remembers
        marks.Release(B);
        Assert.Null(marks.Find(B));
    }
}
