using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// WD-MODES-UI Modus-Wähler über die echte Bühne (StageWindow, Chip öffnet den Wähler): „Aus“ (0) + 4 Plätze + „Eigene“;
/// Tipp auf „Eigene“ wählt, erneuter Tipp schaltet weiter, Rechtsklick listet alle mit „Bearbeiten …“; ohne eigene Modi kein
/// „Eigene“; gesperrt → Hinweis statt Wahl. Danach wird die Einstellungsdatei neu gelesen.
/// </summary>
public sealed class ModesUiPickerTest
{
    private static (ControllerFixture F, StageWindow Window, List<string> Opened) Show(WhisperLoomSettings settings)
    {
        Loc.Instance.SetLanguage("de");
        var f = new ControllerFixture(settings);
        var opened = new List<string>();
        var window = new StageWindow(new StageViewModel(f.Controller, () => opened.Add("settings"), () => opened.Add("modes"))) { Width = 1000, Height = 760 };
        window.Show();
        ModesUiKit.Settle(window);
        ModesUiKit.Click(window, ModesUiKit.Named<Button>(window, "StageButton"));
        return (f, window, opened);
    }

    [AvaloniaFact]
    public void Chip_opens_off_four_slots_and_custom_with_digit_zero_for_off()
    {
        var (f, window, _) = Show(ModesUiKit.Settings(customs: 3));
        using var _f = f;
        var picker = ModesUiKit.Named<Design.StagePicker>(window, "StagePickerView");
        Assert.True(picker.IsEffectivelyVisible);
        var vm = (Design.StagePickerViewModel)picker.DataContext!;
        Assert.Equal(["off", "polish", "beautify", "prompt", "instruct", "custom"], vm.Options.Select(o => o.Key));
        Assert.Equal(["0", "1", "2", "3", "4", "5"], vm.Options.Select(o => o.NumberText));
        Assert.Equal(["Aus", "Glätten", "Verschönern", "Prompt", "Nach Anweisung", "Eigene"], vm.Options.Select(o => o.Text));
        window.Close();
    }

    [AvaloniaFact]
    public void Tap_on_custom_picks_then_cycles_and_a_slot_ends_the_custom_mode()
    {
        var (f, window, _) = Show(ModesUiKit.Settings(customs: 3));
        using var _f = f;
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"));
        Assert.Equal("m1", f.Store.Load().Refine.CustomActive);
        Assert.Equal("Modus: Modus 1", ((StageViewModel)window.DataContext!).StageChipText);
        // Erneuter Tipp: der Wähler blieb offen, „Eigene: Modus 1“ schaltet zum nächsten.
        Assert.True(ModesUiKit.Named<Design.StagePicker>(window, "StagePickerView").IsEffectivelyVisible);
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"));
        Assert.Equal("m2", f.Store.Load().Refine.CustomActive);
        ModesUiKit.Shot(window, "stufen-waehler-eigene");

        // Ein Platz (eingebaute Stufe) beendet den eigenen Modus (N-UI-4) und schließt den Wähler.
        ModesUiKit.Click(window, ModesUiKit.Option(window, "beautify"));
        var saved = f.Store.Load().Refine;
        Assert.Equal(("beautify", ""), (saved.Stage, saved.CustomActive));
        Assert.False(ModesUiKit.Named<Design.StagePicker>(window, "StagePickerView").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Right_click_on_custom_lists_all_filters_picks_and_offers_edit()
    {
        var (f, window, opened) = Show(ModesUiKit.Settings(customs: 12));
        using var _f = f;
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"), MouseButton.Right);
        var list = ModesUiKit.Named<Border>(window, "OwnList");
        Assert.True(list.IsEffectivelyVisible);
        Assert.Equal("", f.Store.Load().Refine.CustomActive); // Rechtsklick wählt nichts
        ModesUiKit.Shot(window, "stufen-waehler-liste");

        ModesUiKit.Type(window, ModesUiKit.Named<TextBox>(window, "OwnFilterBox"), "11");
        var vm = (Design.StagePickerViewModel)ModesUiKit.Named<Design.StagePicker>(window, "StagePickerView").DataContext!;
        Assert.Equal(["custom:m11"], vm.OwnModes.Select(o => o.Key));
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom:m11"));
        Assert.Equal("m11", f.Store.Load().Refine.CustomActive);

        ModesUiKit.Click(window, ModesUiKit.Named<Button>(window, "StageButton"));
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"), MouseButton.Right);
        ModesUiKit.Click(window, ModesUiKit.Named<Button>(window, "EditModesButton"));
        Assert.Equal(["modes"], opened);
        window.Close();
    }

    [AvaloniaFact]
    public void Keyboard_context_key_opens_the_list_and_escape_closes_only_it()
    {
        var (f, window, _) = Show(ModesUiKit.Settings(customs: 2));
        using var _f = f;
        var picker = ModesUiKit.Named<Design.StagePicker>(window, "StagePickerView");
        var vm = (Design.StagePickerViewModel)picker.DataContext!;
        picker.Focus();
        window.KeyPress(Key.D5, RawInputModifiers.None, PhysicalKey.Digit5, "5"); // „Eigene“ = 5
        Assert.Equal("m1", f.Store.Load().Refine.CustomActive);
        vm.Highlight(5);
        window.KeyPress(Key.F10, RawInputModifiers.Shift, PhysicalKey.F10, null);
        ModesUiKit.Settle(window);
        Assert.True(vm.IsOwnListOpen);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        ModesUiKit.Settle(window);
        Assert.False(vm.IsOwnListOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void Arrows_move_inside_the_open_list_and_enter_picks_the_visible_row()
    {
        var (f, window, _) = Show(ModesUiKit.Settings(customs: 12));
        using var _f = f;
        var picker = ModesUiKit.Named<Design.StagePicker>(window, "StagePickerView");
        var vm = (Design.StagePickerViewModel)picker.DataContext!;
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"), MouseButton.Right);
        Assert.Equal("custom:m1", Assert.Single(vm.OwnModes, o => o.IsHighlighted).Key);

        window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null); // rundum: letzte Zeile, unter dem sichtbaren Teil
        ModesUiKit.Settle(window);

        Assert.Equal("custom:m12", Assert.Single(vm.OwnModes, o => o.IsHighlighted).Key);
        Assert.True(ModesUiKit.Named<ScrollViewer>(window, "OwnScroll").Offset.Y > 0); // die markierte Zeile ist im Bild

        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        ModesUiKit.Settle(window);
        Assert.Equal("m2", f.Store.Load().Refine.CustomActive);
        window.Close();
    }

    [AvaloniaFact]
    public void Enter_after_typing_picks_the_first_match_and_nothing_without_a_match()
    {
        var (f, window, _) = Show(ModesUiKit.Settings(customs: 12));
        using var _f = f;
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"), MouseButton.Right);
        var box = ModesUiKit.Named<TextBox>(window, "OwnFilterBox");

        ModesUiKit.Type(window, box, "gibt es nicht");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal("", f.Store.Load().Refine.CustomActive);

        ModesUiKit.Type(window, box, "11");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        ModesUiKit.Settle(window);
        Assert.Equal("m11", f.Store.Load().Refine.CustomActive);
        window.Close();
    }

    [AvaloniaFact]
    public void Without_custom_modes_the_custom_slot_is_hidden()
    {
        var (f, window, _) = Show(ModesUiKit.Settings(customs: 0));
        using var _f = f;
        Assert.False(ModesUiKit.HasOption(window, "custom"));
        Assert.True(ModesUiKit.HasOption(window, "instruct"));
        window.Close();
    }

    [AvaloniaFact]
    public void Locked_slots_show_the_hint_instead_of_choosing()
    {
        var (f, window, _) = Show(ModesUiKit.Settings(customs: 2, unlocked: false));
        using var _f = f;
        Assert.Equal("Prompt – gesperrt", ((Design.StageOption)ModesUiKit.Option(window, "prompt").DataContext!).Text);
        ModesUiKit.Click(window, ModesUiKit.Option(window, "prompt"));
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"));
        var saved = f.Store.Load().Refine;
        Assert.Equal(("off", ""), (saved.Stage, saved.CustomActive));
        Assert.True(ModesUiKit.Named<TextBlock>(window, "HintText").IsEffectivelyVisible);
        Assert.StartsWith("Gesperrt:", ModesUiKit.Named<TextBlock>(window, "HintText").Text);
        window.Close();
    }
}
