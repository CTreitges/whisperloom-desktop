using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.ReviewFix;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// FOLGE-IMPORT-V6 (Gesamt-Review M2, Vertrag Nachtrag V2/V6): Gerät B hat „E-Mail“ aktiv und importiert den Export von
/// Gerät A, der „E-Mail“ nicht enthält und <c>customActive</c> auf einen eigenen neuen Modus („note“) setzt. V2 aktiviert
/// „note“ nicht, „E-Mail“ gibt es nicht mehr: aktiv ist „kein eigener Modus“. Die Warnung muss das sagen (V6, mit Namen
/// „E-Mail“) statt „die bisherige Wahl bleibt“. Wege: echte Sync-Seite (Vorschau + Übernehmen, gespeicherter Stand neu
/// gelesen) und echter CLI-Import <c>WhisperLoom sync import|provision</c> (<see cref="SyncCommands"/>) gegen einen
/// gespeicherten Vorbestand.
/// </summary>
public sealed class FolgeImportV6Test : IDisposable
{
    private const string NotActivatedTail = "die bisherige Wahl bleibt";
    private const string Mail = """{"id":"mail","name":"E-Mail","instruction":"Schreib eine E-Mail.","model":""}""";
    private const string NoteNew = """{"id":"note","name":"Notiz","instruction":"Kurze Notiz.","model":""}""";

    /// <summary>Export von Gerät A: nur „Notiz“, aktiv „note“.</summary>
    private const string ExportOfA = $$$"""{"schemaVersion":1,"refine":{"customModes":[{{{NoteNew}}}],"customActive":"note"}}""";

    private readonly string _data = Path.Combine(Path.GetTempPath(), "wl-folge-v6-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public FolgeImportV6Test() => Directory.CreateDirectory(_data);

    public void Dispose()
    {
        _out.Dispose();
        _err.Dispose();
        Directory.Delete(_data, recursive: true);
    }

    /// <summary>Gerät B: aktiver eigener Modus „E-Mail“ plus Felder, die der Import nicht berührt.</summary>
    private static WhisperLoomSettings DeviceB(string active = "mail")
    {
        var settings = new WhisperLoomSettings
        {
            Refine = new RefineSettings
            {
                Stage = "beautify",
                PromptEnabled = true,
                CustomModes = [new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib eine E-Mail." }],
                CustomActive = active,
            },
        };
        settings.Output.PressEnter = true;
        settings.History.Size = 50;
        return settings;
    }

    private static void AssertOtherFieldsKept(WhisperLoomSettings after) =>
        Assert.Equal(("beautify", true, true, 50), (after.Refine.Stage, after.Refine.PromptEnabled, after.Output.PressEnter, after.History.Size));

    private async Task<(int Code, WhisperLoomSettings After)> CliAsync(string verb, string json)
    {
        new SettingsStore(_data).Save(DeviceB());
        var file = Path.Combine(_data, "import.json");
        File.WriteAllText(file, json);
        var code = await new SyncCommands(_data, new MemorySecretStore(), _out, _err).RunAsync(verb, file, false, CancellationToken.None);
        return (code, new SettingsStore(_data).Load());
    }

    [AvaloniaFact]
    public async Task Sync_page_import_that_removes_the_active_mode_names_it_instead_of_keeping_the_previous_choice()
    {
        using var f = new ControllerFixture(DeviceB());
        var window = ReviewFixGesamtTest.OpenSettings(f, "system");
        var vm = window.Settings!;

        await vm.Sync.Preview(ExportOfA);
        Dispatcher.UIThread.RunJobs();
        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus").Text!;
        Assert.Contains(Loc.Instance.Format("Fix_SyncModeActiveMissing", "E-Mail"), status, StringComparison.Ordinal);
        Assert.DoesNotContain(NotActivatedTail, status, StringComparison.Ordinal);
        await vm.Sync.ApplyCommand.ExecuteAsync(null);

        var saved = f.Store.Load();
        Assert.Equal("", saved.Refine.CustomActive); // kein Modus der Datei aktiviert (V2), „E-Mail“ entfernt (V6)
        Assert.Equal(["note"], saved.Refine.CustomModes.Select(m => m.Id));
        AssertOtherFieldsKept(saved);
        window.Close();
    }

    [Fact]
    public async Task Cli_import_that_removes_the_active_mode_names_it_instead_of_keeping_the_previous_choice()
    {
        var (code, after) = await CliAsync("import", ExportOfA);

        Assert.Equal(0, code);
        Assert.Equal("", after.Refine.CustomActive);
        Assert.Equal(["note"], after.Refine.CustomModes.Select(m => m.Id));
        var err = _err.ToString();
        var warning = Assert.Single(err.Split('\n'), l => l.Contains("es gilt kein eigener Modus", StringComparison.Ordinal));
        Assert.Contains("„E-Mail“", warning, StringComparison.Ordinal);
        Assert.DoesNotContain(NotActivatedTail, err, StringComparison.Ordinal);
        AssertOtherFieldsKept(after);
    }

    [Fact]
    public async Task Provisioning_may_activate_the_mode_of_the_file_so_nothing_falls_back()
    {
        // Firmenvorgabe ist ein anderer Weg (V2-Ausnahme): sie darf „note“ aktivieren, es gibt keinen Rückfall auf "".
        var (code, after) = await CliAsync("provision", ExportOfA);

        Assert.Equal(0, code);
        Assert.Equal("note", after.Refine.CustomActive);
        Assert.DoesNotContain(NotActivatedTail, _err.ToString(), StringComparison.Ordinal);
        AssertOtherFieldsKept(after);
    }

    [Fact]
    public void Preview_carries_the_removed_mode_for_the_sync_page_and_no_v2_warning()
    {
        var preview = SyncImport.Preview(DeviceB(), SyncDocument.Parse(ExportOfA), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        var warning = Assert.Single(preview.CustomModeWarnings);
        Assert.Equal((CustomModeWarningKind.ActiveMissing, "E-Mail"), (warning.Kind, warning.Mode));
        Assert.DoesNotContain(preview.Warnings, w => w.Contains(NotActivatedTail, StringComparison.Ordinal));
    }

    [Fact]
    public void Neighbour_no_local_custom_mode_active_gives_only_the_v2_warning()
    {
        var preview = SyncImport.Preview(DeviceB(active: ""), SyncDocument.Parse(ExportOfA), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Equal("", preview.Settings!.Refine.CustomActive);
        var warning = Assert.Single(preview.CustomModeWarnings);
        Assert.Equal((CustomModeWarningKind.NotActivated, "Notiz"), (warning.Kind, warning.Mode));
        Assert.Contains(NotActivatedTail, warning.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Neighbour_active_mode_contained_in_the_file_stays_active()
    {
        var json = $$$"""{"schemaVersion":1,"refine":{"customModes":[{{{Mail}}},{{{NoteNew}}}],"customActive":"note"}}""";

        var preview = SyncImport.Preview(DeviceB(), SyncDocument.Parse(json), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Equal("mail", preview.Settings!.Refine.CustomActive);
        var warning = Assert.Single(preview.CustomModeWarnings);
        Assert.Equal(CustomModeWarningKind.NotActivated, warning.Kind);
        Assert.Contains(NotActivatedTail, warning.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Neighbour_file_without_custom_active_warns_as_v6_like_before()
    {
        var json = $$$"""{"schemaVersion":1,"refine":{"customModes":[{{{NoteNew}}}]}}""";

        var preview = SyncImport.Preview(DeviceB(), SyncDocument.Parse(json), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Equal("", preview.Settings!.Refine.CustomActive);
        var warning = Assert.Single(preview.CustomModeWarnings);
        Assert.Equal((CustomModeWarningKind.ActiveMissing, "E-Mail"), (warning.Kind, warning.Mode));
    }

    [Fact]
    public void Profile_whose_mode_is_removed_names_it_instead_of_keeping_the_previous_choice()
    {
        // Gleiche Klasse beim App-Profil: Profil „cmd“ hatte „E-Mail“, die Datei entfernt es und will „note“ setzen.
        var current = Provisioning.Plan(new WhisperLoomSettings(), SyncDocument.Parse($$$"""
            {"refine":{"customModes":[{{{Mail}}}]},"desktop":{"profiles":[{"process":"cmd.exe","customActive":"mail"}]}}
            """)).Settings!;
        var json = $$$"""{"schemaVersion":1,"refine":{"customModes":[{{{NoteNew}}}]},"desktop":{"profiles":[{"process":"cmd.exe","customActive":"note"}]}}""";

        var preview = SyncImport.Preview(current, SyncDocument.Parse(json), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        var warning = Assert.Single(preview.CustomModeWarnings);
        Assert.Equal((CustomModeWarningKind.ActiveMissing, "E-Mail"), (warning.Kind, warning.Mode));
        Assert.StartsWith("desktop.profiles[].customActive", warning.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(preview.Warnings, w => w.Contains(NotActivatedTail, StringComparison.Ordinal));
    }

    // F11 / Vertrag V9: Die Datei bringt ausdrücklich customActive:"" mit und enthält „E-Mail“ nicht — auch das beendet den
    // lokal aktiven Modus und warnt wie V6 mit dessen Namen. Gilt für jeden Import (Sync-Seite, CLI, Firmenvorgabe).
    private const string ExportWithEmptyActive = $$$"""{"schemaVersion":1,"refine":{"customModes":[{{{NoteNew}}}],"customActive":""}}""";

    [AvaloniaFact]
    public async Task F11_sync_page_import_with_empty_custom_active_names_the_removed_mode()
    {
        using var f = new ControllerFixture(DeviceB());
        var window = ReviewFixGesamtTest.OpenSettings(f, "system");
        var vm = window.Settings!;

        await vm.Sync.Preview(ExportWithEmptyActive);
        Dispatcher.UIThread.RunJobs();
        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus").Text!;
        Assert.Contains(Loc.Instance.Format("Fix_SyncModeActiveMissing", "E-Mail"), status, StringComparison.Ordinal);
        await vm.Sync.ApplyCommand.ExecuteAsync(null);

        var saved = f.Store.Load();
        Assert.Equal("", saved.Refine.CustomActive);
        Assert.Equal(["note"], saved.Refine.CustomModes.Select(m => m.Id));
        AssertOtherFieldsKept(saved);
        window.Close();
    }

    [Theory]
    [InlineData("import")]
    [InlineData("provision")]
    public async Task F11_cli_import_with_empty_custom_active_names_the_removed_mode(string verb)
    {
        var (code, after) = await CliAsync(verb, ExportWithEmptyActive);

        Assert.Equal(0, code);
        Assert.Equal("", after.Refine.CustomActive);
        var warning = Assert.Single(_err.ToString().Split('\n'), l => l.Contains("es gilt kein eigener Modus", StringComparison.Ordinal));
        Assert.Contains("„E-Mail“", warning, StringComparison.Ordinal);
        AssertOtherFieldsKept(after);
    }

    // Vertrag V9 gilt auch, wenn der Modus in der Datei bleibt: customActive:"" beendet ihn, die Warnung nennt ihn
    // (Text „beendet“, nicht „fehlt“, weil der Modus noch da ist) — genau einmal.
    private const string ExportKeepsMailButEndsIt = $$$"""{"schemaVersion":1,"refine":{"customModes":[{{{Mail}}}],"customActive":""}}""";
    private const string EndedText = "beendet den eigenen Modus";

    [Fact]
    public void F11_empty_custom_active_while_the_mode_stays_in_the_file_still_names_it()
    {
        var preview = SyncImport.Preview(DeviceB(), SyncDocument.Parse(ExportKeepsMailButEndsIt), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Equal("", preview.Settings!.Refine.CustomActive);
        Assert.Equal(["mail"], preview.Settings.Refine.CustomModes.Select(m => m.Id));
        var warning = Assert.Single(preview.CustomModeWarnings);
        Assert.Equal("E-Mail", warning.Mode);
        Assert.Contains(EndedText, warning.Text, StringComparison.Ordinal);
        Assert.Single(preview.Warnings, w => w.Contains("„E-Mail“", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task F11_sync_page_names_the_ended_mode_while_it_stays_in_the_file()
    {
        using var f = new ControllerFixture(DeviceB());
        var window = ReviewFixGesamtTest.OpenSettings(f, "system");
        var vm = window.Settings!;

        await vm.Sync.Preview(ExportKeepsMailButEndsIt);
        Dispatcher.UIThread.RunJobs();
        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus").Text!;
        Assert.Contains(Loc.Instance.Format("Folge_SyncModeActiveEnded", "E-Mail"), status, StringComparison.Ordinal);
        Assert.DoesNotContain("!Folge_", status, StringComparison.Ordinal);
        await vm.Sync.ApplyCommand.ExecuteAsync(null);

        var saved = f.Store.Load();
        Assert.Equal("", saved.Refine.CustomActive);
        Assert.Equal(["mail"], saved.Refine.CustomModes.Select(m => m.Id));
        AssertOtherFieldsKept(saved);
        window.Close();
    }

    [Theory]
    [InlineData("import")]
    [InlineData("provision")]
    public async Task F11_cli_names_the_ended_mode_while_it_stays_in_the_file(string verb)
    {
        var (code, after) = await CliAsync(verb, ExportKeepsMailButEndsIt);

        Assert.Equal(0, code);
        Assert.Equal("", after.Refine.CustomActive);
        var warning = Assert.Single(_err.ToString().Split('\n'), l => l.Contains(EndedText, StringComparison.Ordinal));
        Assert.Contains("„E-Mail“", warning, StringComparison.Ordinal);
        AssertOtherFieldsKept(after);
    }

    [Fact]
    public void F11_neighbour_empty_custom_active_without_a_local_active_mode_does_not_warn()
    {
        var preview = SyncImport.Preview(DeviceB(active: ""), SyncDocument.Parse(ExportWithEmptyActive), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Empty(preview.CustomModeWarnings);
    }
}
