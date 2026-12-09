using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Tests.Settings;

namespace WhisperLoom.Core.Tests.Security;

/// <summary>
/// FIX-CASE-KEYS Nachtrag F2/F10 (Audit sec-wl-desktop): Die Vorschau führt Pfade als Text mit Punkten
/// (<c>SyncTree.Leaves</c>). Ein Name mit Punkt trifft den Pfad eines echten Feldes; trägt er den alten Wert, verschwindet
/// dessen Zeile. <see cref="SyncDocument.Parse(string)"/> weist solche Namen ab (außer unter <c>policy</c>, <c>secrets</c>,
/// <c>android</c>, die nicht in die Vorschau gehen).
/// </summary>
public sealed class FixCaseKeysDotTest
{
    /// <summary>F10 für sich (ohne Köder-Schreibweise): jede Änderung steht in der Vorschau, oder die Datei wird abgewiesen.</summary>
    [Theory]
    [InlineData("""{"polish":{"trailingSpace":false},"polish.trailingSpace":true}""", "polish.trailingSpace")]
    [InlineData("""{"refine":{"stage":"polish"},"refine.stage":"off"}""", "refine.stage")]
    [InlineData("""{"output":{"alwaysCopy":true},"output.alwaysCopy":false}""", "output.alwaysCopy")]
    public void Every_change_is_visible_in_the_preview_or_the_file_is_rejected(string json, string path)
    {
        ImportPreview preview;
        try
        {
            preview = SyncFixtures.Import(json);
        }
        catch (SyncFormatException)
        {
            return; // abgewiesen: nichts übernommen
        }

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.True(preview.Changes.Any(c => c.Path == path),
            $"Zeile {path} fehlt; Zeilen der Vorschau: " + string.Join(", ", preview.Changes.Select(c => $"{c.Path}: {c.Old} -> {c.New}")));
    }

    [Theory]
    [InlineData("""{"output.pressEnter":false}""")]
    [InlineData("""{"refine.customActive":"","refine":{"customActive":"x"}}""")]
    // Tiefer: gleiche Wirkung, sobald neben dem Punkt-Namen ein Objekt gleichen Anfangs steht (untypisierte Abschnitte).
    [InlineData("""{"desktop":{"a":{"b":1},"a.b":1}}""")]
    [InlineData("""{"refine":{"stage.x":1}}""")]
    [InlineData("""{"desktop":{"profiles":[{"name":"T","x.y":1}]}}""")]
    public void File_with_a_dotted_field_name_is_rejected(string json)
    {
        var e = Assert.Throws<SyncFormatException>(() => SyncDocument.Parse(json));

        Assert.Contains("Punkt", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dotted_paths_of_the_policy_and_key_names_stay_allowed()
    {
        var file = SyncDocument.Parse("""
            {"refine":{"stage":"polish"},"policy":{"levels":{"refine.stage":"fixed"}},"secrets":{"groq":"test-key-not-real-1"},"android":{"x.y":1}}
            """);

        Assert.True(file.IsProvisioning);
        var plan = Provisioning.Plan(new WhisperLoomSettings(), file);
        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
    }
}
