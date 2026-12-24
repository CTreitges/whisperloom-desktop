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
/// EXTRA-IMPORT-WARN: Die Import-Vorschau auf der echten Seite „System“ zeigt jede Warnung, die nicht zu eigenen Modi gehört,
/// einzeln mit ihrem Inhalt und übersetzt — vorher stand für jede („management ignoriert“ wie Keys) derselbe Satz
/// „Keys und Richtlinie … werden ignoriert“. Übernehmen übernimmt weiter nur die erlaubten Felder.
/// </summary>
public sealed class ExtraImportWarnTest
{
    private const string ImportFile = """
        {"secrets":{"stt":"test-key-not-real-1"},
         "management":{"serverUrl":"https://it.example"},
         "history":{"size":25}}
        """;

    private static async Task<(SettingsWindow Window, SettingsViewModel Vm, string[] Lines)> PreviewAsync(ControllerFixture f, string language, string json)
    {
        Loc.Instance.SetLanguage(language);
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 1100, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var vm = window.Settings!;
        SettingsUi.Show(window, "system");
        await vm.Sync.Preview(json);
        Dispatcher.UIThread.RunJobs();
        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus");
        Assert.True(status.IsEffectivelyVisible);
        return (window, vm, [.. status.Text!.Split('\n').Select(l => l.TrimStart('•', ' '))]);
    }

    [AvaloniaFact]
    public async Task ExtraImportWarn_secrets_and_management_show_two_german_lines_and_apply_keeps_rules()
    {
        using var f = new ControllerFixture();
        var (window, vm, lines) = await PreviewAsync(f, "de", ImportFile);

        var secrets = Assert.Single(lines, l => l.Contains("(secrets)", StringComparison.Ordinal));
        var management = Assert.Single(lines, l => l.Contains("(management)", StringComparison.Ordinal));
        Assert.Equal("Keys in der Datei (secrets) werden ignoriert; Keys übernimmt nur „WhisperLoom provision“.", secrets);
        Assert.Equal("Firmen-Anbindung in der Datei (management) wird ignoriert; sie gehört zum Gerät und kommt nie per Import.", management);
        Assert.DoesNotContain(lines, l => l.Contains("Richtlinie", StringComparison.Ordinal));
        Assert.Equal(lines.Length, lines.Distinct(StringComparer.Ordinal).Count());
        window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus").BringIntoView();
        HelpButtonTest.Snap(window, "EXTRA-IMPORT-WARN.png");

        await vm.Sync.ApplyCommand.ExecuteAsync(null);

        var saved = f.Store.Load();
        Assert.Equal(25, saved.History.Size);
        Assert.Equal("", saved.Management.ServerUrl);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ExtraImportWarn_lines_are_translated_in_english()
    {
        using var f = new ControllerFixture();
        var (window, _, lines) = await PreviewAsync(f, "en", ImportFile);

        Assert.Contains("Keys in the file (secrets) are ignored; keys are taken over only via \"WhisperLoom provision\".", lines);
        Assert.Contains("Company connection in the file (management) is ignored; it belongs to the device and never comes via import.", lines);
        Assert.DoesNotContain(lines, l => l.Contains("ignoriert", StringComparison.Ordinal));
        window.Close();
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaFact]
    public async Task ExtraImportWarn_policy_alone_names_only_the_policy()
    {
        using var f = new ControllerFixture();
        var (window, _, lines) = await PreviewAsync(f, "de", """{"policy":{"historyEnabled":false},"history":{"size":25}}""");

        Assert.Contains("Richtlinie in der Datei (policy) wird ignoriert; eine Richtlinie übernimmt nur „WhisperLoom provision“.", lines);
        Assert.DoesNotContain(lines, l => l.Contains("(secrets)", StringComparison.Ordinal) || l.Contains("(management)", StringComparison.Ordinal));
        window.Close();
    }
}
