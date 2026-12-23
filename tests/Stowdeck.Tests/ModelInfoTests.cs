using System.Text;
using System.Text.Json;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck.Tests;

/// <summary>The model column: what's read from a transcript's latest reply, and how it's worded.</summary>
public sealed class ModelInfoTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sk-model-" + Guid.NewGuid().ToString("N"));
    private const string Id = "11111111-2222-3333-4444-555555555555";
    private const string Cwd = @"C:\Work\my-proj";

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string FilePath => Path.Combine(_root, SessionStore.EncodeProjectDir(Cwd), Id + ".jsonl");

    private void Append(params object[] records)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.AppendAllText(FilePath, string.Concat(records.Select(r => (r as string ?? JsonSerializer.Serialize(r)) + "\n")), new UTF8Encoding(false));
    }

    private static object User(string text) => new { type = "user", isSidechain = false, message = new { role = "user", content = text }, timestamp = "2026-12-01T10:00:00Z", cwd = Cwd };

    private static object Reply(string model, string? effort = "high", int input = 2, int created = 3000, int read = 309_000, bool sidechain = false, string at = "2026-12-01T10:00:05Z")
    {
        var r = new Dictionary<string, object?>
        {
            ["type"] = "assistant", ["isSidechain"] = sidechain, ["timestamp"] = at, ["cwd"] = Cwd,
            ["message"] = new { role = "assistant", model, content = Array.Empty<object>(), usage = new { input_tokens = input, cache_creation_input_tokens = created, cache_read_input_tokens = read, output_tokens = 777 } },
        };
        if (effort != null) r["effort"] = effort;
        return r;
    }

    private ModelInfo? Read() => new SessionStore(_root).GetSessionFromFile(FilePath)?.Model;

    // ------------------------------------------------------------ names

    [Theory]
    [InlineData("claude-opus-5-6", "Opus 5.6")]
    [InlineData("claude-opus-5-6-20261101", "Opus 5.6")]
    [InlineData("claude-opus-5-20260101", "Opus 5")]
    [InlineData("claude-sonnet-5-6@20261101", "Sonnet 5.6")]
    [InlineData("claude-haiku-5-5", "Haiku 5.5")]
    [InlineData("claude-newfamily-12-34", "Newfamily 12.34")] // not a model that exists: new ones work without an update
    [InlineData("claude-3-5-sonnet-20241022", "Sonnet 3.5")]
    [InlineData("claude-3-opus-20240229", "Opus 3")]
    [InlineData("us.anthropic.claude-opus-5-6-v1:0", "Opus 5.6")]
    [InlineData("claude-opus-5-6[1m]", "Opus 5.6")]
    [InlineData("claude-opus-latest", "claude-opus-latest")]   // not a shape we know: shown as it is
    [InlineData("claude-opus-5-6-preview", "claude-opus-5-6-preview")]
    [InlineData("my-gateway/model", "my-gateway/model")]
    [InlineData("claude-opus-5-6\n", "claude-opus-5-6\n")]
    public void IdsBecomeNames(string id, string name) => Assert.Equal(name, ModelInfo.NameOf(id));

    [Theory]
    [InlineData(0, "0 context")]
    [InlineData(950, "950 context")]
    [InlineData(1000, "1k context")]
    [InlineData(311_499, "311k context")]
    [InlineData(311_500, "312k context")]
    [InlineData(999_499, "999k context")]
    [InlineData(999_600, "1M context")]
    [InlineData(1_240_000, "1.24M context")]
    public void ContextIsRounded(long tokens, string label) => Assert.Equal(label, ModelInfo.ContextLabel(tokens));

    // ------------------------------------------------------------ reading

    [Fact]
    public void TheLatestMainReplyDecides()
    {
        Append(User("hi"), Reply("claude-sonnet-5-6", "medium", 1, 1, 1), Reply("claude-opus-5-6", "xhigh"));
        var m = Read()!;
        Assert.Equal("Opus 5.6 · xhigh", m.Label);
        Assert.Equal("312k context", m.Context);
        Assert.Equal(312_002, m.ContextTokens); // the three input counts, not the output
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T10:00:05Z"), m.At);

        // Neither a subagent's reply nor one Claude Code wrote itself changes it.
        Append(Reply("claude-haiku-5-5", "low", 5, 5, 5, sidechain: true), Reply("<synthetic>", null, 0, 0, 0));
        Assert.Equal(m, Read());
    }

    [Fact]
    public void AChangeShowsAfterTheNextReplyAndIsReadIncrementally()
    {
        Append(User("hi"), Reply("claude-opus-5-5"));
        var store = new SessionStore(_root);
        Assert.Equal("Opus 5.5 · high", store.GetSessionFromFile(FilePath)!.Model!.Label);
        Append(new { type = "user", message = new { role = "user", content = "<command-name>/model</command-name>" }, timestamp = "2026-12-01T10:01:00Z" });
        Assert.Equal("Opus 5.5 · high", store.GetSessionFromFile(FilePath)!.Model!.Label); // no reply yet
        Append(Reply("claude-opus-5-6", "low"));
        Assert.Equal("Opus 5.6 · low", store.GetSessionFromFile(FilePath)!.Model!.Label);
    }

    [Fact]
    public void EffortIsNeverFilledIn()
    {
        Append(User("hi"), Reply("claude-opus-5-6", "high"), Reply("claude-opus-5-6", null));
        var m = Read()!;
        Assert.Null(m.Effort); // not carried over from the reply before
        Assert.Equal("Opus 5.6", m.Label);
        Assert.DoesNotContain("Effort", m.Describe(_ => "now"));
    }

    [Fact]
    public void NoReplyLeavesItBlank()
    {
        Append(User("hi"));
        var info = new SessionStore(_root).GetSessionFromFile(FilePath)!;
        Assert.Null(info.Model);
        var row = new RecentRow { Info = info };
        Assert.Equal("", row.ModelText);
        Assert.Equal("", row.ContextText);
        Assert.Null(row.ModelTooltip);
    }

    [Fact]
    public void OddValuesAreIgnoredNotShown()
    {
        Append(User("hi"),
            """{"type":"assistant","message":{"model":7,"usage":"x"},"effort":{"a":1},"timestamp":"nonsense"}""",
            """{"type":"assistant","message":"text"}""");
        Assert.Null(Read());
        Append("""{"type":"assistant","message":{"model":"claude-opus-5-6","usage":{"input_tokens":-5,"cache_read_input_tokens":"9"}},"effort":["high"]}""");
        var m = Read()!;
        Assert.Equal(("Opus 5.6", ""), (m.Label, m.Context));
    }

    /// <summary>A big transcript is read by its first 256 KB and last 1 MB. An old reply in the head must not pass for the latest.</summary>
    [Fact]
    public void ABigTranscriptWithNoReplyInItsTailStaysBlank()
    {
        var filler = JsonSerializer.Serialize(new { type = "attachment", data = new string('x', 100_000) });
        Append(User("hi"), Reply("claude-sonnet-5-5"));
        Append(Enumerable.Repeat((object)filler, 90).ToArray()); // about 9 MB
        var store = new SessionStore(_root);
        var info = store.GetSessionFromFile(FilePath)!;
        Assert.Equal("hi", info.FirstPrompt);
        Assert.Null(info.Model);
        Append(Reply("claude-opus-5-6")); // what's added later is read as usual
        Assert.Equal("Opus 5.6 · high", store.GetSessionFromFile(FilePath)!.Model!.Label);
        Assert.Equal("Opus 5.6 · high", Read()!.Label); // and a fresh look finds it in the tail
    }

    [Fact]
    public void TheTooltipHasTheFullIdTheTimeAndTheExactCount()
    {
        Append(User("hi"), Reply("claude-opus-5-6-20261101"));
        var tip = new RecentRow { Info = new SessionStore(_root).GetSessionFromFile(FilePath)! }.ModelTooltip!;
        Assert.Contains("claude-opus-5-6-20261101", tip);
        Assert.Contains("312,002 tokens", tip);
        Assert.Contains("From the reply at: ", tip);
        Assert.Contains("latest reply, so a change shows after the next one", tip);
    }

    // ------------------------------------------------------------ the hidden "Terminal:" line

    [Theory]
    [InlineData("Terminal: Harbor (Stowdeck) Thanks for the update.", "Thanks for the update.")]
    [InlineData("Terminal: card lab 2 (my-app) Next: the menu (File)", "Next: the menu (File)")]
    [InlineData("Terminal: Harbor (Stowdeck)", "Terminal: Harbor (Stowdeck)")]          // nothing else to show
    [InlineData("Terminal: it crashed, see the log", "Terminal: it crashed, see the log")] // an ordinary sentence
    [InlineData("Please open Terminal: A (B) now", "Please open Terminal: A (B) now")]
    public void ALeadingTerminalLineIsLeftOutOfTheList(string message, string shown) => Assert.Equal(shown, PromptText.Shown(message));

    [Fact]
    public void TheFullMessageStaysInTheTooltipAndInSearch()
    {
        var row = new RecentRow { Info = new SessionInfo { SessionId = Id, FilePath = "f", ProjectDir = Cwd, Title = "Fix login", LastPrompt = "Terminal: Harbor (Stowdeck) Please fix it", LastActive = DateTimeOffset.Now } };
        Assert.Equal("Please fix it", row.Summary);
        Assert.Contains("Terminal: Harbor (Stowdeck) Please fix it", row.Tooltip);
        Assert.True(SessionSearch.Match(SearchQuery.Parse("harbor"), row.SearchFields().ToList()).IsMatch);
    }

    // ------------------------------------------------------------ columns

    [Fact]
    public void ANarrowWindowDropsTheFolderFirstThenTheContext()
    {
        var c = new RowColumns();
        c.Fit(980);
        Assert.Equal((System.Windows.Visibility.Visible, System.Windows.Visibility.Visible), (c.FolderVisibility, c.ContextVisibility));
        Assert.True(c.Folder.Value > 0);
        c.Fit(780);
        Assert.Equal((System.Windows.Visibility.Collapsed, System.Windows.Visibility.Visible), (c.FolderVisibility, c.ContextVisibility));
        Assert.Equal(0, c.Folder.Value);
        c.Fit(560);
        Assert.Equal((System.Windows.Visibility.Collapsed, System.Windows.Visibility.Collapsed), (c.FolderVisibility, c.ContextVisibility));
        Assert.True(c.Status.Value >= 90); // the status always has room
    }
}
