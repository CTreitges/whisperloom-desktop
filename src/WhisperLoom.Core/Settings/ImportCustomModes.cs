using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.Core.Settings;

/// <summary>Ein eigener Modus, den eine Import-Datei neu anlegt oder ändert (Daten für die Import-Vorschau).</summary>
/// <param name="FirstLine">Erste nicht leere Zeile der Anweisung (getrimmt), damit eine Datei sie nicht still austauscht.</param>
public sealed record CustomModeChange(string Id, string Name, string FirstLine, bool IsNew);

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
    public static List<CustomModeChange> Guard(JsonObject incoming, WhisperLoomSettings current, JsonObject currentTree, List<string> warnings)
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
        var remaining = fileModes.Select(m => KeyRoutes.Field(m, "id")).ToHashSet(StringComparer.Ordinal);
        var previous = current.Refine.CustomActive;
        // Bisherige Wahl, wenn es den Modus nach dem Import noch gibt; sonst keiner (der Validator verlangt eine vorhandene ID).
        var fallback = remaining.Contains(previous) ? previous : "";

        foreach (var refine in refines)
        {
            Reset(refine, touched, previous, fallback, "refine.customActive", warnings);
        }
        // Wirksam nach dem Import: der Wert der Datei (letzte Schreibweise), sonst die bisherige Wahl.
        var active = refines.LastOrDefault(r => Last(r, ActiveField) is not null) is { } withActive ? KeyRoutes.Field(withActive, ActiveField) : previous;
        WarnChangedActive(active, previous, newInstruction, "refine.customActive", warnings);
        var oldProfiles = (ImportProfiles.Profiles(currentTree) ?? []).OfType<JsonObject>()
            .GroupBy(ImportProfiles.Identity).ToDictionary(g => g.Key, g => KeyRoutes.Field(g.Last(), ActiveField));
        foreach (var profile in (ImportProfiles.Profiles(incoming) ?? []).OfType<JsonObject>())
        {
            var was = oldProfiles.GetValueOrDefault(ImportProfiles.Identity(profile), "");
            Reset(profile, touched, was, remaining.Contains(was) ? was : "", "desktop.profiles[].customActive", warnings);
            WarnChangedActive(KeyRoutes.Field(profile, ActiveField), was, newInstruction, "desktop.profiles[].customActive", warnings);
        }
        return changes;
    }

    /// <summary>
    /// Nachtrag V3: Bleibt der bisher aktive Modus aktiv und die Datei ändert seine Anweisung, warnt der Import — sonst
    /// gälte nach einem Import ohne Vorschau (Sync) still die neue Anweisung.
    /// </summary>
    private static void WarnChangedActive(string active, string previous, Dictionary<string, string> newInstruction, string path, List<string> warnings)
    {
        if (active.Length > 0 && active == previous && newInstruction.TryGetValue(active, out var name))
        {
            warnings.Add($"{path}: Anweisung des aktiven Modus „{name}“ wurde durch den Import geändert.");
        }
    }

    /// <summary>Setzt jede Schreibweise von <c>customActive</c> zurück, die auf einen berührten Modus zeigt und neu gewählt wäre.</summary>
    private static void Reset(JsonObject section, HashSet<string> touched, string previous, string fallback, string path, List<string> warnings)
    {
        foreach (var key in section.Select(p => p.Key).Where(k => k.Equals(ActiveField, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var value = section[key] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";
            if (touched.Contains(value) && value != previous)
            {
                section[key] = fallback;
                warnings.Add($"{path}: Modus „{value}“ ist in der Datei neu oder geändert und wird nicht aktiviert; die bisherige Wahl bleibt.");
            }
        }
    }

    private static string FirstLine(string text) =>
        text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

    private static IEnumerable<JsonObject> Sections(JsonObject root, string name) =>
        root.Where(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).OfType<JsonObject>();

    private static JsonNode? Last(JsonObject o, string name) =>
        o.LastOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
}
