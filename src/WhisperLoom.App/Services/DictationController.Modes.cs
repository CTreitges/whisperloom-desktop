using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Services;

/// <summary>
/// Modus wählen über Plätze und eigene Modi (WD-MODES-UI, Vertrag <c>contract-slots.md</c>): ein Weg für Wähler, Tray,
/// Hotkey und CLI. Eine eingebaute Stufe setzt <c>refine.customActive</c> auf "" (<see cref="SetStage"/>), ein eigener Modus
/// setzt <c>customActive</c> und lässt <c>refine.stage</c> stehen.
/// </summary>
public sealed partial class DictationController
{
    /// <summary>Der wirksame Modus (<see cref="ModeSlots.ActiveKey"/>): <c>custom:&lt;id&gt;</c> oder der Stufen-Schlüssel.</summary>
    public string ActiveModeKey => ModeSlots.ActiveKey(Settings.Refine, StageLocked);

    /// <summary>Name des wirksamen Modus (eigener Modus vor der Stufe).</summary>
    public string ActiveModeLabel => ModeSlots.ActiveLabel(Settings.Refine, StageLocked);

    /// <summary>
    /// <c>off</c> oder eingebauter Schlüssel → <see cref="SetStage"/>; <c>custom:&lt;id&gt;</c> → dieser eigene Modus;
    /// <see cref="ModeSlots.OwnKey"/> → Platz „Eigene“ (Tipp: erster bzw. nächster eigener Modus, <see cref="CustomModeRules.Next"/>).
    /// IT-Sperre der Stufe: nichts ändert sich.
    /// </summary>
    /// <returns>Der danach wirksame Modus (<see cref="ActiveModeKey"/>).</returns>
    /// <exception cref="ArgumentException">Unbekannt, gesperrt (nicht freigeschaltet) oder ohne eigene Modi.</exception>
    public string SelectMode(string key)
    {
        if (!ModeSlots.IsCustom(key))
        {
            SetStage(key);
            return ActiveModeKey;
        }
        if (StageLocked)
        {
            _log.Event("stage.locked");
            return ActiveModeKey;
        }
        var refine = Settings.Refine;
        if (!CustomModeRules.Unlocked(refine))
        {
            throw new ArgumentException("Eigene Modi sind nicht freigeschaltet", nameof(key));
        }
        var id = key == ModeSlots.OwnKey ? CustomModeRules.Next(refine) : CustomModeRules.CustomIdOf(key)!;
        if (CustomModeRules.Find(refine, id) is null)
        {
            throw new ArgumentException("Eigener Modus nicht vorhanden", nameof(key));
        }
        refine.CustomActive = id;
        _saveSettings(Settings);
        OnPropertyChanged(nameof(Stage));
        // Nur Metadaten: dass ein eigener Modus gilt, nicht welcher (Name und Anweisung sind Nutzertext).
        _log.Event("stage.set", ("stage", "custom"));
        return ActiveModeKey;
    }

    /// <summary>
    /// „Nächster Modus“ (Hotkey, Bühne, CLI <c>stage next</c>): „Aus“ → Plätze → „Eigene“ → „Aus“; gesperrte und doppelte
    /// Plätze werden übersprungen. Ein aktiver Modus ohne Platz springt zum ersten Platz nach „Aus“.
    /// </summary>
    public string NextMode()
    {
        if (StageLocked)
        {
            _log.Event("stage.locked");
            return ActiveModeKey;
        }
        var entries = ModeSlots.Dictation(Settings.Refine);
        var keys = entries.Where(e => !e.Locked).Select(e => e.Key).Distinct().ToList();
        var marked = ModeSlots.Marked(entries, ActiveModeKey);
        var index = marked is null ? 0 : keys.IndexOf(marked);
        return SelectMode(keys[(index + 1) % keys.Count]);
    }

    /// <summary>Durchschalten eines App-Profils: „Aus“ und die eingebauten, freigeschalteten Plätze (Profile kennen keine eigenen Modi).</summary>
    private IReadOnlyList<RefineMode> ProfileCycle()
    {
        var places = ModeSlots.Places(Settings.Refine).Where(e => !e.Locked && !ModeSlots.IsCustom(e.Key)).Select(e => RefineModes.FromKey(e.Key));
        return [.. new[] { RefineMode.Off }.Concat(places).Distinct()];
    }
}
