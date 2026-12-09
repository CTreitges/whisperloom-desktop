using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tray;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// WD-MODES-UI Regressionen aus der Übergabe von WD-MODES-CORE, nur über Schnittstellen, die es schon vorher gab (Rot-Lauf auf
/// der Basis): N-UI-4 (eingebaute Stufe beendet den eigenen Modus), Pflicht 1 (<c>Stage_instruct</c> statt Platzhalter),
/// N-UI-2 (Tray auf Plätze) und „Nach Anweisung“ in der Auswahl „Standard-Modus“ (sonst zeigte die Seite „Text“ „Aus“).
/// </summary>
public sealed class ModesUiRegressionTest
{
    public ModesUiRegressionTest() => Loc.Instance.SetLanguage("de");

    [AvaloniaFact]
    public void Builtin_stage_from_tray_hotkey_or_cli_ends_the_active_custom_mode()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 2));
        f.Controller.Settings.Refine.CustomActive = "m2";
        Assert.Equal(RefineMode.Beautify, f.Controller.SetStage("beautify"));
        Assert.Equal("", f.Store.Load().Refine.CustomActive);

        f.Controller.Settings.Refine.CustomActive = "m1";
        f.Controller.SetStage("next");
        Assert.Equal("", f.Store.Load().Refine.CustomActive);
    }

    [AvaloniaFact]
    public void Instruct_label_is_localized_in_both_languages()
    {
        Assert.Equal("Nach Anweisung", Loc.Instance["Stage_instruct"]);
        Loc.Instance.SetLanguage("en");
        Assert.Equal("By instruction", Loc.Instance["Stage_instruct"]);
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaFact]
    public void Tray_mode_menu_follows_the_slots()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 1));
        var tray = new TrayMenu(f.Controller, _ => { });
        var menu = tray.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header?.StartsWith("Modus:", StringComparison.Ordinal) == true); // WD-MENU (F3)
        var headers = menu.Menu!.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).Select(i => i.Header).ToList();
        Assert.Equal(["Aus", "Glätten", "Verschönern", "Prompt", "Nach Anweisung", "Eigene", "Modi bearbeiten …"], headers);
    }

    [AvaloniaFact]
    public void Settings_window_keeps_the_instruct_stage_when_something_else_changes()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 0));
        f.Controller.Settings.Refine.Stage = "instruct";
        var vm = new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()) { AutoSave = true };
        // Vorher fehlte „Nach Anweisung“ in der Auswahl: die Seite „Text“ zeigte „Aus“ als Standard-Modus an.
        Assert.Equal("instruct", vm.Stage.Value);
        vm.SttFallbackEnabled = !vm.SttFallbackEnabled;
        vm.Pending.GetAwaiter().GetResult();
        Assert.Equal("instruct", f.Store.Load().Refine.Stage);
    }
}
