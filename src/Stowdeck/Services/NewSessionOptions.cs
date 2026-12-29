namespace Stowdeck.Services;

/// <summary>One of the models or effort levels a new session can be given: what Claude Code calls it, and what you read.</summary>
public sealed record ClaudeChoice(string Key, string Name);

/// <summary>
/// What a new session starts with: an ID made here, so it's known before the session runs, and the model and effort you
/// chose. Those come from two fixed lists and are looked up there, so no text from anywhere else reaches a command line.
/// Null means Claude Code decides, as it does without Stowdeck.
/// </summary>
public sealed record NewSessionOptions
{
    /// <summary>Claude Code's own names for the latest model of each kind (claude --model).</summary>
    public static IReadOnlyList<ClaudeChoice> Models { get; } = new ClaudeChoice[] { new("fable", "Fable"), new("opus", "Opus"), new("sonnet", "Sonnet"), new("haiku", "Haiku") };

    /// <summary>The levels claude --effort takes. With one the model doesn't have, Claude Code uses the next lower one it does.</summary>
    public static IReadOnlyList<ClaudeChoice> Efforts { get; } = new ClaudeChoice[] { new("low", "Low"), new("medium", "Medium"), new("high", "High"), new("xhigh", "xHigh"), new("max", "Max") };

    public string Id { get; }
    public ClaudeChoice? Model { get; }
    public ClaudeChoice? Effort { get; }

    private NewSessionOptions(string id, ClaudeChoice? model, ClaudeChoice? effort) => (Id, Model, Effort) = (id, model, effort);

    /// <summary>Throws for a key that isn't in the list: better than quietly starting with something you didn't choose.</summary>
    public static NewSessionOptions Create(string? modelKey = null, string? effortKey = null) =>
        new(Guid.NewGuid().ToString("D"), Pick(Models, modelKey, nameof(modelKey)), Pick(Efforts, effortKey, nameof(effortKey)));

    private static ClaudeChoice? Pick(IReadOnlyList<ClaudeChoice> from, string? key, string name) =>
        key == null ? null : from.FirstOrDefault(c => c.Key == key) ?? throw new ArgumentException("Not one of the choices.", name);

    /// <summary>For claude's command line: fixed words, and an ID made of digits, a-f and hyphens.</summary>
    internal string Arguments => " --session-id " + Id + (Model == null ? "" : " --model " + Model.Key) + (Effort == null ? "" : " --effort " + Effort.Key);
}
