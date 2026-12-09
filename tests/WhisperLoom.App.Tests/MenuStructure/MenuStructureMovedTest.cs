using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using Avalonia.VisualTree;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.MenuStructure;

/// <summary>
/// WD-MENU (PFLICHT:wirkungsnachweis): Jede umgezogene Einstellung wird über den neuen Weg gefunden – Klick in der echten
/// Seitenleiste, Steuerelement auf der Seite –, geändert, gespeichert und nach erneutem Öffnen neu gelesen.
/// </summary>
public sealed class MenuStructureMovedTest
{
    public MenuStructureMovedTest() => Loc.Instance.SetLanguage("de");

    private static void Expand(SettingsWindow window, string name)
    {
        var expander = MenuStructureKit.Named<Expander>(window, name);
        ModesUiKit.Click(window, expander.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First());
        Assert.True(expander.IsExpanded, name);
    }

    /// <summary>Modell je Modus: „Eigenes Modell …“ wählen, Namen tippen, Enter.</summary>
    private static void TypeCustomModel(SettingsWindow window, string boxName, string model)
    {
        var box = MenuStructureKit.Named<CustomChoiceBox>(window, boxName);
        var combo = box.FindControl<ComboBox>("Box")!;
        combo.SelectedItem = combo.Items.Cast<Choice>().Last();
        ModesUiKit.Settle(window);
        var text = box.FindControl<TextBox>("CustomBox")!;
        ModesUiKit.Type(window, text, model);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        ModesUiKit.Settle(window);
    }

    [AvaloniaFact]
    public async Task Stage_settings_moved_to_system_interface_change_save_and_reread()
    {
        using var f = new ControllerFixture();
        var window = MenuStructureKit.Open(f);
        MenuStructureKit.ClickSidebar(window, "system");
        ModesUiKit.Type(window, MenuStructureKit.Named<TextBox>(window, "StageFontSizeBox"), "44");
        ModesUiKit.Click(window, MenuStructureKit.Named<ToggleSwitch>(window, "StageDarkToggle"));
        await window.Settings!.Pending;
        MenuStructureKit.Shot(window, "umgezogen-buehne-system");
        window.Close();

        var desktop = SettingsStore.Desktop(f.Store.Load());
        Assert.Equal((44d, true), (desktop.StageFontSize, desktop.StageDark));
        var again = MenuStructureKit.Open(f);
        MenuStructureKit.ClickSidebar(again, "system");
        Assert.Equal("44", MenuStructureKit.Named<TextBox>(again, "StageFontSizeBox").Text);
        Assert.True(MenuStructureKit.Named<ToggleSwitch>(again, "StageDarkToggle").IsChecked);
        again.Close();
    }

    [AvaloniaFact]
    public async Task Mode_settings_moved_from_text_to_modes_change_save_and_reread()
    {
        using var f = new ControllerFixture(new WhisperLoomSettings { Language = "de", Engine = "online" });
        var window = MenuStructureKit.Open(f, height: 1100);
        MenuStructureKit.ClickSidebar(window, "modes");
        ModesUiKit.Click(window, MenuStructureKit.Named<ToggleSwitch>(window, "PromptEnabledToggle"));
        MenuStructureKit.ClickOption(window, MenuStructureKit.Named<OptionGroup>(window, "StageBox"), "beautify");
        Expand(window, "PolishExpander");
        MenuStructureKit.ClickOption(window, MenuStructureKit.Named<OptionGroup>(window, "PolishCleanupBox"), "readable");
        ModesUiKit.Click(window, MenuStructureKit.Named<ToggleSwitch>(window, "ParagraphsPolishToggle"));
        TypeCustomModel(window, "ModelPolishBox", "modell-glatt");
        Expand(window, "BeautifyExpander");
        ModesUiKit.Click(window, MenuStructureKit.Named<ToggleSwitch>(window, "ParagraphsBeautifyToggle"));
        TypeCustomModel(window, "ModelBeautifyBox", "modell-schoen");
        Expand(window, "SummarizeExpander");
        MenuStructureKit.ClickOption(window, MenuStructureKit.Named<OptionGroup>(window, "SummarizeFormBox"), "prose");
        TypeCustomModel(window, "ModelSummarizeBox", "modell-kurz");
        Expand(window, "PromptExpander");
        TypeCustomModel(window, "ModelPromptBox", "modell-prompt");
        await window.Settings!.Pending;
        MenuStructureKit.Shot(window, "umgezogen-modi");
        window.Close();

        var s = f.Store.Load();
        Assert.True(s.Refine.PromptEnabled);
        Assert.Equal(("beautify", "readable", "prose"), (s.Refine.Stage, s.Refine.PolishCleanup, s.Refine.SummarizeForm));
        Assert.Equal((false, false), (s.Refine.ParagraphsPolish, s.Refine.ParagraphsBeautify));
        Assert.Equal(["modell-glatt", "modell-schoen", "modell-kurz", "modell-prompt"],
            new[] { "polish", "beautify", "summarize", "prompt" }.Select(k => s.Llm.StageModels.GetValueOrDefault(k)));

        // Neu gelesen: dieselben Steuerelemente zeigen die gespeicherten Werte.
        var again = MenuStructureKit.Open(f, height: 1100);
        MenuStructureKit.ClickSidebar(again, "modes");
        Assert.True(MenuStructureKit.Named<ToggleSwitch>(again, "PromptEnabledToggle").IsChecked);
        Assert.Equal("beautify", ((Choice)MenuStructureKit.Named<OptionGroup>(again, "StageBox").SelectedItem!).Value);
        Assert.Equal("readable", ((Choice)MenuStructureKit.Named<OptionGroup>(again, "PolishCleanupBox").SelectedItem!).Value);
        Assert.Equal("prose", ((Choice)MenuStructureKit.Named<OptionGroup>(again, "SummarizeFormBox").SelectedItem!).Value);
        Assert.False(MenuStructureKit.Named<ToggleSwitch>(again, "ParagraphsPolishToggle").IsChecked);
        Expand(again, "PromptExpander");
        Assert.Equal("modell-prompt", MenuStructureKit.Named<CustomChoiceBox>(again, "ModelPromptBox").FindControl<TextBox>("CustomBox")!.Text);
        again.Close();
    }

    [AvaloniaFact]
    public void Opening_and_closing_every_page_keeps_the_settings_file_byte_for_byte()
    {
        // Vorbestand mit Werten abseits der Vorgaben, auch auf den umgezogenen Seiten.
        var settings = ModesUiKit.Settings(customs: 2);
        settings.Refine.Stage = "summarize";
        settings.Refine.PolishCleanup = "readable";
        settings.Llm.StageModels["prompt"] = "eigenes-modell";
        settings.History.Size = 50;
        using var f = new ControllerFixture(settings);
        var desktop = SettingsStore.Desktop(settings);
        desktop.StageFontSize = 52;
        desktop.StageDark = true;
        SettingsStore.SetDesktop(settings, desktop);
        f.Store.Save(settings);
        var before = File.ReadAllBytes(f.Store.FilePath);

        var window = MenuStructureKit.Open(f);
        foreach (var page in window.Shell!.Pages.Select(p => p.Id).ToList())
        {
            MenuStructureKit.ClickSidebar(window, page);
        }
        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before, File.ReadAllBytes(f.Store.FilePath));
    }
}
