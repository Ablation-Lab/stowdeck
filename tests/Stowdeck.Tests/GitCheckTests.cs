using System.Diagnostics;
using Stowdeck.Services;

namespace Stowdeck.Tests;

/// <summary>Runs after everything else and by itself: one test here sets variables that git reads.</summary>
[CollectionDefinition(nameof(GitCheckTests), DisableParallelization = true)]
public sealed class GitCheckCollection;

/// <summary>
/// The uncommitted-work check with real git and made-up repositories: what it says about ordinary projects, and that
/// nothing is started from a project's own settings. The program they name here writes its name to a file when it runs.
/// </summary>
[Collection(nameof(GitCheckTests))]
public sealed class GitCheckTests : IDisposable
{
    private static readonly string? GitExe = LocalRepoUpdateSource.FindGit();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sk-git " + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _ran;
    private readonly string _program;

    public GitCheckTests()
    {
        Directory.CreateDirectory(_root);
        _ran = Path.Combine(_root, "ran.txt");
        _program = Slashes(Path.Combine(_root, "program.sh"));
        File.WriteAllText(_program, $"#!/bin/sh\necho \"$1\" >> '{Slashes(_ran)}'\ncat\n");
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); // git's objects are read-only
            Directory.Delete(_root, true);
        }
        catch { }
    }

    private static string Slashes(string path) => path.Replace('\\', '/');
    private string[] Ran => File.Exists(_ran) ? File.ReadAllLines(_ran) : Array.Empty<string>();
    /// <summary>The program as the value of a setting; it writes this name down.</summary>
    private string Program(string name) => $"\"sh '{_program}' {name}\"";

    private static string Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo(GitExe!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-C", dir, "-c", "protocol.file.allow=always" }.Concat(args)) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardInput.Close(); // the test program reads it to its end
        var error = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, string.Join(' ', args) + ": " + error.Result);
        return output;
    }

    /// <summary>A repository with one commit: a.txt, d\b.txt and a .gitattributes that gives .txt files the filter x.</summary>
    private string Repo(string name, bool commit = true)
    {
        Skip.If(GitExe == null, "git isn't installed");
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(dir, "d"));
        Git(dir, "init", "-q");
        File.WriteAllText(Path.Combine(dir, "a.txt"), "a\n");
        File.WriteAllText(Path.Combine(dir, "d", "b.txt"), "one\ntwo\nthree\nfour\n");
        File.WriteAllText(Path.Combine(dir, ".gitattributes"), "*.txt filter=x\n");
        foreach (var file in new[] { "a.txt", "d/b.txt" }) File.SetLastWriteTimeUtc(Path.Combine(dir, file), DateTime.UtcNow.AddHours(-1)); // git looks into brand new files again
        if (commit) Commit(dir);
        return dir;
    }

    private static void Commit(string dir)
    {
        Git(dir, "add", ".");
        Git(dir, "commit", "-q", "-m", "one");
    }

    private static void Configure(string dir, string text) => File.AppendAllText(Path.Combine(dir, ".git", "config"), text);

    /// <summary>The same size and another date: git has to read the file to know whether it changed.</summary>
    private static void Change(string dir, string file = "a.txt", string text = "b\n")
    {
        File.WriteAllText(Path.Combine(dir, file), text);
        File.SetLastWriteTimeUtc(Path.Combine(dir, file), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    /// <summary>Adds this to the settings of your own that git has in the tests, until it's disposed of.</summary>
    private Undo YourSettings(string text)
    {
        var before = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL")!;
        var file = Path.Combine(_root, "yours");
        File.WriteAllText(file, File.ReadAllText(before) + text);
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", file);
        return new Undo(() => Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", before));
    }

    private sealed record Undo(Action Do) : IDisposable { public void Dispose() => Do(); }

    /// <summary>The badge's hover text without the time.</summary>
    private static string Says(string folder)
    {
        var state = GitStatusCache.Query(folder);
        return state == null ? "nothing" : state.Describe().Split("\nChecked at")[0].TrimStart('\n').Replace("\n", " | ");
    }

    // ------------------------------------------------------------------ ordinary projects

    [SkippableFact]
    public void ChangedNewRenamedAndDeletedFilesAreCounted()
    {
        var repo = Repo("ordinary");
        Assert.Equal("Branch: main", Says(repo));
        Change(repo);
        Assert.Equal("Uncommitted: 1 modified |   a.txt | Branch: main", Says(repo));
        Assert.Equal("Uncommitted: 1 modified |   a.txt | Branch: main", Says(Path.Combine(repo, "d"))); // a folder inside it
        File.WriteAllText(Path.Combine(repo, "new.txt"), "x");
        Assert.Equal("Uncommitted: 1 modified, 1 untracked |   a.txt |   new.txt | Branch: main", Says(repo));
        Git(repo, "mv", "d/b.txt", "d/c.txt");
        Assert.Equal("Uncommitted: 1 staged, 1 modified, 1 untracked |   a.txt |   d/c.txt |   new.txt | Branch: main", Says(repo));
        File.Delete(Path.Combine(repo, "a.txt"));
        File.Delete(Path.Combine(repo, "new.txt"));
        Assert.Equal("Uncommitted: 1 staged, 1 modified |   a.txt |   d/c.txt | Branch: main", Says(repo));
    }

    [SkippableFact]
    public void CommitsAheadAndBehindAreCounted()
    {
        var from = Repo("from");
        Git(_root, "clone", "-q", from, "clone");
        var clone = Path.Combine(_root, "clone");
        Assert.Equal("Branch: main", Says(clone));
        File.WriteAllText(Path.Combine(from, "two.txt"), "2");
        Commit(from);
        Git(clone, "fetch", "-q");
        File.WriteAllText(Path.Combine(clone, "three.txt"), "3");
        Commit(clone);
        Assert.Equal("Unpushed: 1 commit ahead of origin/main | Branch: main (1 behind origin/main)", Says(clone));
        Git(clone, "switch", "-q", "-c", "topic");
        Assert.Equal("Unpushed: branch topic has no upstream branch | Branch: topic", Says(clone));
    }

    [SkippableFact]
    public void AWorktreeAndAProjectWithASubmoduleAreChecked()
    {
        var repo = Repo("main");
        Git(repo, "worktree", "add", "-q", "../side", "-b", "side");
        var side = Path.Combine(_root, "side");
        Change(side);
        Assert.Equal("Uncommitted: 1 modified |   a.txt | Branch: side", Says(side));
        Assert.Equal("Branch: main", Says(repo));

        Git(repo, "submodule", "--quiet", "add", Slashes(Repo("part")), "part");
        Git(repo, "commit", "-q", "-m", "part");
        Change(Path.Combine(repo, "part")); // what's changed inside a submodule isn't this project's
        Assert.Equal("Branch: main", Says(repo));
    }

    [SkippableFact]
    public void AProjectWithGitLfsIsChecked()
    {
        var repo = Repo("lfs");
        try { Git(repo, "lfs", "install", "--local"); }
        catch (Exception) { Skip.If(true, "Git LFS isn't installed"); }
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.bin filter=lfs diff=lfs merge=lfs -text\n");
        File.WriteAllText(Path.Combine(repo, "a.bin"), "cat\n");
        Commit(repo);
        Change(repo, "a.bin", "cat\n"); // only its date
        Assert.Equal("Branch: main", Says(repo));
        var kept = Directory.GetFiles(Path.Combine(repo, ".git", "lfs"), "*", SearchOption.AllDirectories);
        Change(repo, "a.bin", "dog\n");
        Assert.Equal("Uncommitted: 1 modified |   a.bin | Branch: main", Says(repo));
        Assert.Equal(kept, Directory.GetFiles(Path.Combine(repo, ".git", "lfs"), "*", SearchOption.AllDirectories)); // no copy of it is made
    }

    /// <summary>Files in Git LFS: the badge says what git says when it may start git-lfs.</summary>
    [SkippableTheory]
    [InlineData("sha1", false)]
    [InlineData("sha256", false)]
    [InlineData("sha1", true)]
    public void GitLfsFilesAreComparedAsGitDoes(string hash, bool inYourOwnSettings)
    {
        Skip.If(GitExe == null, "git isn't installed");
        var repo = Path.Combine(_root, "lfs files");
        Directory.CreateDirectory(Path.Combine(repo, "sub dir"));
        Git(repo, "init", "-q", "--object-format=" + hash);
        const string settings = "[filter \"lfs\"]\n\tclean = git-lfs clean -- %f\n\tsmudge = git-lfs smudge -- %f\n\tprocess = git-lfs filter-process\n\trequired = true\n";
        using var own = inYourOwnSettings ? YourSettings(settings) : null;
        if (!inYourOwnSettings) Configure(repo, settings);
        try { Git(repo, "lfs", "version"); }
        catch (Exception) { Skip.If(true, "Git LFS isn't installed"); }
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.bin filter=lfs diff=lfs merge=lfs -text\n");
        var names = Enumerable.Range(0, 300).Select(n => $"sub dir/a file with quite a long name, so that all of them together don't fit on one command line of Windows, é{n}.bin").ToList();
        foreach (var name in names) File.WriteAllText(Path.Combine(repo, name), name);
        foreach (var name in new[] { "same.bin", "other.bin", "staged.bin", "moved.bin", "both.bin", "empty.bin" }) File.WriteAllText(Path.Combine(repo, name), name == "empty.bin" ? "" : "one " + name + new string('x', 200));
        File.WriteAllText(Path.Combine(repo, "text.txt"), "cat\n");
        Commit(repo);
        void Agree()
        {
            // git's own answer, from a copy of its list of files: asking would write the new dates down
            var says = Says(repo);
            var index = Path.Combine(repo, ".git", "index");
            File.Copy(index, index + ".kept", true);
            var expected = GitState.Parse(Git(repo, "status", "--porcelain=v2", "--branch", "-z"), false, DateTime.UtcNow).Describe().Split("\nChecked at")[0].TrimStart('\n').Replace("\n", " | ");
            File.Move(index + ".kept", index, true);
            Assert.Equal(expected, says);
        }
        foreach (var name in names) Change(repo, name, name); // only their dates
        Change(repo, "empty.bin", "");
        Agree();
        Assert.Equal("Branch: main", Says(repo));
        Change(repo, "same.bin", "one same.bin" + new string('x', 200));
        Change(repo, "other.bin", "two other.bin" + new string('x', 199));
        Change(repo, "text.txt", "dog\n");
        Change(repo, "staged.bin", "two");
        Git(repo, "add", "staged.bin");
        File.SetLastWriteTimeUtc(Path.Combine(repo, "staged.bin"), new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc)); // staged, and then only its date
        Change(repo, "both.bin", "two");
        Git(repo, "add", "both.bin");
        Change(repo, "both.bin", "three");
        Git(repo, "mv", "moved.bin", "sub dir/moved here.bin");
        File.SetLastWriteTimeUtc(Path.Combine(repo, "sub dir", "moved here.bin"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Agree();
        Assert.StartsWith("Uncommitted: 3 staged, 3 modified |", Says(repo));
        // taken out of LFS: git calls it modified until it's committed again
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.bin filter=lfs diff=lfs merge=lfs -text\nsame.bin !filter\n");
        Agree();
        Assert.StartsWith("Uncommitted: 3 staged, 5 modified |", Says(repo));
    }

    /// <summary>Git LFS may keep its files somewhere else, or they may be gone: what's in the project is compared all the same.</summary>
    [SkippableTheory]
    [InlineData("elsewhere")]
    [InlineData("elsewhere, cloned")]
    [InlineData("deleted")]
    public void GitLfsFilesAreComparedWhereverItKeepsThem(string store)
    {
        var elsewhere = Path.Combine(_root, "store");
        using var own = YourSettings("[filter \"lfs\"]\n\tclean = git-lfs clean -- %f\n\tsmudge = git-lfs smudge -- %f\n\tprocess = git-lfs filter-process\n\trequired = true\n" +
                                     (store == "deleted" ? "" : $"[lfs]\n\tstorage = {Slashes(elsewhere)}\n"));
        var repo = Repo("stored", commit: false);
        try { Git(repo, "lfs", "version"); }
        catch (Exception) { Skip.If(true, "Git LFS isn't installed"); }
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.bin filter=lfs diff=lfs merge=lfs -text\n");
        File.WriteAllText(Path.Combine(repo, "a.bin"), "cat\n");
        Commit(repo);
        if (store == "elsewhere, cloned")
        {
            Git(_root, "clone", "-q", repo, "clone");
            repo = Path.Combine(_root, "clone");
            Assert.Equal("cat\n", File.ReadAllText(Path.Combine(repo, "a.bin")));
        }
        var here = Path.Combine(repo, ".git", "lfs");
        if (store == "deleted") { Assert.True(Directory.Exists(here)); Directory.Move(here, elsewhere); }
        Assert.False(Directory.Exists(Path.Combine(here, "objects")));
        Change(repo, "a.bin", "cat\n"); // only its date
        Assert.Equal("Branch: main", Says(repo));
        Change(repo, "a.bin", "dog\n");
        Assert.Equal("Uncommitted: 1 modified |   a.bin | Branch: main", Says(repo));
    }

    /// <summary>Only ordinary files are opened to be compared, and never through a link.</summary>
    [SkippableFact]
    public void AnLfsFileIsntComparedThroughALink()
    {
        var repo = Repo("links");
        try { Git(repo, "lfs", "install", "--local"); }
        catch (Exception) { Skip.If(true, "Git LFS isn't installed"); }
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt filter=lfs\n");
        File.WriteAllText(Path.Combine(repo, "d", "b.txt"), "cat\n");
        Commit(repo);
        const string said = "d/b.txt\0filter\0lfs\0";
        var committed = Git(repo, "rev-parse", "HEAD:d/b.txt").Trim();
        int Same(string mode) => LfsFiles.Unchanged(repo, $"1 .M N... {mode} {mode} {mode} {committed} {committed} d/b.txt\0", _ => said, TimeSpan.FromSeconds(10))!.Count;
        Assert.Equal((1, 1, 0), (Same("100644"), Same("100755"), Same("120000")));
        Directory.Move(Path.Combine(repo, "d"), Path.Combine(_root, "real"));
        Link(Path.Combine(repo, "d"), Path.Combine(_root, "real"));
        Assert.Equal("cat\n", File.ReadAllText(Path.Combine(repo, "d", "b.txt")));
        Assert.Equal(0, Same("100644"));
        Directory.Delete(Path.Combine(repo, "d")); // the link only
    }

    /// <summary>A file that git calls modified and that can't be read here, or not in time.</summary>
    [Fact]
    public void AnLfsFileThatCantBeComparedIsLeftAsGitSays()
    {
        Directory.CreateDirectory(_root);
        const string output = "1 .M N... 100644 100644 100644 aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa a.bin\0";
        const string said = "a.bin\0filter\0lfs\0";
        Assert.Empty(LfsFiles.Unchanged(_root, output, _ => said, TimeSpan.FromSeconds(10))!); // not there
        File.WriteAllText(Path.Combine(_root, "a.bin"), "a");
        Assert.Empty(LfsFiles.Unchanged(_root, output, _ => said, TimeSpan.FromSeconds(10))!); // another
        Assert.Null(LfsFiles.Unchanged(_root, output, _ => said, TimeSpan.Zero)); // too late
        Assert.Null(LfsFiles.Unchanged(_root, output, _ => null, TimeSpan.FromSeconds(10)));
    }

    /// <summary>Thousands of changed files take many runs of git to ask about. Without one in LFS that ends soon, and with one the badge stays away rather than being wrong.</summary>
    [Fact]
    public void AskingAboutThousandsOfFilesEndsInTime()
    {
        Directory.CreateDirectory(_root);
        var output = string.Concat(Enumerable.Range(0, 20_000).Select(n => $"1 .M N... 100644 100644 100644 {new string('a', 40)} {new string('a', 40)} folder/with/a/long/name/{n}.txt\0"));
        (int Runs, int? Same) Ask(string filter, int each)
        {
            int runs = 0;
            var same = LfsFiles.Unchanged(_root, output, files => { runs++; Thread.Sleep(each); return string.Concat(files.Select(f => f + "\0filter\0" + filter + "\0")); }, TimeSpan.FromSeconds(4));
            return (runs, same?.Count);
        }
        var all = Ask("unspecified", 0);
        Assert.Equal((true, 0), (all.Runs > 20, all.Same));
        var slow = Ask("unspecified", 300);
        Assert.Equal((true, 0), (slow.Runs is > 1 and < 9, slow.Same));
        var lfs = Ask("lfs", 300);
        Assert.Equal((true, null), (lfs.Runs is > 1 and < 16, lfs.Same));
    }

    // ------------------------------------------------------------------ git starts nothing

    /// <summary>
    /// Whatever the check of the settings lets through: git is run here without it, in a project that names a program.
    /// Nothing starts, and there's no answer rather than one that may be wrong.
    /// </summary>
    [SkippableTheory]
    [InlineData("[filter \"x\"]\n\tclean = {0}\n")]
    [InlineData("[filter \"x\"]\n\tclean = {0}\n\trequired = true\n")]
    [InlineData("[filter \"x\"]\n\tprocess = {0}\n")]
    [InlineData("[filter \"x\"]\n\tclean = git --version\n")]
    public void GitCantStartAnotherProgram(string settings)
    {
        var repo = Repo("alone");
        Configure(repo, settings.Replace("{0}", Program("alone")));
        string[] args = { "--porcelain=v2", "-z" };
        Assert.Equal("", LaunchGuard.RunReadOnlyGit(GitExe!, repo, "status", args, TimeSpan.FromSeconds(20))!.StdOut); // nothing to start
        Change(repo);
        Assert.Null(LaunchGuard.RunReadOnlyGit(GitExe!, repo, "status", args, TimeSpan.FromSeconds(20)));
        Assert.Empty(Ran);
    }

    /// <summary>A filter in your own settings isn't started either: no badge while git would need it, and the usual one otherwise.</summary>
    [SkippableFact]
    public void AFilterOfYourOwnIsntStarted()
    {
        var repo = Repo("own");
        using (YourSettings($"[filter \"x\"]\n\tclean = {Program("own")}\n"))
        {
            File.WriteAllText(Path.Combine(repo, "new.md"), "x");
            Assert.Equal("Uncommitted: 1 untracked |   new.md | Branch: main", Says(repo));
            Change(repo);
            Assert.Equal("nothing", Says(repo));
        }
        Assert.Empty(Ran);
    }

    /// <summary>The git.exe on the PATH may be a small one that starts the real one.</summary>
    [SkippableFact]
    public void TheRealGitIsFound()
    {
        Skip.If(GitExe == null, "git isn't installed");
        var real = LaunchGuard.RealGit(GitExe!);
        Assert.NotNull(real);
        Assert.Equal(real, LaunchGuard.RealGit(real!));
        var small = Path.Combine(real!, "..", "..", "..", "cmd", "git.exe");
        if (File.Exists(small))
        {
            small = Path.GetFullPath(small);
            Assert.Equal(real, LaunchGuard.RealGit(small));
            Assert.Equal(0, LaunchGuard.RunReadOnlyGit(small, Repo("small"), "status", new[] { "-z" }, TimeSpan.FromSeconds(20))?.ExitCode);
        }
        Assert.Null(LaunchGuard.RealGit(Path.Combine(_root, "git.exe")));
    }

    /// <summary>One that comes first in the PATH and can't be used here, such as Cygwin's, doesn't hide the next one.</summary>
    [SkippableFact]
    public void TheFirstGitThatCanBeUsedIsTaken()
    {
        Skip.If(GitExe == null, "git isn't installed");
        Directory.CreateDirectory(_root);
        var other = Path.Combine(_root, "git.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), other); // it knows nothing of --exec-path
        var before = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", _root + ";" + before);
            Assert.Equal(other, Launcher.SearchPath("git.exe"));
            Assert.Equal(GitExe, LocalRepoUpdateSource.FindGit());
        }
        finally { Environment.SetEnvironmentVariable("PATH", before); }
    }

    [Fact]
    public void AProgramThatRunsAloneGetsItsArgumentsAndIsEndedInTime()
    {
        var shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        LoneProcess.Result Run(string script, int seconds) =>
            LoneProcess.Run(new ProcessStartInfo(shell) { WorkingDirectory = _root, ArgumentList = { "/d", "/c", script } }, TimeSpan.FromSeconds(seconds));
        var many = Run($"(for /L %i in (1,1,9000) do @(echo output&echo {new string('e', 150)} 1>&2))& exit 7", 60); // more errors than a pipe holds
        Assert.Equal((7, 9000 * 8, false), (many.ExitCode, many.StdOut.Length, many.WantedAnother));
        var began = Stopwatch.StartNew();
        var slow = Run("for /L %i in (0,0,1) do @rem", 2);
        Assert.Null(slow.ExitCode);
        Assert.True(began.Elapsed < TimeSpan.FromSeconds(20));
        Assert.Throws<ArgumentException>(() => { using var p = Process.GetProcessById(slow.ProcessId); if (p.HasExited) throw new ArgumentException(); });
        Assert.True(Run("whoami.exe", 60).WantedAnother);
    }

    /// <summary>
    /// Terminals that are opened during the checks may keep hold of what git writes into, for as long as they're open.
    /// Every badge is there all the same, and the log speaks of no time that was up.
    /// </summary>
    [SkippableFact]
    public void NoBadgeIsLostWhenTerminalsAreOpenedDuringTheChecks()
    {
        var folders = Enumerable.Range(0, 10).Select(n => Repo("project" + n)).ToList();
        LaunchGuard.LogDirOverride = Path.Combine(_root, "logs");
        try
        {
            for (int round = 0; round < 12; round++)
            {
                var cache = new GitStatusCache();
                int back = 0;
                using var all = new ManualResetEventSlim();
                cache.Updated += _ => { if (Interlocked.Increment(ref back) == folders.Count) all.Set(); };
                var opened = new List<Process>();
                try
                {
                    var opening = Task.Run(() =>
                    {
                        using (LaunchGuard.UserAction(LaunchGuard.OpenSnapshot))
                            for (int n = 0; n < 8; n++)
                                opened.Add(LaunchGuard.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true }, "test")!);
                    });
                    cache.Request(folders);
                    Assert.True(all.Wait(TimeSpan.FromSeconds(30))); // half of what the terminals stay open, so none was waited for
                    opening.GetAwaiter().GetResult();
                    Assert.Equal(folders, folders.Where(f => cache.Get(f) != null));
                }
                finally { foreach (var p in opened) { p.Kill(); p.Dispose(); } }
            }
            Assert.DoesNotContain("  TIMEOUT ", string.Concat(Directory.GetFiles(LaunchGuard.LogDir).Select(File.ReadAllText)));
        }
        finally { LaunchGuard.LogDirOverride = null; }
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "\"\"")]
    [InlineData("a b", "\"a b\"")]
    [InlineData(@"C:\a b\", @"""C:\a b\\""")]
    [InlineData(@"C:\a\", @"C:\a\")]
    [InlineData("a\"b", @"""a\""b""")]
    [InlineData(@"a\""b c", @"""a\\\""b c""")]
    public void ArgumentsAreWrittenAsProgramsReadThem(string argument, string written) => Assert.Equal(written, LoneProcess.Quoted(argument));

    [Theory]
    [InlineData("-z", "filter", "--", "a b.bin")]
    [InlineData("-z", "filter", "--")]
    [InlineData("-z", "filter", "--", "../a")]
    [InlineData("-z", "filter", "--", "C:/a")]
    [InlineData("-z", "filter", "--", "//server/a")]
    [InlineData("--stdin", "filter", "--", "a")]
    [InlineData("-z", "--all", "--", "a")]
    public void AttributesAreOnlyAskedForFilesInTheProject(params string[] args) =>
        Assert.Equal(args[^1] == "a b.bin", LaunchGuard.CheckReadOnlyGit(@"C:\git.exe", @"C:\a", "check-attr", args) == null);

    [SkippableFact]
    public void TheUsualSettingsOfAProjectDontStopTheCheck()
    {
        var repo = Repo("usual");
        Configure(repo, """
            # what git and other tools write
            [core]
            	autocrlf = input ; with a remark
            	hooksPath = .husky/_
            	sshCommand = ssh -i ~/.ssh/other
            	longpaths = true
            [user]
            	name = "Some One"
            [remote "origin"] # a remark
            	url = https://github.com/example-org/demo.git
            	fetch = +refs/heads/*:refs/remotes/origin/*
            [branch "main"]
            	remote = origin
            	merge = refs/heads/main
            	vscode-merge-base = origin/main
            [lfs]
            	repositoryformatversion = 0
            [lfs "https://github.com/example-org/demo.git/info/lfs"]
            	access = basic
            	locksverify = true
            [diff "docx"]
            	textconv = pandoc
            [alias]
            	st = status
            [some-tool "C:\\a\\"]
            	folder = C:\\b\\

            """);
        Git(repo, "config", "extensions.worktreeConfig", "true");
        Git(repo, "config", "--worktree", "core.sparseCheckout", "false");
        Change(repo);
        Assert.StartsWith("Uncommitted: 1 modified |   a.txt", Says(repo));
    }

    /// <summary>A project can tell git status to leave new files out. The badge counts them all the same.</summary>
    [SkippableFact]
    public void NewFilesAreCountedWhateverTheProjectSays()
    {
        var repo = Repo("quiet");
        Configure(repo, "[status]\n\tshowUntrackedFiles = no\n");
        File.WriteAllText(Path.Combine(repo, "new.txt"), "x");
        Assert.Equal("Uncommitted: 1 untracked |   new.txt | Branch: main", Says(repo));
    }

    // ------------------------------------------------------------------ settings that aren't followed

    /// <summary>The program does run when git is asked directly: without this the tests below would show nothing.</summary>
    [SkippableFact]
    public void TheTestProgramLeavesAMark()
    {
        var repo = Repo("control");
        Configure(repo, $"[filter \"x\"]\n\tclean = {Program("control")}\n");
        Change(repo);
        Git(repo, "status");
        Assert.Contains("control", Ran);
    }

    [SkippableTheory]
    [InlineData("[filter \"lfs\"] clean = {0}\n")]
    [InlineData("[user] [filter \"x\"] clean = {0}\n")]
    [InlineData("[user]\t[filter \"x\"]\n\tclean = {0}\n")]
    [InlineData("[filter.x]\n\tclean = {0}\n")]
    [InlineData("[Filter \"x\"]\n\tProcess = {0}\n")]
    [InlineData("[core] worktree = {1}\n")]
    [InlineData("[core]\n\teditor = x\\\n[user]\n\tworktree = {1}\n")]
    [InlineData("[core]\n\tattributesFile = {1}/file\n")]
    [InlineData("[diff]\n\torderFile = {1}/file\n")]
    [InlineData("[include]\n\tpath = {1}/file\n")]
    public void AProjectWithSettingsOutsideTheListGetsNoBadge(string settings)
    {
        var repo = Repo("settings", commit: false);
        if (settings.Contains("lfs")) File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt filter=lfs\n");
        Commit(repo);
        Directory.CreateDirectory(Path.Combine(_root, "elsewhere"));
        File.WriteAllText(Path.Combine(_root, "elsewhere", "file"), "");
        Configure(repo, settings.Replace("{0}", Program("filter")).Replace("{1}", Slashes(Path.Combine(_root, "elsewhere"))));
        Change(repo);
        var says = Says(repo);
        Assert.Empty(Ran);
        Assert.Equal("nothing", says);
    }

    [SkippableTheory]
    [InlineData("[lfs \"extension.x\"]\n\tclean = {0}\n\tsmudge = {0}\n\tpriority = 0\n")]
    [InlineData("[lfs]\n\tstorage = {1}\n")]
    public void GitLfsWithOtherThanItsUsualSettingsGetsNoBadge(string settings)
    {
        var repo = Repo("lfs");
        try { Git(repo, "lfs", "install", "--local"); }
        catch (Exception) { Skip.If(true, "Git LFS isn't installed"); }
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt filter=lfs\n");
        Commit(repo);
        var elsewhere = Path.Combine(_root, "elsewhere");
        Configure(repo, settings.Replace("{0}", $"sh {Slashes(Path.GetRelativePath(repo, _program))} lfs").Replace("{1}", Slashes(elsewhere)));
        Change(repo);
        var says = Says(repo);
        Assert.Empty(Ran);
        Assert.False(Directory.Exists(elsewhere));
        Assert.Equal("nothing", says);
    }

    private static void Link(string link, string to)
    {
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{to}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!) p.WaitForExit();
        Assert.True(Directory.Exists(link));
    }

    /// <summary>Only a whole repository is checked, and never one further out instead.</summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFolderWhoseOwnRepositoryIsntWholeGetsNoBadge(bool throughALink)
    {
        var outer = Repo("outer");
        Configure(outer, $"[filter \"x\"]\n\tclean = {Program("outer")}\n");
        Change(outer);
        var inner = Path.Combine(outer, "in");
        Directory.CreateDirectory(Path.Combine(inner, ".git"));
        if (throughALink)
        {
            var link = Path.Combine(_root, "link");
            Link(link, inner);
            inner = link;
        }
        var says = Says(inner);
        // git is told as well to look no further
        if (!throughALink) Assert.Equal(128, LaunchGuard.RunReadOnlyGit(GitExe!, inner, "status", new[] { "--porcelain=v2" }, TimeSpan.FromSeconds(20))?.ExitCode);
        Assert.Equal("it isn't a whole repository", GitRepo.UnsafeForStatus(inner));
        if (throughALink) Directory.Delete(inner); // the link only
        Assert.Empty(Ran);
        Assert.Equal("nothing", says);
    }

    /// <summary>The settings that are looked at are those that git uses, wherever the project keeps them.</summary>
    [SkippableTheory]
    [InlineData("commondir")]
    [InlineData("commondir file")]
    [InlineData("spaces")]
    [InlineData("space at the end")]
    [InlineData("bare")]
    [InlineData("bare, from a folder in it")]
    [InlineData("worktree")]
    public void TheSettingsLookedAtAreTheOnesGitUses(string layout)
    {
        var repo = Repo("layout");
        var git = Path.Combine(repo, ".git");
        var filter = $"[filter \"x\"]\n\tclean = {Program(layout)}\n";
        switch (layout)
        {
            case "commondir":
                var shared = Repo("shared");
                Configure(shared, filter);
                File.WriteAllText(Path.Combine(git, "commondir"), "../../shared/.git\n");
                break;
            case "spaces":
                Configure(repo, filter);
                Directory.Move(git, Path.Combine(repo, " real"));
                File.WriteAllText(git, "gitdir:  real\n");
                break;
            case "commondir file": // in the folder that .git leads to
                var other = Repo("other");
                Configure(other, filter);
                Directory.Move(git, Path.Combine(repo, "real"));
                File.WriteAllText(git, "gitdir: real\n");
                File.WriteAllText(Path.Combine(repo, "real", "commondir"), "../../other/.git\u00a0\n");
                Directory.Move(Path.Combine(other, ".git"), Path.Combine(other, ".git\u00a0"));
                Directory.CreateDirectory(Path.Combine(other, ".git"));
                break;
            case "space at the end":
                Directory.Move(git, Path.Combine(repo, "real"));
                Git(_root, "clone", "-q", "--bare", Path.Combine(repo, "real"), Path.Combine(repo, "real\u00a0"));
                File.AppendAllText(Path.Combine(repo, "real\u00a0", "config"), "[core]\n\tbare = false\n" + filter);
                File.Copy(Path.Combine(repo, "real", "index"), Path.Combine(repo, "real\u00a0", "index"));
                File.WriteAllText(git, "gitdir: real\u00a0\n");
                break;
            case "bare":
            case "bare, from a folder in it":
                Git(repo, "config", "core.worktree", Slashes(repo));
                Configure(repo, filter);
                foreach (var entry in Directory.GetFileSystemEntries(git)) Directory.Move(entry, Path.Combine(repo, Path.GetFileName(entry)));
                break;
            case "worktree":
                Git(repo, "config", "extensions.worktreeConfig", "true");
                File.WriteAllText(Path.Combine(git, "config.worktree"), filter);
                break;
        }
        Change(repo);
        var says = Says(layout == "bare, from a folder in it" ? Path.Combine(repo, "d") : repo);
        Assert.Empty(Ran);
        // why it was left out: git isn't even asked
        Assert.Equal(layout.StartsWith("bare") ? "it isn't a whole repository" : layout.StartsWith("space") || layout == "commondir file" ? "the git folder isn't local" : "it defines a filter", GitRepo.UnsafeForStatus(repo));
        Assert.Equal("nothing", says);
        Git(layout == "bare, from a folder in it" ? Path.Combine(repo, "d") : repo, "status"); // git by itself does run it
        Assert.NotEmpty(Ran);
    }

    /// <summary>A folder that's a git folder itself, with files somewhere else, isn't a project: git is told so as well.</summary>
    [SkippableFact]
    public void AGitFolderByItselfIsntAsked()
    {
        var repo = Repo("itself");
        var git = Path.Combine(repo, ".git");
        Git(repo, "config", "core.worktree", Slashes(repo));
        Assert.Equal(0, LaunchGuard.RunReadOnlyGit(GitExe!, repo, "status", new[] { "--porcelain=v2" }, TimeSpan.FromSeconds(20))?.ExitCode);
        foreach (var entry in Directory.GetFileSystemEntries(git)) Directory.Move(entry, Path.Combine(repo, Path.GetFileName(entry)));
        Assert.Equal(128, LaunchGuard.RunReadOnlyGit(GitExe!, repo, "status", new[] { "--porcelain=v2" }, TimeSpan.FromSeconds(20))?.ExitCode);
    }

    [Theory]
    [InlineData("files", null)]
    [InlineData("reftable", null)]
    [InlineData("other", "extensions.refstorage is set")]
    [InlineData("files://C:/elsewhere", "extensions.refstorage is set")]
    public void BranchesAreOnlyKeptInAWayThatsKnown(string storage, string? why) =>
        Assert.Equal(why, GitRepo.UnsafeConfig($"[core]\n\trepositoryformatversion = 1\n[extensions]\n\trefStorage = {storage}\n"));

    /// <summary>What a partly cloned repository doesn't have isn't fetched: not for the badge, nor for the version check.</summary>
    [SkippableFact]
    public void NothingIsFetched()
    {
        var from = Repo("from");
        var lines = string.Concat(Enumerable.Range(1, 400).Select(n => n + "\n"));
        File.WriteAllText(Path.Combine(from, "long.txt"), lines);
        Commit(from);
        File.WriteAllText(Path.Combine(from, "d", "b.txt"), "x");
        Commit(from);
        Git(from, "config", "uploadpack.allowFilter", "true");
        Git(from, "config", "uploadpack.allowAnySHA1InWant", "true");
        var upload = Path.Combine(_root, "upload.sh");
        File.WriteAllText(upload, $"#!/bin/sh\necho fetch >> '{Slashes(_ran)}'\nexec git-upload-pack \"$@\"\n");
        foreach (var filter in new[] { "blob:none", "tree:0" })
        {
            var name = filter[..4];
            Git(_root, "clone", "-q", "--no-checkout", "--filter=" + filter, "file:///" + Slashes(from), name);
            var partly = Path.Combine(_root, name);
            void Watch() => Git(partly, "config", "remote.origin.uploadpack", $"sh '{Slashes(upload)}'");
            if (name == "blob")
            {
                Git(partly, "read-tree", "HEAD");
                Git(partly, "rm", "-q", "--cached", "long.txt");
                File.WriteAllText(Path.Combine(partly, "longer.txt"), lines + "401\n");
                Git(partly, "add", "longer.txt");
                Watch();
                Assert.Equal("nothing", Says(partly));
                Assert.NotNull(LaunchGuard.RunReadOnlyGit(GitExe!, partly, "status", new[] { "--porcelain=v2" }, TimeSpan.FromSeconds(20))); // it didn't even want to
            }
            else
            {
                var first = Git(partly, "rev-parse", "HEAD~1").Trim();
                Watch();
                Assert.NotNull(LaunchGuard.RunReadOnlyGit(GitExe!, partly, "rev-list", new[] { "--count", first + "..HEAD", "--", "d" }, TimeSpan.FromSeconds(20)));
            }
            Assert.Empty(Ran);
        }
    }

    /// <summary>
    /// Every setting of git's that names a program, except the ones that keep the check from running at all, and every
    /// hook: none of them starts anything here, whatever state the project is in.
    /// </summary>
    [SkippableFact]
    public void NoProgramThatAProjectNamesIsStarted()
    {
        var repo = Repo("programs");
        Git(repo, "submodule", "--quiet", "add", Slashes(Repo("part")), "part");
        Git(repo, "commit", "-q", "-m", "part");
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt diff=y merge=y\n");
        Commit(repo);
        Git(repo, "mv", "d/b.txt", "d/c.txt");
        File.AppendAllText(Path.Combine(repo, "d", "c.txt"), "five\n");
        Change(repo, "d/new.txt");
        Change(repo, "a.txt", "a\n"); // only its date: git would like to write that down

        File.AppendAllText(Path.Combine(repo, ".git", "modules", "part", "config"), $"[filter \"x\"]\n\tclean = {Program("submodule")}\n");
        Change(Path.Combine(repo, "part"));
        Assert.Empty(Ran);

        var hooks = Path.Combine(_root, "hooks");
        Directory.CreateDirectory(hooks);
        var names = Directory.GetFiles(Path.Combine(repo, ".git", "hooks")).Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Concat(new[] { "post-index-change", "reference-transaction", "post-checkout", "pre-auto-gc", "fsmonitor-watchman", "query-watchman" }).Distinct();
        foreach (var hook in names) File.WriteAllText(Path.Combine(hooks, hook), $"#!/bin/sh\necho hook >> '{Slashes(_ran)}'\n");
        string P(string key) => $"\t{key} = {Program(key)}\n";
        Configure(repo, $"[core]\n\thooksPath = {Slashes(hooks)}\n" + P("editor") + P("pager") + P("sshCommand") + P("fsmonitor") +
                        "[diff]\n" + P("external") + "[diff \"y\"]\n" + P("command") + P("textconv") + "[merge \"y\"]\n" + P("driver") +
                        "[pager]\n" + P("status") + P("rev-list") + "[alias]\n" + $"\tstatus = !sh '{_program}' alias\n" +
                        "[hook \"h\"]\n" + P("command") + "\tevent = post-index-change\n" +
                        "[remote \"origin\"]\n\turl = ext::sh\n" + P("uploadpack") + P("receivepack") + P("vcs") +
                        "[branch \"main\"]\n\tremote = origin\n\tmerge = refs/heads/main\n" +
                        "[credential]\n" + P("helper") + "[gpg]\n" + P("program") + "[log]\n\tshowSignature = true\n" +
                        "[status]\n\tsubmoduleSummary = true\n[submodule \"part\"]\n" + $"\tupdate = !sh '{_program}' update\n" +
                        "[interactive]\n" + P("diffFilter") + "[sequence]\n" + P("editor") + "[gc]\n" + P("recentObjectsHook"));
        Assert.StartsWith("Uncommitted: ", Says(repo));
        Assert.Empty(Ran);
        Git(repo, "status"); // git by itself does run some of them here
        Assert.NotEmpty(Ran);
    }

    /// <summary>What Stowdeck was started with says nothing about a project.</summary>
    [SkippableFact]
    public void VariablesStowdeckWasStartedWithArentPassedOn()
    {
        var repo = Repo("variables");
        Change(repo);
        var set = new Dictionary<string, string>
        {
            ["GIT_CONFIG_COUNT"] = "1", ["GIT_CONFIG_KEY_0"] = "filter.x.clean", ["GIT_CONFIG_VALUE_0"] = $"sh '{_program}' variable",
            ["GIT_OBJECT_DIRECTORY"] = Path.Combine(_root, "none"), ["GIT_COMMON_DIR"] = Path.Combine(_root, "none"),
        };
        string says;
        foreach (var (name, value) in set) Environment.SetEnvironmentVariable(name, value);
        try { says = Says(repo); }
        finally { foreach (var name in set.Keys) Environment.SetEnvironmentVariable(name, null); }
        Assert.Empty(Ran);
        Assert.Equal("Uncommitted: 1 modified |   a.txt | Branch: main", says);
    }
}
