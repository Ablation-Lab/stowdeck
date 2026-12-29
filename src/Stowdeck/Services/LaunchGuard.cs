using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace Stowdeck.Services;

/// <summary>
/// The only way Stowdeck starts a process.
///
/// - A launch is allowed only inside an explicit user action (<see cref="UserAction"/>), opened by the
///   Open, Open selected, Open snapshot, Open group, New session and Open folder buttons (Snapshots tab and Settings) and the project tools in a
///   row's menu. Background work (auto-refresh, session detection, the
///   tray, the command line) has no such scope, so any launch attempted from there is refused.
/// - Shell execution is refused outright (no URIs, documents or verbs handed to the shell), the
///   executable must be a full path, and wt.exe must be given a new-tab command (wt with no or
///   malformed arguments opens help or settings windows).
/// - Every launch, every refused attempt, user actions and app start/exit are logged with a timestamp
///   and the calling source location to %APPDATA%\Stowdeck\logs\launches-yyyy-MM-dd.log.
/// </summary>
public static class LaunchGuard
{
    public const string Open = "Open";
    public const string OpenSelected = "Open selected";
    public const string OpenSnapshot = "Open snapshot";
    /// <summary>"Open 2 closed" on a group's heading.</summary>
    public const string OpenGroup = "Open group";
    public const string OpenSnapshotsFolder = "Open snapshots folder";
    public const string OpenRepoFolder = "Open repo folder";
    public const string NewSession = "New session";
    // A project's tools, in a row's menu.
    public const string OpenProjectFolder = "Tools: Open folder";
    public const string OpenInVSCode = "Tools: VS Code";
    public const string OpenGitHub = "Tools: GitHub";
    public const string RemotionStudio = "Tools: Remotion Studio";
    public const string DevServer = "Tools: Dev server";
    public const string OpenInBrowser = "Tools: open running server in browser";
    // The local MCP connector (Stowdeck.exe --mcp): a tool call the MCP client asked the user to approve.
    public const string McpOpenApp = "MCP: open app";
    public const string McpOpenSession = "MCP: open session";
    private static readonly HashSet<string> AllowedActions = new()
    {
        Open, OpenSelected, OpenSnapshot, OpenGroup, OpenSnapshotsFolder, OpenRepoFolder, NewSession,
        OpenProjectFolder, OpenInVSCode, OpenGitHub, RemotionStudio, DevServer, OpenInBrowser, McpOpenApp, McpOpenSession,
    };

    private static readonly AsyncLocal<string?> CurrentActionSlot = new();
    private static readonly object LogGate = new();
    private const int KeepLogDays = 14;

    /// <summary>Tests put this in place of Process.Start, to see what would run. Every check still comes first.</summary>
    internal static Func<ProcessStartInfo, Process?>? StartForTests { get; set; }

    /// <summary>Tests point this at a temp folder.</summary>
    internal static string? LogDirOverride { get; set; }

    public static string LogDir => LogDirOverride ??
        Path.Combine(AppPaths.DataDir, "logs");

    public static string? CurrentAction => CurrentActionSlot.Value;

    /// <summary>
    /// Opens a launch scope for an explicit user action. The scope flows into awaits and Task.Run started
    /// inside it, and ends when disposed.
    /// </summary>
    public static IDisposable UserAction(string action,
        [CallerMemberName] string caller = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!AllowedActions.Contains(action)) throw new ArgumentException("Not an allowed user action: " + action, nameof(action));
        var previous = CurrentActionSlot.Value;
        CurrentActionSlot.Value = action;
        Log("ACTION", $"action={action}  caller={Where(file, line, caller)}");
        return new Scope(previous);
    }

    /// <summary>
    /// Marks background work (auto-refresh, detection): clears any launch scope for the duration, so even
    /// a refresh that happened to start inside a user action can never launch anything.
    /// </summary>
    public static IDisposable Background()
    {
        var previous = CurrentActionSlot.Value;
        CurrentActionSlot.Value = null;
        return new Scope(previous);
    }

    private sealed class Scope(string? previous) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CurrentActionSlot.Value = previous;
        }
    }

    /// <summary>Starts a process if allowed; otherwise logs the attempt and throws.</summary>
    public static Process? Start(ProcessStartInfo psi, string purpose,
        [CallerMemberName] string caller = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var where = Where(file, line, caller);
        var action = CurrentActionSlot.Value ?? "(none)";
        var what = $"action={action}  caller={where}  purpose={purpose}  exe={psi.FileName}  args={Summarise(psi.Arguments)}";
        if (Check(psi) is { } refusal)
        {
            Log("BLOCKED", what + "  reason=" + refusal);
            throw new InvalidOperationException("Launch blocked: " + refusal);
        }
        Log("LAUNCH", what);
        try
        {
            var p = StartForTests is { } fake ? fake(psi) : Process.Start(psi);
            Log("STARTED", $"action={action}  caller={where}  pid={p?.Id.ToString() ?? "?"}");
            return p;
        }
        catch (Exception ex)
        {
            Log("FAILED", $"action={action}  caller={where}  error={ex.Message}");
            throw;
        }
    }

    /// <summary>Why a launch must be refused, or null if it's allowed.</summary>
    internal static string? Check(ProcessStartInfo psi)
    {
        if (CurrentActionSlot.Value == null)
            return "not inside an explicit user action (Open, Open selected, Open snapshot, Open group, New session, a project tool, an Open folder button or an approved MCP open tool)";
        if (psi.UseShellExecute)
            return "shell execution is not allowed";
        if (string.IsNullOrWhiteSpace(psi.FileName) || !Path.IsPathFullyQualified(psi.FileName))
            return "the executable must be a full path";
        if (string.Equals(Path.GetFileName(psi.FileName), "wt.exe", StringComparison.OrdinalIgnoreCase) &&
            !psi.Arguments.Contains("new-tab ", StringComparison.Ordinal))
            return "wt.exe must be given a new-tab command";
        return null;
    }

    // ------------------------------------------------------------------ read-only git queries

    public sealed record ToolResult(int ExitCode, string StdOut, bool TimedOut);

    private static readonly HashSet<string> ReadOnlyGitCommands = new(StringComparer.Ordinal) { "rev-parse", "rev-list", "status", "check-attr" };
    /// <summary>git status only with these (machine-readable output; --no-optional-locks keeps it from writing the index).</summary>
    private static readonly HashSet<string> StatusArgs = new(StringComparer.Ordinal) { "--porcelain=v2", "--branch", "-z", "--ignore-submodules=all", "--untracked-files=normal" };
    private static readonly HashSet<string> GitSettingsPlaces = new(StringComparer.OrdinalIgnoreCase) { "GIT_CONFIG_GLOBAL", "GIT_CONFIG_SYSTEM", "GIT_CONFIG_NOSYSTEM" };
    private static readonly System.Text.RegularExpressions.Regex GitRevisionArg = new(
        @"^(--count|--verify|--quiet|--short|HEAD|[0-9a-f]{7,64}|[0-9a-f]{7,64}\.\.HEAD)$");
    private static readonly System.Text.RegularExpressions.Regex GitPathspecArg = new(@"^[A-Za-z0-9_][A-Za-z0-9_./-]*$");

    /// <summary>
    /// Runs a read-only git query for the version footer. It isn't a user-visible launch, so no user action is
    /// needed, but it follows the same rules as every other process start: absolute path, no shell, no
    /// window, logged. Only <c>rev-parse</c>/<c>rev-list</c> with revision/path arguments, and <c>status</c> and
    /// <c>check-attr</c> with fixed options (the "uncommitted changes" badge), are allowed. Optional locks are disabled so
    /// git never writes to the repository, nothing is fetched, only a repository in this very folder is used, and the
    /// process is ended on timeout. Git can't start another program here (see <see cref="LoneProcess"/>): if it wanted
    /// to, there's no answer. Git LFS's filter is left out for that reason (see <see cref="LfsFiles"/>). With <paramref name="logRoutine"/>
    /// false (the badge's repeated checks) only refusals, failures and timeouts are logged, so the log stays readable.
    /// Returns null if refused or if git couldn't be run (callers stay quiet).
    /// </summary>
    public static ToolResult? RunReadOnlyGit(string gitExe, string repoDir, string command, IReadOnlyList<string> args, TimeSpan timeout,
        bool logRoutine = true,
        [CallerMemberName] string caller = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var where = Where(file, line, caller);
        var what = $"caller={where}  exe={gitExe}  repo={repoDir}  args={command} {string.Join(' ', args)}";
        if (CheckReadOnlyGit(gitExe, repoDir, command, args) is { } refusal)
        {
            Log("BLOCKED", what + "  reason=" + refusal);
            return null;
        }

        if (RealGit(gitExe) is not { } git)
        {
            Log("FAILED", $"caller={where}  error=git.exe itself not found from {gitExe}");
            return null;
        }
        var psi = new ProcessStartInfo(git) { WorkingDirectory = repoDir };
        foreach (var a in new[] { "--no-optional-locks", "--no-pager", "-c", "core.fsmonitor=false", "-c", "safe.bareRepository=explicit",
                     "-c", "filter.lfs.clean=", "-c", "filter.lfs.process=", "-c", "filter.lfs.required=false", "-C", repoDir, command }.Concat(args))
            psi.ArgumentList.Add(a);
        DropGitVariables(psi);
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_NO_LAZY_FETCH"] = "1";
        psi.Environment["GIT_ALLOW_PROTOCOL"] = "none";
        psi.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(repoDir)) ?? repoDir;

        if (logRoutine) Log("TOOL", what);
        try
        {
            var p = LoneProcess.Run(psi, timeout);
            if (p.ExitCode is not { } exit)
            {
                Log("TIMEOUT", $"caller={where}  pid={p.ProcessId}  after={timeout.TotalSeconds:0.#}s  repo={repoDir}");
                return new ToolResult(-1, "", TimedOut: true);
            }
            if (logRoutine || exit != 0) Log("TOOLDONE", $"caller={where}  pid={p.ProcessId}  exit={exit}  repo={repoDir}");
            if (!p.WantedAnother) return new ToolResult(exit, p.StdOut, TimedOut: false);
            Log("BLOCKED", $"caller={where}  pid={p.ProcessId}  repo={repoDir}  reason=git wanted to start another program");
            return null;
        }
        catch (Exception ex)
        {
            Log("FAILED", $"caller={where}  error={ex.Message}");
            return null;
        }
    }

    /// <summary>Of the variables Stowdeck was started with, git gets only those that say where the user's own git settings are.</summary>
    private static void DropGitVariables(ProcessStartInfo psi)
    {
        foreach (var v in psi.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase) && !GitSettingsPlaces.Contains(k)).ToList())
            psi.Environment.Remove(v);
    }

    private static readonly ConcurrentDictionary<string, string> RealGits = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Git itself. The git.exe on the PATH is often a small program that starts it, which can't work where only one
    /// program may run. So it's asked, once, where git's own programs are. That's in Windows' own folder, away from any project.
    /// </summary>
    internal static string? RealGit(string gitExe)
    {
        if (RealGits.TryGetValue(gitExe, out var known) && File.Exists(known)) return known;
        try
        {
            var psi = new ProcessStartInfo(gitExe, "--exec-path")
            {
                UseShellExecute = false,
                CreateNoWindow = true, // hidden: also keeps Windows from handing it a Terminal window
                RedirectStandardOutput = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = Environment.SystemDirectory,
            };
            DropGitVariables(psi);
            Log("TOOL", $"exe={gitExe}  args=--exec-path  (where git itself is)");
            using var p = Process.Start(psi)!;
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(5000) || !output.Wait(1000))
            {
                try { p.Kill(entireProcessTree: true); } catch { } // our own git child only
                return null;
            }
            var programs = Path.GetFullPath(output.Result.Trim()); // …\mingw64\libexec\git-core
            var real = new[] { Path.Combine(programs, "..", "..", "bin", "git.exe"), Path.Combine(programs, "git.exe") }.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
            if (p.ExitCode != 0 || real == null) return null;
            return RealGits[gitExe] = real;
        }
        catch (Exception)
        {
            return null;
        }
    }

    internal static string? CheckReadOnlyGit(string gitExe, string repoDir, string command, IReadOnlyList<string> args)
    {
        if (string.IsNullOrWhiteSpace(gitExe) || !Path.IsPathFullyQualified(gitExe) ||
            !string.Equals(Path.GetFileName(gitExe), "git.exe", StringComparison.OrdinalIgnoreCase))
            return "only git.exe by full path is allowed";
        if (string.IsNullOrWhiteSpace(repoDir) || !Path.IsPathFullyQualified(repoDir))
            return "the repository must be a full path";
        if (!ReadOnlyGitCommands.Contains(command))
            return "only read-only git queries (rev-parse, rev-list, status, check-attr) are allowed";
        if (command == "check-attr")
            return args.Count > 3 && args.Take(3).SequenceEqual(new[] { "-z", "filter", "--" }) && args.Skip(3).All(a => a.Length > 0 && !Path.IsPathRooted(a) && !a.Split('/').Contains(".."))
                ? null : "git check-attr only takes -z filter -- and files in the repository";
        if (command == "status")
            return args.All(StatusArgs.Contains) && args.Distinct().Count() == args.Count ? null : "git status only takes --porcelain=v2, --branch, -z, --ignore-submodules=all and --untracked-files=normal";
        bool pathspecs = false;
        foreach (var a in args)
        {
            if (a == "--") { pathspecs = true; continue; }
            if (pathspecs ? !GitPathspecArg.IsMatch(a) || a.Contains("..") : !GitRevisionArg.IsMatch(a))
                return "argument not allowed: " + a;
        }
        return null;
    }

    /// <summary>Logs a lifecycle or diagnostic event (app start/exit, etc.).</summary>
    public static void LogEvent(string kind, string message) => Log(kind, message);

    private static string Where(string file, int line, string member) => $"{Path.GetFileName(file)}:{line} {member}";

    private static string Summarise(string args)
    {
        if (string.IsNullOrEmpty(args)) return "(none)";
        var flat = args.Replace('\r', ' ').Replace('\n', ' ');
        return flat.Length <= 300 ? flat : flat[..300] + $"… ({flat.Length} chars)";
    }

    private static void Log(string kind, string message)
    {
        try
        {
            lock (LogGate)
            {
                var dir = LogDir;
                Directory.CreateDirectory(dir);
                var now = DateTimeOffset.Now;
                var path = Path.Combine(dir, $"launches-{now:yyyy-MM-dd}.log");
                bool newFile = !File.Exists(path);
                File.AppendAllText(path, $"{now:yyyy-MM-dd HH:mm:ss.fff zzz}  {kind,-8} pid={Environment.ProcessId}  {Escape(message)}\r\n",
                    new UTF8Encoding(false));
                if (newFile) PruneOldLogs(dir, now);
            }
        }
        catch
        {
            // Logging must never break the app.
        }
    }

    /// <summary>
    /// One log entry is one line: line breaks, control and escape characters, and invisible or bidi marks in a
    /// label, folder or command are written as \uXXXX, so nothing can forge a log line or hide text.
    /// </summary>
    internal static string Escape(string message)
    {
        StringBuilder? sb = null;
        for (int i = 0; i < message.Length; i++)
        {
            var ch = message[i];
            bool hide = char.IsControl(ch) || char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator;
            if (!hide) { sb?.Append(ch); continue; }
            sb ??= new StringBuilder(message, 0, i, message.Length + 16);
            sb.Append("\\u").Append(((int)ch).ToString("X4"));
        }
        return sb?.ToString() ?? message;
    }

    private static void PruneOldLogs(string dir, DateTimeOffset now)
    {
        foreach (var f in Directory.EnumerateFiles(dir, "launches-*.log"))
        {
            var stamp = Path.GetFileNameWithoutExtension(f)["launches-".Length..];
            if (DateTime.TryParseExact(stamp, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d) &&
                d < now.Date.AddDays(-KeepLogDays))
                File.Delete(f);
        }
    }
}
