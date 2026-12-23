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
        MessageWindow.InTests = m => throw new InvalidOperationException("a message box would have been shown: " + m.Heading);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Dir, true); } catch { } };
    }
}
