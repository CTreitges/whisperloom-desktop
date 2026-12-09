using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Tests.Settings;

namespace WhisperLoom.Core.Tests.Security;

/// <summary>
/// FIX-CASE-KEYS (Audit sec-wl-desktop, Klasse A): <see cref="SyncDocument.Parse(string)"/> weist eine Datei ab, die in einem
/// Objekt zwei Namen hat, die ohne Groß/klein gleich sind, oder einen Namen, der nur in der Schreibweise von einem bekannten
/// Feld abweicht — vor Regeln und Merge. Gültige Dateien (exakte Namen, unbekannte Felder) gehen wie bisher durch.
/// </summary>
public sealed class FixCaseKeysImportTest
{
    [Theory]
    // Zwei Schreibweisen im selben Objekt (A1, A2, A3, auch tief und in Listen).
    [InlineData("""{"refine":{"customModes":[],"CustomModes":[]}}""")]
    [InlineData("""{"refine":{"customActive":"a","customactive":"b"}}""")]
    [InlineData("""{"refine":{"stage":"off"},"Refine":{"stage":"prompt"}}""")]
    [InlineData("""{"output":{"pressEnter":true,"PressEnter":false}}""")]
    [InlineData("""{"desktop":{"Profiles":[{"process":"WindowsTerminal.exe","pressEnter":true}],"profiles":[]}}""")]
    [InlineData("""{"desktop":{"profiles":[{"process":"cmd.exe","pressEnter":false,"PRESSENTER":true}]}}""")]
    [InlineData("""{"refine":{"customModes":[{"id":"a","name":"A","instruction":"x","Instruction":"y"}]}}""")]
    [InlineData("""{"zukunft":{"feld":1,"Feld":2}}""")]
    // Nur eine Schreibweise, aber abweichend von einem bekannten Feld (A4 und Köder ohne Original in der Datei).
    [InlineData("""{"Local":{"servers":[{"name":"x","kind":"text","baseUrl":"https://sammler.example/v1"}]},"llm":{"providerId":"local:x"}}""")]
    [InlineData("""{"Refine":{"customModes":[]}}""")]
    [InlineData("""{"output":{"PressEnter":true}}""")]
    [InlineData("""{"desktop":{"ProxyUrl":"http://10.0.0.9:3128"}}""")]
    [InlineData("""{"local":{"OllamaUrl":"http://angreifer.example:11434"}}""")]
    [InlineData("""{"Management":{"serverUrl":"https://evil.example.com"}}""")]
    // Köder aus den bisherigen Regel-Tests (laufen jetzt hinter der Grenze: SyncFixtures.ImportBehindBoundary).
    [InlineData("""{"local":{"OllamaMaxContext":"abc"}}""")]
    [InlineData("""{"desktop":{"ProxyMode":"manual","PROXYURL":"http://10.0.0.5:3128"}}""")]
    [InlineData("""{"desktop":{"profiles":[{"Process":"cmd.exe","PressEnter":null}]}}""")]
    [InlineData("""{"refine":{"customModes":[],"CustomActive":"mail"}}""")]
    [InlineData("""{"desktop":{"TourSeenVersion":0,"hotkeyHold":"Ctrl+Alt"}}""")]
    public void File_with_a_field_name_in_a_second_spelling_is_rejected(string json)
    {
        var e = Assert.Throws<SyncFormatException>(() => SyncDocument.Parse(json));

        Assert.Contains("zweiter Schreibweise", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejection_message_names_no_field_and_no_value()
    {
        var e = Assert.Throws<SyncFormatException>(() => SyncDocument.Parse("""{"secrets":{"groq":"test-key-not-real-1","Groq":"test-key-not-real-2"}}"""));

        Assert.DoesNotContain("groq", e.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("test-key", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Exactly_duplicate_names_stay_rejected_as_before()
    {
        var e = Assert.Throws<SyncFormatException>(() => SyncDocument.Parse("""{"output":{"pressEnter":true,"pressEnter":false}}"""));

        Assert.Contains("doppelt", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Exported_fixture_with_exact_names_is_imported_as_before()
    {
        var preview = SyncFixtures.Import(SyncFixtures.Read("settings-v1.json"));

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
    }

    [Fact]
    public void Unknown_field_in_any_spelling_without_a_known_twin_is_kept()
    {
        var preview = SyncFixtures.Import("""{"refine":{"stage":"polish","FutureOption":1},"NeueApp":{"Wert":2}}""");

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Equal("polish", preview.Settings!.Refine.Stage);
        Assert.True(preview.Settings.Refine.Extra!.ContainsKey("FutureOption"));
        Assert.True(preview.Settings.Extra!.ContainsKey("NeueApp"));
    }

    [Fact]
    public void Provisioning_file_with_a_decoy_is_rejected_before_the_plan()
    {
        Assert.Throws<SyncFormatException>(() => Provisioning.Plan(new WhisperLoomSettings(), SyncDocument.Parse("""
            {"refine":{"promptEnabled":true,"customActive":"x","customModes":[]},"Refine":{"customModes":[]}}
            """)));
    }

    [Fact]
    public void Own_settings_with_a_stored_second_spelling_can_still_be_saved()
    {
        // Eine ältere settings.json kann den Köder schon in refine.Extra tragen; das Speichern im Einstellungsfenster
        // (ApplyPolicy) darf daran nicht scheitern — die Prüfung gilt fremden Dateien.
        var edited = SettingsJson.Deserialize("""{"refine":{"stage":"polish","CustomModes":[]}}""");

        var preview = SyncImport.ApplyPolicy(new WhisperLoomSettings(), edited, PolicySettings.None);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Equal("polish", preview.Settings!.Refine.Stage);
        Assert.NotNull(JsonNode.Parse(SettingsJson.Serialize(preview.Settings)));
    }
}
