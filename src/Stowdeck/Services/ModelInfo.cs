using System.Globalization;
using System.Text.RegularExpressions;

namespace Stowdeck.Services;

/// <summary>
/// What the latest main-conversation reply in a transcript says about itself: the model's ID, the effort level (only if
/// Claude Code recorded one on that reply) and how many tokens of context it was given. Nothing here is ever taken from
/// settings or guessed.
/// </summary>
public sealed record ModelInfo(string ModelId, string? Effort, long? ContextTokens, DateTimeOffset? At)
{
    private const int MaxIdLength = 80, MaxEffortLength = 20;

    // claude-opus-5-6, claude-opus-5-20260101, claude-opus-5-6@20260101, us.anthropic.claude-opus-5-6-v1:0
    private static readonly Regex Current = new(
        @"\A(?:[a-z]{2,8}\.)?(?:anthropic\.)?claude-(?<family>[a-z]{3,20})-(?<major>\d{1,2})(?:-(?<minor>\d{1,2}))?(?:[-@]\d{8})?(?:-v\d{1,2}(?::\d{1,2})?)?(?:\[\w{1,6}\])?\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    // The older order: claude-3-5-sonnet-20241022
    private static readonly Regex Older = new(
        @"\A(?:[a-z]{2,8}\.)?(?:anthropic\.)?claude-(?<major>\d{1,2})(?:-(?<minor>\d{1,2}))?-(?<family>[a-z]{3,20})(?:[-@]\d{8})?(?:-v\d{1,2}(?::\d{1,2})?)?(?:\[\w{1,6}\])?\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>"Opus 5.6" for claude-opus-5-6, whatever the family and number; an ID of any other shape is shown as it is.</summary>
    public static string NameOf(string id)
    {
        var m = Current.Match(id);
        if (!m.Success) m = Older.Match(id);
        if (!m.Success) return id;
        var family = m.Groups["family"].Value.ToLowerInvariant();
        return char.ToUpperInvariant(family[0]) + family[1..] + " " + m.Groups["major"].Value + (m.Groups["minor"].Success ? "." + m.Groups["minor"].Value : "");
    }

    /// <summary>"312k context"; the exact count is in the tooltip.</summary>
    public static string ContextLabel(long tokens) => tokens switch
    {
        < 1000 => tokens.ToString(CultureInfo.InvariantCulture) + " context",
        < 999_500 => ((tokens + 500) / 1000).ToString(CultureInfo.InvariantCulture) + "k context",
        _ => (tokens / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "M context",
    };

    public string Name => NameOf(ModelId);
    /// <summary>The first line of the model column: "Opus 5.6 · high", or the model alone when no effort was recorded.</summary>
    public string Label => Effort == null ? Name : Name + " · " + Effort;
    /// <summary>The second line: the context in use. Empty when the reply didn't say.</summary>
    public string Context => ContextTokens is { } n ? ContextLabel(n) : "";

    public string Describe(Func<DateTimeOffset?, string> when)
    {
        var lines = new List<string> { "Model: " + ModelId };
        if (Effort != null) lines.Add("Effort: " + Effort);
        if (ContextTokens is { } n) lines.Add("Context in use: " + n.ToString("N0", CultureInfo.InvariantCulture) + " tokens");
        if (At is { } at) lines.Add("From the reply at: " + when(at));
        lines.Add("This is the model of the latest reply, so a change shows after the next one.");
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The values as read from a transcript, tidied (no control or invisible characters, sensible lengths). Null for a
    /// missing model and for &lt;synthetic&gt; messages, which Claude Code writes itself.
    /// </summary>
    public static ModelInfo? From(string? modelId, string? effort, long? contextTokens, DateTimeOffset? at)
    {
        var id = Tidy(modelId, MaxIdLength);
        if (id == null || id == "<synthetic>") return null;
        return new ModelInfo(id, Tidy(effort, MaxEffortLength), contextTokens is >= 0 ? contextTokens : null, at);
    }

    private static string? Tidy(string? s, int max) => NicknameStore.Clean(s) is { } c ? (c.Length > max ? c[..max] : c) : null;
}

/// <summary>What a list shows of your last message.</summary>
public static class PromptText
{
    // "Terminal: Harbor (Stowdeck) Thanks for…": the first line some prompts start with, to say which window they're for.
    // Transcripts keep the last message with its line breaks flattened, so the closing bracket marks the end of the line.
    private static readonly Regex TerminalLine = new(@"\ATerminal: [^()]{1,60} \([^()]{1,40}\)\s+(?=\S)", RegexOptions.CultureInvariant);

    /// <summary>The message without a leading "Terminal: name (project)" line. A message that's only that line is kept.</summary>
    public static string? Shown(string? message) => message == null ? null : TerminalLine.Replace(message, "", 1);
}
