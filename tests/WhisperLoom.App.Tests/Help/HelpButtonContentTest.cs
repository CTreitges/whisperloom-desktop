using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.App.Views.Help;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Help;

/// <summary>
/// WD-HELP (R-9, R-10, R-11, Hilfe-Konzept 4–6): neuer Einstieg der Hilfe-Übersicht mit „Kurz erklärt“ (eingestellte
/// Tastenkürzel) und den Aufgaben zu Modi, Thema „Modi“ statt „Stufen“, Gruppe „Mehr“, und „Einstellung öffnen“, das die
/// echten Einstellungen auf der Seite öffnet und die Zeile wie einen Suchtreffer markiert.
/// </summary>
public sealed class HelpButtonContentTest : IDisposable
{
    private readonly Action<HelpSetting>? _previous = HelpLauncher.SettingsHandler;

    public HelpButtonContentTest() => Loc.Instance.SetLanguage("de");

    public void Dispose() => HelpLauncher.SettingsHandler = _previous;

    private static HelpWindow Open(HelpViewModel help, string topic)
    {
        var window = new HelpWindow(help);
        window.Show();
        window.ShowTopic(topic);
        ModesUiKit.Settle(window);
        return window;
    }

    [AvaloniaFact]
    public void HelpButton_overview_shows_the_configured_shortcuts_and_the_modes_tasks()
    {
        var settings = new WhisperLoomSettings();
        var desktop = SettingsStore.Desktop(settings);
        desktop.HotkeyHold = "Ctrl+Shift";
        SettingsStore.SetDesktop(settings, desktop);
        settings.Selection.HotkeyCombo = "";
        var window = Open(new HelpViewModel(shortcuts: HelpShortcuts.From(settings)), HelpCatalog.Overview);

        var card = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ShortCard");
        Assert.True(card.IsEffectivelyVisible);
        var texts = card.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Kurz erklärt", texts);
        HelpButtonTest.Snap(window, "WD-HELP-einstieg.png");
        // Eingestellte Werte statt Standard; Markierung ohne Kürzel = „aus“.
        Assert.Contains("Strg+Umschalt", texts); // R-22: Tastenkappen in der Sprache der Oberfläche
        Assert.Contains("Strg+Leertaste", texts);
        Assert.Contains("Strg+Alt+Leertaste", texts);
        Assert.Contains("aus", texts);
        Assert.Contains(Loc.Instance["Help_Short_Next"], texts);
        // Der Platz in der Karte trägt seit WD-TOUR „Tour starten“ (Klick geprüft in TourButtonTest).
        var slot = window.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "TourStartSlot");
        Assert.True(slot.IsEffectivelyVisible);
        Assert.True(card.IsVisualAncestorOf(slot));

        // Die Karte steht über „Was willst du tun?“; die neuen Aufgaben führen zu „Modi“.
        var tasks = window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "TaskList");
        Assert.True(card.TranslatePoint(default, window)!.Value.Y < tasks.TranslatePoint(default, window)!.Value.Y);
        var custom = tasks.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is HelpTaskView { Task.Key: "customMode" });
        Assert.Contains(custom.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Einen eigenen Modus anlegen");
        ModesUiKit.Click(window, custom);
        Assert.Equal("modes", window.Help!.SelectedSection!.Id);
        Assert.True(window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SectionTitle").IsEffectivelyVisible);
        Assert.Equal("Modi", window.Help.SelectedSection.Title);

        // Englisch gleich gegliedert.
        Loc.Instance.SetLanguage("en");
        window.Help.Open(HelpCatalog.Overview);
        ModesUiKit.Settle(window);
        Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "In short" && t.IsEffectivelyVisible);
        Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "off" && t.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void HelpButton_modes_topic_replaces_stages_and_group_more()
    {
        var help = new HelpViewModel();
        Assert.Null(HelpCatalog.Find("stages"));
        var modes = help.Section("modes");
        Assert.Equal("Modi", modes.Title);
        var headings = modes.Lines.Where(l => l.IsHeading).Select(l => l.Text).ToList();
        Assert.Contains("Prompt und eigene Modi einschalten", headings);
        Assert.Contains("Eigene Modi", headings);
        Assert.Contains("Sichtbare Plätze", headings);
        Assert.Contains(modes.Lines, l => l.Text.Contains("Nach Anweisung", StringComparison.Ordinal) && l.Text.Contains("Beispiel", StringComparison.Ordinal));
        Assert.True(modes.HasShots);
        Assert.Equal("modes", HelpCatalog.TopicForPage("modes"));
        Assert.Equal("Mehr", Loc.Instance["HelpGroup_more"]);
        // F3: sichtbar kein „Stufe“ mehr in den Hilfetexten über Modi (Ausnahme: „Drei Stufen je Einstellung“ der IT = Ebenen).
        foreach (var section in help.Sections.Where(s => s.Id != "it"))
        {
            Assert.All(section.SearchLines(), line => Assert.DoesNotContain("Stufe", line, StringComparison.Ordinal));
        }
    }

    [AvaloniaFact]
    public void HelpButton_open_setting_jumps_to_the_row_and_highlights_it()
    {
        using var f = new ControllerFixture();
        SettingsShellViewModel.LastPage = "dictation";
        var settings = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()));
        settings.Show();
        Dispatcher.UIThread.RunJobs();
        HelpLauncher.SettingsHandler = s => settings.Shell!.OpenAt(s.Page, s.Path);
        var window = Open(new HelpViewModel(), "modes");

        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OpenSettingButton");
        Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Einstellung öffnen" && t.IsEffectivelyVisible);
        ModesUiKit.Click(window, button);
        ModesUiKit.Settle(settings);
        Assert.Equal("modes", settings.Shell!.SelectedPage!.Id);
        var row = settings.GetVisualDescendants().OfType<SettingRow>().Single(r => r.Path == "refine.promptEnabled");
        Assert.True(row.IsEffectivelyVisible);
        Assert.True(row.IsFlashing, "Zeile nicht markiert");
        HelpButtonTest.Snap(settings, "WD-HELP-einstellung-oeffnen.png");

        // Abschnitt ohne einzelne Einstellung: kein Knopf.
        window.Help!.Open("trouble");
        ModesUiKit.Settle(window);
        Assert.False(button.IsEffectivelyVisible);
        window.Close();
        settings.Close();
    }

    [AvaloniaFact]
    public void HelpButton_every_open_setting_target_exists_on_its_page()
    {
        using var f = new ControllerFixture();
        SettingsShellViewModel.LastPage = "dictation";
        var settings = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()));
        settings.Show();
        Dispatcher.UIThread.RunJobs();
        foreach (var (topic, target) in HelpCatalog.TopicSettings)
        {
            Assert.NotNull(HelpCatalog.Find(topic));
            Assert.Contains(target.Page, SettingsCatalog.Pages);
            if (target.Path is null)
            {
                continue;
            }
            Assert.Equal(target.Page, SettingsCatalog.Find(target.Path)?.Page);
            if (!OperatingSystem.IsWindows() && target.Page == "dictation")
            {
                // Wie SettingsCoverageTest/SelectionSettingsTest: unter Linux erzeugt „Diktat“ die Zeilen für Tastenkürzel und
                // Markierung nicht (Desktop-Kürzel statt Windows-Startern); „Einstellung öffnen“ zeigt dann nur die Seite.
                continue;
            }
            var view = SettingsUi.Show(settings, target.Page);
            Assert.Contains(view.GetLogicalDescendants().OfType<SettingRow>(), r => r.Path == target.Path);
        }
        // Jede Seite, die zu einem Abschnitt führt, hat dort ein Ziel zurück (außer IT und Fehlerbehebung ohne Seite).
        Assert.All(HelpCatalog.PageTopics.Values.Distinct(), topic => Assert.NotNull(HelpCatalog.SettingFor(topic)));
        settings.Close();
    }
}
