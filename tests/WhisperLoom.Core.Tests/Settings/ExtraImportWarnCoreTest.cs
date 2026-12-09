using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>
/// EXTRA-IMPORT-WARN: Der Import liefert jede Warnung außerhalb der eigenen Modi auch als Art (Daten für die Oberfläche);
/// die Klartexte für die CLI bleiben wie vorher.
/// </summary>
public class ExtraImportWarnCoreTest
{
    [Fact]
    public void ExtraImportWarn_each_ignored_section_has_its_own_kind_and_cli_text_stays()
    {
        var preview = SyncFixtures.Import("""
            {"secrets":{"stt":"test-key-not-real-1"},"policy":{"historyEnabled":false},
             "management":{"serverUrl":"https://it.example"},"history":{"size":25}}
            """);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Equal(
            [ImportWarningKind.SecretsIgnored, ImportWarningKind.PolicyIgnored, ImportWarningKind.ManagementIgnored],
            preview.ImportWarnings.Select(w => w.Kind));
        Assert.Equal(
            ["Keys und Richtlinie (secrets, policy) übernimmt nur „WhisperLoom provision“; hier ignoriert.",
             "management (Firmen-Anbindung) übernimmt kein Import; hier ignoriert."],
            preview.Warnings);
        Assert.All(preview.ImportWarnings, w => Assert.Contains(w.Text, preview.Warnings));
        Assert.Equal(25, preview.Settings!.History.Size);
        Assert.Equal("", preview.Settings.Management.ServerUrl);
    }

    [Fact]
    public void ExtraImportWarn_plain_file_has_no_import_warnings()
    {
        var preview = SyncFixtures.Import("""{"history":{"size":25}}""");

        Assert.Empty(preview.ImportWarnings);
        Assert.Empty(preview.Warnings);
    }
}
