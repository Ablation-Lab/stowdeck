using System.Text;

namespace Stowdeck.Services;

/// <summary>
/// What was typed in the search box, split into words. Every word must match (in any field), case-insensitively.
/// </summary>
public sealed class SearchQuery : IEquatable<SearchQuery>
{
    public const int MaxTerms = 12;
    public const int MaxTermLength = 100;

    public static readonly SearchQuery Empty = new(Array.Empty<string>());

    private SearchQuery(IReadOnlyList<string> terms) => Terms = terms;

    public IReadOnlyList<string> Terms { get; }
    public bool IsEmpty => Terms.Count == 0;

    /// <summary>Splits on whitespace; repeated words count once. Very long input is capped (12 words of 100 characters).</summary>
    public static SearchQuery Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Empty;
        var terms = new List<string>();
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var term = word.Length > MaxTermLength ? word[..MaxTermLength] : word;
            if (!terms.Contains(term, StringComparer.OrdinalIgnoreCase)) terms.Add(term);
            if (terms.Count == MaxTerms) break;
        }
        return terms.Count == 0 ? Empty : new SearchQuery(terms);
    }

    public bool Equals(SearchQuery? other) =>
        other != null && other.Terms.Count == Terms.Count &&
        Terms.Zip(other.Terms).All(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase));

    public override bool Equals(object? obj) => Equals(obj as SearchQuery);

    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var t in Terms) h.Add(t, StringComparer.OrdinalIgnoreCase);
        return h.ToHashCode();
    }

    public override string ToString() => string.Join(" ", Terms);
}

/// <summary>
/// One piece of text a session can be found by. <paramref name="Shown"/> fields are visible on the row (its name
/// and folder), so a match there is highlighted in place; a match in a hidden one (the full folder path, the git
/// branch, a note) is spelled out on an extra line under the row, labelled with <paramref name="Label"/>.
/// </summary>
public sealed record SearchField(string Label, string? Text, bool Shown);

/// <param name="IsMatch">Every word matched somewhere.</param>
/// <param name="Detail">Where the words that aren't visible on the row matched, e.g. "Branch: promo-build", or null.</param>
public sealed record SearchMatch(bool IsMatch, string? Detail)
{
    public static readonly SearchMatch Everything = new(true, null);
    public static readonly SearchMatch Nothing = new(false, null);
}

/// <summary>The search box's matching rules (pure, unit-tested).</summary>
public static class SessionSearch
{
    public const int SnippetRadius = 50;
    private const int MaxFieldDetail = 120;

    public static bool Contains(string? text, string term) =>
        !string.IsNullOrEmpty(text) && text.Contains(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Matches a session against the query. <paramref name="conversation"/> holds, for each word found in the
    /// session's conversation, a snippet around it (null when conversations aren't being searched).
    /// </summary>
    public static SearchMatch Match(SearchQuery query, IReadOnlyList<SearchField> fields, IReadOnlyDictionary<string, string>? conversation = null)
    {
        if (query.IsEmpty) return SearchMatch.Everything;
        var details = new List<string>();
        string? snippet = null;
        foreach (var term in query.Terms)
        {
            if (fields.Any(f => f.Shown && Contains(f.Text, term))) continue;
            var hidden = fields.FirstOrDefault(f => !f.Shown && Contains(f.Text, term));
            if (hidden != null)
            {
                var line = hidden.Label + ": " + FieldDetail(hidden.Text!, term);
                if (!details.Contains(line, StringComparer.Ordinal)) details.Add(line);
                continue;
            }
            if (conversation != null && conversation.TryGetValue(term, out var s))
            {
                snippet ??= s;
                continue;
            }
            return SearchMatch.Nothing;
        }
        if (snippet != null) details.Add("In conversation: " + snippet);
        return new SearchMatch(true, details.Count == 0 ? null : string.Join("  ·  ", details));
    }

    /// <summary>A short field (a path, a branch) in full; a long one (a note) as a snippet around the word.</summary>
    private static string FieldDetail(string text, string term)
    {
        var flat = Flatten(text);
        if (flat.Length <= MaxFieldDetail) return flat;
        int i = flat.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        return i < 0 ? flat[..(MaxFieldDetail - 1)] + "…" : Snippet(flat, i, term.Length, SnippetRadius);
    }

    /// <summary>For each word of the query found in <paramref name="text"/>, a snippet around its first occurrence.</summary>
    public static Dictionary<string, string> FindInText(SearchQuery query, string text, int radius = SnippetRadius)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var term in query.Terms)
        {
            int i = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (i >= 0) found[term] = Snippet(text, i, term.Length, radius);
        }
        return found;
    }

    /// <summary>
    /// About <paramref name="radius"/> characters either side of a match, on one line, starting and ending at a
    /// word boundary where there is one nearby, with "…" where the text was cut.
    /// </summary>
    public static string Snippet(string text, int index, int length, int radius = SnippetRadius)
    {
        index = Math.Clamp(index, 0, text.Length);
        int start = Math.Max(0, index - radius);
        int end = Math.Min(text.Length, index + length + radius);
        if (start > 0)
        {
            int space = IndexOfWhiteSpace(text, start, index);
            if (space >= 0) start = space + 1;
        }
        if (end < text.Length)
        {
            int space = LastIndexOfWhiteSpace(text, index + length, end);
            if (space >= 0) end = space;
        }
        // Never split a surrogate pair (an emoji, say).
        if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start])) start++;
        if (end > 0 && end < text.Length && char.IsLowSurrogate(text[end])) end++;
        return (start > 0 ? "…" : "") + Flatten(text[start..end]) + (end < text.Length ? "…" : "");
    }

    private static int IndexOfWhiteSpace(string s, int from, int to)
    {
        for (int i = from; i < to; i++) if (char.IsWhiteSpace(s[i])) return i;
        return -1;
    }

    private static int LastIndexOfWhiteSpace(string s, int from, int to)
    {
        for (int i = to - 1; i >= from; i--) if (char.IsWhiteSpace(s[i])) return i;
        return -1;
    }

    /// <summary>Line breaks, tabs and runs of spaces become single spaces; control characters are dropped.</summary>
    public static string Flatten(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
            if (char.IsControl(ch)) continue;
            if (space) { sb.Append(' '); space = false; }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Splits text into pieces for highlighting: every occurrence of every word is a hit, overlapping or adjacent
    /// hits merge into one. With no query the whole text is one plain piece.
    /// </summary>
    public static List<(string Text, bool Hit)> Split(string? text, SearchQuery? query)
    {
        var parts = new List<(string, bool)>();
        if (string.IsNullOrEmpty(text)) return parts;
        if (query == null || query.IsEmpty) { parts.Add((text, false)); return parts; }

        var hit = new bool[text.Length];
        foreach (var term in query.Terms)
        {
            for (int i = text.IndexOf(term, StringComparison.OrdinalIgnoreCase); i >= 0;
                 i = i + 1 < text.Length ? text.IndexOf(term, i + 1, StringComparison.OrdinalIgnoreCase) : -1)
                for (int j = i; j < i + term.Length && j < text.Length; j++) hit[j] = true;
        }
        int startOfRun = 0;
        for (int i = 1; i <= text.Length; i++)
        {
            if (i < text.Length && hit[i] == hit[startOfRun]) continue;
            parts.Add((text[startOfRun..i], hit[startOfRun]));
            startOfRun = i;
        }
        return parts;
    }
}
