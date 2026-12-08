using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Tests.Settings;

namespace WhisperLoom.Core.Tests.Contracts;

/// <summary>
/// Format und Leseregeln der eigenen Modi und Plätze (contract-slots.md): Standardwerte, alte Datei vom Stand
/// <c>origin/main</c>, Erhalt unbekannter Felder über Datei schreiben und neu lesen, ungültige Plätze, Import-Prüfung.
/// </summary>
public sealed class CustomModesSettingsTest : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wl-custom-modes-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Echte Lese-/Schreiblogik: Datei schreiben, neu lesen.</summary>
    private WhisperLoomSettings WriteAndRead(WhisperLoomSettings s)
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, SettingsJson.Serialize(s));
        return SettingsJson.Deserialize(File.ReadAllText(path));
    }

    private static RefineSettings ReadRefine(string refineJson) =>
        SettingsJson.Deserialize($$"""{"schemaVersion":1,"refine":{{refineJson}}}""").Refine;

    [Fact]
    public void Defaults_serialize_as_in_the_contract()
    {
        var refine = JsonNode.Parse(SettingsJson.Serialize(new WhisperLoomSettings()))!["refine"]!;

        Assert.True(JsonNode.DeepEquals(new JsonArray(), refine["customModes"]));
        Assert.Equal("", refine["customActive"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""["polish","beautify","prompt","instruct"]"""), refine["slots"]));
    }

    [Fact]
    public void Old_file_from_main_reads_and_writes_back_unchanged_except_the_new_fields()
    {
        var old = SyncFixtures.Read("settings-v1-before-custom-modes.json");

        var back = WriteAndRead(SettingsJson.Deserialize(old));

        Assert.Empty(back.Refine.CustomModes);
        Assert.Equal("", back.Refine.CustomActive);
        Assert.Equal(CustomModeRules.DefaultSlots, CustomModeRules.Slots(back.Refine));
        // Jedes Feld der alten Datei steht unverändert in der neuen; in "refine" kommen genau die drei neuen Felder dazu.
        var before = JsonNode.Parse(old)!.AsObject();
        var after = JsonNode.Parse(SettingsJson.Serialize(back))!.AsObject();
        foreach (var (path, value) in Leaves(before, ""))
        {
            Assert.True(JsonNode.DeepEquals(value, Find(after, path)), path);
        }
        var addedInRefine = after["refine"]!.AsObject().Select(p => p.Key).Except(before["refine"]!.AsObject().Select(p => p.Key));
        Assert.Equal(["customModes", "customActive", "slots"], addedInRefine);
    }

    private static IEnumerable<(string Path, JsonNode? Value)> Leaves(JsonObject o, string prefix) =>
        o.SelectMany(p => p.Value is JsonObject child
            ? Leaves(child, prefix + p.Key + ".")
            : [(prefix + p.Key, p.Value)]);

    private static JsonNode? Find(JsonObject root, string path) =>
        path.Split('.').Aggregate((JsonNode?)root, (node, key) => node?[key]);

    [Fact]
    public void Unknown_fields_in_refine_in_a_mode_and_on_top_level_survive_write_and_read()
    {
        var json = """
            {"schemaVersion":1,"futureSection":{"x":1},
             "refine":{"stage":"polish","futureFlag":true,
               "customModes":[{"id":"mail","name":"Mail","instruction":"Als E-Mail.","model":"m1","icon":"envelope"}]}}
            """;

        var back = WriteAndRead(SettingsJson.Deserialize(json));
        var tree = JsonNode.Parse(SettingsJson.Serialize(back))!;

        Assert.Equal(1, tree["futureSection"]!["x"]!.GetValue<int>());
        Assert.True(tree["refine"]!["futureFlag"]!.GetValue<bool>());
        Assert.Equal("envelope", tree["refine"]!["customModes"]![0]!["icon"]!.GetValue<string>());
        Assert.Equal(("mail", "Mail", "Als E-Mail.", "m1"), (back.Refine.CustomModes[0].Id, back.Refine.CustomModes[0].Name,
            back.Refine.CustomModes[0].Instruction, back.Refine.CustomModes[0].Model));
    }

    [Theory]
    [InlineData("")]                                                // fehlt
    [InlineData("\"slots\":\"polish\",")]                           // keine Liste
    [InlineData("\"slots\":5,")]
    [InlineData("\"slots\":{\"a\":1},")]
    [InlineData("\"slots\":null,")]
    [InlineData("\"slots\":[\"polish\",1,\"prompt\",\"instruct\"],")] // keine Texte
    [InlineData("\"slots\":[\"summarize\",\"polish\",\"prompt\"],")]  // nicht genau 4
    [InlineData("\"slots\":[\"summarize\",\"polish\",\"prompt\",\"instruct\",\"beautify\"],")]
    public void Invalid_slot_lists_fall_back_to_the_default(string slots)
    {
        var refine = ReadRefine($$"""{{{slots}}"stage":"off"}""");

        Assert.Equal(["polish", "beautify", "prompt", "instruct"], CustomModeRules.Slots(refine));
    }

    [Fact]
    public void Unknown_key_or_missing_custom_mode_falls_back_per_position_and_duplicates_stay()
    {
        var refine = ReadRefine("""
            {"customModes":[{"id":"mail","name":"Mail","instruction":"x","model":""}],
             "slots":["off","custom:gone","custom:mail","summarize"]}
            """);

        Assert.Equal(["polish", "beautify", "custom:mail", "summarize"], CustomModeRules.Slots(refine));

        refine.Slots = ["prompt", "prompt", "custom:mail", "custom:mail"];
        Assert.Equal(["prompt", "prompt", "custom:mail", "custom:mail"], CustomModeRules.Slots(refine));
    }

    [Fact]
    public void Import_checks_ids_and_the_active_mode_but_never_the_slots()
    {
        var s = new WhisperLoomSettings();
        s.Refine.CustomModes.Add(new CustomMode { Id = "Mail", Instruction = "x" });
        s.Refine.CustomModes.Add(new CustomMode { Id = "ok-1", Instruction = "x" });
        s.Refine.CustomModes.Add(new CustomMode { Id = "ok-1", Instruction = "y" });
        s.Refine.CustomModes.Add(new CustomMode { Id = new string('a', 33), Instruction = "z" });
        s.Refine.CustomActive = "nope";
        s.Refine.Slots = ["bogus"];

        var errors = SyncValidator.Validate(s);

        Assert.Contains(errors, e => e.StartsWith("refine.customModes[0].id", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.StartsWith("refine.customModes[2].id: doppelt", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.StartsWith("refine.customModes[3].id", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.StartsWith("refine.customActive", StringComparison.Ordinal));
        Assert.DoesNotContain(errors, e => e.Contains("slots", StringComparison.Ordinal));
        Assert.Equal(4, errors.Count);

        s.Refine.CustomModes.RemoveAll(m => m.Id != "ok-1" || m.Instruction != "x");
        s.Refine.CustomActive = "ok-1";
        s.Refine.Stage = "instruct";
        Assert.Empty(SyncValidator.Validate(s));
    }

    [Fact]
    public void A_mode_carries_only_id_name_instruction_and_model_no_keys()
    {
        var s = new WhisperLoomSettings();
        s.Refine.CustomModes.Add(new CustomMode { Id = "mail", Name = "Mail", Instruction = "Als E-Mail.", Model = "" });

        var mode = JsonNode.Parse(SettingsJson.Serialize(s))!["refine"]!["customModes"]![0]!.AsObject();

        Assert.Equal(["id", "name", "instruction", "model"], mode.Select(p => p.Key));
    }
}
