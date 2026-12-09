using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Ux;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// R-21 (EXTRA-DETAILS, Christof 09.12.: „Auswahlliste wie bei Mikrofon“): „Anzahl Einträge“ unter Datenschutz ist eine
/// Auswahlliste mit demselben Stil wie „Mikrofon“ statt sechs Optionsfeldern; gespeicherter Wert und Pfad bleiben gleich.
/// </summary>
public sealed class ExtraDetailsHistorySizeTest
{
    [AvaloniaFact]
    public async Task Anzahl_Eintraege_ist_eine_Auswahlliste_wie_Mikrofon_und_speichert_wie_bisher()
    {
        Loc.Instance.SetLanguage("de");
        ControllerFixture? fixture = null;
        using var scene = await UxSettingsScenes.PageAsync("privacy", ThemeVariant.Light, new UxSettingsScenes.PageSetup(
            Settings: () => new WhisperLoomSettings { Language = "de", Engine = "online", History = new HistorySettings { Size = 100 } },
            Arrange: f => fixture = f));
        var w = (SettingsWindow)scene.Window;
        ModesUiKit.Settle(w);

        // Gleiches Steuerelement und gleicher Stil wie „Mikrofon“ (DictationPage: ComboBox Classes="row").
        var box = ModesUiKit.Named<ComboBox>(w, "HistorySizeBox");
        Assert.Contains("row", box.Classes);
        Assert.Equal(["10", "25", "50", "100", "250", "500"], box.Items.OfType<Choice>().Select(c => c.Value));
        // Vorbestand: die gespeicherte Größe 100 ist gewählt.
        Assert.Equal("100", Assert.IsType<Choice>(box.SelectedItem).Value);

        // Die Zeile ist nicht mehr höher als eine gewöhnliche Einstellungszeile (vorher sechs Felder untereinander).
        var row = w.GetVisualDescendants().OfType<SettingRow>().Single(r => r.Path == "history.size");
        Assert.True(row.Bounds.Height <= 80, $"Zeile „Anzahl Einträge“ {row.Bounds.Height} px hoch");

        // Wahl über das echte Steuerelement: Vergrößern speichert ohne Rückfrage unter history.size.
        box.SelectedItem = box.Items.OfType<Choice>().Single(c => c.Value == "250");
        await w.Settings!.HistorySizePending;
        await w.Settings!.Pending;
        Assert.False(w.Settings!.HistoryShrinkPending);
        Assert.Equal(250, fixture!.Controller.Settings.History.Size);
    }
}
