using System.Text.RegularExpressions;

namespace WhisperLoom.Core.Contracts.Settings;

/// <summary>
/// Leseregeln für eigene Modi und Plätze (Vertrag <c>contract-slots.md</c>, gleich auf Android): wirksame Plätze,
/// aktiver eigener Modus, Durchschalten, Freischaltung wie „Prompt“ und die strengere Prüfung beim Import.
/// </summary>
public static partial class CustomModeRules
{
    /// <summary>Präfix eines Platzes, der einen eigenen Modus nennt: <c>custom:&lt;id&gt;</c>.</summary>
    public const string CustomPrefix = "custom:";

    /// <summary>Genau so viele frei belegbare Plätze; „Aus“ und „Eigene“ kommen in der Oberfläche dazu.</summary>
    public const int SlotCount = 4;

    /// <summary>Hinweis statt Aufruf, wenn der eigene Modus keine Anweisung hat. Nennt die Anweisung nie.</summary>
    public const string MsgNoInstruction = "Eigener Modus ohne Anweisung — Text bleibt unverändert";

    /// <summary>Fehlerklasse zu <see cref="MsgNoInstruction"/> (Logs nur Metadaten).</summary>
    public const string EmptyInstructionClass = "EmptyInstruction";

    /// <summary>Standard je Position: Glätten, Verschönern, Prompt, Nach Anweisung.</summary>
    public static readonly IReadOnlyList<string> DefaultSlots = ["polish", "beautify", "prompt", "instruct"];

    /// <summary>Eingebaute Schlüssel, die ein Platz tragen darf (<c>off</c> ist kein Platz).</summary>
    public static readonly IReadOnlyList<string> BuiltinSlotKeys = ["polish", "beautify", "summarize", "prompt", "instruct"];

    [GeneratedRegex("^[a-z0-9-]{1,32}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    /// <summary>Eigene Modi und „Nach Anweisung“ sind freigeschaltet wie „Prompt“ (Christof 02.12.: „Pro-Funktion wie Prompt“).</summary>
    public static bool Unlocked(RefineSettings refine) => refine.PromptEnabled;

    public static CustomMode? Find(RefineSettings refine, string? id) =>
        string.IsNullOrEmpty(id) ? null : refine.CustomModes.FirstOrDefault(m => m.Id == id);

    /// <summary>Der wirksame eigene Modus: freigeschaltet und <c>customActive</c> nennt einen vorhandenen; sonst null (es gilt <c>refine.stage</c>).</summary>
    public static CustomMode? Active(RefineSettings refine) =>
        Unlocked(refine) ? Find(refine, refine.CustomActive) : null;

    /// <summary>
    /// Die vier wirksamen Plätze: fehlt die Liste oder ist sie nicht genau 4 lang → Standard; ein unbekannter Schlüssel oder
    /// <c>custom:&lt;id&gt;</c> ohne Modus fällt auf den Standard derselben Position zurück. Doppelte bleiben (Nutzerwille).
    /// </summary>
    public static IReadOnlyList<string> Slots(RefineSettings refine)
    {
        if (refine.Slots is not { Count: SlotCount } stored)
        {
            return DefaultSlots;
        }
        return [.. stored.Select((slot, i) => IsKnownSlot(refine, slot) ? slot : DefaultSlots[i])];
    }

    /// <summary>ID des eigenen Modus, den ein Platz nennt; null bei einem eingebauten Schlüssel.</summary>
    public static string? CustomIdOf(string slot) =>
        slot.StartsWith(CustomPrefix, StringComparison.Ordinal) ? slot[CustomPrefix.Length..] : null;

    /// <summary>
    /// Durchschalten am Platz „Eigene“: der nächste eigene Modus nach dem aktiven, nach dem letzten wieder der erste; ohne
    /// (gültigen) aktiven der erste. "" = keine eigenen Modi.
    /// </summary>
    public static string Next(RefineSettings refine)
    {
        var modes = refine.CustomModes;
        if (modes.Count == 0)
        {
            return "";
        }
        var index = modes.FindIndex(m => m.Id == refine.CustomActive);
        return modes[(index + 1) % modes.Count].Id;
    }

    /// <summary>Import (strenger als Lesen): gültige, eindeutige IDs; <c>customActive</c> leer oder vorhanden.</summary>
    public static void Validate(RefineSettings refine, List<string> errors)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < refine.CustomModes.Count; i++)
        {
            var id = refine.CustomModes[i].Id;
            if (!IsValidId(id))
            {
                errors.Add($"refine.customModes[{i}].id: a–z, 0–9, „-“, 1–32 Zeichen");
            }
            else if (!seen.Add(id))
            {
                errors.Add($"refine.customModes[{i}].id: doppelt ({id})");
            }
        }
        if (refine.CustomActive.Length > 0 && Find(refine, refine.CustomActive) is null)
        {
            errors.Add("refine.customActive: \"\" oder die ID eines eigenen Modus");
        }
    }

    private static bool IsKnownSlot(RefineSettings refine, string slot) =>
        BuiltinSlotKeys.Contains(slot) || (CustomIdOf(slot) is { } id && Find(refine, id) is not null);
}
