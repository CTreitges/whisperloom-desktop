using System.ComponentModel;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// Schreibweg der Seite „Modi“ (WD-MODES-UI): Plätze, eigene Modi und aktiver eigener Modus an der Arbeitskopie. Gespeichert
/// wird wie überall nur der geänderte Pfad (<see cref="Services.SettingsMerge"/>), alle anderen Felder bleiben unberührt.
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>Stufen-Einstellungen der Arbeitskopie (nur lesen; ändern über <see cref="ChangeModes"/>).</summary>
    internal RefineSettings ModesRefine => _s.Refine;

    /// <summary>Ändert Plätze bzw. eigene Modi an der Kopie und speichert sofort (AutoSave).</summary>
    internal void ChangeModes(Action<RefineSettings> write)
    {
        write(_s.Refine);
        OnPropertyChanged(nameof(ModesRefine));
        Touch();
    }

    /// <summary>
    /// G1/G3 (WD-FIXES): Der aktive eigene Modus kann sich bei offenem Fenster ändern (Tray, Overlay, Hotkey, Bühne); die
    /// Kopie kennt dann den alten. Hat das Fenster <c>customActive</c> selbst nicht geändert, übernehmen Kopie und Vergleichsstand
    /// den Live-Wert — eine folgende Änderung (Löschen, Standard-Modus) wird so ein geänderter Pfad und gespeichert.
    /// </summary>
    /// <returns>true, wenn die Kopie den Live-Wert übernommen hat.</returns>
    internal bool AdoptLiveCustomActive()
    {
        var live = _controller.Settings.Refine.CustomActive;
        if (_s.Refine.CustomActive == live || _s.Refine.CustomActive != _baseline.Refine.CustomActive)
        {
            return false;
        }
        _s.Refine.CustomActive = live;
        _baseline.Refine.CustomActive = live;
        OnPropertyChanged(nameof(ModesRefine));
        return true;
    }

    /// <summary>
    /// R2 (WD-FIXES Runde 2): meldet einen Moduswechsel außerhalb des Fensters (Tray, Overlay, Hotkey, Bühne, CLI), damit die
    /// Seite „Modi“ dem Live-Stand folgt. Abmelden über <see cref="UnwatchLiveMode"/> (Fenster zu).
    /// </summary>
    internal void WatchLiveMode(PropertyChangedEventHandler handler) => _controller.PropertyChanged += handler;

    internal void UnwatchLiveMode(PropertyChangedEventHandler handler) => _controller.PropertyChanged -= handler;

    /// <summary>Einrichtung: Der Nutzer wählt die Stufe, die schon gespeichert ist, statt des aktiven eigenen Modus.</summary>
    internal void EndCustomMode()
    {
        EndCustomOnStageChange();
        Touch();
    }

    /// <summary>
    /// Standard-Modus auf der Seite „Modi“ geändert: eine eingebaute Stufe beendet einen aktiven eigenen Modus (N-UI-4, wie
    /// Wähler, Tray und Hotkey), geprüft gegen den Live-Stand (G3). Beim Aufbau der Kopie (noch nicht bereit) bleibt er stehen.
    /// </summary>
    private void EndCustomOnStageChange()
    {
        if (!_ready)
        {
            return;
        }
        AdoptLiveCustomActive();
        if (_s.Refine.CustomActive.Length > 0)
        {
            _s.Refine.CustomActive = "";
            OnPropertyChanged(nameof(ModesRefine));
        }
    }
}
