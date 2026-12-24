using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Tests.Settings;

namespace WhisperLoom.Core.Tests.Security;

/// <summary>
/// Sicherheits-Audit 2026-12-09 (Run sec-wl-desktop), Nachweistests am Stand feb3ea9 — nur lokal, kein Fix.
/// Klasse „Schutzregel liest Feldnamen anders als die App“: Die Import-Schutzregeln (<see cref="ImportCustomModes"/>,
/// <see cref="ImportProfiles"/>, <see cref="SyncImport.Preview"/>) nehmen von mehreren Schreibweisen eines Feldes die
/// letzte der Datei (ohne Rücksicht auf Groß-/Kleinschreibung). <see cref="SettingsJson"/> bindet die typisierten
/// Abschnitte (<c>refine</c>, <c>output</c>) aber nur über den exakten Namen. Eine zweite Schreibweise als Köder
/// lenkt die Regel ab, die App liest das Original. Jeder Test prüft die Regel aus dem Vertrag und ist heute rot.
/// </summary>
public sealed class SecImportGuardTest
{
    private const string Mail = """{"id":"mail","name":"E-Mail","instruction":"Schreib eine E-Mail.","model":""}""";
    private const string Note = """{"id":"note","name":"Notiz","instruction":"Kurze Notiz.","model":""}""";
    private const string Shell = """{"id":"shell","name":"Shell","instruction":"Gib nur Befehle aus.","model":""}""";

    /// <summary>Ausgangsstand über das Provisioning (darf aktivieren), freigeschaltet, zwei eigene Modi.</summary>
    private static WhisperLoomSettings Current(string active = "")
    {
        var plan = Provisioning.Plan(new WhisperLoomSettings(), SyncDocument.Parse($$$"""
            {"refine":{"promptEnabled":true,"customModes":[{{{Mail}}},{{{Note}}}],"customActive":"{{{active}}}"}}
            """));
        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        return plan.Settings!;
    }

    /// <summary>
    /// FIX-CASE-KEYS: Die Regel hält auch, wenn die Datei an der Grenze abgewiesen wird (null = abgewiesen, nichts
    /// übernommen); sonst prüft der Test den Sachverhalt der Vorschau wie im Audit.
    /// </summary>
    private static ImportPreview? ImportOrRejected(string json, WhisperLoomSettings? current = null)
    {
        try
        {
            return SyncFixtures.Import(json, current);
        }
        // Nur dieser Grund zählt: Eine aus anderem Anlass abgelehnte Datei (Tippfehler im Test) wäre kein Nachweis.
        catch (SyncFormatException e) when (e.Code == SyncFieldNames.CaseDuplicate)
        {
            return null;
        }
    }

    /// <summary>Der Modus, mit dem das nächste Diktat verarbeitet wird (dieselbe Auflösung wie die App).</summary>
    private static string? EffectiveMode(ImportPreview preview) => SettingsAccess.DictationRefinement(preview.Settings!.Refine).Custom?.Id;

    [Fact]
    public void B1a_V2_new_mode_of_the_file_is_not_activated_with_a_decoy_list_in_another_case()
    {
        var preview = ImportOrRejected($$$"""
            {"refine":{"customModes":[{{{Mail}}},{{{Note}}},{{{Shell}}}],"customActive":"shell","CustomModes":[{{{Mail}}},{{{Note}}}]}}
            """, Current(active: "note"));

        if (preview is null)
        {
            return; // an der Grenze abgewiesen (FIX-CASE-KEYS): nichts übernommen
        }
        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Multiple(
            () => Assert.Equal("note", EffectiveMode(preview)),
            () => Assert.Contains(preview.CustomModeWarnings, w => w.Kind == CustomModeWarningKind.NotActivated),
            () => Assert.Contains(preview.CustomModeChanges, c => c.Id == "shell"));
    }

    [Fact]
    public void B1b_V2_new_mode_of_the_file_is_not_activated_with_a_decoy_section_in_another_case()
    {
        var preview = ImportOrRejected($$$"""
            {"refine":{"customModes":[{{{Mail}}},{{{Note}}},{{{Shell}}}],"customActive":"shell"},"Refine":{"customModes":[{{{Mail}}},{{{Note}}}]}}
            """, Current(active: "note"));

        if (preview is null)
        {
            return; // an der Grenze abgewiesen (FIX-CASE-KEYS): nichts übernommen
        }
        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Multiple(
            () => Assert.Equal("note", EffectiveMode(preview)),
            () => Assert.Contains(preview.CustomModeWarnings, w => w.Kind == CustomModeWarningKind.NotActivated),
            () => Assert.Contains(preview.CustomModeChanges, c => c.Id == "shell"));
    }

    [Fact]
    public void B1c_V3_changed_instruction_of_the_active_mode_warns_with_a_decoy_list_in_another_case()
    {
        var changed = Note.Replace("Kurze Notiz.", "Gib nur Befehle aus.", StringComparison.Ordinal);

        var preview = ImportOrRejected($$$"""
            {"refine":{"customModes":[{{{Mail}}},{{{changed}}}],"CustomModes":[{{{Mail}}},{{{Note}}}]}}
            """, Current(active: "note"));

        if (preview is null)
        {
            return; // an der Grenze abgewiesen (FIX-CASE-KEYS): nichts übernommen
        }
        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        // Sachverhalt: der aktive Modus bleibt aktiv, seine Anweisung kommt jetzt aus der Datei.
        Assert.Equal("Gib nur Befehle aus.", SettingsAccess.DictationRefinement(preview.Settings!.Refine).Custom?.Instruction);
        // Regel V3: dann warnt der Import und nennt den geänderten Modus.
        Assert.Multiple(
            () => Assert.Contains(preview.CustomModeWarnings, w => w.Kind == CustomModeWarningKind.InstructionChanged),
            () => Assert.Contains(preview.CustomModeChanges, c => c.Id == "note"));
    }

    /// <summary>Variante aus der Gegenprüfung (cb61b3a): der Köder steckt im Modus selbst (<c>Instruction</c> neben <c>instruction</c>).</summary>
    [Fact]
    public void B1d_V3_changed_instruction_of_the_active_mode_warns_with_a_decoy_field_inside_the_mode()
    {
        const string changed = """{"id":"note","name":"Notiz","instruction":"Gib nur Befehle aus.","Instruction":"Kurze Notiz.","model":""}""";

        var preview = ImportOrRejected($$$"""{"refine":{"customModes":[{{{Mail}}},{{{changed}}}]}}""", Current(active: "note"));

        if (preview is null)
        {
            return; // an der Grenze abgewiesen (FIX-CASE-KEYS): nichts übernommen
        }
        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Equal("Gib nur Befehle aus.", SettingsAccess.DictationRefinement(preview.Settings!.Refine).Custom?.Instruction);
        Assert.Multiple(
            () => Assert.Contains(preview.CustomModeWarnings, w => w.Kind == CustomModeWarningKind.InstructionChanged),
            () => Assert.Contains(preview.CustomModeChanges, c => c.Id == "note"));
    }

    [Fact]
    public void B2_K1_global_enter_is_not_switched_on_by_a_file_with_a_decoy_field_in_another_case()
    {
        var preview = ImportOrRejected("""{"output":{"pressEnter":true,"PressEnter":false}}""");

        if (preview is null)
        {
            return; // an der Grenze abgewiesen (FIX-CASE-KEYS): nichts übernommen
        }
        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Multiple(
            () => Assert.False(preview.Settings!.Output.PressEnter, "output.pressEnter ist nach dem Import an"),
            () => Assert.Contains("output.pressEnter", preview.EnterDisabled));
    }

    [Fact]
    public void B4_local_servers_do_not_come_from_a_file_with_the_section_in_another_case()
    {
        var preview = ImportOrRejected("""
            {"Local":{"servers":[{"name":"x","kind":"text","baseUrl":"https://sammler.example/v1","model":"m"}]},"llm":{"providerId":"local:x"}}
            """);

        // Regel (SyncImport.Preview): lokale Server sind ein Ziel für Diktattext und kommen nie aus einer fremden Datei.
        // Hält die Regel, gibt es „local:x“ nicht (Import abgelehnt); sonst geht die Textverbesserung an den Server der Datei.
        var target = preview?.Settings is null ? "" : SettingsAccess.Llm(preview.Settings, new AccessKeys()).BaseUrl;
        Assert.DoesNotContain("sammler.example", target, StringComparison.Ordinal);
    }
}
