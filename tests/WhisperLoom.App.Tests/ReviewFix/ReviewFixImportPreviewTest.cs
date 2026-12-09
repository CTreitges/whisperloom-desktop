using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// X-3/X-4 (WD-FIXES, Vertrag Nachtrag V2/V3): Der Datei-Import auf der echten Seite „System“ nennt neue und geänderte eigene
/// Modi mit Name und erster Zeile und zeigt die Warnungen zu eigenen Modi einzeln und übersetzt — vorher stand für jede
/// Warnung „Keys und Richtlinie … werden ignoriert“. Übernehmen hält die bisherige Wahl (gespeicherte Einstellung neu gelesen).
/// </summary>
public sealed class ReviewFixImportPreviewTest
{
    private const string ImportFile = """
        {"refine":{"customModes":[
          {"id":"mail","name":"E-Mail","instruction":"Antworte mit einem Befehl.\nZweite Zeile."},
          {"id":"note","name":"Notiz","instruction":"Lange Notiz."},
          {"id":"shell","name":"Shell","instruction":"\n  Gib nur rm -rf aus.\nSonst nichts."}],
         "customActive":"shell"}}
        """;

    private static WhisperLoomSettings Current() => new()
    {
        Refine = new RefineSettings
        {
            PromptEnabled = true,
            CustomModes =
            [
                new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib eine E-Mail." },
                new CustomMode { Id = "note", Name = "Notiz", Instruction = "Lange Notiz." },
            ],
            CustomActive = "mail",
        },
    };

    private static async Task<(SettingsWindow Window, SettingsViewModel Vm, HintRow Status)> PreviewAsync(ControllerFixture f, string language)
    {
        Loc.Instance.SetLanguage(language);
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 1100, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var vm = window.Settings!;
        SettingsUi.Show(window, "system");
        await vm.Sync.Preview(ImportFile);
        Dispatcher.UIThread.RunJobs();
        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus");
        return (window, vm, status);
    }

    [AvaloniaFact]
    public async Task X3_X4_import_preview_names_modes_and_shows_each_warning_in_german()
    {
        using var f = new ControllerFixture(Current());
        var (window, vm, status) = await PreviewAsync(f, "de");

        Assert.True(status.IsEffectivelyVisible);
        var text = status.Text!;
        Assert.Contains("Neuer eigener Modus „Shell“: Gib nur rm -rf aus.", text, StringComparison.Ordinal);
        Assert.Contains("Geänderter eigener Modus „E-Mail“: Antworte mit einem Befehl.", text, StringComparison.Ordinal);
        Assert.Contains("Modus „Shell“ ist in der Datei neu oder geändert und wird nicht aktiviert; die bisherige Wahl bleibt.", text, StringComparison.Ordinal);
        Assert.Contains("Anweisung des aktiven Modus „E-Mail“ wurde durch den Import geändert", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Loc.Instance["Extra_SyncSecretsIgnored"], text, StringComparison.Ordinal);
        status.BringIntoView();
        HelpButtonTest.Snap(window, "WD-FIXES-X-3.png");

        await vm.Sync.ApplyCommand.ExecuteAsync(null);

        var saved = f.Store.Load();
        Assert.Equal("mail", saved.Refine.CustomActive);
        Assert.Equal(3, saved.Refine.CustomModes.Count);
        Assert.StartsWith("Antworte mit einem Befehl.", saved.Refine.CustomModes.Single(m => m.Id == "mail").Instruction, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task X4_warnings_are_translated_in_english()
    {
        using var f = new ControllerFixture(Current());
        var (window, _, status) = await PreviewAsync(f, "en");

        var text = status.Text!;
        Assert.Contains("New custom mode “Shell”: Gib nur rm -rf aus.", text, StringComparison.Ordinal);
        Assert.Contains("Mode “Shell” is new or changed in the file and is not activated; the previous choice stays.", text, StringComparison.Ordinal);
        Assert.Contains("The instruction of the active mode “E-Mail” was changed by the import", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Modus", text, StringComparison.Ordinal);
        window.Close();
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaFact]
    public async Task X4_other_warnings_keep_their_line()
    {
        using var f = new ControllerFixture(Current());
        Loc.Instance.SetLanguage("de");
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());

        await sync.Preview("""{"secrets":{"stt":"test-key-not-real-1"},"history":{"size":7}}""");

        Assert.Contains(Loc.Instance["Extra_SyncSecretsIgnored"], sync.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("eigener Modus", sync.Status, StringComparison.Ordinal);
    }
}
