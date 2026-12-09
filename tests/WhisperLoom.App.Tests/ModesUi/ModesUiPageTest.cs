using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// WD-MODES-UI Seite „Modi“ über das echte Einstellungsfenster: anlegen, bearbeiten, löschen mit „Rückgängig“, sortieren,
/// Sichtbare Plätze, „Standard wiederherstellen“, gesperrt → Hinweis. Nach jedem Schritt wird die Einstellungsdatei neu gelesen.
/// </summary>
public sealed class ModesUiPageTest : IDisposable
{
    private readonly ControllerFixture _f;
    private readonly SettingsWindow _window;

    public ModesUiPageTest() : this(ModesUiKit.Settings(customs: 2))
    {
    }

    private ModesUiPageTest(WhisperLoomSettings settings)
    {
        Loc.Instance.SetLanguage("de");
        _f = new ControllerFixture(settings);
        _window = new SettingsWindow(new SettingsViewModel(_f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 900, Height = 1100 };
        _window.Show();
        SettingsUi.Show(_window, "modes");
    }

    public void Dispose()
    {
        _window.Close();
        _f.Dispose();
    }

    private ModesPageViewModel Page => (ModesPageViewModel)_window.Shell!.SelectedPage!;

    private async Task<RefineSettings> SavedAsync()
    {
        await _window.Settings!.Pending;
        return _f.Store.Load().Refine;
    }

    private Button RowButton(string modeName, string text) =>
        ModesUiKit.Named<ItemsControl>(_window, "ModeList").GetVisualDescendants().OfType<Button>()
            .First(b => b.DataContext is CustomModeRow r && r.Name == modeName && (b.Content as string) == text);

    [AvaloniaFact]
    public void Page_sits_after_recognition_in_the_sidebar_and_binds_the_three_contract_fields()
    {
        Assert.Equal(["dictation", "recognition", "modes", "text"], SettingsCatalog.Pages.Take(4));
        Assert.Equal("Modi", Page.Title);
        var paths = SettingsUi.Rows(_window).Select(r => r.Path).Order().ToList();
        // WD-MENU (R-4): dazu Freischaltung, Standard-Modus und eingebaute Modi (vorher auf „Text“).
        // Als Menge: zugeklappte Expander-Inhalte kommen in Rows nicht in XAML-Reihenfolge.
        Assert.Equal(new[] { "refine.slots", "refine.promptEnabled", "refine.stage", "refine.polishCleanup", "refine.paragraphsPolish", "llm.stageModels.polish",
            "refine.paragraphsBeautify", "llm.stageModels.beautify", "refine.summarizeForm", "llm.stageModels.summarize", "llm.stageModels.prompt",
            "refine.customActive", "refine.customModes" }.Order(), paths);
        Assert.False(SettingsCatalog.Exceptions.ContainsKey("refine.slots"));
        Assert.Equal(77, SettingsCatalog.Entries.Count);
        ModesUiKit.Shot(_window, "seite-modi");
    }

    [AvaloniaFact]
    public async Task Add_edit_delete_undo_and_sort_save_and_reread()
    {
        // Anlegen
        ModesUiKit.Click(_window, ModesUiKit.Named<Button>(_window, "AddModeButton"));
        ModesUiKit.Type(_window, ModesUiKit.Named<TextBox>(_window, "NameBox"), "Stichpunkte fürs Ticket");
        ModesUiKit.Type(_window, ModesUiKit.Named<TextBox>(_window, "InstructionBox"), "Fasse als Stichpunkte zusammen.");
        ModesUiKit.Type(_window, ModesUiKit.Named<TextBox>(_window, "ModelBox"), "gpt-test");
        ModesUiKit.Click(_window, ModesUiKit.Named<Button>(_window, "ApplyModeButton"));
        var saved = await SavedAsync();
        var added = saved.CustomModes[^1];
        Assert.Equal(("stichpunkte-fuers-ticket", "Stichpunkte fürs Ticket", "Fasse als Stichpunkte zusammen.", "gpt-test"),
            (added.Id, added.Name, added.Instruction, added.Model));

        // Bearbeiten
        ModesUiKit.Click(_window, RowButton("Modus 1", "Bearbeiten"));
        ModesUiKit.Type(_window, ModesUiKit.Named<TextBox>(_window, "NameBox"), "Mail");
        ModesUiKit.Click(_window, ModesUiKit.Named<Button>(_window, "ApplyModeButton"));
        saved = await SavedAsync();
        Assert.Equal(("m1", "Mail"), (saved.CustomModes[0].Id, saved.CustomModes[0].Name));

        // Sortieren: „Mail“ eine Stelle nach unten
        ModesUiKit.Click(_window, RowButton("Mail", "↓"));
        saved = await SavedAsync();
        Assert.Equal(["m2", "m1", "stichpunkte-fuers-ticket"], saved.CustomModes.Select(m => m.Id));

        // Löschen und Rückgängig
        ModesUiKit.Click(_window, RowButton("Modus 2", "Löschen"));
        saved = await SavedAsync();
        Assert.Equal(["m1", "stichpunkte-fuers-ticket"], saved.CustomModes.Select(m => m.Id));
        Assert.True(ModesUiKit.Named<Button>(_window, "UndoButton").IsEffectivelyVisible);
        ModesUiKit.Click(_window, ModesUiKit.Named<Button>(_window, "UndoButton"));
        saved = await SavedAsync();
        Assert.Equal(["m2", "m1", "stichpunkte-fuers-ticket"], saved.CustomModes.Select(m => m.Id));
        ModesUiKit.Shot(_window, "eigene-modi");
    }

    [AvaloniaFact]
    public async Task Empty_name_shows_the_error_and_saves_nothing()
    {
        ModesUiKit.Click(_window, ModesUiKit.Named<Button>(_window, "AddModeButton"));
        ModesUiKit.Click(_window, ModesUiKit.Named<Button>(_window, "ApplyModeButton"));
        Assert.Equal("Gib einen Namen ein.", Page.EditError);
        await _window.Settings!.Pending;
        Assert.False(File.Exists(_f.Store.FilePath)); // nichts gespeichert
        Assert.Equal(2, _f.Controller.Settings.Refine.CustomModes.Count);
    }

    [AvaloniaFact]
    public async Task Visible_slots_take_a_custom_mode_and_restore_defaults()
    {
        var slot = ModesUiKit.Named<ItemsControl>(_window, "SlotList").GetVisualDescendants().OfType<ComboBox>().ToList();
        Assert.Equal(4, slot.Count);
        slot[2].SelectedItem = slot[2].Items.OfType<Choice>().Single(c => c.Value == "custom:m2");
        ModesUiKit.Settle(_window);
        var saved = await SavedAsync();
        Assert.Equal(["polish", "beautify", "custom:m2", "instruct"], saved.Slots);
        Assert.Contains("Modus 2", ModesUiKit.Named<TextBlock>(_window, "PreviewText").Text);
        ModesUiKit.Shot(_window, "sichtbare-plaetze");

        ModesUiKit.Click(_window, ModesUiKit.Named<Button>(_window, "ResetSlotsButton"));
        saved = await SavedAsync();
        Assert.Equal(CustomModeRules.DefaultSlots, saved.Slots);
        var after = ModesUiKit.Named<ItemsControl>(_window, "SlotList").GetVisualDescendants().OfType<ComboBox>().ToList();
        Assert.Equal("prompt", ((Choice)after[2].SelectedItem!).Value);
    }

    [AvaloniaFact]
    public async Task Active_custom_mode_is_chosen_on_the_page()
    {
        var box = ModesUiKit.Named<ComboBox>(_window, "ActiveBox");
        box.SelectedItem = box.Items.OfType<Choice>().Single(c => c.Value == "m2");
        ModesUiKit.Settle(_window);
        Assert.Equal("m2", (await SavedAsync()).CustomActive);
        Assert.Equal("custom:m2", _f.Controller.ActiveModeKey);
    }
}
