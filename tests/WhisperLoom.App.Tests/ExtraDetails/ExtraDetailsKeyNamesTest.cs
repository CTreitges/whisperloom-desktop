using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using WhisperLoom.App.Design;
using WhisperLoom.App.Features.History;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Ux;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;
using static WhisperLoom.App.Tests.ExtraDetails.ExtraDetailsKit;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// R-22 (EXTRA-DETAILS) headless über die echten Fenster: Tastenkappen in der Sprache der Oberfläche (de: Strg, Umschalt,
/// Leertaste; en: Ctrl, Shift, Space) in Einrichtung, Einstellungen, Verlauf und Hilfe; gespeichert bleibt die Kombination englisch.
/// </summary>
public sealed class ExtraDetailsKeyNamesTest
{
    [AvaloniaFact]
    public async Task Einrichtung_zeigt_Strg_und_Leertaste_auf_Deutsch_und_Ctrl_und_Space_auf_Englisch()
    {
        Loc.Instance.SetLanguage("de");
        using (var scene = await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Hotkey))
        {
            Assert.Equal("Strg+Win", scene.Window.FindControl<TextBlock>("HoldCombo")!.Text);
            Assert.Equal("Strg+Leertaste", scene.Window.FindControl<TextBlock>("ToggleCombo")!.Text);
        }
        Loc.Instance.SetLanguage("en");
        try
        {
            using var scene = await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Hotkey);
            Assert.Equal("Ctrl+Win", scene.Window.FindControl<TextBlock>("HoldCombo")!.Text);
            Assert.Equal("Ctrl+Space", scene.Window.FindControl<TextBlock>("ToggleCombo")!.Text);
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    [AvaloniaFact]
    public async Task Einrichtung_Fertig_nennt_die_Starttasten_auf_Deutsch()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Done);
        var hint = Shown(ModesUiKit.Named<KeycapText>(scene.Window, "DoneHintText"));
        Assert.Contains("Strg+Win", hint);
        Assert.Contains("Strg+Leertaste", hint);
        Assert.DoesNotContain("Ctrl", hint);
    }

    [AvaloniaFact]
    public async Task Einstellungen_Diktat_zeigt_alle_Kuerzel_auf_Deutsch_und_speichert_sie_unveraendert()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Globale Tastenkürzel zeigt „Diktat“ nur unter Windows (Linux: Befehl für ein Desktop-Kürzel)");
        }
        Loc.Instance.SetLanguage("de");
        using var scene = await UxSettingsScenes.PageAsync("dictation", ThemeVariant.Light);
        var w = (SettingsWindow)scene.Window;
        var caps = Texts(w.FindControl<ContentControl>("PageHost")!);
        Assert.Contains("Strg+Win", caps);
        Assert.Contains("Strg+Leertaste", caps);
        Assert.Contains("Strg+Alt+Leertaste", caps);
        Assert.Contains("Strg+Alt+Umschalt+V", caps);
        Assert.Contains("Strg+Alt+Umschalt+S", caps);
        Assert.DoesNotContain(caps, t => t.Contains("Ctrl", StringComparison.Ordinal) || t.Contains("Shift", StringComparison.Ordinal));
        Assert.Equal("Ctrl+Win", w.Settings!.Hotkeys.Hold.Value);
    }

    [AvaloniaFact]
    public async Task Verlauf_leer_nennt_die_Starttasten_auf_Deutsch()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(new WhisperLoomSettings { Language = "de" });
        var actions = new HistoryActions(_ => Task.FromResult(true), null, null, f.Controller.EditHistoryAsync, [],
            StartKeys: HistoryActions.StartKeysFor(new DesktopSettings(), windows: true));
        var vm = new HistoryViewModel(f.History, actions, () => DateTimeOffset.Now);
        await vm.LoadAsync();
        var w = new HistoryWindow(vm) { Width = 1040, Height = 640 };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var hint = Shown(ModesUiKit.Named<KeycapText>(w, "EmptyHint"));
        Assert.Contains("Strg+Win", hint);
        Assert.Contains("Strg+Leertaste", hint);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Hilfe_Kurz_erklaert_nennt_die_Kuerzel_auf_Deutsch()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxWindowScenes.Help(ThemeVariant.Light, topic: null);
        var texts = Texts(ModesUiKit.Named<ItemsControl>(scene.Window, "ShortcutList"));
        Assert.Contains("Strg+Win", texts);
        Assert.Contains("Strg+Leertaste", texts);
        Assert.Contains("Strg+Alt+Leertaste", texts);
        Assert.Contains("Strg+Alt+Umschalt+S", texts);
    }
}
