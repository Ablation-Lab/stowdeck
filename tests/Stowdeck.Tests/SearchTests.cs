using System.Diagnostics;
using System.Text;
using Stowdeck.Services;
using Xunit.Abstractions;

namespace Stowdeck.Tests;

public sealed class SearchQueryTests
{
    [Fact]
    public void SplitsOnWhitespaceAndDropsRepeats()
    {
        var q = SearchQuery.Parse("  promo\tbuild \n Promo  ");
        Assert.Equal(new[] { "promo", "build" }, q.Terms);
        Assert.False(q.IsEmpty);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t ")]
    public void BlankIsEmpty(string? text) => Assert.True(SearchQuery.Parse(text).IsEmpty);

    [Fact]
    public void CapsWordsAndLength()
    {
        var q = SearchQuery.Parse(string.Join(" ", Enumerable.Range(0, 30).Select(i => "w" + i)) + " " + new string('x', 500));
        Assert.Equal(SearchQuery.MaxTerms, q.Terms.Count);
        Assert.All(SearchQuery.Parse(new string('x', 500)).Terms, t => Assert.Equal(SearchQuery.MaxTermLength, t.Length));
    }

    [Fact]
    public void EqualityIgnoresCase()
    {
        Assert.Equal(SearchQuery.Parse("Promo Build"), SearchQuery.Parse("promo build"));
        Assert.NotEqual(SearchQuery.Parse("promo build"), SearchQuery.Parse("build promo"));
        Assert.Equal(SearchQuery.Parse("A b").GetHashCode(), SearchQuery.Parse("a B").GetHashCode());
    }
}

public sealed class SessionSearchMatchTests
{
    private static readonly SearchField[] Promo =
    {
        new("Name", "Promo organiser", Shown: true),
        new("Folder", "promorg", Shown: true),
        new("Folder", @"C:\Projects\promorg", Shown: false),
        new("Branch", "release-build", Shown: false),
        new("Note", null, Shown: false),
    };

    private static SearchMatch M(string q, IReadOnlyList<SearchField>? fields = null, IReadOnlyDictionary<string, string>? conv = null) =>
        SessionSearch.Match(SearchQuery.Parse(q), fields ?? Promo, conv);

    [Fact]
    public void EmptyQueryMatchesEverything() => Assert.Same(SearchMatch.Everything, M(""));

    [Fact]
    public void CaseInsensitiveSubstring()
    {
        Assert.True(M("PROMO").IsMatch);
        Assert.True(M("organ").IsMatch);
        Assert.Null(M("promo").Detail); // visible on the row: highlighted in place, no extra line
    }

    [Fact]
    public void EveryWordMustMatch_InAnyField()
    {
        var both = M("promo build");
        Assert.True(both.IsMatch);                       // "promo" in the name, "build" in the branch
        Assert.Equal("Branch: release-build", both.Detail);
        Assert.False(M("promo deploy").IsMatch);          // one word missing
        Assert.False(M("deploy").IsMatch);
    }

    [Fact]
    public void HiddenFieldsAreSpelledOut()
    {
        Assert.Equal(@"Folder: C:\Projects\promorg", M("projects").Detail);
        Assert.Equal(@"Folder: C:\Projects\promorg  ·  Branch: release-build", M("projects release").Detail);
        Assert.Equal("Branch: release-build", M("release build").Detail); // the same line once
    }

    [Fact]
    public void LongNotesShowASnippet()
    {
        var note = "Waiting on the council results. " + new string('a', 200) + " then ship the newsletter draft to the list";
        var m = M("newsletter", new[] { new SearchField("Note", note, false) });
        Assert.True(m.IsMatch);
        Assert.StartsWith("Note: …", m.Detail);
        Assert.Contains("newsletter", m.Detail);
        Assert.True(m.Detail!.Length < 140);
    }

    [Fact]
    public void ConversationHitsCountOnlyWhenGiven()
    {
        var conv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["invoice"] = "…send the invoice today…" };
        Assert.False(M("promo invoice").IsMatch);
        var m = M("promo invoice", conv: conv);
        Assert.True(m.IsMatch);
        Assert.Equal("In conversation: …send the invoice today…", m.Detail);
        // A word that's also in a field uses the field, not the conversation.
        Assert.Null(M("promo", conv: new Dictionary<string, string> { ["promo"] = "x" }).Detail);
    }

    [Fact]
    public void NullAndEmptyFieldsNeverMatch()
    {
        Assert.False(M("x", new[] { new SearchField("Name", null, true), new SearchField("Branch", "", false) }).IsMatch);
    }
}

public sealed class SnippetAndHighlightTests
{
    [Fact]
    public void SnippetCutsAtWordsAndMarksCuts()
    {
        var text = string.Join(" ", Enumerable.Range(0, 60).Select(i => "word" + i)) + " needle " + string.Join(" ", Enumerable.Range(0, 60).Select(i => "tail" + i));
        int i = text.IndexOf("needle", StringComparison.Ordinal);
        var s = SessionSearch.Snippet(text, i, 6, 30);
        Assert.StartsWith("…word", s);
        Assert.EndsWith("…", s);
        Assert.Contains("needle", s);
        Assert.DoesNotContain("  ", s);
        Assert.True(s.Length <= 6 + 2 * 30 + 2);
    }

    [Fact]
    public void SnippetOfShortTextHasNoEllipsisAndIsOneLine()
    {
        Assert.Equal("fix the promo\nbuild".Replace("\n", " "), SessionSearch.Snippet("fix the promo\nbuild", 8, 5));
    }

    [Fact]
    public void SnippetNeverSplitsASurrogatePair()
    {
        var text = new string('a', 40) + "😀" + "needle" + "😀" + new string('b', 40);
        int i = text.IndexOf("needle", StringComparison.Ordinal);
        foreach (var radius in Enumerable.Range(1, 45))
        {
            var s = SessionSearch.Snippet(text, i, 6, radius).Trim('…');
            Assert.False(char.IsLowSurrogate(s[0]), $"radius {radius}");
            Assert.False(char.IsHighSurrogate(s[^1]), $"radius {radius}");
        }
    }

    [Fact]
    public void FindInTextGivesASnippetPerWordFound()
    {
        var found = SessionSearch.FindInText(SearchQuery.Parse("Deploy staging missing"), "we should deploy to STAGING first");
        Assert.Equal(2, found.Count);
        Assert.Contains("deploy", found["deploy"]);
        Assert.Contains("STAGING", found["staging"]);
    }

    [Fact]
    public void SplitMarksEveryOccurrenceAndMergesOverlaps()
    {
        var parts = SessionSearch.Split("Promo build: promotion", SearchQuery.Parse("promo omo build"));
        Assert.Equal(new[] { ("Promo", true), (" ", false), ("build", true), (": ", false), ("promo", true), ("tion", false) }, parts);
        Assert.Equal("Promo build: promotion", string.Concat(parts.Select(p => p.Text)));
    }

    [Fact]
    public void SplitWithoutQueryIsOnePlainPiece()
    {
        Assert.Equal(new[] { ("abc", false) }, SessionSearch.Split("abc", null));
        Assert.Equal(new[] { ("abc", false) }, SessionSearch.Split("abc", SearchQuery.Empty));
        Assert.Empty(SessionSearch.Split("", SearchQuery.Parse("a")));
        Assert.Equal(new[] { ("aaa", true) }, SessionSearch.Split("aaa", SearchQuery.Parse("a")));
    }
}

public sealed class ConversationIndexTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "stowdeck-search-" + Guid.NewGuid().ToString("N"));

    public ConversationIndexTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static string User(string text, string extra = "") =>
        $$$"""{"parentUuid":null,{{{extra}}}"type":"user","message":{"role":"user","content":{{{System.Text.Json.JsonSerializer.Serialize(text)}}}},"timestamp":"2026-12-01T10:00:00Z"}""";

    private static string Assistant(params string[] blocks) =>
        $$$"""{"type":"assistant","message":{"role":"assistant","content":[{{{string.Join(",", blocks)}}}]}}""";

    private static string Text(string t) => $$$"""{"type":"text","text":{{{System.Text.Json.JsonSerializer.Serialize(t)}}}}""";

    private static string Extract(string line)
    {
        var sb = new StringBuilder();
        ConversationIndex.ExtractText(Encoding.UTF8.GetBytes(line), sb);
        return sb.ToString();
    }

    [Fact]
    public void KeepsTypedTextAndClaudesReplies()
    {
        Assert.Equal("fix the promo build\n", Extract(User("fix the promo build")));
        Assert.Equal("Done.\nAll green.\n", Extract(Assistant(Text("Done."), """{"type":"tool_use","name":"Bash","input":{"command":"secret-ish"}}""", Text("All green."))));
        // Content as an array of blocks, as Claude Code writes pasted text.
        Assert.Equal("hello\n", Extract("""{"type":"user","message":{"role":"user","content":[{"type":"text","text":"hello"}]}}"""));
    }

    [Fact]
    public void SkipsToolOutputThinkingMetaAndSubagents()
    {
        Assert.Equal("", Extract("""{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"x","content":"file contents"}]}}"""));
        Assert.Equal("", Extract(Assistant("""{"type":"thinking","thinking":"private reasoning"}""")));
        Assert.Equal("", Extract(User("meta text", "\"isMeta\":true,")));
        Assert.Equal("", Extract(User("subagent prompt", "\"isSidechain\":true,")));
        Assert.Equal("", Extract(User("<command-name>/clear</command-name>")));
        Assert.Equal("", Extract(User("[Request interrupted by user]")));
        Assert.Equal("", Extract("""{"type":"summary","summary":"user said type":"user" in text"}"""));
        Assert.Equal("", Extract("""{"type":"ai-title","aiTitle":"Promo"}"""));
    }

    [Fact]
    public void IgnoresBrokenLines()
    {
        Assert.Equal("", Extract("""{"type":"user","message":{"role":"user","content":"cut off"""));
        Assert.Equal("", Extract("not json \"type\":\"user\""));
        Assert.Equal("", Extract(""));
    }

    [Fact]
    public void SpacedJsonWorksToo()
    {
        Assert.Equal("spaced\n", Extract("""{"type": "user", "message": {"role": "user", "content": "spaced"}}"""));
        Assert.Equal("reply\n", Extract("""{ "type" : "assistant", "message" : { "content" : [ { "type" : "text", "text" : "reply" } ] } }"""));
    }

    [Fact]
    public void TypeAfterMessageStillCounts()
    {
        Assert.Equal("late type\n", Extract("""{"message":{"content":"late type"},"type":"user"}"""));
    }

    [Fact]
    public void ReadsIncrementallyAndNeverWrites()
    {
        var path = Path.Combine(_dir, "a.jsonl");
        File.WriteAllText(path, User("first message about invoices") + "\n" + Assistant(Text("noted")) + "\n");
        var before = File.ReadAllBytes(path);
        var stamp = File.GetLastWriteTimeUtc(path);

        var index = new ConversationIndex();
        var hits = index.Search(SearchQuery.Parse("invoices"), new[] { path });
        Assert.Contains("invoices", hits[path]["invoices"]);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));

        // A line being written (no newline yet) waits; once complete it's picked up.
        File.AppendAllText(path, User("second about the newsletter"));
        Assert.Empty(index.Search(SearchQuery.Parse("newsletter"), new[] { path }));
        File.AppendAllText(path, "\n");
        Assert.Single(index.Search(SearchQuery.Parse("newsletter"), new[] { path }));
        Assert.Equal("first message about invoices\nnoted\nsecond about the newsletter\n", index.TextOf(path));

        // Rewritten shorter: starts again rather than reading from the old offset.
        File.WriteAllText(path, User("replaced") + "\n");
        Assert.Equal("replaced\n", index.TextOf(path));
    }

    [Fact]
    public void MissingFilesAreSkippedAndUnlistedOnesForgotten()
    {
        var a = Path.Combine(_dir, "a.jsonl");
        File.WriteAllText(a, User("alpha") + "\n");
        var index = new ConversationIndex();
        Assert.Single(index.Search(SearchQuery.Parse("alpha"), new[] { a, Path.Combine(_dir, "missing.jsonl") }));
        Assert.Equal(2, index.Size.Sessions);
        index.Search(SearchQuery.Parse("alpha"), Array.Empty<string>());
        Assert.Equal(0, index.Size.Sessions);
    }

    [Fact]
    public void CancelledSearchThrowsAndTheNextOneFinishes()
    {
        var path = Path.Combine(_dir, "big.jsonl");
        File.WriteAllLines(path, Enumerable.Range(0, 3000).Select(i => User("line " + i + " " + new string('x', 500))));
        var index = new ConversationIndex();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => index.Search(SearchQuery.Parse("line"), new[] { path }, cts.Token));
        Assert.StartsWith("…line 2999", index.Search(SearchQuery.Parse("2999"), new[] { path })[path]["2999"]);
    }
}

/// <summary>
/// Times "Search conversations" over the real ~/.claude transcripts (read-only), printing only counts and times.
/// Runs only when SK_LIVE=1:  $env:SK_LIVE=1; dotnet test --filter LiveConversationSearch --logger "console;verbosity=detailed"
/// </summary>
public sealed class LiveConversationSearchTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void LiveConversationSearch()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("SK_LIVE") == "1", "Reads the real ~/.claude data; set SK_LIVE=1 to run.");
        var store = new SessionStore();
        foreach (var days in new[] { 1, 7, 30 })
        {
            var sw = Stopwatch.StartNew();
            var recent = store.GetRecent(DateTimeOffset.Now.AddDays(-days));
            var listMs = sw.ElapsedMilliseconds;
            var files = recent.Select(r => r.FilePath).ToList();
            long bytes = files.Sum(f => new FileInfo(f).Length);
            var fields = recent.Select(r => new[]
            {
                new SearchField("Name", r.Title, true), new SearchField("Folder", r.ProjectDir, false), new SearchField("Branch", r.GitBranch, false),
            }).ToList();

            var index = new ConversationIndex();
            sw.Restart();
            index.Search(SearchQuery.Parse("zzqqxx"), files);
            var buildMs = sw.ElapsedMilliseconds;
            var (sessions, chars) = index.Size;
            sw.Restart();
            var hits = index.Search(SearchQuery.Parse("build test"), files);
            var searchMs = sw.ElapsedMilliseconds;
            sw.Restart();
            int fieldMatches = 0;
            for (int i = 0; i < 100; i++) fieldMatches = fields.Count(f => SessionSearch.Match(SearchQuery.Parse("promo build"), f).IsMatch);
            var fieldUs = sw.Elapsed.TotalMicroseconds / 100;

            // Sanity check: the first prompt Stowdeck already shows should be in the index (counts only, no text printed).
            int withPrompt = recent.Count(r => r.FirstPrompt != null);
            int found = recent.Count(r => r.FirstPrompt is { } p &&
                SessionSearch.Flatten(index.TextOf(r.FilePath)).Contains(p.Length > 40 ? p[..40] : p, StringComparison.Ordinal));

            output.WriteLine($"{days,2} day(s): {recent.Count} sessions, {bytes / 1e6:F0} MB of transcripts, list {listMs} ms");
            output.WriteLine($"    first prompt found in the index for {found} of {withPrompt} sessions");
            output.WriteLine($"    conversation index: first build {buildMs} ms, {sessions} sessions, {chars / 1e6:F1} M chars");
            output.WriteLine($"    search \"build test\" after build: {searchMs} ms, {hits.Count} sessions with a hit");
            output.WriteLine($"    name/folder/branch match over the list: {fieldUs:F0} µs ({fieldMatches} match \"promo build\")");
        }
    }
}
