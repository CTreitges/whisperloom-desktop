using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels.Settings;

namespace WhisperLoom.App.Tests.MenuStructure;

/// <summary>
/// Nacharbeit WD-MENU Runde 1: Der Ort eines Suchtreffers („Seite › Gruppe“) kommt aus dem Titel der echten Seite in der
/// Seitenleiste, auch für Seiten mit eigenem Titelschlüssel (Modi: <c>Modes_PageTitle</c> statt <c>Page_modes</c>).
/// Geprüft für jeden Katalogeintrag in de und en, im Treffertext, im Screenreader-Text und bei der Suche nach dem Seitennamen.
/// </summary>
public sealed class MenuStructureSearchTest
{
    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public void Every_search_hit_names_the_real_page_title_and_group(string language)
    {
        Loc.Instance.SetLanguage(language);
        try
        {
            using var f = new ControllerFixture();
            var window = MenuStructureKit.Open(f);
            var shell = window.Shell!;

            // Jeder Pfad enthält einen Punkt, „.“ findet also jede auf diesem System verfügbare Einstellung.
            shell.SearchText = ".";
            Assert.NotEmpty(shell.Results);
            foreach (var modesEntry in SettingsCatalog.Entries.Where(e => e.Page == "modes"))
            {
                Assert.Contains(shell.Results, r => r.Entry.Path == modesEntry.Path);
            }
            foreach (var hit in shell.Results)
            {
                var expected = $"{shell.Page(hit.Entry.Page).Title} › {Loc.Instance[hit.Entry.GroupKey]}";
                Assert.Equal((hit.Entry.Path, expected), (hit.Entry.Path, hit.Location));
                Assert.DoesNotContain("!", hit.Location, StringComparison.Ordinal);
            }

            // Screenreader: der Treffer-Knopf trägt den Ort als HelpText (Seite „Modi“ als Beispiel der umgezogenen Zeilen).
            shell.SearchText = "refine.stage";
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var button = window.FindControl<ItemsControl>("ResultList")!.GetVisualDescendants().OfType<Button>()
                .First(b => b.DataContext is SearchResult { Entry.Path: "refine.stage" });
            Assert.Equal($"{shell.Page("modes").Title} › {Loc.Instance["Nav_G_DefaultMode"]}", AutomationProperties.GetHelpText(button));

            // Suche nach dem Seitennamen findet die Einstellungen dieser Seite.
            shell.SearchText = shell.Page("modes").Title;
            Assert.Contains(shell.Results, r => r.Entry.Path == "refine.stage");
            window.Close();
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }
}
