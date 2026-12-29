using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Stowdeck.Services;

/// <summary>
/// Read-only facts about a project's git repository: where it is and its remotes (read straight from the git config
/// file, no git process), the GitHub page for the Tools menu, and its status for the "uncommitted changes" badge.
/// </summary>
public static class GitRepo
{
    /// <summary>
    /// The repository root for a folder (the folder or the nearest parent with .git), or null. Network folders are
    /// skipped, and so are a drive root and the user profile folder as roots: a .git there is usually a dotfiles
    /// repository, whose changes have nothing to do with the project.
    /// </summary>
    public static string? FindRoot(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !IsLocal(dir)) return null;
        try
        {
            if (!Path.IsPathFullyQualified(dir)) return null;
            var profile = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            var current = new DirectoryInfo(dir);
            for (int i = 0; current != null && i < 64; i++, current = current.Parent)
            {
                var dotGit = Path.Combine(current.FullName, ".git");
                if (!Directory.Exists(dotGit) && !File.Exists(dotGit)) continue;
                if (current.Parent == null || string.Equals(Path.TrimEndingDirectorySeparator(current.FullName), profile, StringComparison.OrdinalIgnoreCase))
                    return null;
                return current.FullName;
            }
        }
        catch (Exception) { }
        return null;
    }

    /// <summary>A fully qualified local path, with its drive letter: not a network share or device path (\\server, \\?\, //).</summary>
    internal static bool IsLocal(string path)
    {
        try
        {
            return path.Length > 2 && path[1] == ':' && Path.IsPathFullyQualified(path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The repository's git folder: root\.git, or for a worktree (.git is a file) the folder it points to, and its
    /// shared folder (commondir). Null unless every one of those is a local path: a crafted .git file pointing at
    /// \\server\share would otherwise make Stowdeck, or git, connect to that share in the background.
    /// </summary>
    internal static (string GitDir, string CommonDir)? GitDirs(string root)
    {
        try
        {
            var dotGit = Path.Combine(root, ".git");
            var gitDir = Directory.Exists(dotGit) ? dotGit : NamedIn(dotGit, "gitdir: ", root);
            if (gitDir == null) return null;
            var commonFile = Path.Combine(gitDir, "commondir");
            var common = File.Exists(commonFile) ? NamedIn(commonFile, "", gitDir) : gitDir;
            return common == null ? null : (gitDir, common);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The folder that a small file of git's names, taken letter for letter as git does. Null unless it's a local path.</summary>
    private static string? NamedIn(string file, string prefix, string from)
    {
        if (!File.Exists(file) || new FileInfo(file).Length > 4096) return null;
        var text = Read(file).TrimEnd('\r', '\n');
        if (!text.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var path = text[prefix.Length..];
        if (path != path.Trim() || path.Any(c => char.IsControl(c) || c == '\uFFFD') || !IsLocalOrRelative(path)) return null;
        var full = Path.GetFullPath(Path.Combine(from, path));
        bool sameDrive = string.Equals(Path.GetPathRoot(full), Path.GetPathRoot(Path.GetFullPath(from)), StringComparison.OrdinalIgnoreCase);
        return IsLocal(full) && (sameDrive || !IsNetworkDrive(full)) ? full : null;
    }

    /// <summary>A small file's text, byte for byte as git reads it (File.ReadAllText drops a mark at the start).</summary>
    private static string Read(string file) => Encoding.UTF8.GetString(File.ReadAllBytes(file));

    /// <summary>Whether a path's drive letter stands for a folder on another computer. (Replaced in tests.)</summary>
    internal static Func<string, bool> IsNetworkDrive = path => new DriveInfo(path).DriveType == DriveType.Network;

    /// <summary>A local full path, or a relative one (no network path, and no drive-relative "C:x", "\x" or stream ':').</summary>
    private static bool IsLocalOrRelative(string p)
    {
        if (p.Length == 0 || p.StartsWith(@"\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal)) return false;
        return Path.IsPathFullyQualified(p) ? IsLocal(p) : !p.Contains(':') && !Path.IsPathRooted(p);
    }

    /// <summary>The repository's config file: .git\config, or for a worktree the shared one. Null if it isn't local.</summary>
    internal static string? ConfigPath(string root) => GitDirs(root) is { } d ? Path.Combine(d.CommonDir, "config") : null;

    /// <summary>
    /// Why git status shouldn't run in this repository in the background, or null. Git follows a repository's own
    /// config, which can name commands to run (filters) and files elsewhere. So it only runs in a whole repository
    /// whose config is written the way git writes it and, in the sections git status uses, holds nothing but the
    /// settings in <see cref="Allowed"/>. Any other simply gets no badge. Git LFS's standard filter is allowed (and not used: see <see cref="LfsFiles"/>).
    /// </summary>
    internal static string? UnsafeForStatus(string root)
    {
        if (GitDirs(root) is not { } dirs) return "the git folder isn't local";
        try
        {
            if (File.Exists(Path.Combine(dirs.CommonDir, "objects", "info", "alternates"))) return "object alternates";
            // (where git finds none here, it looks for one further out)
            if (!Directory.Exists(Path.Combine(dirs.CommonDir, "objects")) || !Directory.Exists(Path.Combine(dirs.CommonDir, "refs")) ||
                !Head.IsMatch(Read(Path.Combine(dirs.GitDir, "HEAD"))))
                return "it isn't a whole repository";
            foreach (var config in new[] { Path.Combine(dirs.CommonDir, "config"), Path.Combine(dirs.GitDir, "config.worktree") })
            {
                if (!File.Exists(config)) continue;
                if (new FileInfo(config).Length > 1024 * 1024) return "config too big to check";
                if (UnsafeConfig(Read(config)) is { } why) return why;
            }
            return null;
        }
        catch (Exception)
        {
            return "config unreadable";
        }
    }

    private static readonly Regex Head = new(@"\A(ref: refs/|[0-9a-f]{40})", RegexOptions.CultureInvariant);

    /// <summary>
    /// What a repository's config may hold in the sections git status uses. Other sections are for other git commands
    /// and other tools. The few settings here that name a program are for commands Stowdeck never runs, or are switched
    /// off when it runs git (see <see cref="LaunchGuard.RunReadOnlyGit"/>).
    /// </summary>
    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
    {
        ["core"] = ("abbrev autocrlf bare bigfilethreshold checkstat commentchar commentstring commitgraph compression deltabasecachelimit editor eol " +
                    "filemode fscache fsmonitor fsync fsyncmethod fsyncobjectfiles hidedotfiles hookspath ignorecase ignorestat logallrefupdates longpaths " +
                    "loosecompression multipackindex notesref packedgitlimit packedgitwindowsize pager precomposeunicode preloadindex protecthfs protectntfs " +
                    "quotepath repositoryformatversion safecrlf sharedrepository sparsecheckout sparsecheckoutcone splitindex sshcommand symlinks trustctime " +
                    "untrackedcache usereplacerefs warnambiguousrefs whitespace").Split(' '),
        ["extensions"] = "compatobjectformat noop objectformat partialclone preciousobjects refstorage relativeworktrees worktreeconfig".Split(' '),
        ["diff"] = ("algorithm autorefreshindex binary cachetextconv colormoved colormovedws command context dstprefix external guitool ignoresubmodules " +
                    "indentheuristic interhunkcontext mnemonicprefix noprefix relative renamelimit renames srcprefix statgraphwidth statnamewidth submodule " +
                    "suppressblankempty textconv tool trustexitcode wordregex wserrorhighlight xfuncname").Split(' '),
        ["filter"] = "clean process required smudge".Split(' '),
        ["lfs"] = ("access activitytimeout allowincompletepush batch concurrenttransfers dialtimeout fetchexclude fetchinclude fetchrecentalways " +
                   "fetchrecentcommitsdays fetchrecentrefsdays fetchrecentremoterefs keepalive locksverify pruneoffsetdays pushurl " +
                   "repositoryformatversion setlockablereadonly skipdownloaderrors tlstimeout url").Split(' '),
    };

    private static readonly HashSet<string> LfsFilterValues = new(StringComparer.Ordinal)
        { "git-lfs clean -- %f", "git-lfs smudge -- %f", "git-lfs filter-process" };

    // A section's name, or one setting, alone on its line: how git writes them.
    private static readonly Regex Section = new(@"\A\[([A-Za-z0-9-]+)(?:[ \t]+""((?:[^""\\]|\\.)*)"")?\][ \t]*(?:[#;].*)?\z", RegexOptions.CultureInvariant);
    private static readonly Regex Setting = new(@"\A([A-Za-z][A-Za-z0-9-]*)[ \t]*(?:=(.*))?\z", RegexOptions.CultureInvariant);

    internal static string? UnsafeConfig(string configText)
    {
        string section = "", name = "";
        foreach (var raw in configText.Split('\n'))
        {
            var line = raw.Trim(' ', '\t', '\r', '\uFEFF');
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (Section.Match(line) is { Success: true } s)
            {
                (section, name) = (s.Groups[1].Value.ToLowerInvariant(), s.Groups[2].Value);
                if (section is "include" or "includeif") return "it includes other config files";
                if (section == "filter" && name != "lfs") return "it defines a filter";
                continue;
            }
            // (an odd number of \ at the end: the next line belongs to this one)
            if (Setting.Match(line) is not { Success: true } m || (line.Length - line.TrimEnd('\\').Length) % 2 != 0)
                return "its config isn't written the usual way";
            var key = m.Groups[1].Value.ToLowerInvariant();
            var value = m.Groups[2].Value.Trim(' ', '\t').Trim('"');
            if (section == "filter" && key != "required" && !LfsFilterValues.Contains(value)) return "its LFS filter isn't the standard one";
            if (Allowed.TryGetValue(section, out var allowed) && !allowed.Contains(key) || key == "refstorage" && value is not ("files" or "reftable"))
                return $"{section}.{key} is set";
        }
        return null;
    }

    /// <summary>The remotes (name, url) in a git config file's text.</summary>
    internal static List<(string Name, string Url)> ParseRemotes(string configText)
    {
        var list = new List<(string, string)>();
        string? remote = null;
        foreach (var raw in configText.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                var m = Regex.Match(line, @"^\[\s*remote\s+""([^""]+)""\s*\]");
                remote = m.Success ? m.Groups[1].Value : null;
                continue;
            }
            if (remote == null) continue;
            var kv = Regex.Match(line, @"^url\s*=\s*(.+)$", RegexOptions.IgnoreCase);
            if (kv.Success) list.Add((remote, kv.Groups[1].Value.Trim().Trim('"')));
        }
        return list;
    }

    public static List<(string Name, string Url)> Remotes(string root)
    {
        try
        {
            var config = ConfigPath(root);
            if (config == null || !File.Exists(config) || new FileInfo(config).Length > 1024 * 1024) return new();
            return ParseRemotes(File.ReadAllText(config));
        }
        catch (Exception)
        {
            return new();
        }
    }

    // Only the scheme and host ignore case (written out, not IgnoreCase: that would let [A-Za-z] match the Kelvin sign).
    private static readonly Regex GitHubRemote = new(
        @"^(?:(?:[Hh][Tt][Tt][Pp][Ss]?|[Ss][Ss][Hh]|[Gg][Ii][Tt])://(?:[^@/\s]+@)?[Gg][Ii][Tt][Hh][Uu][Bb]\.[Cc][Oo][Mm](?::[0-9]{1,5})?/|git@[Gg][Ii][Tt][Hh][Uu][Bb]\.[Cc][Oo][Mm]:)" +
        @"(?<owner>[A-Za-z0-9](?:[A-Za-z0-9-]{0,38}))/(?<repo>[A-Za-z0-9._-]{1,100}?)(?:\.git)?/?$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The https://github.com/owner/repo page for a remote URL (https, ssh or git@ form), or null if it isn't a
    /// github.com repository. Owner and repository are limited to GitHub's own characters, so the page address can't
    /// carry anything else (and any user name or token in the remote is dropped).
    /// </summary>
    public static string? GitHubPage(string? remoteUrl)
    {
        if (remoteUrl == null) return null;
        var m = GitHubRemote.Match(remoteUrl.Trim());
        if (!m.Success) return null;
        var repo = m.Groups["repo"].Value;
        if (repo is "." or "..") return null;
        return "https://github.com/" + m.Groups["owner"].Value + "/" + repo;
    }

    /// <summary>The GitHub page of a folder's repository (origin first), or null.</summary>
    public static string? GitHubPageFor(string dir)
    {
        if (FindRoot(dir) is not { } root) return null;
        var remotes = Remotes(root);
        return remotes.OrderBy(r => r.Name == "origin" ? 0 : 1).Select(r => GitHubPage(r.Url)).FirstOrDefault(u => u != null);
    }
}

/// <summary>A repository's state for the badge: what's uncommitted and what isn't pushed.</summary>
public sealed record GitState(
    string? Branch, string? Upstream, int Ahead, int Behind, bool NoUpstream,
    int Staged, int Modified, int Untracked, int Conflicts, IReadOnlyList<string> Paths, DateTime CheckedAt)
{
    public bool Uncommitted => Staged + Modified + Untracked + Conflicts > 0;
    public bool Unpushed => Ahead > 0 || NoUpstream;
    public bool HasWork => Uncommitted || Unpushed;

    /// <summary>What the lists say under the folder: everything that's true.</summary>
    public string BadgeText => Uncommitted && Unpushed ? "± uncommitted, unpushed" : Uncommitted ? "± uncommitted" : Unpushed ? "± unpushed" : "";

    /// <summary>The hover text: counts, a few file names and the push state.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        if (Uncommitted)
        {
            var parts = new List<string>();
            if (Staged > 0) parts.Add($"{Staged} staged");
            if (Modified > 0) parts.Add($"{Modified} modified");
            if (Untracked > 0) parts.Add($"{Untracked} untracked");
            if (Conflicts > 0) parts.Add($"{Conflicts} with conflicts");
            sb.Append("Uncommitted: ").AppendJoin(", ", parts);
            foreach (var p in Paths) sb.Append("\n  ").Append(p);
            int total = Staged + Modified + Untracked + Conflicts;
            if (total > Paths.Count && Paths.Count > 0) sb.Append("\n  … and ").Append(total - Paths.Count).Append(" more");
        }
        if (Ahead > 0)
            sb.Append(sb.Length > 0 ? "\n" : "").Append($"Unpushed: {Ahead} commit{(Ahead == 1 ? "" : "s")} ahead of {Upstream}");
        else if (NoUpstream)
            sb.Append(sb.Length > 0 ? "\n" : "").Append($"Unpushed: branch {Branch} has no upstream branch");
        if (Branch != null) sb.Append("\nBranch: ").Append(Branch).Append(Behind > 0 ? $" ({Behind} behind {Upstream})" : "");
        sb.Append($"\nChecked at {CheckedAt.ToLocalTime():HH:mm:ss}");
        return sb.ToString();
    }

    /// <summary>
    /// Parses <c>git status --porcelain=v2 --branch -z</c>. A branch without an upstream counts as unpushed only when the
    /// repository has a remote to push to and the branch has commits.
    /// </summary>
    /// <param name="unchanged">Files that git calls modified and that aren't (see <see cref="LfsFiles"/>).</param>
    public static GitState Parse(string output, bool hasRemote, DateTime checkedAt, IReadOnlySet<string>? unchanged = null)
    {
        string? oid = null, head = null, upstream = null;
        int ahead = 0, behind = 0, staged = 0, modified = 0, untracked = 0, conflicts = 0;
        var paths = new List<string>();
        var records = output.Split('\0');
        for (int i = 0; i < records.Length; i++)
        {
            var r = records[i];
            if (r.Length < 2) continue;
            if (r.StartsWith("# ", StringComparison.Ordinal))
            {
                var parts = r.Split(' ', 3);
                if (parts.Length < 3) continue;
                switch (parts[1])
                {
                    case "branch.oid": oid = parts[2]; break;
                    case "branch.head": head = parts[2]; break;
                    case "branch.upstream": upstream = parts[2]; break;
                    case "branch.ab":
                        var ab = parts[2].Split(' ');
                        if (ab.Length == 2)
                        {
                            int.TryParse(ab[0].TrimStart('+'), out ahead);
                            int.TryParse(ab[1].TrimStart('-'), out behind);
                        }
                        break;
                }
                continue;
            }
            string? path = null;
            switch (r[0])
            {
                case '1':
                case '2':
                {
                    var f = r.Split(' ', r[0] == '1' ? 9 : 10);
                    if (f.Length < (r[0] == '1' ? 9 : 10)) continue;
                    bool isStaged = f[1][0] != '.', isModified = f[1].Length > 1 && f[1][1] != '.' && unchanged?.Contains(f[^1]) != true;
                    if (isStaged) staged++;
                    if (isModified) modified++;
                    if (isStaged || isModified) path = f[^1];
                    if (r[0] == '2') i++; // a rename or copy is followed by its original path
                    break;
                }
                case 'u':
                {
                    var f = r.Split(' ', 11);
                    if (f.Length < 11) continue;
                    conflicts++;
                    path = f[^1];
                    break;
                }
                case '?':
                    untracked++;
                    path = r[2..];
                    break;
            }
            if (path != null && paths.Count < 8) paths.Add(path);
        }
        var branch = head is null or "(detached)" ? null : head;
        bool noUpstream = upstream == null && branch != null && hasRemote && oid != null && oid != "(initial)";
        return new GitState(head, upstream, ahead, behind, noUpstream, staged, modified, untracked, conflicts, paths, checkedAt);
    }
}

/// <summary>
/// Whether files kept in Git LFS changed. What's committed of such a file is a few lines with its hash and size, and
/// git compares it by starting git-lfs, which it can't here. So git status calls every one with another date
/// modified, and those are compared here.
/// </summary>
internal static class LfsFiles
{
    /// <summary>
    /// How long git is asked, run after run, which of thousands of changed files are in LFS. If none was until then, the
    /// project doesn't use it, most likely, and the rest counts as git says.
    /// </summary>
    internal static readonly TimeSpan Asking = TimeSpan.FromSeconds(2);

    /// <summary>The files in git status's output that git calls modified and that are as they were committed. Null if that couldn't be found out in time.</summary>
    /// <param name="attributes">Runs git check-attr for these files; null if it failed.</param>
    internal static IReadOnlySet<string>? Unchanged(string root, string output, Func<IReadOnlyList<string>, string?> attributes, TimeSpan timeout)
    {
        var began = Stopwatch.GetTimestamp();
        var modified = Modified(output);
        var same = new HashSet<string>(StringComparer.Ordinal);
        bool any = false;
        var paths = modified.Keys.ToList();
        for (int from = 0, to; from < paths.Count; from = to)
        {
            var taken = Stopwatch.GetElapsedTime(began);
            if (from > 0 && !any && taken > Asking) return same;
            if (from > 0 && taken > timeout) return null;
            int length = paths[from].Length;
            for (to = from + 1; to < paths.Count && (length += paths[to].Length + 3) < 20_000; to++) { } // a command line takes 32,000 letters
            if (attributes(paths.GetRange(from, to - from)) is not { } said) return null;
            var parts = said.Split('\0'); // path, "filter", value
            for (int i = 0; i + 2 < parts.Length; i += 3)
            {
                if (parts[i + 2] != "lfs" || !modified.TryGetValue(parts[i], out var committed)) continue;
                any = true;
                if (Pointer(root, parts[i], committed.Length, () => Stopwatch.GetElapsedTime(began) > timeout, out bool late) == committed) same.Add(parts[i]);
                if (late) return null;
            }
        }
        return same;
    }

    /// <summary>The ordinary files that git calls modified (their contents, not their kind), with the hash of what's committed or staged.</summary>
    private static Dictionary<string, string> Modified(string output)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var records = output.Split('\0');
        for (int i = 0; i < records.Length; i++)
        {
            bool renamed = records[i].StartsWith("2 ", StringComparison.Ordinal);
            if (!renamed && !records[i].StartsWith("1 ", StringComparison.Ordinal)) continue;
            var f = records[i].Split(' ', renamed ? 10 : 9); // 1 XY sub mH mI mW hH hI path
            if (renamed) i++;
            if (f.Length == (renamed ? 10 : 9) && f[1].Length == 2 && f[1][1] == 'M' && f[4] == f[5] && f[5].StartsWith("100", StringComparison.Ordinal)) found[f[^1]] = f[7];
        }
        return found;
    }

    /// <summary>The hash git gives to what LFS commits for this file, or null. A link is never followed, neither the file itself nor a folder on the way.</summary>
    private static string? Pointer(string root, string path, int hashLength, Func<bool> isLate, out bool late)
    {
        late = false;
        try
        {
            var file = Path.GetFullPath(Path.Combine(root, path));
            if (new FileInfo(file).LinkTarget != null) return null;
            for (var dir = Path.GetDirectoryName(file); dir?.Length > root.Length; dir = Path.GetDirectoryName(dir))
                if (new DirectoryInfo(dir).LinkTarget != null) return null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            long size = 0;
            for (int n; (n = stream.Read(buffer)) > 0; size += n)
            {
                sha.AppendData(buffer, 0, n);
                if (late = isLate()) return null;
            }
            var pointer = $"version https://git-lfs.github.com/spec/v1\noid sha256:{Convert.ToHexStringLower(sha.GetHashAndReset())}\nsize {size}\n";
            var blob = Encoding.ASCII.GetBytes($"blob {pointer.Length}\0{pointer}");
            return Convert.ToHexStringLower(hashLength == 64 ? SHA256.HashData(blob) : SHA1.HashData(blob));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null; // as git said, then
        }
    }
}

/// <summary>
/// The badge's background checks: git status per project folder, at most two at a time, each result kept for a minute
/// (ten minutes when there's no result: not a repository, skipped as unsafe, timed out or failed).
/// Nothing here ever runs on the UI thread, and a slow or failing repository just has no badge.
/// </summary>
public sealed class GitStatusCache
{
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(60);
    /// <summary>Not a repository, skipped, timed out or failed: looked at again only after this long.</summary>
    public static readonly TimeSpan RetryNoState = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly string[] StatusArgs = { "--porcelain=v2", "--branch", "-z", "--ignore-submodules=all", "--untracked-files=normal" };

    private sealed record Entry(GitState? State, DateTime CheckedAt);

    private readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(2);
    private readonly Func<string, GitState?> _query;
    private readonly Func<DateTime> _now;

    /// <summary>Raised (on a background thread) with the folder whose state was just checked.</summary>
    public event Action<string>? Updated;

    public GitStatusCache() : this(Query, () => DateTime.UtcNow) { }

    internal GitStatusCache(Func<string, GitState?> query, Func<DateTime> now)
    {
        _query = query;
        _now = now;
    }

    /// <summary>The last known state for a folder (null: not a repo, not checked yet, or the check failed).</summary>
    public GitState? Get(string? folder) => folder != null && _cache.TryGetValue(Key(folder), out var e) ? e.State : null;

    /// <summary>Checks, in the background, each folder whose result is missing or older than a minute.</summary>
    public void Request(IEnumerable<string?> folders)
    {
        foreach (var folder in folders.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => Key(f!)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_cache.TryGetValue(folder, out var e) && _now() - e.CheckedAt < (e.State == null ? RetryNoState : Fresh)) continue;
            if (!_pending.TryAdd(folder, 0)) continue;
            _ = Task.Run(async () =>
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                GitState? state = null;
                try
                {
                    using (LaunchGuard.Background()) state = _query(folder);
                }
                catch (Exception) { }
                finally
                {
                    _gate.Release();
                }
                _cache[folder] = new Entry(state, _now());
                _pending.TryRemove(folder, out _);
                try { Updated?.Invoke(folder); } catch (Exception) { }
            });
        }
    }

    internal static string Key(string folder) => folder.TrimEnd('\\', '/');

    private static string? _git;

    /// <summary>git status for the folder's repository, or null if it isn't one, git isn't installed, or it fails.</summary>
    internal static GitState? Query(string folder)
    {
        if (GitRepo.FindRoot(folder) is not { } root) return null;
        if (GitRepo.UnsafeForStatus(root) is { } why)
        {
            LaunchGuard.LogEvent("GITSKIP", $"repo={root}  reason={why} (no uncommitted changes badge for it)");
            return null;
        }
        if (_git is { } last && LaunchGuard.RealGit(last) == null) _git = null; // uninstalled or moved since
        if ((_git ??= LocalRepoUpdateSource.FindGit()) is not { } git) return null;
        string? Ask(string command, IReadOnlyList<string> args) =>
            LaunchGuard.RunReadOnlyGit(git, root, command, args, Limit, logRoutine: false) is { ExitCode: 0, TimedOut: false } r ? r.StdOut : null;
        if (Ask("status", StatusArgs) is not { } output) return null;
        if (LfsFiles.Unchanged(root, output, files => Ask("check-attr", new[] { "-z", "filter", "--" }.Concat(files).ToList()), Limit) is not { } unchanged) return null;
        return GitState.Parse(output, GitRepo.Remotes(root).Count > 0, DateTime.UtcNow, unchanged);
    }
}
