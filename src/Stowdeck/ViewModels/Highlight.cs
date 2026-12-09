using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Stowdeck.Services;

namespace Stowdeck.ViewModels;

/// <summary>
/// Shows text in a TextBlock with the search words highlighted. Use instead of Text:
/// <c>vm:Highlight.Text="{Binding MainLabel}" vm:Highlight.Query="{Binding Search.Query}"</c>.
/// </summary>
public static class Highlight
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Highlight), new PropertyMetadata(null, Changed));

    public static readonly DependencyProperty QueryProperty = DependencyProperty.RegisterAttached(
        "Query", typeof(SearchQuery), typeof(Highlight), new PropertyMetadata(null, Changed));

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);
    public static SearchQuery? GetQuery(DependencyObject d) => (SearchQuery?)d.GetValue(QueryProperty);
    public static void SetQuery(DependencyObject d, SearchQuery? value) => d.SetValue(QueryProperty, value);

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        var text = GetText(tb) ?? "";
        var query = GetQuery(tb);
        if (query == null || query.IsEmpty)
        {
            tb.Text = text; // also clears any highlighted runs
            return;
        }
        tb.Inlines.Clear();
        var back = tb.TryFindResource("SearchHit") as Brush ?? Brushes.Goldenrod;
        var fore = tb.TryFindResource("SearchHitText") as Brush ?? Brushes.Black;
        foreach (var (piece, hit) in SessionSearch.Split(text, query))
            tb.Inlines.Add(hit ? new Run(piece) { Background = back, Foreground = fore } : new Run(piece));
    }
}
