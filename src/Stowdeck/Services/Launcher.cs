using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Stowdeck.Services;

/// <summary>
/// One window/tab to open. SessionId null = start a fresh claude in the folder. Title (the session's nickname)
/// becomes the window/tab title and is kept there (Claude's own title updates are switched off for it).
/// With <paramref name="Terminal"/> set it's a terminal session instead (no claude): the shell opens in the
/// folder and runs that command, which the user has confirmed. With <paramref name="Npm"/> set it starts Remotion
/// Studio or the dev server in the folder (npm.cmd run dev or npx.cmd remotion studio), from the row's menu. With
/// <paramref name="Group"/> set, its Windows Terminal tab goes in that group's window. <paramref name="Again"/>: you were
/// told this session is open or being opened, and want a second copy. <paramref name="New"/>: the ID, model and effort of
/// a fresh session.
/// </summary>
public sealed record LaunchItem(string ProjectDir, string? SessionId, string Label, string? Title = null, TerminalCommand? Terminal = null,
    NpmCommand? Npm = null, LaunchGroup? Group = null, bool Again = false, NewSessionOptions? New = null)
{
    /// <summary>The conversation this opens, when that's known beforehand.</summary>
    public string? OpensId => SessionId ?? New?.Id;

    /// <summary>A Claude Code session (new or resumed), not a terminal or an npm launch (Remotion Studio, dev server).</summary>
    public bool IsClaude => Terminal == null && Npm == null;
}

/// <summary>
/// What a launch knows about a group: its id and the key of its colour, both checked. Not its name, so the name can't
/// reach a command line.
/// </summary>
public sealed record LaunchGroup
{
    public string Id { get; }
    public string ColourKey { get; }

    private LaunchGroup(string id, string colourKey) => (Id, ColourKey) = (id, colourKey);

    /// <summary>Null (so no group) for an id that isn't exactly 8 characters from a-z and 0-9.</summary>
    public static LaunchGroup? From(string? id, string? colourKey) =>
        Models.SessionGroup.IsValidId(id) ? new LaunchGroup(id!, GroupColours.Resolve(colourKey)) : null;

    public static LaunchGroup? From(Models.SessionGroup? group) => group == null ? null : From(group.Id, group.Colour);

    /// <summary>The Windows Terminal window all of the group's tabs open in.</summary>
    public string WindowName => "stowdeck-g-" + Id;
}

public sealed class LaunchResult
{
    public List<LaunchItem> OpenedItems { get; } = new();
    public IEnumerable<string> Opened => OpenedItems.Select(i => i.Label);
    public List<string> Skipped { get; } = new();
    public string? Error { get; set; }
    public bool UsedPowerShellWindows { get; set; }
    /// <summary>Windows Terminal tabs were asked for but Terminal isn't installed, so PowerShell windows were used.</summary>
    public bool TerminalMissing { get; set; }
    public bool ClaudeNotFound { get; set; }
}

/// <summary>
/// Opens Claude Code sessions in Windows Terminal tabs (or separate PowerShell windows as a fallback).
///
/// Injection safety: no user-controlled text (folder names, labels, notes) is ever parsed as a command.
/// Each tab runs <c>powershell -EncodedCommand</c> with a script whose only dynamic values are
/// single-quoted PowerShell literals (with every quote character doubled) and a GUID validated with
/// <see cref="Guid.TryParseExact(string, string, out Guid)"/>. On the wt command line the folder is
/// passed with Windows argv quoting plus wt's <c>\;</c> escape, and the tab title is reduced to a
/// safe character set. Notes are never passed to any process.
/// </summary>
public static partial class Launcher
{
    private const int MaxCommandLine = 28_000; // CreateProcess limit is 32,767

    public static string PowerShellPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>
    /// The classic console host. Starting PowerShell through it gives a real PowerShell window even when
    /// Windows' default terminal is set to Windows Terminal (which would otherwise take over new consoles).
    /// </summary>
    public static string ConhostPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "conhost.exe");

    public static string? FindWindowsTerminal()
    {
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "wt.exe");
        if (File.Exists(alias)) return alias;
        return SearchPath("wt.exe");
    }

    /// <summary>Full path to the Claude Code CLI, or null if it can't be found (then "claude" is used via PATH).</summary>
    public static string? FindClaude()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var native = Path.Combine(home, ".local", "bin", "claude.exe");
        if (File.Exists(native)) return native;
        foreach (var name in new[] { "claude.exe", "claude.cmd" })
            if (SearchPath(name) is { } p) return p;
        var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "claude.cmd");
        return File.Exists(npm) ? npm : null;
    }

    /// <summary>
    /// Searches PATH for an executable. Only fully qualified PATH entries are used: a relative entry such as
    /// "." would resolve differently once the launched shell has changed into the project folder, letting a
    /// repository plant its own claude.cmd.
    /// </summary>
    internal static string? SearchPath(string exe) => SearchPaths(exe).FirstOrDefault();

    /// <summary>Every program of this name in the PATH's folders, in their order.</summary>
    internal static IEnumerable<string> SearchPaths(string exe)
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in paths)
        {
            string p;
            try
            {
                var dir = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
                if (!Path.IsPathFullyQualified(dir)) continue;
                p = Path.GetFullPath(Path.Combine(dir, exe));
                if (!File.Exists(p)) continue;
            }
            catch (Exception) { continue; }
            yield return p;
        }
    }

    /// <summary>
    /// Opens them, except the ones somebody else is opening at this moment: every session is marked first (see
    /// <see cref="OpenMarks"/>), here, because everything Stowdeck opens comes through here.
    /// </summary>
    /// <param name="running">
    /// The session IDs running now, asked once they're marked: a mark goes when its session is seen running, so somebody
    /// may have opened one since you last looked. Those aren't opened, unless they're marked <see cref="LaunchItem.Again"/>.
    /// </param>
    public static LaunchResult Launch(IReadOnlyList<LaunchItem> items, OpenMode mode = OpenMode.PowerShellWindow, OpenMarks? marks = null,
        Func<IEnumerable<string>>? running = null)
    {
        var result = new LaunchResult();
        bool anyClaude = items.Any(i => i.IsClaude);
        var claude = anyClaude ? FindClaude() : null;
        result.ClaudeNotFound = anyClaude && claude == null;
        claude ??= "claude";
        bool claudeIsBatch = claude.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                             claude.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        var valid = new List<LaunchItem>();
        foreach (var it in items)
        {
            if (Validate(it) is { } why) result.Skipped.Add($"{it.Label}: {why}");
            // cmd.exe can't use a UNC current directory and silently falls back to C:\Windows.
            else if (it.IsClaude && claudeIsBatch && it.ProjectDir.StartsWith(@"\\", StringComparison.Ordinal))
                result.Skipped.Add($"{it.Label}: network (UNC) folders aren't supported with the npm claude.cmd");
            else if (it.OpensId != null && valid.Any(v => Same(v, it)))
                result.Skipped.Add($"{it.Label}: it was listed twice, and opens once");
            else valid.Add(it);
        }

        marks ??= new OpenMarks();
        var marked = valid.Where(i => i.OpensId != null).ToList();
        if (marked.Count > 0)
        {
            var refused = marks.Take(marked.Select(i => (i.OpensId!, i.Again)).ToList());
            foreach (var it in marked.Where(i => refused.ContainsKey(i.OpensId!)).ToList())
            {
                marked.Remove(it);
                if (it.New != null && marks.Find(it.OpensId) == null) continue; // only busy, and nobody else can know a new ID
                result.Skipped.Add($"{it.Label}: {refused[it.OpensId!]}");
                valid.Remove(it);
            }
        }

        var configDir = ClaudePaths.CustomConfigDir;
        var wt = mode == OpenMode.WindowsTerminalTab ? FindWindowsTerminal() : null;
        result.TerminalMissing = mode == OpenMode.WindowsTerminalTab && wt == null;
        try
        {
            if (running != null && valid.Any(i => i.SessionId != null && !i.Again))
            {
                var now = new HashSet<string>(running(), StringComparer.OrdinalIgnoreCase);
                foreach (var it in valid.Where(i => i.SessionId != null && !i.Again && now.Contains(i.SessionId)).ToList())
                {
                    result.Skipped.Add($"{it.Label}: it's been opened in the meantime");
                    valid.Remove(it);
                }
            }
            if (valid.Count == 0) { } // nothing left to open
            else if (wt != null) LaunchInWindowsTerminal(wt, valid, claude, configDir, result);
            else
            {
                result.UsedPowerShellWindows = true;
                foreach (var it in valid)
                {
                    LaunchInPowerShellWindow(it, claude, configDir);
                    result.OpenedItems.Add(it); // record each success as it happens
                }
            }
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
        }
        foreach (var it in marked.Except(result.OpenedItems)) marks.Release(it.OpensId!); // it didn't open, so it can be tried again at once
        return result;

        static bool Same(LaunchItem a, LaunchItem b) => string.Equals(a.OpensId, b.OpensId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns a reason to skip, or null when the item is safe to launch.</summary>
    public static string? Validate(LaunchItem it)
    {
        if (string.IsNullOrWhiteSpace(it.ProjectDir)) return "no folder recorded";
        if (it.ProjectDir.IndexOfAny(new[] { '"', '\0', '\r', '\n' }) >= 0) return "folder path contains invalid characters";
        if (HasLoneSurrogate(it.ProjectDir)) return "folder name can't be passed to PowerShell (invalid Unicode)";
        try
        {
            if (!Path.IsPathFullyQualified(it.ProjectDir)) return "folder path is not absolute";
            if (!Directory.Exists(it.ProjectDir)) return "folder missing (" + it.ProjectDir + ")";
        }
        catch (Exception)
        {
            return "folder path is not valid";
        }
        if (it.SessionId != null && !SessionStore.IsValidSessionId(it.SessionId)) return "invalid session id";
        if (it.New != null && (it.SessionId != null || !it.IsClaude)) return "only a new Claude session can have a model and effort";
        if (it.Terminal != null && it.Npm != null) return "an entry can't be both a terminal and an npm launch";
        if (it.Terminal is { } t) return ValidateTerminal(t, it.SessionId);
        if (it.Npm is { } s) return ValidateNpm(s, it.ProjectDir, it.SessionId);
        return null;
    }

    /// <summary>
    /// Remotion Studio and the dev server: only npm.cmd run dev or npx.cmd remotion studio, from a local folder that still has its
    /// package.json. npm.cmd runs through cmd.exe, which can't use a network (UNC) folder and would silently start in
    /// C:\Windows instead, so those are refused.
    /// </summary>
    internal static string? ValidateNpm(NpmCommand s, string projectDir, string? sessionId)
    {
        if (sessionId != null) return s.What + " can't carry a Claude session id";
        if (projectDir.StartsWith(@"\\", StringComparison.Ordinal) || projectDir.StartsWith("//", StringComparison.Ordinal))
            return "network (UNC) folders aren't supported for " + s.What;
        if (RemotionStudio.Check(s, projectDir) is { } why) return why;
        if (RemotionStudio.CheckFolder(projectDir) is { } folderWhy) return folderWhy;
        try
        {
            if (!File.Exists(s.Exe)) return Path.GetFileName(s.Exe) + " no longer exists (" + s.Exe + ")";
            if (!File.Exists(Path.Combine(projectDir, "package.json"))) return "the folder has no package.json";
        }
        catch (Exception)
        {
            return "the path is not valid";
        }
        return null;
    }

    /// <summary>A terminal command must name an existing .exe by full path, with arguments on one line.</summary>
    internal static string? ValidateTerminal(TerminalCommand t, string? sessionId)
    {
        if (sessionId != null) return "a terminal entry can't carry a Claude session id";
        if (t.Args.Length > TerminalCommands.MaxCommandLength) return "the command is too long";
        if (ValidateTerminalShape(t) is { } why) return why;
        if (t.Exe == null) return null;
        try
        {
            if (!File.Exists(t.Exe)) return "the program no longer exists (" + t.Exe + ")";
        }
        catch (Exception)
        {
            return "the program path is not valid";
        }
        return null;
    }

    /// <summary>The checks that don't touch the disk (BuildTerminalScript runs them again before building).</summary>
    private static string? ValidateTerminalShape(TerminalCommand t)
    {
        // No control, escape, bidi or invisible characters: what the confirmation showed must be what runs.
        if (TerminalCommands.HiddenCharacter(t.Args, allowTab: true) is { } hidden) return "the command contains " + hidden;
        if (t.Exe == null) return t.Args.Length == 0 ? null : "arguments without a program";
        return TerminalCommands.CheckExe(t.Exe);
    }

    private static bool HasLoneSurrogate(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return true;
                i++;
            }
            else if (char.IsLowSurrogate(s[i])) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ command building (pure, unit-tested)

    /// <summary>A PowerShell single-quoted literal. PowerShell treats ' and the Unicode single quotes as delimiters.</summary>
    public static string PsQuote(string s)
    {
        var sb = new StringBuilder(s.Length + 2).Append('\'');
        foreach (var ch in s)
        {
            sb.Append(ch);
            if (ch is '\'' or '‘' or '’' or '‚' or '‛') sb.Append(ch);
        }
        return sb.Append('\'').ToString();
    }

    /// <summary>
    /// The PowerShell script each tab runs. Dynamic values appear only as PsQuote literals or a validated GUID.
    /// - $ErrorActionPreference='Stop' around Set-Location: if the folder can't be entered the script stops
    ///   (the shell stays open thanks to -NoExit) instead of starting claude in the wrong folder.
    /// - NoDefaultCurrentDirectoryInExePath: stops cmd.exe (npm's claude.cmd shim calls bare "node")
    ///   from running a node.exe/node.bat planted in the project folder.
    /// - CLAUDE_CONFIG_DIR is forwarded when Stowdeck is reading a non-default Claude folder.
    /// - With a Title (nickname): the console title is set to it (a quoted literal) and Claude's own
    ///   terminal-title updates are switched off (CLAUDE_CODE_DISABLE_TERMINAL_TITLE), or Claude would
    ///   replace it within a second. Sessions without a nickname keep Claude's live title.
    /// </summary>
    public static string BuildScript(LaunchItem it, string claude, string? configDir = null)
    {
        if (it.Terminal != null) return BuildTerminalScript(it);
        if (it.Npm != null) return BuildNpmScript(it);
        if (it.SessionId != null && !SessionStore.IsValidSessionId(it.SessionId))
            throw new ArgumentException("Invalid session id", nameof(it));
        var sb = new StringBuilder();
        sb.Append("$ErrorActionPreference = 'Stop'; ");
        sb.Append("$env:NoDefaultCurrentDirectoryInExePath = '1'; ");
        if (!string.IsNullOrEmpty(configDir)) sb.Append("$env:CLAUDE_CONFIG_DIR = ").Append(PsQuote(configDir)).Append("; ");
        if (NicknameStore.Clean(it.Title) is { } title)
        {
            // A title must never stop the session from starting, so a host that refuses it is ignored.
            sb.Append("try { $Host.UI.RawUI.WindowTitle = ").Append(PsQuote(title)).Append(" } catch { }; ");
            sb.Append("$env:CLAUDE_CODE_DISABLE_TERMINAL_TITLE = '1'; ");
        }
        sb.Append("Set-Location -LiteralPath ").Append(PsQuote(it.ProjectDir)).Append("; ");
        sb.Append("$ErrorActionPreference = 'Continue'; ");
        sb.Append("Write-Host ").Append(PsQuote((it.SessionId != null ? "Stowdeck: resuming " : "Stowdeck: new session in ") + it.Label))
          .Append(" -ForegroundColor DarkGray; ");
        sb.Append("& ").Append(PsQuote(claude));
        if (it.SessionId != null) sb.Append(" --resume ").Append(it.SessionId);
        else if (it.New != null) sb.Append(it.New.Arguments);
        return sb.ToString();
    }

    /// <summary>
    /// The script for a terminal entry. As with Claude sessions, every dynamic value is a PsQuote literal. The
    /// command is not PowerShell text: the program's path and its argument string go into a ProcessStartInfo, so
    /// Windows receives the arguments exactly as saved, and nothing in them is interpreted by PowerShell. The
    /// program shares the window's console (interactive programs work) and the shell stays open afterwards.
    /// </summary>
    public static string BuildTerminalScript(LaunchItem it)
    {
        var t = it.Terminal ?? throw new ArgumentException("Not a terminal entry", nameof(it));
        if (ValidateTerminalShape(t) is { } why) throw new ArgumentException(why, nameof(it));
        // The label is shown in the console, so it's cleaned of control and escape characters (no terminal sequences).
        var label = NicknameStore.Clean(it.Label) ?? "terminal";
        var sb = new StringBuilder();
        sb.Append("$ErrorActionPreference = 'Stop'; ");
        sb.Append("$env:NoDefaultCurrentDirectoryInExePath = '1'; ");
        sb.Append("try { $Host.UI.RawUI.WindowTitle = ").Append(PsQuote(SafeTitle(NicknameStore.Clean(it.Title) ?? label))).Append(" } catch { }; ");
        sb.Append("Set-Location -LiteralPath ").Append(PsQuote(it.ProjectDir)).Append("; ");
        sb.Append("$ErrorActionPreference = 'Continue'; ");
        sb.Append("Write-Host ").Append(PsQuote("Stowdeck: " + label + " in " + it.ProjectDir)).Append(" -ForegroundColor DarkGray; ");
        if (t.Exe != null)
        {
            sb.Append("Write-Host ").Append(PsQuote("Stowdeck: running " + t.Display)).Append(" -ForegroundColor DarkGray; ");
            sb.Append("$skStart = New-Object System.Diagnostics.ProcessStartInfo; ");
            sb.Append("$skStart.FileName = ").Append(PsQuote(t.Exe)).Append("; ");
            sb.Append("$skStart.Arguments = ").Append(PsQuote(t.Args)).Append("; ");
            sb.Append("$skStart.UseShellExecute = $false; ");
            sb.Append("$skStart.WorkingDirectory = ").Append(PsQuote(it.ProjectDir)).Append("; ");
            sb.Append("try { $skProcess = [System.Diagnostics.Process]::Start($skStart); $skProcess.WaitForExit() } ");
            sb.Append("catch { Write-Host ('Stowdeck: could not start it: ' + $_.Exception.Message) -ForegroundColor Red }");
        }
        return sb.ToString();
    }

    /// <summary>
    /// The script for Remotion Studio or the dev server. As for every launch, the folder is only a PsQuote literal, and Set-Location
    /// runs with $ErrorActionPreference='Stop': if the folder can't be entered the script ends there (the shell
    /// stays open) and npm never runs, so it can't start in the wrong folder. The tool path and its fixed arguments
    /// are literals too. NoDefaultCurrentDirectoryInExePath stops cmd.exe (which runs npm.cmd) from picking up a
    /// node.exe from the folder instead of the installed one.
    /// </summary>
    public static string BuildNpmScript(LaunchItem it)
    {
        var s = it.Npm ?? throw new ArgumentException("Not an npm launch", nameof(it));
        if (RemotionStudio.Check(s, it.ProjectDir) is { } why) throw new ArgumentException(why, nameof(it));
        if (it.ProjectDir.IndexOfAny(RemotionStudio.CmdSpecial) >= 0)
            throw new ArgumentException("the folder path contains a cmd.exe command character", nameof(it));
        var label = NicknameStore.Clean(it.Label) ?? "project";
        var sb = new StringBuilder();
        sb.Append("$ErrorActionPreference = 'Stop'; ");
        sb.Append("$env:NoDefaultCurrentDirectoryInExePath = '1'; ");
        sb.Append("try { $Host.UI.RawUI.WindowTitle = ").Append(PsQuote(SafeTitle(NicknameStore.Clean(it.Title) ?? label))).Append(" } catch { }; ");
        sb.Append("Set-Location -LiteralPath ").Append(PsQuote(it.ProjectDir)).Append("; ");
        sb.Append("$ErrorActionPreference = 'Continue'; ");
        sb.Append("Write-Host ").Append(PsQuote("Stowdeck: " + s.What + " for " + label + " in " + it.ProjectDir)).Append(" -ForegroundColor DarkGray; ");
        sb.Append("Write-Host ").Append(PsQuote("Stowdeck: running " + s.Display)).Append(" -ForegroundColor DarkGray; ");
        sb.Append("& ").Append(PsQuote(s.Exe));
        foreach (var a in s.Args) sb.Append(' ').Append(PsQuote(a));
        return sb.ToString();
    }

    public static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

    /// <summary>Quotes one argument so CommandLineToArgvW yields it back unchanged.</summary>
    public static string WinQuote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"', '\\' }) < 0) return arg;
        var sb = new StringBuilder("\"");
        int backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\') { backslashes++; continue; }
            if (ch == '"') { sb.Append('\\', backslashes * 2 + 1).Append('"'); backslashes = 0; continue; }
            sb.Append('\\', backslashes).Append(ch);
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// A tab title safe for the wt command line: letters, digits, spaces and a little harmless punctuation.
    /// Never ';' (wt's command separator), '%', quotes, backslashes or control characters.
    /// </summary>
    public static string SafeTitle(string label)
    {
        var sb = new StringBuilder();
        foreach (var ch in label)
        {
            if (sb.Length >= 60) break;
            if (char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' or '.' or '(' or ')' or '[' or ']' or ':' or ',' or '!' or '?' or '\'' or '+' or '#' or '@' or '&' or '/')
                sb.Append(ch);
        }
        var t = sb.ToString().Trim();
        if (t.Length == 0) return "claude";
        // wt would read a leading '-' as one of its own options ("--title -d x" or "--help"), so prefix it.
        return t[0] == '-' ? "_" + t : t;
    }

    /// <summary>
    /// wt splits its command line on ';' (escape rules for "\;" next to path backslashes are ambiguous) and
    /// expands %VAR% in -d, so a folder containing ';' or '%' is not passed via -d at all: the encoded
    /// script's Set-Location moves into it instead. The title never contains ';', '%' or quotes.
    /// With a nickname, the tab is titled with it and --suppressApplicationTitle keeps Claude from replacing it.
    /// In a group, the tab has the group's colour: one of six fixed values, never text from a file.
    /// </summary>
    public static string BuildTabArgs(LaunchItem it, string claude, string? configDir = null)
    {
        // Claude sessions with a nickname, and npm tabs, keep their title (npm and cmd would otherwise replace it).
        var nickname = it.Terminal == null ? NicknameStore.Clean(it.Title) : null;
        var sb = new StringBuilder("new-tab --title ").Append(WinQuote(SafeTitle(nickname ?? it.Title ?? it.Label)));
        if (nickname != null) sb.Append(" --suppressApplicationTitle");
        if (it.Group is { } g) sb.Append(" --tabColor ").Append(GroupColours.TabColour(g.ColourKey));
        if (it.ProjectDir.IndexOfAny(new[] { ';', '%' }) < 0) sb.Append(" -d ").Append(WinQuote(it.ProjectDir));
        sb.Append(' ').Append(WinQuote(PowerShellPath)).Append(" -NoLogo -NoExit -EncodedCommand ")
          .Append(Encode(BuildScript(it, claude, configDir)));
        return sb.ToString();
    }

    /// <summary>
    /// The name a tab was opened with and keeps, from its shell's command line: the other way round from <see cref="BuildTabArgs"/>.
    /// Null for everything that isn't exactly a script of <see cref="BuildScript"/> with a nickname. Nothing else in it is used.
    /// </summary>
    internal static string? KeptTitle(string? commandLine)
    {
        if (commandLine == null || EncodedShell().Match(commandLine) is not { Success: true } shell) return null;
        string script;
        try { script = Encoding.Unicode.GetString(Convert.FromBase64String(shell.Groups[1].Value)); }
        catch (FormatException) { return null; }
        return KeptTitleScript().Match(script) is { Success: true } m ? SafeTitle(DoubledQuote().Replace(m.Groups[1].Value, "$1")) : null;
    }

    private const string InPsQuotes = "(?:[^'‘’‚‛]|(?:''|‘‘|’’|‚‚|‛‛))*"; // as PsQuote writes it
    [GeneratedRegex(@"powershell\.exe""? -NoLogo -NoExit -EncodedCommand ([A-Za-z0-9+/]+=*)\s*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EncodedShell();
    [GeneratedRegex(@"\A\$ErrorActionPreference = 'Stop'; \$env:NoDefaultCurrentDirectoryInExePath = '1'; (?:\$env:CLAUDE_CONFIG_DIR = '" + InPsQuotes +
        @"'; )?try { \$Host\.UI\.RawUI\.WindowTitle = '(" + InPsQuotes + @")' } catch { }; \$env:CLAUDE_CODE_DISABLE_TERMINAL_TITLE = '1'; ", RegexOptions.CultureInvariant)]
    private static partial Regex KeptTitleScript();
    [GeneratedRegex("(['‘’‚‛])\\1", RegexOptions.CultureInvariant)]
    private static partial Regex DoubledQuote();

    /// <summary>Builds one or more wt command lines (split to stay under the OS length limit), with the items each opens.</summary>
    public static List<(string CommandLine, List<LaunchItem> Items)> BuildWtCommandLines(
        IReadOnlyList<LaunchItem> items, string claude, string windowName, string? configDir = null)
    {
        var lines = new List<(string, List<LaunchItem>)>();
        var prefix = "-w " + windowName + " ";
        var current = new StringBuilder();
        var currentItems = new List<LaunchItem>();
        foreach (var it in items)
        {
            var tab = BuildTabArgs(it, claude, configDir);
            if (current.Length > 0 && prefix.Length + current.Length + 3 + tab.Length > MaxCommandLine)
            {
                lines.Add((prefix + current, currentItems));
                current.Clear();
                currentItems = new List<LaunchItem>();
            }
            if (current.Length > 0) current.Append(" ; ");
            current.Append(tab);
            currentItems.Add(it);
        }
        if (current.Length > 0) lines.Add((prefix + current, currentItems));
        return lines;
    }

    /// <summary>
    /// The wt command lines for a whole launch: one window per group, named after its id, so a later launch finds it again
    /// while it's open; everything outside a group shares one new window, <paramref name="ungrouped"/>. Windows come in
    /// the order their first tab does.
    /// </summary>
    public static List<(string Window, string CommandLine, List<LaunchItem> Items)> BuildWtWindows(
        IReadOnlyList<LaunchItem> items, string claude, string ungrouped, string? configDir = null) =>
        items.GroupBy(i => i.Group?.WindowName ?? ungrouped)
            .SelectMany(w => BuildWtCommandLines(w.ToList(), claude, w.Key, configDir).Select(l => (w.Key, l.CommandLine, l.Items)))
            .ToList();

    // ------------------------------------------------------------------ process start

    /// <summary>Windows Terminal needs a moment to open its first window, and a new one, before it can be given more tabs.</summary>
    internal static TimeSpan WindowPause { get; set; } = TimeSpan.FromMilliseconds(1500);

    private static void LaunchInWindowsTerminal(string wt, IReadOnlyList<LaunchItem> items, string claude, string? configDir,
        LaunchResult result)
    {
        var lines = BuildWtWindows(items, claude, "stowdeck-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), configDir);
        for (int i = 0; i < lines.Count; i++)
        {
            var psi = new ProcessStartInfo(wt, lines[i].CommandLine) { UseShellExecute = false };
            CleanEnvironment(psi);
            foreach (var it in lines[i].Items) LogTerminalCommand(it);
            var labels = string.Join(", ", lines[i].Items.Select(x => x.Label));
            using (LaunchGuard.Start(psi, $"Windows Terminal: {lines[i].Items.Count} tab(s): {labels}")) { }
            result.OpenedItems.AddRange(lines[i].Items); // record each chunk as it succeeds
            if (i < lines.Count - 1) Thread.Sleep(i == 0 || lines[i + 1].Window == lines[i].Window ? WindowPause : WindowPause / 3);
        }
    }

    private static void LaunchInPowerShellWindow(LaunchItem it, string claude, string? configDir)
    {
        var psi = BuildPowerShellWindowStart(it, claude, configDir);
        CleanEnvironment(psi);
        LogTerminalCommand(it);
        using (LaunchGuard.Start(psi, $"PowerShell window: {it.Label}")) { }
    }

    /// <summary>
    /// The launch log records each terminal command in plain text (the window's own command line is base64), in
    /// full (at most 4,000 characters), so the log shows what actually ran. Likely passwords, tokens and keys are
    /// replaced by *** first.
    /// </summary>
    private static void LogTerminalCommand(LaunchItem it)
    {
        if (it.Npm is { } s)
        {
            LaunchGuard.LogEvent("COMMAND", $"action={LaunchGuard.CurrentAction ?? "(none)"}  label={NicknameStore.Clean(it.Label)}  folder={it.ProjectDir}  run={s.Exe} {string.Join(' ', s.Args)}");
            return;
        }
        if (it.Terminal is not { } t) return;
        var run = t.Exe == null ? "(shell only)" : TerminalCommands.Redact(t.Display);
        LaunchGuard.LogEvent("COMMAND", $"action={LaunchGuard.CurrentAction ?? "(none)"}  label={NicknameStore.Clean(it.Label)}  folder={it.ProjectDir}  run={run}");
    }

    /// <summary>
    /// conhost.exe "…\powershell.exe" -NoLogo -NoExit -EncodedCommand &lt;base64&gt;
    /// The only text on this command line is two fixed system paths and base64, so nothing from the folder
    /// name or session can be parsed as a command; the folder reaches the script as a quoted literal and
    /// is also the process's working directory.
    /// </summary>
    public static ProcessStartInfo BuildPowerShellWindowStart(LaunchItem it, string claude, string? configDir = null) =>
        new(ConhostPath, WinQuote(PowerShellPath) + " -NoLogo -NoExit -EncodedCommand " + Encode(BuildScript(it, claude, configDir)))
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = it.ProjectDir,
        };

    /// <summary>
    /// Variables Claude Code sets for its own child processes. If Stowdeck was started from inside a
    /// Claude Code session it inherits them, and they stop a new claude from starting normally. Only these
    /// are removed (and only when not part of the user's persistent environment), so user configuration such
    /// as CLAUDE_CONFIG_DIR or CLAUDE_CODE_USE_BEDROCK passes through untouched.
    /// </summary>
    private static readonly string[] SessionScopedVariables =
    {
        "CLAUDECODE", "CLAUDE_PID", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_CHILD_SESSION", "CLAUDE_CODE_SESSION_ID",
        "CLAUDE_CODE_SESSION_ATTENDED", "CLAUDE_CODE_MESSAGING_SOCKET", "CLAUDE_CODE_MESSAGING_TOKEN", "CLAUDE_CODE_SSE_PORT",
    };

    internal static void CleanEnvironment(ProcessStartInfo psi)
    {
        var kept = CleanEnvironment(psi, IsPersistent);
        // Other CLAUDE* variables pass through (they may be deliberate per-shell settings such as
        // CLAUDE_CODE_USE_BEDROCK), but a new session-scoped one in a future Claude Code would too, so their
        // names (never values) are logged to make that visible.
        if (kept.Count > 0)
            LaunchGuard.LogEvent("ENV", "passed through non-persistent CLAUDE* variables: " + string.Join(", ", kept));
    }

    /// <summary>
    /// Removes the session-scoped variables that aren't persistent, and returns the names of any other
    /// non-persistent CLAUDE* variables left in place.
    /// </summary>
    internal static List<string> CleanEnvironment(ProcessStartInfo psi, Func<string, bool> isPersistent)
    {
        foreach (var key in SessionScopedVariables)
            if (psi.Environment.ContainsKey(key) && !isPersistent(key)) psi.Environment.Remove(key);
        return psi.Environment.Keys
            .Where(k => k.StartsWith("CLAUDE", StringComparison.OrdinalIgnoreCase) && !isPersistent(k) &&
                        !SessionScopedVariables.Contains(k, StringComparer.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsPersistent(string key) =>
        Environment.GetEnvironmentVariable(key, EnvironmentVariableTarget.User) != null ||
        Environment.GetEnvironmentVariable(key, EnvironmentVariableTarget.Machine) != null;
}
