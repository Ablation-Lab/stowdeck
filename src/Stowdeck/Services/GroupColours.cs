namespace Stowdeck.Services;

/// <summary>
/// The six group colours, stored by key. The windows draw them from the theme (Group* in Themes/Dark.xaml and
/// Light.xaml); Windows Terminal tabs get one of the fixed values here, never anything from a file.
/// </summary>
public static class GroupColours
{
    private static readonly (string Key, string Name, string Tab)[] All =
    {
        ("teal", "Teal", "#4FB0A5"), ("violet", "Violet", "#A48AE0"), ("pink", "Pink", "#D583AE"),
        ("olive", "Olive", "#A3AD5C"), ("bronze", "Bronze", "#B58A5C"), ("slate", "Slate", "#8E99AB"),
    };

    public static IReadOnlyList<string> Keys { get; } = All.Select(c => c.Key).ToArray();

    /// <summary>The colour's entry; slate for a key that isn't one of the six.</summary>
    private static (string Key, string Name, string Tab) Of(string? key) => All.FirstOrDefault(c => c.Key == key) is { Key: not null } c ? c : All[^1];

    public static string Resolve(string? key) => Of(key).Key;
    public static string NameOf(string? key) => Of(key).Name;
    /// <summary>The value for Windows Terminal's --tabColor: always one of the six constants above.</summary>
    public static string TabColour(string? key) => Of(key).Tab;
    /// <summary>The theme resource with this colour's brush.</summary>
    public static string BrushKey(string? key) => "Group" + Of(key).Name;

    /// <summary>For a new group: the first colour no group uses yet, or the least used one.</summary>
    public static string Next(IEnumerable<string> used)
    {
        var counts = used.Select(Resolve).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        return Keys.OrderBy(k => counts.GetValueOrDefault(k)).First();
    }
}
