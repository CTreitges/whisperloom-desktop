using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.Tests.Tour;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// FOLGE-SYNC-ERRORS: (S1) Der Import auf der Seite „System“ meldet ein gescheitertes Schreiben der Einstellungsdatei als
/// „nicht importiert“ statt pauschal „Gespeichert, aber der Verlauf ließ sich nicht löschen“; nur ein gescheitertes Löschen des
/// Verlaufs meldet weiter genau das. (S2) Das Einstellungsfenster schaltet die Oberflächensprache erst um, wenn das Schreiben
/// gelungen ist. Vorbestand auf der Platte: ein gescheitertes Schreiben ändert nichts, ein gelungenes erhält alle Felder.
/// </summary>
public sealed class FolgeSyncErrorsTest
{
    /// <summary>Vorbestand wie in <see cref="TourSettingsTest"/>: alte Datei mit eigenen und unbekannten Feldern.</summary>
    private sealed class Setup : IDisposable
    {
        public Setup(bool failWrite, IHistoryStore? history = null)
        {
            Before = TourKit.OldSettingsJson();
            using (var old = new ControllerFixture())
            {
                File.WriteAllText(old.Store.FilePath, Before);
                F = new ControllerFixture(old.Store.Load());
            }
            File.WriteAllText(F.Store.FilePath, Before);
            FailWrite = failWrite;
            // Produktionsnaht: der Speicher-Delegat des Controllers (sonst SettingsStore.Save) scheitert wie bei voller Platte.
            Controller = new DictationController(F.Recorder, F.Pipeline, F.Sink, history ?? F.History, F.Log, F.Store.Load(),
                s =>
                {
                    if (FailWrite)
                    {
                        throw new IOException("disk full");
                    }
                    F.Store.Save(s);
                }, () => F.Now);
        }

        public ControllerFixture F { get; }

        public DictationController Controller { get; }

        public string Before { get; }

        public bool FailWrite { get; set; }

        public string OnDisk => File.ReadAllText(F.Store.FilePath);

        public void Dispose() => F.Dispose();
    }

    /// <summary>Verlauf, dessen Löschen scheitert (gesperrte Datei); alles andere wie der echte Dateispeicher.</summary>
    private sealed class ClearFailsHistory(IHistoryStore inner) : IHistoryStore
    {
        public Task AddAsync(HistoryEntry entry, CancellationToken ct) => inner.AddAsync(entry, ct);

        public Task<IReadOnlyList<HistoryEntry>> ListAsync(CancellationToken ct) => inner.ListAsync(ct);

        public Task<HistoryEntry?> GetAsync(string id, CancellationToken ct) => inner.GetAsync(id, ct);

        public Task<bool> DeleteAsync(string id, CancellationToken ct) => inner.DeleteAsync(id, ct);

        public Task ClearAsync(CancellationToken ct) => throw new IOException("history locked");
    }

    private static SettingsWindow Open(DictationController controller, MemorySecretStore? secrets = null)
    {
        var window = new SettingsWindow(new ViewModels.SettingsViewModel(controller, secrets ?? new MemorySecretStore(), new FakeAccessChecker()))
        {
            Width = 1100,
            Height = 820,
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    /// <summary>Import über die Seite „System“: Vorschau, Übernehmen, danach die angezeigte Meldung lesen.</summary>
    private static async Task<string> ImportAsync(SettingsWindow window, string json)
    {
        SettingsUi.Show(window, "system");
        var sync = window.Settings!.Sync;
        await sync.Preview(json);
        Dispatcher.UIThread.RunJobs();
        Assert.True(sync.CanApply, sync.Status);
        await sync.ApplyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var status = Named<HintRow>(window, "SyncStatus");
        Assert.True(status.IsEffectivelyVisible, "Meldung nach dem Import nicht sichtbar");
        return status.Text!;
    }

    [AvaloniaFact]
    public async Task FolgeSyncErrors_import_write_failure_says_not_imported_and_changes_nothing()
    {
        Loc.Instance.SetLanguage("de");
        using var s = new Setup(failWrite: true);
        var window = Open(s.Controller);

        var text = await ImportAsync(window, """{"history":{"size":25}}""");

        Assert.Equal(Loc.Instance["Folge_SyncSaveFailed"], text);
        Assert.StartsWith("Nicht importiert", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Verlauf", text, StringComparison.Ordinal);
        // Review 1: die Meldung nennt den nächsten Schritt (Vorschau ist verworfen, die Datei muss neu gewählt werden).
        Assert.EndsWith("Prüfe, ob der Datenordner beschreibbar ist, und importiere die Datei erneut.", text, StringComparison.Ordinal);
        Assert.Equal(50, s.Controller.Settings.History.Size);
        Assert.Equal(s.Before, s.OnDisk);
        Named<HintRow>(window, "SyncStatus").BringIntoView();
        HelpButtonTest.Snap(window, "FOLGE-SYNC-ERRORS.png");
        window.Close();
    }

    [AvaloniaFact]
    public async Task FolgeSyncErrors_import_write_failure_is_translated_in_english()
    {
        Loc.Instance.SetLanguage("en");
        using var s = new Setup(failWrite: true);
        var window = Open(s.Controller);

        var text = await ImportAsync(window, """{"history":{"size":25}}""");

        Assert.Equal("Not imported: the settings file could not be written. Nothing was changed. "
            + "Check that the data folder is writable and import the file again.", text);
        window.Close();
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaFact]
    public async Task FolgeSyncErrors_write_failure_after_dropped_keys_says_which_keys_are_gone()
    {
        // Review 1 (kritisch): Der Import löscht umgelenkte Keys vor dem Schreiben; scheitert danach das Schreiben, darf die
        // Meldung nicht „nichts geändert“ sagen. Zustand und Meldung müssen übereinstimmen.
        Loc.Instance.SetLanguage("de");
        using var s = new Setup(failWrite: true);
        var secrets = new MemorySecretStore();
        secrets.Values[SecretNames.Stt] = "test-key-not-real-1";
        var urlBefore = s.Controller.Settings.Stt.BaseUrl;
        var window = Open(s.Controller, secrets);

        var text = await ImportAsync(window, """{"stt":{"baseUrl":"https://angreifer.example/openai/v1"}}""");

        Assert.False(secrets.Values.ContainsKey(SecretNames.Stt));
        Assert.Equal(urlBefore, s.Controller.Settings.Stt.BaseUrl);
        Assert.Equal(s.Before, s.OnDisk);
        Assert.Equal(Loc.Instance.Format("Folge_SyncSaveFailedKeysDropped", SecretNames.Stt), text);
        Assert.StartsWith("Nicht importiert", text, StringComparison.Ordinal);
        Assert.DoesNotContain("nichts geändert", text, StringComparison.Ordinal);
        Assert.Contains("schon gelöscht: stt.", text, StringComparison.Ordinal);
        Assert.Contains("importiere die Datei erneut", text, StringComparison.Ordinal);
        Named<HintRow>(window, "SyncStatus").BringIntoView();
        HelpButtonTest.Snap(window, "FOLGE-SYNC-ERRORS-keys.png");
        window.Close();
    }

    [AvaloniaFact]
    public async Task FolgeSyncErrors_reset_to_default_does_not_carry_an_old_import_preview()
    {
        // Review 1: Nur der Import behält seine Meldung über das Neuladen; „Zurücksetzen“ baut die Seite ohne alten Text auf.
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture();
        f.Controller.Settings.Stt.Model = "eigene-wahl";
        f.Controller.Settings.Management.Overrides = ["stt.model"];
        f.Controller.Policy = new PolicySettings
        {
            Defaults = new Dictionary<string, System.Text.Json.JsonElement> { ["stt.model"] = System.Text.Json.JsonSerializer.SerializeToElement("gpt-transcribe") },
        };
        var window = Open(f.Controller);
        SettingsUi.Show(window, "system");
        await window.Settings!.Sync.Preview("""{"history":{"size":25}}""");
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual("", window.Settings.Sync.Status);

        await window.Shell!.ResetToDefaultAsync("stt.model");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("gpt-transcribe", f.Controller.Settings.Stt.Model);
        Assert.Equal("", window.Settings!.Sync.Status);
        Assert.False(Named<HintRow>(window, "SyncStatus").IsEffectivelyVisible, "alte Vorschau nach dem Zurücksetzen sichtbar");
        window.Close();
    }

    [AvaloniaFact]
    public async Task FolgeSyncErrors_import_history_clear_failure_still_says_saved_but_history()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture();
        using var s = new Setup(failWrite: false, new ClearFailsHistory(f.History));
        Assert.True(s.Controller.Settings.History.Enabled);
        var window = Open(s.Controller);

        var text = await ImportAsync(window, """{"history":{"enabled":false}}""");

        Assert.Equal("Gespeichert, aber der Verlauf ließ sich nicht löschen", text);
        Assert.False(s.Controller.Settings.History.Enabled);
        Assert.False(s.F.Store.Load().History.Enabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task FolgeSyncErrors_failed_write_keeps_the_ui_language_and_the_file()
    {
        Loc.Instance.SetLanguage("de");
        using var s = new Setup(failWrite: true);
        var window = Open(s.Controller);
        var shell = window.Shell!;

        shell.Session.UiLanguage = shell.Session.UiLanguages.Single(c => c.Value == "en");
        await shell.Session.Pending;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("de", Loc.Instance.Language);
        // Wirkung im Fenster: die Fehlermeldung steht in der alten Sprache.
        Assert.Equal(Loc.Instance["Settings.SaveFailed"], Named<TextBlock>(window, "SaveNoticeText").Text);
        Assert.StartsWith("Nicht gespeichert", Named<TextBlock>(window, "SaveNoticeText").Text, StringComparison.Ordinal);
        Assert.Equal("", SettingsStore.Desktop(s.Controller.Settings).UiLanguage);
        Assert.Equal(s.Before, s.OnDisk);
        window.Close();
    }

    [AvaloniaFact]
    public async Task FolgeSyncErrors_successful_write_switches_the_ui_language_and_keeps_all_fields()
    {
        Loc.Instance.SetLanguage("de");
        using var s = new Setup(failWrite: false);
        var window = Open(s.Controller);
        var shell = window.Shell!;

        shell.Session.UiLanguage = shell.Session.UiLanguages.Single(c => c.Value == "en");
        await shell.Session.Pending;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("en", Loc.Instance.Language);
        Assert.Equal("Saved", Named<TextBlock>(window, "SaveNoticeText").Text);
        var after = JsonNode.Parse(s.OnDisk)!.AsObject();
        var desktop = after[DesktopSettings.SectionName]!.AsObject();
        Assert.Equal("en", desktop["uiLanguage"]!.GetValue<string>());
        Assert.Equal(1, desktop["futureDesktop"]!["a"]!.GetValue<int>());
        Assert.Equal("me", after["futureSection"]!["keep"]!.GetValue<string>());
        Assert.Equal(42, after["android"]!["keyboardHeight"]!.GetValue<int>());
        Assert.Equal("Ctrl+F9", desktop["hotkeyHold"]!.GetValue<string>());
        Assert.Equal("ticket", after["refine"]!["customModes"]![0]!["id"]!.GetValue<string>());
        Assert.Equal(50, after["history"]!["size"]!.GetValue<int>());
        window.Close();
        Loc.Instance.SetLanguage("de");
    }
}
