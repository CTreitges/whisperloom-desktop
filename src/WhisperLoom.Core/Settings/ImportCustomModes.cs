using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.Core.Settings;

/// <summary>Ein eigener Modus, den eine Import-Datei neu anlegt oder ändert (Daten für die Import-Vorschau).</summary>
/// <param name="Id">ID wörtlich aus der Datei, nicht zur Anzeige.</param>
/// <param name="Name">Name in Anzeigeform (<see cref="SyncImport.ShownName"/>: ohne Steuerzeichen, gekürzt; sonst die ID).</param>
/// <param name="FirstLine">Erste nicht leere Zeile der Anweisung in Anzeigeform, damit eine Datei sie nicht still austauscht.</param>
public sealed record CustomModeChange(string Id, string Name, string FirstLine, bool IsNew);

/// <summary>Art einer Import-Warnung zu eigenen Modi (Vertrag Nachtrag V2 bzw. V3).</summary>
public enum CustomModeWarningKind
{
    /// <summary>V2: Die Datei wollte einen neuen oder geänderten Modus aktivieren; die bisherige Wahl bleibt.</summary>
    NotActivated,

    /// <summary>V3: Der aktive Modus bleibt, die Datei hat seine Anweisung geändert.</summary>
    InstructionChanged,

    /// <summary>
    /// G1 (WD-FIXES): <c>refine.customActive</c> zeigt nach dem Zusammenführen auf einen Modus, den es nicht gibt; es gilt
    /// kein eigener Modus (statt die ganze Datei abzulehnen). <see cref="CustomModeWarning.Mode"/> ist der Name des entfernten
    /// Modus (Vertrag Nachtrag V6), ohne Namen seine ID. Ebenso, wenn V2 den Modus der Datei nicht aktiviert und der bisher
    /// aktive Modus aus der Datei fehlt (FOLGE-IMPORT-V6).
    /// </summary>
    ActiveMissing,

    /// <summary>
    /// Vertrag Nachtrag V8: Der Import schaltet die Freischaltung (<c>refine.promptEnabled</c>: „Prompt“, „Nach Anweisung“,
    /// eigene Modi) ein. Eigene, deutliche Warnung statt nur einer Feldänderung; <see cref="CustomModeWarning.Mode"/> ist leer.
    /// </summary>
    UnlockEnabled,

    /// <summary>
    /// Vertrag Nachtrag V9: Die Datei bringt ausdrücklich <c>refine.customActive: ""</c> mit und beendet so den aktiven eigenen
    /// Modus, der in ihr noch vorkommt. <see cref="CustomModeWarning.Mode"/> ist sein Name (fehlt er, gilt <see cref="ActiveMissing"/>).
    /// </summary>
    ActiveEnded,
}

/// <summary>
/// Eine Warnung zu eigenen Modi als Daten, damit die Oberfläche sie übersetzt anzeigt (WD-FIXES X-4). <paramref name="Text"/>
/// ist derselbe deutsche Klartext wie in <see cref="ImportPreview.Warnings"/> (CLI).
/// </summary>
/// <param name="Mode">Name des Modus (sonst seine ID).</param>
public sealed record CustomModeWarning(CustomModeWarningKind Kind, string Mode, string Text);

/// <summary>
/// Eigene Modi aus einer fremden Datei (Vertrag Nachtrag V2, Konzept §4): Ein Import setzt <c>refine.customActive</c>
/// und <c>desktop.profiles[].customActive</c> nie auf einen Modus, den dieselbe Datei neu anlegt oder ändert — die
/// bisherige Wahl bleibt, dazu eine Warnung. Nur für <see cref="SyncImport.Preview"/>; das Provisioning der IT
/// (<see cref="Provisioning"/>) darf einen Modus vorgeben. Felder ohne Rücksicht auf Groß-/Kleinschreibung wie die App
/// (<see cref="KeyRoutes.Field"/>).
/// </summary>
internal static class ImportCustomModes
{
    private const string ActiveField = "customActive";

    /// <summary>Prüft <paramref name="incoming"/> (Wurzel der Datei) gegen den Stand und setzt die Auswahl zurück.</summary>
    /// <returns>Neue und geänderte Modi in der Reihenfolge der Datei.</returns>
    public static List<CustomModeChange> Guard(JsonObject incoming, WhisperLoomSettings current, JsonObject currentTree, List<string> warnings,
        List<CustomModeWarning>? modeWarnings = null)
    {
        var refines = Sections(incoming, "refine").ToList();
        if (refines.LastOrDefault(r => Last(r, "customModes") is JsonArray) is not { } withModes)
        {
            return [];
        }
        var known = current.Refine.CustomModes.GroupBy(m => m.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var fileModes = ((JsonArray)Last(withModes, "customModes")!).OfType<JsonObject>().ToList();
        var changes = new List<CustomModeChange>();
        // Nachtrag V3: Modi, deren Anweisung die Datei ändert (ID → Name nach dem Import).
        var newInstruction = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var mode in fileModes)
        {
            var (id, name, instruction, model) = (KeyRoutes.Field(mode, "id"), KeyRoutes.Field(mode, "name"),
                KeyRoutes.Field(mode, "instruction"), KeyRoutes.Field(mode, "model"));
            var isNew = !known.TryGetValue(id, out var old);
            if (isNew || old!.Name != name || old.Instruction != instruction || old.Model != model)
            {
                changes.Add(new CustomModeChange(id, name, FirstLine(instruction), isNew));
            }
            if (!isNew && old!.Instruction != instruction && id.Length > 0)
            {
                newInstruction[id] = name;
            }
        }
        var touched = changes.Select(c => c.Id).Where(id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        var names = changes.Where(c => c.Id.Length > 0).GroupBy(c => c.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last().Name, StringComparer.Ordinal);
        var sink = new Warnings(warnings, modeWarnings ?? [], names, current.Refine);
        var remaining = fileModes.Select(m => KeyRoutes.Field(m, "id")).ToHashSet(StringComparer.Ordinal);
        var previous = current.Refine.CustomActive;
        // Bisherige Wahl, wenn es den Modus nach dem Import noch gibt; sonst keiner (der Validator verlangt eine vorhandene ID).
        var fallback = remaining.Contains(previous) ? previous : "";

        foreach (var refine in refines)
        {
            // Beendet der Rückfall den aktiven Modus, warnt SyncImport.Merge einmal für jeden Import (Nachtrag V9).
            Reset(refine, touched, previous, fallback, "refine.customActive", sink, warnEnded: false);
        }
        // Wirksam nach dem Import: der Wert der Datei (letzte Schreibweise), sonst die bisherige Wahl.
        var active = refines.LastOrDefault(r => Last(r, ActiveField) is not null) is { } withActive ? KeyRoutes.Field(withActive, ActiveField) : previous;
        WarnChangedActive(active, previous, newInstruction, "refine.customActive", sink);
        var oldProfiles = (ImportProfiles.Profiles(currentTree) ?? []).OfType<JsonObject>()
            .GroupBy(ImportProfiles.Identity).ToDictionary(g => g.Key, g => KeyRoutes.Field(g.Last(), ActiveField));
        foreach (var profile in (ImportProfiles.Profiles(incoming) ?? []).OfType<JsonObject>())
        {
            var was = oldProfiles.GetValueOrDefault(ImportProfiles.Identity(profile), "");
            Reset(profile, touched, was, remaining.Contains(was) ? was : "", "desktop.profiles[].customActive", sink, warnEnded: true);
            WarnChangedActive(KeyRoutes.Field(profile, ActiveField), was, newInstruction, "desktop.profiles[].customActive", sink);
        }
        // Die Regeln oben brauchen die Namen der Datei wörtlich, die Vorschau bekommt sie in Anzeigeform.
        return [.. changes.Select(c => c with { Name = SyncImport.ShownName(c.Name, c.Id) })];
    }

    /// <summary>
    /// Nachtrag V3: Bleibt der bisher aktive Modus aktiv und die Datei ändert seine Anweisung, warnt der Import — sonst
    /// gälte nach einem Import ohne Vorschau (Sync) still die neue Anweisung.
    /// </summary>
    private static void WarnChangedActive(string active, string previous, Dictionary<string, string> newInstruction, string path, Warnings warnings)
    {
        if (active.Length > 0 && active == previous && newInstruction.TryGetValue(active, out var name))
        {
            // Der Name stammt aus der fremden Datei und geht in der CLI auf die Konsole: ohne Steuerzeichen, gekürzt.
            var shown = SyncImport.ShownName(name, active);
            warnings.Add(CustomModeWarningKind.InstructionChanged, shown, $"{path}: Anweisung des aktiven Modus „{shown}“ wurde durch den Import geändert.");
        }
    }

    /// <summary>
    /// Setzt jede Schreibweise von <c>customActive</c> zurück, die auf einen berührten Modus zeigt und neu gewählt wäre.
    /// Beendet der Rückfall auf <c>""</c> dabei den bisher aktiven Modus (die Datei entfernt ihn), sagt die Warnung das
    /// wie Nachtrag V6 mit dessen Namen — „die bisherige Wahl bleibt“ wäre falsch (FOLGE-IMPORT-V6). Mit
    /// <paramref name="warnEnded"/> = false warnt hier keiner, weil der Aufrufer die Warnung an anderer Stelle einmal ausgibt.
    /// </summary>
    private static void Reset(JsonObject section, HashSet<string> touched, string previous, string fallback, string path, Warnings warnings,
        bool warnEnded)
    {
        foreach (var key in section.Select(p => p.Key).Where(k => k.Equals(ActiveField, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var value = section[key] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";
            if (!touched.Contains(value) || value == previous)
            {
                continue;
            }
            section[key] = fallback;
            if (fallback != previous)
            {
                if (warnEnded)
                {
                    var removed = RemovedName(warnings.Current, previous);
                    warnings.Add(CustomModeWarningKind.ActiveMissing, removed, $"{path}: {ActiveMissingText(removed)}");
                }
                continue;
            }
            warnings.Add(CustomModeWarningKind.NotActivated, warnings.NameOf(value),
                $"{path}: Modus „{SyncImport.ShownId(value)}“ ist in der Datei neu oder geändert und wird nicht aktiviert; die bisherige Wahl bleibt.");
        }
    }

    /// <summary>Vertrag Nachtrag V6: Klartext der Warnung, wenn der aktive Modus wegfällt und kein eigener Modus gilt.</summary>
    internal static string ActiveMissingText(string mode) => $"Eigener Modus „{mode}“ ist nicht vorhanden; es gilt kein eigener Modus.";

    /// <summary>Vertrag Nachtrag V9: Klartext, wenn <c>customActive: ""</c> der Datei den aktiven, weiter vorhandenen Modus beendet.</summary>
    internal static string ActiveEndedText(string mode) => $"Dieser Import beendet den eigenen Modus „{mode}“; es gilt kein eigener Modus.";

    /// <summary>Anzeigename des bisher aktiven Modus <paramref name="id"/> aus dem Stand vor dem Import, ohne Namen seine ID.</summary>
    internal static string RemovedName(RefineSettings current, string id) =>
        SyncImport.ShownName(CustomModeRules.Find(current, id)?.Name ?? "", id);

    /// <summary>Schreibt jede Warnung als Klartext (CLI) und als Daten (Oberfläche).</summary>
    private sealed class Warnings(List<string> texts, List<CustomModeWarning> data, Dictionary<string, string> names, RefineSettings current)
    {
        /// <summary>Stand vor dem Import (Namen entfernter Modi).</summary>
        public RefineSettings Current => current;

        public string NameOf(string id) => SyncImport.ShownName(names.GetValueOrDefault(id, ""), id);

        public void Add(CustomModeWarningKind kind, string mode, string text)
        {
            texts.Add(text);
            data.Add(new CustomModeWarning(kind, mode, text));
        }
    }

    /// <summary>Höchstlänge der ersten Zeile einer Anweisung in der Vorschau; die ganze Anweisung steht in der Zeile <c>refine.customModes</c>.</summary>
    private const int FirstLineMax = 200;

    /// <summary>Erste Zeile mit sichtbarem Text: eine Zeile nur aus verborgenen Zeichen verdeckt die Anweisung nicht.</summary>
    private static string FirstLine(string text) =>
        text.Split('\n').Select(l => SyncImport.ShownId(l, FirstLineMax)).FirstOrDefault(l => l.Length > 0) ?? "";

    /// <summary>Bringt die Datei selbst ein <c>refine.customActive</c> mit (jede Schreibweise)?</summary>
    internal static bool BringsActive(JsonObject root) => Sections(root, "refine").Any(r => Last(r, ActiveField) is not null);

    private static IEnumerable<JsonObject> Sections(JsonObject root, string name) =>
        root.Where(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).OfType<JsonObject>();

    private static JsonNode? Last(JsonObject o, string name) =>
        o.LastOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
}
