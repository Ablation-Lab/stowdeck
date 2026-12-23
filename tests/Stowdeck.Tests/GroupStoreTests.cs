using System.Text.Json;
using System.Text.Json.Nodes;
using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.Tests;

/// <summary>groups.json: nothing you or a later version wrote is ever lost, and a damaged file is never written over.</summary>
public sealed class GroupStoreTests : IDisposable
{
    private const string A = "aaaa1111-0000-4000-8000-000000000001", B = "bbbb2222-0000-4000-8000-000000000002";
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sk-groups-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "groups.json");

    public GroupStoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private GroupStore Store(string? json = null)
    {
        if (json != null) File.WriteAllText(FilePath, json);
        return new GroupStore(FilePath);
    }

    private JsonNode OnDisk() => JsonNode.Parse(File.ReadAllText(FilePath))!;

    [Fact]
    public void StartsEmptyAndRoundTrips()
    {
        var store = Store();
        Assert.Empty(store.Current.Groups);
        Assert.Null(store.Problem);
        Assert.False(store.Update(_ => false));
        Assert.False(File.Exists(FilePath)); // nothing changed: nothing written

        string id = "";
        Assert.True(store.Update(d =>
        {
            var g = GroupRules.Create(d, "  My \u202E apps\r\n", "violet");
            id = g.Id;
            GroupRules.Move(d, new[] { new GroupMember(A, @"C:\a", "Fix login") }, g.Id, Now);
            GroupRules.SetFolders(d, g, new[] { @"C:\a\" }, Now);
            g.Terminals.Add(new SnapshotTerminal { Kind = "terminal", Label = "node", ProjectDir = @"C:\a", CommandLine = "\"C:\\n.exe\" x" });
            return true;
        }));
        Assert.True(SessionGroup.IsValidId(id));

        var g2 = Assert.Single(new GroupStore(FilePath).Current.Groups);
        Assert.Equal((id, "My apps", "violet", false), (g2.Id, g2.Name, g2.Colour, g2.Folded));
        Assert.Equal((A, "hand", @"C:\a", "Fix login"), (g2.Sessions[0].Id, g2.Sessions[0].AddedBy, g2.Sessions[0].Folder, g2.Sessions[0].Title));
        Assert.Equal((@"C:\a", Now), (g2.Folders[0].Path, g2.Folders[0].Since));
        Assert.Equal("node", g2.Terminals[0].Label);
        Assert.Contains("\"name\": \"My apps\"", File.ReadAllText(FilePath)); // readable
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]                                     // cut off by a power cut
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("""{ "version": 1, "groups": {} }""")]
    [InlineData("""{ "version": 1, "groups": "none" }""")]
    [InlineData("""{ "groups": [], "groups": [ { "id": "abcd1234" } ] }""")] // a key given twice: one of them would be lost
    [InlineData("""{ "groups": [] /* mine */ }""")]                          // so would a comment
    public void AnUnreadableFileIsKeptAndNeverWrittenOver(string damaged)
    {
        var store = Store(damaged);
        Assert.Empty(store.Current.Groups);
        Assert.Contains(FilePath, store.Problem);
        Assert.Throws<GroupsUnreadableException>(() => store.Update(d => { GroupRules.Create(d, "New", "teal"); return true; }));
        Assert.Equal(damaged, File.ReadAllText(FilePath));

        File.WriteAllText(FilePath, """{ "groups": [ { "id": "abcd1234", "name": "Fixed" } ] }"""); // you repaired it: no restart needed
        Assert.Equal("Fixed", Assert.Single(store.Current.Groups).Name);
        Assert.Null(store.Problem);
    }

    [Fact]
    public void AFileInAnotherEncodingIsNotSavedWithItsLettersDamaged()
    {
        var store = Store();
        var ansi = System.Text.Encoding.Latin1.GetBytes("{ \"groups\": [ { \"id\": \"abcd1234\", \"name\": \"Caf\u00e9\" } ] }"); // as Windows PowerShell's Set-Content writes it
        File.WriteAllBytes(FilePath, ansi);
        Assert.Contains("UTF-8", store.Problem);
        Assert.Throws<GroupsUnreadableException>(() => store.Update(d => { d.Groups.Clear(); return true; }));
        Assert.Equal(ansi, File.ReadAllBytes(FilePath));

        foreach (var encoding in new System.Text.Encoding[] { new System.Text.UTF8Encoding(true), new System.Text.UnicodeEncoding(false, true), new System.Text.UnicodeEncoding(true, true) }) // Notepad's others are fine
        {
            File.WriteAllText(FilePath, "{ \"groups\": [ { \"id\": \"abcd1234\", \"name\": \"Caf\u00e9\" } ] }", encoding);
            File.SetLastWriteTimeUtc(FilePath, DateTime.UtcNow.AddMinutes(encoding.CodePage % 97 + 1));
            Assert.Equal("Caf\u00e9", Assert.Single(store.Current.Groups).Name);
        }
    }

    [Fact]
    public void TextThatCouldntBeSavedAgainCountsAsUnreadable()
    {
        const string half = """{ "groups": [ { "id": "abcd1234", "name": "Half an emoji \ud83d" } ] }""";
        var store = Store(half);
        if (store.Problem == null) store.Update(d => { d.Groups[0].Folded = true; return true; }); // either it can be saved, or it's left alone
        else Assert.Equal(half, File.ReadAllText(FilePath));
    }

    [Fact]
    public void AFileMadeByAnotherProgramInTheMeantimeIsKept()
    {
        var store = Store();
        int runs = 0;
        store.Update(d =>
        {
            if (++runs == 1) File.WriteAllText(FilePath, """{ "groups": [ { "id": "abcd1234", "name": "Just made" } ] }""");
            GroupRules.Create(d, "Mine", "teal");
            return true;
        });
        Assert.Equal(new[] { "Just made", "Mine" }, store.Current.Groups.Select(g => g.Name).Order());
    }

    [Fact]
    public void ALockedFileIsNotTakenForAnEmptyOne()
    {
        var store = Store("""{ "groups": [ { "id": "abcd1234", "name": "Apps" } ] }""");
        Assert.Single(store.Current.Groups);
        File.SetLastWriteTimeUtc(FilePath, DateTime.UtcNow.AddMinutes(1)); // so it's read again
        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Single(store.Current.Groups); // still shown
            Assert.NotNull(store.Problem);
            Assert.Throws<GroupsUnreadableException>(() => store.Update(d => { d.Groups.Clear(); return true; }));
        }
        Assert.Null(store.Problem);
        Assert.Single(store.Current.Groups);
    }

    [Theory]
    [InlineData("abcd123")]
    [InlineData("abcd12345")]
    [InlineData("ABCD1234")]
    [InlineData("abcd 234")]
    [InlineData("abcd123;")]
    [InlineData("abcd123\n")]
    [InlineData("abcd12٣٤")]   // digits, but not 0-9
    [InlineData("àbcd1234")]
    [InlineData("\" ; calc")]
    [InlineData("")]
    [InlineData(null)]
    public void OnlyTheExactIdFormIsAccepted(string? id)
    {
        Assert.False(SessionGroup.IsValidId(id));
        var store = Store(new JsonObject { ["groups"] = new JsonArray(new JsonObject { ["id"] = id, ["name"] = "Odd" }, new JsonObject { ["id"] = "good0001", ["name"] = "Good" }) }.ToJsonString());
        Assert.Equal("good0001", Assert.Single(store.Current.Groups).Id);
        store.Update(d => { d.Groups[0].Folded = true; return true; });
        Assert.Equal("Odd", (string?)OnDisk()["groups"]![1]!["name"]); // not used, but not thrown away either
        Assert.Equal(id, (string?)OnDisk()["groups"]![1]!["id"]);
    }

    [Fact]
    public void NewIdsHaveTheRightFormAndAreNotReused()
    {
        var ids = Enumerable.Range(0, 200).Select(_ => SessionGroup.NewId(_ => false)).ToList();
        Assert.All(ids, id => Assert.True(SessionGroup.IsValidId(id)));
        Assert.Equal(200, ids.Distinct().Count());
        int asked = 0;
        SessionGroup.NewId(_ => ++asked < 3);
        Assert.Equal(3, asked);
    }

    [Fact]
    public void UnknownFieldsAndUnusableEntriesSurviveAChange()
    {
        var store = Store($$"""
            {
              "version": 7, "madeBy": { "x": [1, 2] },
              "groups": [
                { "id": "abcd1234", "name": "Apps", "colour": "puce", "order": 5, "icon": "star",
                  "folders": [ { "path": "C:\\a", "since": "2026-12-01T00:00:00Z", "deep": true }, { "path": "relative" }, 4 ],
                  "sessions": [ { "id": "{{A}}", "pinned": true }, { "id": "not-an-id", "note": "keep me" }, "text", { "id": "{{A}}", "copy": 2 }, { "id": "{{B}}", "addedAt": "nonsense" } ],
                  "terminals": [ { "kind": "terminal", "label": "t", "projectDir": "C:\\a", "future": 1 }, { "label": "not marked" } ] },
                { "id": "abcd1234", "name": "Same id" },
                { "id": "wxyz9876", "name": "Wrong type", "sessions": "all of them" },
                { "id": "null0001", "sessions": null, "folders": null, "terminals": null }
              ],
              "byHand": [ { "id": "{{B}}", "why": "me" }, { "id": 5 } ]
            }
            """);
        Assert.Equal(new[] { "null0001", "abcd1234" }, store.Current.InOrder.Select(g => g.Id)); // order 0, then 5
        var apps = store.Current.Find("abcd1234")!;
        Assert.Equal(A, Assert.Single(apps.Sessions).Id);
        Assert.Single(apps.Folders);
        Assert.Single(apps.Terminals);
        Assert.Equal("slate", GroupColours.Resolve(apps.Colour)); // shown as one of the six…
        Assert.Equal("Group", store.Current.Find("null0001")!.Name);

        store.Update(d => { d.Find("abcd1234")!.Name = "Renamed"; return true; });
        store.Update(d => { d.Find("abcd1234")!.Folded = true; return true; });

        var disk = OnDisk();
        Assert.Equal(7, (int)disk["version"]!);
        Assert.Equal(2, (int)disk["madeBy"]!["x"]![1]!);
        var groups = disk["groups"]!.AsArray();
        Assert.Equal(4, groups.Count);
        var g = groups.First(x => (string?)x!["name"] == "Renamed")!;
        Assert.Equal(("puce", "star"), ((string?)g["colour"], (string?)g["icon"])); // …and kept as written
        Assert.True((bool)g["folders"]![0]!["deep"]!);
        Assert.Equal(3, g["folders"]!.AsArray().Count);
        var sessions = g["sessions"]!.AsArray();
        Assert.Equal(5, sessions.Count);
        Assert.True((bool)sessions[0]!["pinned"]!);
        Assert.Contains(sessions, s => s is JsonObject o && (string?)o["note"] == "keep me");
        Assert.Contains(sessions, s => s is JsonObject o && o["copy"] != null);
        Assert.Contains(sessions, s => s is JsonObject o && (string?)o["addedAt"] == "nonsense");
        Assert.Equal(1, (int)g["terminals"]![0]!["future"]!);
        Assert.Equal(2, g["terminals"]!.AsArray().Count);
        Assert.Contains(groups, x => (string?)x!["name"] == "Same id");
        Assert.Contains(groups, x => x!["sessions"] is JsonValue v && (string?)v == "all of them");
        Assert.Equal(("me", 5), ((string?)disk["byHand"]![0]!["why"], (int)disk["byHand"]![1]!["id"]!));
    }

    [Fact]
    public void AnEditMadeWhileStowdeckIsOpenIsNotOverwritten()
    {
        var store = Store("""{ "groups": [ { "id": "abcd1234", "name": "Apps" } ] }""");
        Assert.Equal("Apps", store.Current.Groups[0].Name);
        File.WriteAllText(FilePath, """{ "groups": [ { "id": "abcd1234", "name": "Edited by hand" }, { "id": "second02", "name": "Added by hand" } ] }""");
        store.Update(d => { d.Find("abcd1234")!.Folded = true; return true; });
        Assert.Equal(new[] { "Edited by hand", "Added by hand" }, new GroupStore(FilePath).Current.InOrder.Select(g => g.Name));

        // Even one made between reading the file and saving the change: it starts again from the edited file.
        int runs = 0;
        store.Update(d =>
        {
            if (++runs == 1) File.WriteAllText(FilePath, """{ "groups": [ { "id": "abcd1234", "name": "Edited again, just now" } ] }""");
            d.Find("abcd1234")!.Folded = true;
            return true;
        });
        Assert.Equal(2, runs);
        var g = Assert.Single(new GroupStore(FilePath).Current.Groups);
        Assert.Equal(("Edited again, just now", true), (g.Name, g.Folded));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void AFailedSaveLeavesTheFileAndTheGroupsAsTheyWere()
    {
        var store = Store("""{ "groups": [ { "id": "abcd1234", "name": "Apps" } ] }""");
        Assert.Throws<InvalidOperationException>(() => store.Update(d => { d.Groups.Clear(); throw new InvalidOperationException("boom"); }));
        Assert.Single(store.Current.Groups);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read)) // can be read, can't be replaced
            Assert.ThrowsAny<Exception>(() => store.Update(d => { d.Groups.Clear(); return true; }));
        Assert.Single(store.Current.Groups);
        Assert.Single(new GroupStore(FilePath).Current.Groups);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Theory]
    [InlineData("  Apps  ", "Apps")]
    [InlineData("a\tb\r\nc", "a b c")]
    [InlineData("\u200B\u202E", null)]
    [InlineData("", null)]
    [InlineData("1234567890123456789012345678901234567890EXTRA", "1234567890123456789012345678901234567890")]
    [InlineData("123456789012345678901234567890123456789😀", "123456789012345678901234567890123456789")] // not half an emoji
    public void NamesAreCleanedLikeNicknamesUpTo40(string name, string? clean) => Assert.Equal(clean, SessionGroup.CleanName(name));

    [Fact]
    public void ColoursAreAFixedListOfSix()
    {
        Assert.Equal(new[] { "teal", "violet", "pink", "olive", "bronze", "slate" }, GroupColours.Keys);
        foreach (var key in GroupColours.Keys) Assert.Matches("^#[0-9A-F]{6}$", GroupColours.TabColour(key));
        foreach (var odd in new[] { null, "", "TEAL", "#FF0000", "red\" ; calc", "teal " })
            Assert.Equal(("slate", "#8E99AB"), (GroupColours.Resolve(odd), GroupColours.TabColour(odd)));
        Assert.Equal("teal", GroupColours.Next(Array.Empty<string>()));
        Assert.Equal("pink", GroupColours.Next(new[] { "teal", "violet" }));
        Assert.Equal("violet", GroupColours.Next(GroupColours.Keys.Append("teal")));
    }
}
