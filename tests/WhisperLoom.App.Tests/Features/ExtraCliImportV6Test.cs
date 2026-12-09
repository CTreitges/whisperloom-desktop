using WhisperLoom.App.Cli;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// EXTRA-CLI-IMPORT (B), Vertrag Nachtrag V6: Ein Import ohne gültiges <c>customActive</c>, der den aktiven eigenen Modus
/// entfernt, wird übernommen; aktiv ist dann „kein eigener Modus“, die Warnung nennt den entfernten Modus. Bringt die Datei
/// selbst ein <c>customActive</c> auf eine fehlende ID mit, wird sie abgelehnt. Weg wie in der App: <c>WhisperLoom sync
/// import|provision &lt;datei&gt;</c> (<see cref="SyncCommands"/>) gegen einen gespeicherten Vorbestand.
/// </summary>
public sealed class ExtraCliImportV6Test : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "wl-cli-v6-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public ExtraCliImportV6Test()
    {
        Directory.CreateDirectory(_data);
        // Vorbestand: aktiver eigener Modus „E-Mail“ plus Felder, die der Import nicht berührt.
        var before = new WhisperLoomSettings
        {
            Refine = new RefineSettings
            {
                Stage = "beautify",
                PromptEnabled = true,
                CustomModes =
                [
                    new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib eine E-Mail." },
                    new CustomMode { Id = "note", Name = "Notiz", Instruction = "Kurze Notiz." },
                ],
                CustomActive = "mail",
            },
        };
        before.Output.PressEnter = true;
        before.History.Size = 50;
        new SettingsStore(_data).Save(before);
    }

    public void Dispose()
    {
        _out.Dispose();
        _err.Dispose();
        Directory.Delete(_data, recursive: true);
    }

    private async Task<(int Code, WhisperLoomSettings After)> RunAsync(string verb, string json)
    {
        var file = Path.Combine(_data, "import.json");
        File.WriteAllText(file, json);
        var code = await new SyncCommands(_data, new MemorySecretStore(), _out, _err).RunAsync(verb, file, false, CancellationToken.None);
        return (code, new SettingsStore(_data).Load());
    }

    private const string WithoutMail = """{"schemaVersion":1,"refine":{"customModes":[{"id":"note","name":"Notiz","instruction":"Kurze Notiz.","model":""}]}}""";

    [Theory]
    [InlineData("import")]
    [InlineData("provision")]
    public async Task Removing_the_active_mode_without_custom_active_is_accepted_and_warns_with_its_name(string verb)
    {
        var (code, after) = await RunAsync(verb, WithoutMail);

        Assert.Equal(0, code);
        Assert.Equal("", after.Refine.CustomActive); // kein eigener Modus
        Assert.Equal(["note"], after.Refine.CustomModes.Select(m => m.Id));
        var warning = Assert.Single(_err.ToString().Split('\n'), l => l.Contains("es gilt kein eigener Modus", StringComparison.Ordinal));
        Assert.Contains("„E-Mail“", warning, StringComparison.Ordinal); // Name, nicht die ID „mail“
        // Daten-Erhalt: alles andere bleibt.
        Assert.Equal(("beautify", true, true, 50), (after.Refine.Stage, after.Refine.PromptEnabled, after.Output.PressEnter, after.History.Size));
    }

    [Fact]
    public void Preview_carries_the_name_for_the_sync_page()
    {
        var current = new SettingsStore(_data).Load();

        var preview = SyncImport.Preview(current, SyncDocument.Parse(WithoutMail), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        var warning = Assert.Single(preview.CustomModeWarnings, w => w.Kind == CustomModeWarningKind.ActiveMissing);
        Assert.Equal("E-Mail", warning.Mode);
    }

    [Theory]
    [InlineData("import", "fehlt")]
    [InlineData("provision", "fehlt")]
    [InlineData("import", "mail")] // die Datei entfernt „mail“ und will es zugleich aktiv halten
    public async Task File_with_its_own_custom_active_on_a_missing_id_is_rejected(string verb, string active)
    {
        var json = """{"schemaVersion":1,"refine":{"customModes":[{"id":"note","name":"Notiz","instruction":"Kurze Notiz.","model":""}],"customActive":"ACTIVE"}}"""
            .Replace("ACTIVE", active, StringComparison.Ordinal);

        var (code, after) = await RunAsync(verb, json);

        Assert.Equal(1, code);
        Assert.Contains("refine.customActive", _err.ToString(), StringComparison.Ordinal);
        // Abgelehnt: nichts übernommen.
        Assert.Equal("mail", after.Refine.CustomActive);
        Assert.Equal(["mail", "note"], after.Refine.CustomModes.Select(m => m.Id));
    }
}
