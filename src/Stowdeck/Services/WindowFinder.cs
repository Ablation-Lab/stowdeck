namespace Stowdeck.Services;

public enum WindowKind { Console, WindowsTerminal }

/// <summary>A window found for a session. <paramref name="Tabs"/>: how many terminal tabs or panes it holds (1 for a console window).</summary>
public sealed record FoundWindow(IntPtr Hwnd, int OwnerPid, WindowKind Kind, int Tabs = 1);

/// <summary>
/// Works out which window a running session is in. Read-only: it compares window classes and owners with the process's
/// parents, and sends nothing to any window. (<see cref="WindowGuard"/> is what brings one forward.)
///
/// The nearest process up the chain that owns a console window decides. A classic console window is the window itself.
/// A Windows Terminal tab has an invisible PseudoConsoleWindow, whose root owner is the Terminal window it's in. Any
/// other pseudo console (an editor's built-in terminal, say) has no such window, so the answer is "not found" rather
/// than a guess further up the chain.
/// </summary>
internal static class WindowFinder
{
    internal const string ConsoleClass = "ConsoleWindowClass", TerminalClass = "CASCADIA_HOSTING_WINDOW_CLASS";
    private const int MaxDepth = 16;

    /// <summary>Where the facts come from: the live system, or fakes in tests.</summary>
    internal sealed record Source(
        Func<IReadOnlyList<Native.ConsoleOwner>> ConsoleOwners,
        Func<int, Native.ProcessFacts> Query,
        Func<string?, bool?> IsGuiImage,
        Func<IntPtr, IntPtr> RootOwner,
        Func<IntPtr, Native.WindowFacts?> Window)
    {
        public static readonly Source Live = new(Native.ConsoleWindowOwners, Native.QueryProcess, Native.IsGuiImage, Native.RootOwner, Native.QueryWindow);
    }

    public static FoundWindow? Find(int pid, Source? source = null)
    {
        var src = source ?? Source.Live;
        var owners = src.ConsoleOwners();
        return Consoles(pid, owners, src).Select(o => Resolve(o, owners, src)).FirstOrDefault(w => w != null);
    }

    /// <summary>The console windows of the nearest process up the chain that owns one. None if that can't be told.</summary>
    internal static List<Native.ConsoleOwner> Consoles(int pid, IReadOnlyList<Native.ConsoleOwner> owners, Source src)
    {
        var facts = src.Query(pid);
        var seen = new HashSet<int>();
        for (int depth = 0; depth < MaxDepth && seen.Add(pid); depth++)
        {
            var mine = owners.Where(o => o.Pid == pid).ToList();
            if (mine.Count > 0) return mine;

            // A windowed program has no console to pass on, so whatever is above it is another program's window.
            if (depth > 0 && src.IsGuiImage(facts.ImagePath) == true) return new();
            if (facts.ParentPid is not int parent || parent <= 0) return new();
            var above = src.Query(parent);
            // The parent's PID may have been reused since: only a process that started first can be the parent.
            if (facts.CreationFileTimeUtc is not long child || above.CreationFileTimeUtc is not long older || older > child) return new();
            (pid, facts) = (parent, above);
        }
        return new();
    }

    /// <summary>
    /// The window of a terminal that was running at the last scan. Not running: that process has ended, or another one has
    /// its PID now, and then no window is looked for.
    /// </summary>
    public static (bool Running, FoundWindow? Window) FindTerminal(int? pid, long? created, Source? source = null)
    {
        if (pid is not { } root || created == null || (source ?? Source.Live).Query(root).CreationFileTimeUtc != created) return (false, null);
        return (true, Find(root, source));
    }

    private static FoundWindow? Resolve(Native.ConsoleOwner owner, IReadOnlyList<Native.ConsoleOwner> all, Source src)
    {
        if (owner.Hwnd == IntPtr.Zero) return null;
        if (owner.Kind == Native.ConsoleKind.Classic)
            return owner.Visible ? new FoundWindow(owner.Hwnd, owner.Pid, WindowKind.Console) : null;
        var root = src.RootOwner(owner.Hwnd);
        if (root == IntPtr.Zero || src.Window(root) is not { ClassName: TerminalClass, Visible: true } window) return null;
        int tabs = all.Count(o => o.Kind == Native.ConsoleKind.Pseudo && o.Hwnd != IntPtr.Zero && src.RootOwner(o.Hwnd) == root);
        return new FoundWindow(root, window.Pid, WindowKind.WindowsTerminal, Math.Max(1, tabs));
    }
}
