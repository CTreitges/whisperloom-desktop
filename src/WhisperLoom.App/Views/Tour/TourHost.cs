using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Views.Help;

namespace WhisperLoom.App.Views.Tour;

/// <summary>
/// Das eine Tour-Fenster der App und die Regeln, wann es von selbst erscheint (WD-TOUR):
/// nach der ersten Einrichtung die ganze Tour, für bestehende Nutzer nach einem Update genau einmal „Neu: Tour ansehen?“.
/// „Gesehen“ steht als <c>desktop.tourSeenVersion</c> in den Einstellungen und wird gespeichert, sobald das Fenster schließt –
/// egal ob übersprungen, durchgeblättert oder per Fensterknopf. Tour-Knöpfe öffnen sie über <see cref="TourLauncher"/> jederzeit.
/// </summary>
public sealed class TourHost(DictationController controller)
{
    /// <summary>In diesem Lauf wurde die Tour schon einmal geschlossen (also gesehen), unabhängig vom gespeicherten Stand.</summary>
    private bool _closedThisRun;

    public TourWindow? Window { get; private set; }

    /// <summary>Zuletzt gesehene Tour-Version; 0 = nie (auch Einstellungen einer älteren App-Version ohne das Feld).</summary>
    public int SeenVersion => SettingsStore.Desktop(controller.Settings).TourSeenVersion;

    public void Open(TourMode mode = TourMode.Full)
    {
        if (Window is null)
        {
            var window = new TourWindow(new TourViewModel(mode, SeenVersion, HelpShortcuts.From(controller.Settings)));
            window.Closed += async (_, _) =>
            {
                Window = null;
                _closedThisRun = true;
                await MarkSeenAsync();
            };
            Window = window;
        }
        Window.Show();
        Window.Activate();
    }

    /// <summary>
    /// Erste Einrichtung: schließt sie als erledigt (Fertig oder übersprungen), startet die Tour. „Später fortsetzen“ und eine
    /// erneute Einrichtung (war schon erledigt) starten nichts; wer die Tour schon über den Knopf der Abschlussseite sah, auch nicht.
    /// </summary>
    public void AfterSetup(SetupWindow setup, SetupState state)
    {
        if (state.Done)
        {
            return;
        }
        setup.Closed += async (_, _) =>
        {
            if (_closedThisRun)
            {
                // Absicherung: Seit WD-FIXES X-8 speichert die Einrichtung nur geänderte Pfade (SettingsViewModel.Save über
                // SettingsMerge) und lässt den Tour-Stand stehen; trotzdem eintragen statt die Tour ein zweites Mal zu zeigen.
                await MarkSeenAsync();
            }
            else if (state.Done && SeenVersion < TourCatalog.Version)
            {
                Open();
            }
        };
    }

    /// <summary>App-Start eines bestehenden Nutzers (Einrichtung erledigt): ist die Tour neuer als die gesehene, einmal anbieten.</summary>
    /// <returns>true, wenn das Angebot gezeigt wird.</returns>
    public bool OfferOnStart(SetupState state)
    {
        if (!state.Done || SeenVersion >= TourCatalog.Version)
        {
            return false;
        }
        Open(TourMode.Offer);
        return true;
    }

    /// <summary>Speichert die aktuelle Tour-Version als gesehen. Scheitert das Schreiben, kommt das Angebot beim nächsten Start erneut.</summary>
    public async Task MarkSeenAsync()
    {
        if (SeenVersion >= TourCatalog.Version)
        {
            return;
        }
        var settings = controller.Settings;
        var desktop = SettingsStore.Desktop(settings);
        desktop.TourSeenVersion = TourCatalog.Version;
        SettingsStore.SetDesktop(settings, desktop);
        try
        {
            await controller.ApplySettingsAsync(settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Datenordner nicht beschreibbar: nichts zu retten, die Tour bleibt über die Knöpfe erreichbar.
        }
    }
}
