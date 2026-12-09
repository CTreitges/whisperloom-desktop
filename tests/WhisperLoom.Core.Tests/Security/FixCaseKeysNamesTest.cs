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
