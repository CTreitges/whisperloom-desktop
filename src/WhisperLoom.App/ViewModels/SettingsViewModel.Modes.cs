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
    /// Standard-Modus auf der Seite „Text“ geändert: eine eingebaute Stufe beendet einen aktiven eigenen Modus (N-UI-4, wie
    /// Wähler, Tray und Hotkey). Beim Aufbau der Kopie (noch nicht bereit) bleibt er stehen.
    /// </summary>
    private void EndCustomOnStageChange()
    {
        if (_ready && _s.Refine.CustomActive.Length > 0)
        {
            _s.Refine.CustomActive = "";
            OnPropertyChanged(nameof(ModesRefine));
        }
    }
}
