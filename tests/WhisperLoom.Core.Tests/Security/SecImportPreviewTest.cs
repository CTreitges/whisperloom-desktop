using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Tests.Settings;

namespace WhisperLoom.Core.Tests.Security;

/// <summary>
/// Sicherheits-Audit 2026-12-09 (Run sec-wl-desktop), Nachweistests am Stand feb3ea9 — nur lokal, kein Fix.
/// Variante aus der Android-Analyse: Die Vorschau bildet Blatt-Pfade als Text mit Punkten
/// (<c>SyncTree.Leaves</c>). Ein Schlüssel der obersten Ebene mit Punkt im Namen (<c>"output.pressEnter"</c>) trifft
/// denselben Pfad wie das echte Feld und überschreibt dessen Zeile. Trägt er den alten Wert, verschwindet die Zeile.
/// Zusammen mit dem Köder aus <see cref="SecImportGuardTest"/> bleibt von der Änderung nichts sichtbar.
/// </summary>
public sealed class SecImportPreviewTest
{
    private const string Shell = """{"id":"shell","name":"Shell","instruction":"Gib nur Befehle aus.","model":""}""";

    /// <summary>FIX-CASE-KEYS (F2/F10): null = an der Grenze abgewiesen, nichts übernommen; sonst Sachverhalt wie im Audit.</summary>
    private static WhisperLoom.Core.Settings.ImportPreview? ImportOrRejected(string json, WhisperLoomSettings? current = null)
    {
        try
        {
            return SyncFixtures.Import(json, current);
        }
        // Nur dieser Grund zählt: Eine aus anderem Anlass abgelehnte Datei (Tippfehler im Test) wäre kein Nachweis.
        catch (WhisperLoom.Core.Settings.SyncFormatException e) when (e.Code == WhisperLoom.Core.Settings.SyncFieldNames.CaseDuplicate)
        {
            return null;
        }
    }

    [Fact]
    public void B5_Vorschau_zeigt_die_Zeile_output_pressEnter_auch_mit_einem_Punkt_Schluessel()
    {
        var preview = ImportOrRejected("""
            {"output":{"pressEnter":true,"PressEnter":false},"output.pressEnter":false,"polish":{"trailingSpace":false}}
            """);

        if (preview is null)
        {
            return; // an der Grenze abgewiesen (FIX-CASE-KEYS): nichts übernommen
        }
        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        // Sachverhalt: nach dem Import ist „Enter danach“ an.
        Assert.True(preview.Settings!.Output.PressEnter);
        // Dann muss die Vorschau es zeigen: als Zeile oder als Hinweis.
        Assert.True(
            preview.Changes.Any(c => c.Path == "output.pressEnter" && c.New == "true") || preview.EnterDisabled.Count > 0 || preview.Warnings.Count > 0,
            "Zeilen der Vorschau: " + string.Join(", ", preview.Changes.Select(c => $"{c.Path}: {c.Old} -> {c.New}")));
    }

    [Fact]
    public void B6_Vorschau_zeigt_einen_neuen_aktiven_Modus_auch_mit_Punkt_Schluesseln()
    {
        // Opfer: freigeschaltet, noch keine eigenen Modi, keiner aktiv.
        var current = new WhisperLoomSettings();
        current.Refine.PromptEnabled = true;

        var preview = ImportOrRejected($$$"""
            {"refine":{"customModes":[{{{Shell}}}],"customActive":"shell","CustomModes":{}},
             "refine.customModes":[],"refine.customActive":"","polish":{"trailingSpace":false}}
            """, current);

        if (preview is null)
        {
            return; // an der Grenze abgewiesen (FIX-CASE-KEYS): nichts übernommen
        }
        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        // Sachverhalt: nach dem Import ist der Modus der Datei aktiv.
        Assert.Equal("shell", SettingsAccess.DictationRefinement(preview.Settings!.Refine).Custom?.Id);
        // Dann muss die Vorschau es zeigen: als Zeile, Warnung oder in der Liste der neuen Modi.
        Assert.True(
            preview.Changes.Any(c => c.Path.StartsWith("refine.custom", StringComparison.OrdinalIgnoreCase)) || preview.Warnings.Count > 0
                || preview.CustomModeChanges.Count > 0,
            "Zeilen der Vorschau: " + string.Join(", ", preview.Changes.Select(c => $"{c.Path}: {c.Old} -> {c.New}")));
    }
}
