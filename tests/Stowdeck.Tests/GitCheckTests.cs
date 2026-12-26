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
        Change(repo, "a.bin", "dog\n");
        Assert.Equal("Uncommitted: 1 modified |   a.bin | Branch: main", Says(repo));
    }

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
            using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{inner}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!) p.WaitForExit();
            Assert.True(Directory.Exists(link));
            inner = link;
        }
        var says = Says(inner);
        // git is told as well to look no further
        if (!throughALink) LaunchGuard.RunReadOnlyGit(GitExe!, inner, "status", new[] { "--porcelain=v2" }, TimeSpan.FromSeconds(20));
        else Directory.Delete(inner); // the link only
        Assert.Empty(Ran);
        Assert.Equal("nothing", says);
    }

    /// <summary>The settings that are looked at are those that git uses, wherever the project keeps them.</summary>
    [SkippableTheory]
    [InlineData("commondir")]
    [InlineData("spaces")]
    [InlineData("bare")]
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
            case "bare":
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
        var says = Says(repo);
        Assert.Empty(Ran);
        Assert.Equal("nothing", says);
    }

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
                Says(partly);
            }
            else
            {
                var first = Git(partly, "rev-parse", "HEAD~1").Trim();
                Watch();
                LaunchGuard.RunReadOnlyGit(GitExe!, partly, "rev-list", new[] { "--count", first + "..HEAD", "--", "d" }, TimeSpan.FromSeconds(20));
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
