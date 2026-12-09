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
/// R-22 Nacharbeit Runde 1 (EXTRA-DETAILS): Tastenkappen folgen einem Sprachwechsel bei offenem Fenster. Jede Anzeige öffnet
/// auf Deutsch, wechselt die Oberflächensprache wie das Einstellungsfenster (<c>Loc.Instance.SetLanguage</c>) auf Englisch und
/// zurück; geprüft wird, was das echte Steuerelement zeigt. Prüfer-Fund review-1: nach de → en stand „Strg+Win“ auf der
/// englischen Seite „Dictation“.
/// </summary>
public sealed class ExtraDetailsKeyLanguageTest
{
    private static void Switch(string language)
    {
        Loc.Instance.SetLanguage(language);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Einstellungen_Diktat_Kappen_folgen_dem_Sprachwechsel()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Globale Tastenkürzel zeigt „Diktat“ nur unter Windows (Linux: Befehl für ein Desktop-Kürzel)");
        }
        Loc.Instance.SetLanguage("de");
        try
        {
            using var scene = await UxSettingsScenes.PageAsync("dictation", ThemeVariant.Light);
            var w = (SettingsWindow)scene.Window;
            var host = w.FindControl<ContentControl>("PageHost")!;
            var selection = ModesUiKit.Named<TextBlock>(w, "SelectionHotkeyValue");
            Assert.Contains("Strg+Win", Texts(host));
            Assert.Equal("Strg+Alt+Umschalt+S", Shown(selection));

            Switch("en");
            var en = Texts(host);
            Assert.Contains("Ctrl+Win", en);
            Assert.Contains("Ctrl+Space", en);
            Assert.Contains("Ctrl+Alt+Space", en);
            Assert.Equal("Ctrl+Alt+Shift+S", Shown(selection));
            Assert.DoesNotContain(en, t => t.Contains("Strg", StringComparison.Ordinal) || t.Contains("Leertaste", StringComparison.Ordinal));

            Switch("de");
            Assert.Contains("Strg+Win", Texts(host));
            Assert.Equal("Strg+Alt+Umschalt+S", Shown(selection));
            Assert.Equal("Ctrl+Win", w.Settings!.Hotkeys.Hold.Value);
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    [AvaloniaFact]
    public async Task Einrichtung_Kappen_folgen_dem_Sprachwechsel()
    {
        Loc.Instance.SetLanguage("de");
        try
        {
            using var scene = await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Hotkey);
            var hold = scene.Window.FindControl<TextBlock>("HoldCombo")!;
            Assert.Equal("Strg+Win", hold.Text);
            Switch("en");
            Assert.Equal("Ctrl+Win", hold.Text);
            Switch("de");
            Assert.Equal("Strg+Win", hold.Text);
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    [AvaloniaFact]
    public async Task Verlauf_leer_Kappen_folgen_dem_Sprachwechsel()
    {
        Loc.Instance.SetLanguage("de");
        var w = (HistoryWindow?)null;
        try
        {
            using var f = new ControllerFixture(new WhisperLoomSettings { Language = "de" });
            var actions = new HistoryActions(_ => Task.FromResult(true), null, null, f.Controller.EditHistoryAsync, [],
                StartKeys: HistoryActions.StartKeysFor(new DesktopSettings(), windows: true));
            var vm = new HistoryViewModel(f.History, actions, () => DateTimeOffset.Now);
            await vm.LoadAsync();
            w = new HistoryWindow(vm) { Width = 1040, Height = 640 };
            w.Show();
            Dispatcher.UIThread.RunJobs();
            var hint = ModesUiKit.Named<KeycapText>(w, "EmptyHint");
            Assert.Contains("Strg+Win", Shown(hint));

            Switch("en");
            Assert.Contains("Ctrl+Win", Shown(hint));
            Assert.Contains("Ctrl+Space", Shown(hint));
            Assert.DoesNotContain("Strg", Shown(hint));

            Switch("de");
            Assert.Contains("Strg+Leertaste", Shown(hint));
        }
        finally
        {
            w?.Close();
            Loc.Instance.SetLanguage("de");
        }
    }

    [AvaloniaFact]
    public async Task Hilfe_Kurz_erklaert_Kappen_folgen_dem_Sprachwechsel()
    {
        Loc.Instance.SetLanguage("de");
        try
        {
            using var scene = await UxWindowScenes.Help(ThemeVariant.Light, topic: null);
            Assert.Contains("Strg+Win", Texts(ModesUiKit.Named<ItemsControl>(scene.Window, "ShortcutList")));

            Switch("en");
            var en = Texts(ModesUiKit.Named<ItemsControl>(scene.Window, "ShortcutList"));
            Assert.Contains("Ctrl+Win", en);
            Assert.Contains("Ctrl+Alt+Shift+S", en);
            Assert.DoesNotContain(en, t => t.Contains("Strg", StringComparison.Ordinal));

            Switch("de");
            Assert.Contains("Strg+Leertaste", Texts(ModesUiKit.Named<ItemsControl>(scene.Window, "ShortcutList")));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }
}
