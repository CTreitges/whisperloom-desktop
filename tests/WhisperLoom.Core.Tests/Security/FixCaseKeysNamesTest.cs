using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Security;

/// <summary>
/// FIX-CASE-KEYS: Die bekannten Feldnamen kommen aus den Vertragstypen (wie der Binder sie schreibt); die Ablehnung trägt
/// die Kennung für Übersetzung und Log.
/// </summary>
public sealed class FixCaseKeysNamesTest
{
    private static IEnumerable<string> Names(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Names(p.Value).Prepend(p.Key)),
        JsonArray a => a.SelectMany(Names),
        _ => [],
    };

    [Fact]
    public void Every_property_the_binder_writes_is_a_known_name()
    {
        var s = new WhisperLoomSettings();
        s.Refine.CustomModes = [new CustomMode { Id = "a", Name = "A", Instruction = "x" }];
        s.Providers.Custom = [new CustomProvider { Id = "p", Name = "P", BaseUrl = "https://example.invalid/v1" }];

        var written = Names(JsonNode.Parse(SettingsJson.Serialize(s))).Distinct().ToList();

        Assert.NotEmpty(written);
        Assert.All(written, n => Assert.Contains(n, SyncFieldNames.Known));
    }

    [Theory]
    [InlineData("customModes")]
    [InlineData("customActive")]
    [InlineData("pressEnter")]
    [InlineData("instruction")]
    [InlineData("vocabularyFile")]
    [InlineData("baseUrl")]
    [InlineData("kind")] // LocalServer in local.servers
    [InlineData("profiles")]
    [InlineData("local")]
    public void Known_names_include_typed_and_untyped_fields(string name) => Assert.Contains(name, SyncFieldNames.Known);

    [Fact]
    public void Extension_data_is_no_field_name() => Assert.DoesNotContain("extra", SyncFieldNames.Known);

    /// <summary>Die Ablehnung bleibt streng, nur der Grund ist genauer: Pfad der Richtlinie statt „Feldname in zweiter Schreibweise“.</summary>
    [Theory]
    [InlineData("""{"language":"de","policy":{"levels":{"Language":"fixed"}}}""", "policy-path-case")]
    [InlineData("""{"llm":{"model":"m"},"policy":{"levels":{"LLM":"fixed","llm":"free"}}}""", "policy-path-case")]
    [InlineData("""{"refine":{"stage":"polish"},"policy":{"levels":{"refine.stage":"fixed","Refine.Stage":"free"}}}""", "policy-path-case")]
    [InlineData("""{"Language":"de","policy":{"levels":{"language":"fixed"}}}""", "field-case-duplicate")]
    [InlineData("""{"output":{"pressEnter":true,"PressEnter":false},"policy":{"levels":{"Language":"fixed"}}}""", "field-case-duplicate")] // Köder geht vor
    [InlineData("""{"language":"de","policy":{"AllowLeave":true,"allowLeave":false}}""", "field-case-duplicate")]
    [InlineData("""{"language":"de","policy":{"levels":{"language":"fixed"},"Levels":{"language":"free"}}}""", "field-case-duplicate")]
    [InlineData("""{"language":"de","policy":{"levels":{"Language":"fixed"},"Levels":{}}}""", "field-case-duplicate")]
    [InlineData("""{"language":"de","output.pressEnter":true,"policy":{"levels":{"Language":"fixed"}}}""", "field-dotted-name")] // auch dieser Köder
    public void A_policy_path_in_other_case_has_its_own_code(string json, string code) =>
        Assert.Equal(code, Assert.Throws<SyncFormatException>(() => SyncDocument.Parse(json)).Code);

    [Fact]
    public void A_policy_path_in_the_exact_case_is_accepted_and_a_longer_one_in_other_case_names_the_path()
    {
        static ProvisioningPlan Plan(string json) => Provisioning.Plan(new WhisperLoomSettings(), SyncDocument.Parse(json));

        var exact = Plan("""{"language":"de","policy":{"levels":{"language":"fixed"}}}""");
        Assert.True(exact.CanApply, string.Join("; ", exact.Errors));
        Assert.True(exact.Policy.IsLocked("language"));

        // Mehrteilig fällt der Pfad erst beim Planen auf, mit eigener Meldung; abgelehnt wird die Datei ebenso.
        var other = Plan("""{"refine":{"stage":"polish"},"policy":{"levels":{"Refine.Stage":"fixed"}}}""");
        Assert.False(other.CanApply);
        Assert.Contains("policy.levels: Pfad unbekannt: Refine.Stage", other.Errors);
    }

    [Fact]
    public void Rejection_carries_the_code_for_translation_and_log()
    {
        var e = Assert.Throws<SyncFormatException>(() => SyncDocument.Parse("""{"output":{"PressEnter":true}}"""));

        Assert.Equal(SyncFieldNames.CaseDuplicate, e.Code);
        Assert.Equal("field-case-duplicate", e.Code);
        Assert.Null(Assert.Throws<SyncFormatException>(() => SyncDocument.Parse("[]")).Code);
        Assert.Equal("field-dotted-name", Assert.Throws<SyncFormatException>(() => SyncDocument.Parse("""{"output.pressEnter":false}""")).Code);
    }
}
