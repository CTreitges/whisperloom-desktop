using WhisperLoom.App.Localization;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.App.Services;

/// <summary>Ein Eintrag in Wähler, Tray und „Nächster Modus“: Schlüssel, sichtbarer Name, gesperrt (Hinweis statt Wahl).</summary>
/// <param name="Key"><c>off</c>, ein eingebauter Schlüssel, <c>custom:&lt;id&gt;</c> oder <see cref="ModeSlots.OwnKey"/> (Platz „Eigene“).</param>
public sealed record ModeEntry(string Key, string Label, bool Locked = false);

/// <summary>
/// Was alle Wege zeigen (Vertrag <c>contract-slots.md</c>, Abschnitt „Bedienung“): „Aus“ + 4 Plätze + Platz „Eigene“.
/// Diktat-Wähler (Overlay, Bühne), Markierungs-Wähler, Tray und „Nächster Modus“ lesen dieselbe Liste (R-15), damit dieselbe
/// Ziffer überall denselben Modus meint. Gesperrte Modi (wie „Prompt“) bleiben sichtbar und tragen <see cref="ModeEntry.Locked"/>.
/// </summary>
public static class ModeSlots
{
    /// <summary>Schlüssel des Platzes „Eigene“: Tipp wählt den aktiven eigenen Modus, erneuter Tipp den nächsten.</summary>
    public const string OwnKey = "custom";

    /// <summary>Höchstens so viele eigene Modi direkt im Tray-Untermenü, danach „Alle Modi …“ (R-17).</summary>
    public const int TrayCustomLimit = 9;

    /// <summary>Markierung: „Nach Anweisung umschreiben …“ (Wähler unter IT-Sperre, CLI <c>process-selection --stage</c>).</summary>
    public const string RewriteKey = "instruction";

    /// <summary>
    /// Freischaltpflichtig (eine Liste für alle Wege: Wähler, Tray, CLI, Profil): „Prompt“, „Nach Anweisung“ und das Umschreiben
    /// nach Anweisung auf einer Markierung (<see cref="RewriteKey"/>) — es schickt wie „Nach Anweisung“ Text plus Anweisung ans
    /// Modell (EXTRA-CLI-IMPORT). Groß/klein egal, damit keine Schreibweise an der Liste vorbeigeht.
    /// </summary>
    private static readonly string[] ProKeys = ["prompt", "instruct", RewriteKey];

    /// <summary>Wählbare eingebaute Stufen: die bisherigen (<see cref="RefineModes.SettingsFor"/>) und, freigeschaltet, „Nach Anweisung“.</summary>
    public static IReadOnlyList<RefineMode> Stages(RefineSettings refine) =>
        CustomModeRules.Unlocked(refine) ? [.. RefineModes.SettingsFor(true), RefineMode.Instruct] : RefineModes.SettingsFor(false);

    public static bool IsCustom(string key) => key == OwnKey || CustomModeRules.CustomIdOf(key) is not null;

    /// <summary>
    /// Gesperrt: freischaltpflichtige Modi (<see cref="ProKeys"/>) und eigene Modi, solange sie nicht freigeschaltet sind. Unter
    /// IT-Sperre der Stufe (<paramref name="stageLocked"/>) bleibt <see cref="RewriteKey"/> wie bisher frei (Wähler bietet es
    /// dort an; ob das so bleibt, ist eine offene Vertragsfrage).
    /// </summary>
    public static bool IsLocked(RefineSettings refine, string key, bool stageLocked = false) =>
        !CustomModeRules.Unlocked(refine) && (IsPro(key, stageLocked) || IsCustom(key));

    private static bool IsPro(string key, bool stageLocked) =>
        ProKeys.Contains(key, StringComparer.OrdinalIgnoreCase)
        && !(stageLocked && string.Equals(key, RewriteKey, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sichtbarer Name: eingebaute über <c>Stage_&lt;key&gt;</c>, eigene über ihren Namen (leer → ID).</summary>
    public static string Label(RefineSettings refine, string key)
    {
        if (key == OwnKey)
        {
            return CustomModeRules.Active(refine) is { } active ? Loc.Instance.Format("Modes_OwnActive", NameOf(active)) : Loc.Instance["Modes_Own"];
        }
        if (CustomModeRules.CustomIdOf(key) is { } id)
        {
            return CustomModeRules.Find(refine, id) is { } mode ? NameOf(mode) : id;
        }
        return Loc.Instance["Stage_" + key];
    }

    public static string NameOf(CustomMode mode) => mode.Name.Trim().Length > 0 ? mode.Name.Trim() : mode.Id;

    /// <summary>Die vier wirksamen Plätze (<see cref="CustomModeRules.Slots"/>).</summary>
    public static IReadOnlyList<ModeEntry> Places(RefineSettings refine) =>
        [.. CustomModeRules.Slots(refine).Select(key => new ModeEntry(key, Label(refine, key), IsLocked(refine, key)))];

    /// <summary>Platz „Eigene“; null ohne eigene Modi (dann ausgeblendet).</summary>
    public static ModeEntry? Own(RefineSettings refine) =>
        refine.CustomModes.Count == 0 ? null : new ModeEntry(OwnKey, Label(refine, OwnKey), IsLocked(refine, OwnKey));

    /// <summary>Diktat (Overlay, Bühne, Tray, „Nächster Modus“): „Aus“ + 4 Plätze + „Eigene“.</summary>
    public static IReadOnlyList<ModeEntry> Dictation(RefineSettings refine) =>
        [new ModeEntry("off", Label(refine, "off")), .. Places(refine), .. Own(refine) is { } own ? [own] : Array.Empty<ModeEntry>()];

    /// <summary>Markierung: dieselben 4 Plätze + „Eigene“, ohne „Aus“ (auf einer Markierung wäre „Aus“ wirkungslos).</summary>
    public static IReadOnlyList<ModeEntry> Selection(RefineSettings refine) =>
        [.. Places(refine), .. Own(refine) is { } own ? [own] : Array.Empty<ModeEntry>()];

    /// <summary>Alle eigenen Modi (Liste hinter „Eigene“, Rechtsklick bzw. Tray-Untermenü).</summary>
    public static IReadOnlyList<ModeEntry> Customs(RefineSettings refine) =>
        [.. refine.CustomModes.Select(m => new ModeEntry(CustomModeRules.CustomPrefix + m.Id, NameOf(m), IsLocked(refine, OwnKey)))];

    /// <summary>
    /// Der wirksame Modus: <c>custom:&lt;id&gt;</c> des aktiven eigenen Modus, sonst der Schlüssel der Stufe. Hat die IT die
    /// Stufe gesperrt (<paramref name="stageLocked"/>), gilt sie auch bei aktivem eigenem Modus — wie beim Diktieren
    /// (G2, WD-FIXES: eine Quelle für Tray, Bühne, Overlay und Wähler).
    /// </summary>
    public static string ActiveKey(RefineSettings refine, bool stageLocked = false) =>
        !stageLocked && CustomModeRules.Active(refine) is { } mode ? CustomModeRules.CustomPrefix + mode.Id : SettingsAccess.DictationStage(refine).Key();

    /// <summary>Name des wirksamen Modus (Chip, Tray-Kopf, Bühne) — auch, wenn er auf keinem Platz liegt (Nachtrag V1, F2).</summary>
    public static string ActiveLabel(RefineSettings refine, bool stageLocked = false) => Label(refine, ActiveKey(refine, stageLocked));

    /// <summary>
    /// Markierter Eintrag: der Platz mit dem wirksamen Modus, sonst „Eigene“ bei aktivem eigenem Modus, sonst keiner
    /// (aktiver Modus ohne Platz bleibt aktiv, kein Platz ist markiert: Nachtrag V1, F2).
    /// </summary>
    public static string? Marked(IReadOnlyList<ModeEntry> entries, string activeKey)
    {
        if (entries.Any(e => e.Key == activeKey))
        {
            return activeKey;
        }
        return CustomModeRules.CustomIdOf(activeKey) is not null && entries.Any(e => e.Key == OwnKey) ? OwnKey : null;
    }
}
