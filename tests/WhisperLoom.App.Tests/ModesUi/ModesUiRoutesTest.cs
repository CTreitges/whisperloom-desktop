using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Features.Selection;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tray;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// WD-MODES-UI Tray-Menü-Modell, „Nächster Modus“ (Hotkey, CLI), Markierungs-Wähler und N-UI-4 (jeder Weg, der eine
/// eingebaute Stufe setzt, beendet den eigenen Modus). Lokalisierung <c>Stage_instruct</c> statt Platzhalter.
/// </summary>
public sealed class ModesUiRoutesTest
{
    public ModesUiRoutesTest() => Loc.Instance.SetLanguage("de");

    private static NativeMenuItem ModeMenu(TrayMenu tray) =>
        tray.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header?.StartsWith("Modus:", StringComparison.Ordinal) == true); // WD-MENU (F3): Tray-Kopf „Modus“

    private static List<string> Headers(NativeMenu menu) =>
        [.. menu.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).Select(i => i.Header ?? "")];

    /// <summary>Menümodell als Bild (Bedienweg Tray): Einrückung = Untermenü, ◉/○ = Optionsfeld an/aus, Linie = Trenner.</summary>
    private static void TrayShot(NativeMenuItem root)
    {
        var lines = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 2 };
        void Add(NativeMenuItemBase item, int depth)
        {
            var text = item switch
            {
                NativeMenuItemSeparator => "──────────",
                NativeMenuItem { ToggleType: MenuItemToggleType.Radio } radio => (radio.IsChecked ? "◉ " : "○ ") + radio.Header,
                NativeMenuItem plain => "   " + plain.Header + (plain.Menu is not null ? "  ▸" : ""),
                _ => "",
            };
            lines.Children.Add(new TextBlock { Text = text, Margin = new Avalonia.Thickness(depth * 28, 0, 0, 0), FontSize = 15,
                Foreground = Avalonia.Media.Brushes.Black });
            if (item is NativeMenuItem { Menu: { } sub })
            {
                foreach (var child in sub.Items)
                {
                    Add(child, depth + 1);
                }
            }
        }
        Add(root, 0);
        var window = new Window { Width = 420, Height = 620, Content = new Border { Background = Avalonia.Media.Brushes.White, Child = lines } };
        window.Show();
        ModesUiKit.Shot(window, "tray-menue");
        window.Close();
    }

    [AvaloniaFact]
    public void Tray_shows_off_slots_custom_submenu_and_edit_and_picks_through_the_controller()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 12));
        var opened = new List<string>();
        var tray = new TrayMenu(f.Controller, opened.Add);
        var menu = ModeMenu(tray);
        Assert.Equal(["Aus", "Glätten", "Verschönern", "Prompt", "Nach Anweisung", "Eigene", "Modi bearbeiten …"], Headers(menu.Menu!));
        var own = menu.Menu!.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Eigene");
        Assert.Equal([.. Enumerable.Range(1, 9).Select(i => $"Modus {i}"), "Alle Modi …"], Headers(own.Menu!));

        own.Menu!.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Modus 3").Command!.Execute(null);
        Assert.Equal("m3", f.Store.Load().Refine.CustomActive);
        menu = ModeMenu(tray);
        Assert.Equal("Modus: Modus 3", menu.Header);
        Assert.True(menu.Menu!.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Eigene: Modus 3").IsChecked);
        TrayShot(menu);

        menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Nach Anweisung").Command!.Execute(null);
        var saved = f.Store.Load().Refine;
        Assert.Equal(("instruct", ""), (saved.Stage, saved.CustomActive));
        ModeMenu(tray).Menu!.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Modi bearbeiten …").Command!.Execute(null);
        Assert.Equal([TrayModes.OpenTarget], opened);
    }

    [AvaloniaFact]
    public void Tray_locked_entries_open_the_modes_page_instead_of_choosing()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 1, unlocked: false));
        var opened = new List<string>();
        var menu = ModeMenu(new TrayMenu(f.Controller, opened.Add)).Menu!;
        Assert.Equal(["Aus", "Glätten", "Verschönern", "Prompt – gesperrt", "Nach Anweisung – gesperrt", "Eigene – gesperrt", "Modi bearbeiten …"], Headers(menu));
        menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Prompt – gesperrt").Command!.Execute(null);
        Assert.Equal([TrayModes.OpenTarget], opened);
        Assert.Equal("off", f.Controller.Settings.Refine.Stage);
    }

    [AvaloniaFact]
    public void Next_mode_hotkey_cycles_off_slots_custom_and_back()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 2));
        var seen = Enumerable.Range(0, 6).Select(_ => f.Controller.NextMode()).ToList();
        Assert.Equal(["polish", "beautify", "prompt", "instruct", "custom:m1", "off"], seen);
        Assert.Equal(("off", ""), (f.Store.Load().Refine.Stage, f.Store.Load().Refine.CustomActive));

        // Bild: Bühne nach fünfmal „Nächster Modus“ — der Chip nennt den eigenen Modus.
        Enumerable.Range(0, 5).ToList().ForEach(_ => f.Controller.NextMode());
        var window = new Views.StageWindow(new StageViewModel(f.Controller)) { Width = 1000, Height = 300 };
        window.Show();
        Assert.Equal("Modus: Modus 1", ((StageViewModel)window.DataContext!).StageChipText);
        ModesUiKit.Shot(window, "hotkey-naechster-modus");
        window.Close();
    }

    [AvaloniaFact]
    public void Next_mode_skips_locked_slots_and_old_stage_next_follows_the_slots()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 2, unlocked: false));
        Assert.Equal(["polish", "beautify", "off"], Enumerable.Range(0, 3).Select(_ => f.Controller.NextMode()));
        Assert.Equal(RefineMode.Polish, f.Controller.SetStage("next"));
    }

    [AvaloniaFact]
    public void Every_builtin_stage_route_ends_the_custom_mode()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 2));
        // Wähler/Tray/Hotkey/CLI gehen über SetStage bzw. SelectMode.
        f.Controller.SelectMode("custom:m2");
        Assert.Equal(RefineMode.Summarize, f.Controller.SetStage("summarize"));
        Assert.Equal("", f.Store.Load().Refine.CustomActive);
        f.Controller.SelectMode("custom");
        Assert.Equal("polish", f.Controller.SelectMode("polish"));
        Assert.Equal("", f.Store.Load().Refine.CustomActive);

        // Einstellungen › Text › Standard-Modus.
        f.Controller.SelectMode("custom:m1");
        var vm = new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()) { AutoSave = true };
        Assert.Equal("m1", vm.ModesRefine.CustomActive);
        vm.Stage = vm.Stages.Single(c => c.Value == "beautify");
        vm.Pending.GetAwaiter().GetResult();
        var saved = f.Store.Load().Refine;
        Assert.Equal(("beautify", ""), (saved.Stage, saved.CustomActive));
    }

    [AvaloniaFact]
    public void Instruct_stage_has_its_label_and_survives_the_settings_window()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 0));
        f.Controller.SetStage("instruct");
        Assert.Equal("Nach Anweisung", Loc.Instance["Stage_instruct"]);
        Assert.Equal("Nach Anweisung", new StageViewModel(f.Controller).StageText);
        Loc.Instance.SetLanguage("en");
        Assert.Equal("By instruction", Loc.Instance["Stage_instruct"]);
        Loc.Instance.SetLanguage("de");

        // Vorher fehlte „instruct“ in der Auswahl „Standard-Modus“: jede andere Änderung schrieb dann „off“ zurück.
        var vm = new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()) { AutoSave = true };
        Assert.Equal("instruct", vm.Stage.Value);
        vm.PromptEnabled = true;
        vm.Pending.GetAwaiter().GetResult();
        Assert.Equal("instruct", f.Store.Load().Refine.Stage);
    }

    [AvaloniaFact]
    public async Task Selection_picker_shows_the_same_slots_and_processes_with_a_custom_mode()
    {
        var pipeline = new RecordingPipeline();
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 2), pipeline: pipeline);
        Assert.Equal(["polish", "beautify", "prompt", "instruct", "custom"], f.Controller.SelectionModes().Select(e => e.Key));

        var picker = new Design.StagePickerViewModel(f.Controller.SelectionModes(), f.Controller.ActiveModeKey, ModeSlots.Customs(f.Controller.Settings.Refine));
        var chosen = new List<string>();
        picker.Chosen += chosen.Add;
        var window = new SelectionPickerWindow(noActivate: false) { DataContext = picker, Width = 320, Height = 420 };
        window.Show();
        ModesUiKit.Settle(window);
        Assert.Equal(["1", "2", "3", "4", "5"], picker.Options.Select(o => o.NumberText));
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"), Avalonia.Input.MouseButton.Right);
        ModesUiKit.Shot(window, "markierungs-waehler");
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom:m2"));
        Assert.Equal(["custom:m2"], chosen);
        window.Close();

        Assert.Equal("done", await f.Controller.ProcessSelectionAsync("der text", "custom:m2"));
        Assert.Equal("m2", pipeline.LastRefinement!.Custom!.Id);
        Assert.Equal("done", await f.Controller.ProcessSelectionAsync("der text", "custom"));
        Assert.Equal("m1", pipeline.LastRefinement!.Custom!.Id);
        Assert.DoesNotContain("m2", f.LogText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Selection_rejects_custom_modes_while_locked()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 1, unlocked: false));
        Assert.All(f.Controller.SelectionModes().Where(e => ModeSlots.IsCustom(e.Key) || e.Key is "prompt" or "instruct"), e => Assert.True(e.Locked));
        await Assert.ThrowsAsync<ArgumentException>(() => f.Controller.ProcessSelectionAsync("der text", "custom:m1"));
    }
}
