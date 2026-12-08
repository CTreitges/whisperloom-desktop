using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels.Settings;

namespace WhisperLoom.App.Tests.MenuStructure;

/// <summary>
/// WD-MENU Abnahme 1/2 (PFLICHT:daten-erhalt): Die Seitenleiste zeigt drei benannte Gruppen; jede Einstellung der alten
/// Struktur ist nach dem Umordnen über einen Klick in der echten Seitenleiste auf ihrer neuen Seite und in ihrer Gruppe zu
/// finden. Gezählt wird aus den echten Seiten, nicht aus dem Katalog.
/// </summary>
public sealed class MenuStructureCountTest
{
    public MenuStructureCountTest() => Loc.Instance.SetLanguage("de");

    /// <summary>Pfad → neue Seite und Gruppe, gesammelt per Klick durch alle Einträge der Seitenleiste.</summary>
    private static Dictionary<string, (string Page, string? Group)> NewStructure(Views.SettingsWindow window)
    {
        var real = SettingsCoverageTest.AllPaths().ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, (string, string?)>(StringComparer.Ordinal);
        foreach (var page in window.Shell!.Pages.Select(p => p.Id).ToList())
        {
            MenuStructureKit.ClickSidebar(window, page);
            var rows = MenuStructureKit.RowsWithGroup(window);
            if (page == "dictation" && !OperatingSystem.IsWindows())
            {
                // Unter Linux ist die Gruppe ausgeblendet und die Vorlage je Aktion wird nicht erzeugt (wie SettingsCoverageTest).
                rows.AddRange(window.Settings!.Hotkeys.All.Select(r => (r.Path, (string?)"G_HotkeysMain")));
            }
            foreach (var (path, group) in rows.Where(r => real.Contains(r.Path) || r.Path.StartsWith("secrets.", StringComparison.Ordinal)))
            {
                found.TryAdd(path, (page, group));
            }
        }
        return found;
    }

    [AvaloniaFact]
    public void Settings_old_equal_new_none_lost_counted_from_the_real_pages()
    {
        using var f = new ControllerFixture();
        var window = MenuStructureKit.Open(f);
        var found = NewStructure(window);
        window.Close();

        var old = MenuStructureBaseline.OldPage;
        var lost = old.Keys.Where(p => !found.ContainsKey(p)).ToList();
        var line = $"- Einstellungen alt {old.Count} = neu {found.Count} — verloren {lost.Count} — Test MenuStructureCountTest."
            + nameof(Settings_old_equal_new_none_lost_counted_from_the_real_pages);
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        if (Environment.GetEnvironmentVariable("WLD_MENU_COUNT_FILE") is { Length: > 0 } file)
        {
            File.WriteAllText(file, line + Environment.NewLine);
        }

        Assert.Empty(lost);
        Assert.Equal(77, old.Count);
        Assert.Equal(old.Count, found.Count);
        Assert.Equal(SettingsCatalog.Entries.Count, found.Count);
        // Umgezogen sind genau die zwölf der Zielstruktur; alle übrigen stehen auf ihrer alten Seite.
        var moved = old.Where(o => found[o.Key].Page != o.Value).ToDictionary(o => o.Key, o => found[o.Key].Page);
        Assert.Equal(MenuStructureBaseline.Moved.OrderBy(m => m.Key), moved.OrderBy(m => m.Key));
    }

    [AvaloniaFact]
    public void Every_setting_is_reached_through_the_sidebar_on_its_page_and_in_its_group()
    {
        using var f = new ControllerFixture();
        var window = MenuStructureKit.Open(f);
        var found = NewStructure(window);
        window.Close();
        var problems = SettingsCatalog.Entries
            .Where(e => !found.TryGetValue(e.Path, out var at) || at.Page != e.Page || at.Group != e.GroupKey)
            .Select(e => $"{e.Path}: erwartet {e.Page} › {e.GroupKey}, gefunden {(found.TryGetValue(e.Path, out var at) ? $"{at.Page} › {at.Group}" : "nichts")}")
            .ToList();
        Assert.Empty(problems);
        // Zielstruktur im Einzelnen: Bühne unter System › Oberfläche, Modi mit Standard-Modus und eingebauten Modi.
        Assert.Equal(("system", "G_Interface"), found["desktop.stageDark"]);
        Assert.Equal(("modes", "Nav_G_DefaultMode"), found["refine.stage"]);
        Assert.Equal(("modes", "Modes_SlotsGroup"), found["refine.promptEnabled"]);
        Assert.Equal(("modes", "Nav_G_BuiltinModes"), found["llm.stageModels.prompt"]);
    }

    [AvaloniaFact]
    public void Sidebar_shows_three_named_groups_in_task_order()
    {
        using var f = new ControllerFixture();
        var window = MenuStructureKit.Open(f, height: 760);
        var list = window.FindControl<ListBox>("PageList")!;
        var headers = list.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Classes.Contains("sideGroup") && t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Equal(["Diktieren", "App", "Konto"], headers);
        var titles = window.Shell!.Pages.Select(p => p.Title).ToList();
        Assert.Equal(["Diktat", "Erkennung", "Modi", "Text", "Ausgabe", "Verbindungen", "Datenschutz", "System", "Firma"], titles);
        // Jede Überschrift steht über der ersten Seite ihrer Gruppe.
        Assert.Equal(["dictation", "connections", "company"], window.Shell.Pages.Where(p => p.StartsGroup).Select(p => p.Id));
        MenuStructureKit.ClickSidebar(window, "modes");
        MenuStructureKit.Shot(window, "seitenleiste-gruppen");
        window.Close();
    }
}
