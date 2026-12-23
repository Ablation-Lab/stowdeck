using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Stowdeck.Services;

public enum ShowOutcome
{
    /// <summary>The window is in front.</summary>
    Shown,
    /// <summary>Windows kept it behind (its focus rules); its taskbar button flashes.</summary>
    KeptBehind,
    /// <summary>It isn't the window that was found any more (closed, or hidden) so nothing was done.</summary>
    Gone,
    /// <summary>There was no click behind the call, so nothing was done.</summary>
    Refused,
}

/// <summary>
/// The only place Stowdeck acts on another program's window, and all it can do is restore a minimised one and bring it
/// to the front. It never types into, closes, moves or resizes a window, and has no code that could.
///
/// - It works only for a click (or Enter, or a double-click) on Show: <see cref="Click"/> gives one permission, which the
///   first use takes up. Background work has none, so it's refused.
/// - Only a console or Windows Terminal window that still belongs to the process it was found for is touched.
/// - Every use, and every refusal, is logged with the launches in %APPDATA%\Stowdeck\logs.
/// </summary>
public static class WindowGuard
{
    private sealed class Permission { public int Used; }

    private static readonly AsyncLocal<Permission?> Slot = new();

    /// <summary>What it does to a window. Tests use a fake, so no real window ever moves in a test.</summary>
    internal sealed record Actions(Func<IntPtr, Native.WindowFacts?> Query, Action<IntPtr> Restore, Func<IntPtr, bool> ToFront)
    {
        public static readonly Actions Live = new(Native.QueryWindow, h => ShowWindowAsync(h, SW_RESTORE), SetForegroundWindow);
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>One permission to show one window, for an explicit user action. It ends when disposed or used.</summary>
    public static IDisposable Click()
    {
        var previous = Slot.Value;
        Slot.Value = new Permission();
        return new Scope(previous);
    }

    private sealed class Scope(Permission? previous) : IDisposable
    {
        public void Dispose()
        {
            if (Slot.Value is { } p) Interlocked.Exchange(ref p.Used, 1);
            Slot.Value = previous;
        }
    }

    /// <summary>A click on Show that found no window to act on is logged as well.</summary>
    public static void LogNotFound(int? pid, string? sessionId, bool running) =>
        LaunchGuard.LogEvent("SHOW", $"window=(none)  pid={pid?.ToString() ?? "?"}  session={(SessionStore.IsValidSessionId(sessionId) ? sessionId : "(none)")}  result={(running ? "not found" : "not running")}");

    public static ShowOutcome BringForward(FoundWindow window, string? sessionId,
        [CallerMemberName] string caller = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) =>
        BringForward(window, sessionId, Actions.Live, $"{System.IO.Path.GetFileName(file)}:{line} {caller}");

    internal static ShowOutcome BringForward(FoundWindow window, string? sessionId, Actions actions, string where)
    {
        var what = $"window={window.Kind}  hwnd=0x{window.Hwnd.ToInt64():X}  pid={window.OwnerPid}  session={(SessionStore.IsValidSessionId(sessionId) ? sessionId : "(none)")}  caller={where}";
        if (Slot.Value is not { } permission || Interlocked.Exchange(ref permission.Used, 1) != 0)
        {
            LaunchGuard.LogEvent("BLOCKED", "show  " + what + "  reason=not a click on Show");
            return ShowOutcome.Refused;
        }
        var expected = window.Kind == WindowKind.WindowsTerminal ? WindowFinder.TerminalClass : WindowFinder.ConsoleClass;
        if (window.Hwnd == IntPtr.Zero || actions.Query(window.Hwnd) is not { Visible: true } now || now.ClassName != expected || now.Pid != window.OwnerPid)
        {
            LaunchGuard.LogEvent("SHOW", what + "  result=gone");
            return ShowOutcome.Gone;
        }
        if (now.Minimised) actions.Restore(window.Hwnd); // only then: restoring a maximised window would resize it
        bool front = actions.ToFront(window.Hwnd);
        LaunchGuard.LogEvent("SHOW", what + $"  restored={(now.Minimised ? "yes" : "no")}  result={(front ? "in front" : "kept behind by Windows")}");
        return front ? ShowOutcome.Shown : ShowOutcome.KeptBehind;
    }
}
