using System.Runtime.CompilerServices;
using Stowdeck.Services;

namespace Stowdeck.Tests;

/// <summary>
/// Every test run keeps its settings, names, groups, snapshots and logs in a temporary folder: nothing here ever reads
/// or writes the real %APPDATA%\Stowdeck. Set before any test runs, and removed when the run ends.
/// </summary>
internal static class TestData
{
    public static string Dir { get; } = Path.Combine(Path.GetTempPath(), "stowdeck-tests-" + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    internal static void UseTemporaryData()
    {
        Directory.CreateDirectory(Dir);
        AppPaths.DataDirOverride = Dir;
        Environment.SetEnvironmentVariable(AppPaths.DataDirVariable, Dir); // for the tests that start the real exe
        // Nor is your real Claude folder looked at (the live tests, off unless switched on, are there for that).
        if (Environment.GetEnvironmentVariable("SK_LIVE") != "1") Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", Path.Combine(Dir, "claude"));
        // Git has settings of its own in the tests, not those of the PC.
        var git = Path.Combine(Dir, "gitconfig");
        File.WriteAllText(git, "[user]\n\tname = Test\n\temail = test@example.invalid\n[init]\n\tdefaultBranch = main\n");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", git);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        MessageWindow.InTests = m => throw new InvalidOperationException("a message box would have been shown: " + m.Heading);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Dir, true); } catch { } };
    }
}
