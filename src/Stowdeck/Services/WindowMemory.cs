using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace Stowdeck.Services;

/// <summary>
/// Where the window was, the tab it was on and Recent's time range, in %APPDATA%\Stowdeck\window.json. Losing it only
/// means starting at the default size on the Current tab, so nothing here ever gets in the way of opening or closing.
/// </summary>
public sealed class WindowMemory
{
    public sealed record State
    {
        public double? Left { get; init; }
        public double? Top { get; init; }
        public double? Width { get; init; }
        public double? Height { get; init; }
        public bool Maximised { get; init; }
        public string? Tab { get; init; }
        public int? RecentDays { get; init; }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string _path;

    public WindowMemory(string? path = null) => _path = path ?? Path.Combine(AppPaths.DataDir, "window.json");

    public State Load()
    {
        try
        {
            if (!File.Exists(_path) || new FileInfo(_path).Length > 64 * 1024) return new State();
            return JsonSerializer.Deserialize<State>(File.ReadAllText(_path, Encoding.UTF8), Json) ?? new State();
        }
        catch
        {
            return new State();
        }
    }

    public void Save(State state)
    {
        var tmp = _path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, Json), new UTF8Encoding(false));
            File.Move(tmp, _path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    /// <summary>
    /// Where to put the window, in the same units as <paramref name="screens"/> (each screen without its taskbar). The size
    /// is kept within the screen and never below the smallest one. Position null: centre it, because nothing was saved or
    /// its title bar would be on no screen, where you couldn't reach it.
    /// </summary>
    internal static (Point? Position, Size Size) Place(State saved, IReadOnlyList<Rect> screens, Size normal, Size smallest)
    {
        static bool Usable(double? v) => v is { } d && double.IsFinite(d) && Math.Abs(d) < 100_000;
        double width = Usable(saved.Width) && saved.Width > 0 ? saved.Width!.Value : normal.Width, height = Usable(saved.Height) && saved.Height > 0 ? saved.Height!.Value : normal.Height;
        Rect? on = null;
        if (Usable(saved.Left) && Usable(saved.Top))
        {
            // Enough of the title bar to see and drag: 80 wide, and its full height at the top edge.
            var bar = new Rect(saved.Left!.Value, saved.Top!.Value, width, 24);
            foreach (var s in screens)
            {
                var seen = Rect.Intersect(s, bar);
                if (!seen.IsEmpty && seen.Width >= 80 && seen.Height >= 16) { on = s; break; }
            }
        }
        var limit = on ?? (screens.Count > 0 ? screens[0] : new Rect(0, 0, width, height));
        var size = new Size(Math.Max(smallest.Width, Math.Min(width, limit.Width)), Math.Max(smallest.Height, Math.Min(height, limit.Height)));
        return (on == null ? null : new Point(saved.Left!.Value, saved.Top!.Value), size);
    }
}
