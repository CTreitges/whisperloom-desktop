using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Design;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// Gesamt-Review W14 (Prüfer E): Ein zweiter Prozess importiert (CLI <c>import</c> bzw. <c>provision</c>) und meldet der
/// laufenden App <c>reload</c>, während das Einstellungsfenster offen ist. Die Hülle baut sich danach neu auf. Sonst schriebe
/// die nächste Änderung an einer Liste den alten Stand zurück, denn Listen sind beim Sofort-Speichern Blätter
/// (<see cref="SettingsMerge"/>): importierte eigene Modi verschwänden, entfernte kämen zurück.
/// Weg wie in der App: <see cref="SyncCommands"/> gegen den Datenordner, dann das Verb <c>reload</c> am <see cref="AppHost"/>
/// (Program.cs leitet es nach <c>import</c>/<c>provision</c> an die laufende Instanz weiter).
/// </summary>
public sealed class SettingsReloadTest : IDisposable
{
    // Der Import entfernt „mail“ und bringt „brief“ neu mit; „note“ bleibt.
    private const string ImportFile = """
        {"schemaVersion":1,"refine":{"customModes":[
          {"id":"note","name":"Notiz","instruction":"Kurze Notiz.","model":""},
          {"id":"brief","name":"Brief","instruction":"Schreib einen Brief.","model":""}]}}
        """;

    private readonly string _data = Path.Combine(Path.GetTempPath(), "wl-reload-" + Guid.NewGuid().ToString("N"));
    private readonly MemorySecretStore _secrets = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public SettingsReloadTest()
    {
        Directory.CreateDirectory(_data);
        var before = new WhisperLoomSettings
        {
            Refine = new RefineSettings
            {
                CustomModes =
                [
                    new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib eine E-Mail." },
                    new CustomMode { Id = "note", Name = "Notiz", Instruction = "Kurze Notiz." },
                ],
            },
        };
        new SettingsStore(_data).Save(before);
    }

    public void Dispose()
    {
        SettingsShellViewModel.LastPage = "dictation"; // gemerkte Seite gilt für die Laufzeit: für andere Tests zurücksetzen
        _out.Dispose();
        _err.Dispose();
        Directory.Delete(_data, recursive: true);
    }

    /// <summary>Verlauf, dessen Leeren scheitert (gesperrte Datei).</summary>
    private sealed class ClearFailsHistory(IHistoryStore inner) : IHistoryStore
    {
        public Task AddAsync(HistoryEntry entry, CancellationToken ct) => inner.AddAsync(entry, ct);

        public Task<IReadOnlyList<HistoryEntry>> ListAsync(CancellationToken ct) => inner.ListAsync(ct);

        public Task<HistoryEntry?> GetAsync(string id, CancellationToken ct) => inner.GetAsync(id, ct);

        public Task<bool> DeleteAsync(string id, CancellationToken ct) => inner.DeleteAsync(id, ct);

        public Task ClearAsync(CancellationToken ct) => throw new IOException("history locked");
    }

    private AppHost Host() => new(new AppOptions(_data), _secrets, _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());

    /// <summary>Arbeitskopie am Controller der laufenden App, wie <c>App.CreateSettings</c>.</summary>
    private static SettingsShellViewModel OpenSettings(DictationController controller) =>
        new(new SettingsViewModel(controller, new MemorySecretStore(), new FakeAccessChecker()));

    /// <summary>Zweiter Prozess: Datei übernehmen, danach der laufenden App <c>reload</c> melden. Der Neuaufbau wartet im Dispatcher.</summary>
    private async Task SecondProcessAsync(AppHost host, string verb, string json)
    {
        var file = Path.Combine(_data, "import.json");
        File.WriteAllText(file, json);
        Assert.Equal(0, await new SyncCommands(_data, _secrets, _out, _err).RunAsync(verb, file, false, CancellationToken.None));
        Assert.Equal("reloaded", (await host.ExecuteAsync("reload", [])).Message);
    }

    private static async Task RenameAsync(SettingsShellViewModel shell, string id, string name)
    {
        var modes = (ModesPageViewModel)shell.Page("modes");
        modes.EditCommand.Execute(modes.Modes.Single(m => m.Id == id));
        modes.EditName = name;
        modes.ApplyEditCommand.Execute(null);
        await shell.Session.Pending;
    }

    [AvaloniaFact]
    public async Task Cli_import_with_open_settings_window_then_rename_keeps_the_imported_modes()
    {
        var host = Host();
        using var shell = OpenSettings(host.Controller);
        shell.SelectedPage = shell.Page("modes");

        await SecondProcessAsync(host, "import", ImportFile);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["note", "brief"], host.Controller.Settings.Refine.CustomModes.Select(m => m.Id)); // Stand der App nach reload
        await RenameAsync(shell, "note", "Notizen");

        var live = host.Controller.Settings.Refine.CustomModes;
        Assert.Equal(["note", "brief"], live.Select(m => m.Id)); // „brief“ bleibt, „mail“ kommt nicht zurück
        Assert.Equal("Notizen", live.Single(m => m.Id == "note").Name);
        Assert.Equal(["note", "brief"], new SettingsStore(_data).Load().Refine.CustomModes.Select(m => m.Id)); // auch in der Datei
        Assert.Equal("modes", shell.SelectedPage!.Id); // gleiche Seite wie vor dem Neuaufbau
    }

    [AvaloniaFact]
    public async Task Cli_provision_with_open_settings_window_shows_the_new_policy()
    {
        var host = Host();
        using var shell = OpenSettings(host.Controller);
        Assert.False(shell.Session.HasPolicy);

        await SecondProcessAsync(host, "provision", """{"refine":{"stage":"beautify"},"policy":{"lockSettings":true}}""");
        Dispatcher.UIThread.RunJobs();

        // Ohne Neuaufbau gälte im Fenster weiter „keine Richtlinie“: feste Zeilen blieben sichtbar und änderbar.
        Assert.Same(host.Controller.Policy, shell.Session.Policy);
        Assert.Equal(ManagedState.Fixed, shell.Managed.Source.StateOf("refine.stage"));
    }

    [AvaloniaFact]
    public async Task The_replaced_working_copy_no_longer_saves_after_the_rebuild()
    {
        // Review 1, Befund 2: Ein spätes Ereignis einer abgehängten Seite (Textfeld verliert den Fokus) erreicht noch die alte
        // Arbeitskopie. Sie darf ihre alte Liste nicht mehr über den Import schreiben.
        var host = Host();
        using var shell = OpenSettings(host.Controller);
        var stale = shell.Session;

        await SecondProcessAsync(host, "import", ImportFile);
        Dispatcher.UIThread.RunJobs();
        stale.ChangeModes(r => r.CustomModes.Single(m => m.Id == "note").Name = "Notizen");
        await stale.Pending;

        Assert.NotSame(stale, shell.Session);
        Assert.Equal(["note", "brief"], host.Controller.Settings.Refine.CustomModes.Select(m => m.Id));
        Assert.Equal("Notiz", host.Controller.Settings.Refine.CustomModes.Single(m => m.Id == "note").Name);
    }

    [AvaloniaFact]
    public async Task Reload_that_fails_to_clear_the_history_still_rebuilds_the_window()
    {
        // Review 1, Befund 1: Der neue Stand gilt schon, wenn danach das Leeren des Verlaufs scheitert (ApplySettingsAsync).
        // AppHost.ReloadAsync meldet dann „error“, das Fenster muss den Stand trotzdem kennen.
        using var f = new ControllerFixture();
        var before = f.Store.Load();
        before.History.Enabled = true;
        var controller = new DictationController(f.Recorder, f.Pipeline, f.Sink, new ClearFailsHistory(f.History), f.Log, before, f.Store.Save,
            () => f.Now);
        using var shell = OpenSettings(controller);
        var session = shell.Session;
        var fromDisk = new WhisperLoomSettings();
        fromDisk.History.Enabled = false;

        await Assert.ThrowsAsync<IOException>(() => controller.ReloadSettingsAsync(fromDisk));
        Dispatcher.UIThread.RunJobs();

        Assert.Same(fromDisk, controller.Settings);
        Assert.NotSame(session, shell.Session);
        Assert.False(shell.Session.HistoryEnabled);
    }

    [AvaloniaFact]
    public async Task A_closed_settings_window_is_not_rebuilt_by_a_later_reload()
    {
        // Der Controller lebt länger als das Fenster: nach dem Schließen (SettingsWindow.Closed → Dispose) hängt nichts mehr an ihm.
        var host = Host();
        var shell = OpenSettings(host.Controller);
        var session = shell.Session;
        shell.Dispose();

        await SecondProcessAsync(host, "import", ImportFile);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(session, shell.Session);
    }

    [AvaloniaFact]
    public async Task A_window_closed_while_the_rebuild_is_still_queued_stays_closed()
    {
        // Review 1, Befund 4: reload ist gemeldet, der Neuaufbau wartet noch im Dispatcher, dann schließt das Fenster. Ein
        // Neuaufbau danach hinge die geschlossene Hülle wieder an den Controller.
        var host = Host();
        var shell = OpenSettings(host.Controller);
        var session = shell.Session;

        await SecondProcessAsync(host, "import", ImportFile);
        shell.Dispose();
        Dispatcher.UIThread.RunJobs();

        Assert.Same(session, shell.Session);
    }
}
