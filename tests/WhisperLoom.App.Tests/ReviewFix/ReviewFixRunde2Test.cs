using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// Nacharbeit Runde 2 (WD-FIXES, review-2.md): R2 die Seite „Modi“ zeigte einen bei offenem Fenster über Tray, Overlay oder
/// Hotkey aktivierten eigenen Modus nicht, „Keiner“ war dann nicht wählbar; „Rückgängig“ nach dem Löschen überschrieb einen
/// inzwischen aktivierten Modus. Wege: echtes Einstellungsfenster, echter Controller-Weg wie Tray/Overlay (<c>SelectMode</c>)
/// und Hotkey/Bühne (<c>NextMode</c>), gespeicherte Einstellung neu gelesen.
/// </summary>
public sealed class ReviewFixRunde2Test
{
    private static ComboBox ActiveBox(Window window) => ModesUiKit.Named<ComboBox>(window, "ActiveBox");

    private static string Shown(Window window) => Assert.IsType<Choice>(ActiveBox(window).SelectedItem).Value;

    private static IEnumerable<string> MarkedRows(Window window) =>
        ModesUiKit.Named<ItemsControl>(window, "ModeList").Items.OfType<CustomModeRow>().Where(r => r.IsActive).Select(r => r.Id);

    [AvaloniaFact]
    public async Task R2_modes_page_follows_a_mode_activated_while_the_window_is_open_and_none_ends_it()
    {
        using var f = new ControllerFixture(ReviewFixGesamtTest.TwoModes());
        var window = ReviewFixGesamtTest.OpenSettings(f, "modes");
        Assert.Equal("", Shown(window));

        f.Controller.SelectMode(CustomModeRules.CustomPrefix + "mail"); // wie Tray und Overlay
        Dispatcher.UIThread.RunJobs();
        ActiveBox(window).BringIntoView();
        Help.HelpButtonTest.Snap(window, "WD-FIXES-R2.png"); // vor der Prüfung: der Rot-Lauf liefert so das Bild „vorher“
        Assert.Equal("mail", Shown(window));
        Assert.Equal(["mail"], MarkedRows(window));

        f.Controller.NextMode(); // wie Hotkey und Bühne: nächster Platz, ein eingebauter Modus beendet den eigenen
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(f.Controller.Settings.Refine.CustomActive, Shown(window));

        f.Controller.SelectMode(CustomModeRules.CustomPrefix + "note");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("note", Shown(window));
        Assert.Equal(["note"], MarkedRows(window));

        ActiveBox(window).SelectedIndex = 0; // „Keiner“
        await window.Settings!.Pending;

        Assert.Equal("", f.Store.Load().Refine.CustomActive);
        Assert.Equal("", f.Controller.Settings.Refine.CustomActive);
        Assert.Equal("", Shown(window));
        Assert.Empty(MarkedRows(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task R2_undo_after_delete_keeps_a_mode_activated_meanwhile()
    {
        using var f = new ControllerFixture(ReviewFixGesamtTest.TwoModes(active: "mail"));
        var window = ReviewFixGesamtTest.OpenSettings(f, "modes");
        ModesUiKit.Click(window, ReviewFixGesamtTest.DeleteButton(window, "E-Mail"));
        await window.Settings!.Pending;
        Assert.Equal("", f.Store.Load().Refine.CustomActive);

        f.Controller.SelectMode(CustomModeRules.CustomPrefix + "note"); // wie Tray, nach dem Löschen
        Dispatcher.UIThread.RunJobs();
        ModesUiKit.Click(window, ModesUiKit.Named<Button>(window, "UndoButton"));
        await window.Settings!.Pending;

        var saved = f.Store.Load().Refine;
        Assert.Equal(["mail", "note"], saved.CustomModes.Select(m => m.Id));
        Assert.Equal("note", saved.CustomActive);
        Assert.Equal("note", Shown(window));
        window.Close();
    }

    /// <summary>
    /// Detail: Eine fremde ID aus der Datei bringt weder Steuerzeichen noch langen Text in die Vorschau. Seit Vertrag Nachtrag
    /// V6 lehnt der Import ein <c>customActive</c> der Datei auf eine fehlende ID ab (statt Rückfall mit Warnung).
    /// </summary>
    [AvaloniaFact]
    public async Task Detail_import_rejects_a_foreign_id_without_control_characters_in_the_preview()
    {
        using var f = new ControllerFixture(ReviewFixGesamtTest.TwoModes(active: "mail"));
        var window = ReviewFixGesamtTest.OpenSettings(f, "system");
        var tail = new string('a', 200);

        await window.Settings!.Sync.Preview("{\"refine\":{\"customActive\":\"x\\n\\u001b[31m\\u0007" + tail + "\"}}");
        Dispatcher.UIThread.RunJobs();
        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus").Text!;

        Assert.Contains(Loc.Instance["Sync_Invalid"], status, StringComparison.Ordinal);
        Assert.Contains("refine.customActive", status, StringComparison.Ordinal);
        Assert.Equal("mail", f.Controller.Settings.Refine.CustomActive);
        Assert.DoesNotContain('\u001b', status);
        Assert.DoesNotContain('\u0007', status);
        Assert.DoesNotContain(tail[..60], status, StringComparison.Ordinal);
        window.Close();
    }

    /// <summary>Detail: Die Aufrufübersicht (<c>--help</c>) sagt „&lt;modus&gt;“ statt „&lt;stufe&gt;“.</summary>
    [Fact]
    public void Detail_cli_usage_says_mode()
    {
        using var output = new StringWriter();
        Assert.Equal(0, Program.RunUsage(output));

        var usage = output.ToString();
        Assert.Contains("reprocess [<modus> [<id>]]", usage, StringComparison.Ordinal);
        Assert.Contains("process-selection [--stage <modus>]", usage, StringComparison.Ordinal);
        Assert.DoesNotContain("stufe", usage, StringComparison.OrdinalIgnoreCase);
    }
}
