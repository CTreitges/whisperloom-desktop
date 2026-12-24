using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.Core.Settings;

/// <summary>
/// FIX-CASE-KEYS (Sicherheits-Audit Klasse A): Feldnamen einer fremden Datei, die sich nur in der Groß-/Kleinschreibung
/// unterscheiden. Die Schutzregeln des Imports lesen Namen ohne Rücksicht auf die Schreibweise, der Binder
/// (<see cref="SettingsJson"/>) aber exakt, die App den Abschnitt <c>desktop</c> wieder ohne. Eine zweite Schreibweise
/// als Köder lenkt so die Regel ab. Deshalb lehnt <see cref="SyncDocument.Parse(string)"/> solche Dateien ab, bevor
/// Regeln und Merge laufen.
/// </summary>
public static class SyncFieldNames
{
    /// <summary>Grund der Ablehnung (<see cref="SyncFormatException.Code"/>, Log <c>import.rejected reason=…</c>).</summary>
    public const string CaseDuplicate = "field-case-duplicate";

    /// <summary>Grund der Ablehnung: Name mit Punkt (F2/F10), trifft in der Vorschau den Pfad eines echten Feldes.</summary>
    public const string DottedName = "field-dotted-name";

    /// <summary>Grund der Ablehnung: einteiliger Pfad in <c>policy.levels</c> in anderer Schreibweise als das Feld (z. B. <c>Language</c>).</summary>
    public const string PolicyPathCase = "policy-path-case";

    /// <summary>Abschnitte, deren Schlüssel Punkte tragen dürfen: Pfade der Richtlinie, Key-Namen, Android (nicht in der Vorschau).</summary>
    private static readonly string[] DotsAllowed = [SyncDocument.PolicySection, SyncDocument.SecretsSection, SyncDocument.AndroidSection];

    /// <summary>
    /// Namen der Abschnitte, die der Core nicht typisiert (die App liest sie mit eigenen Klassen): <c>desktop</c> samt
    /// App-Profilen, <c>local</c>, <c>android</c>, dazu <c>secrets</c>/<c>policy</c> des Provisionings. Ein App-Test
    /// prüft, dass jede Eigenschaft von <c>DesktopSettings</c>, <c>AppProfile</c> und <c>LocalSettings</c> hier steht.
    /// </summary>
    public static readonly IReadOnlyList<string> Untyped =
    [
        SyncDocument.DesktopSection, SyncDocument.AndroidSection, "local", SyncDocument.SecretsSection, SyncDocument.PolicySection,
        // desktop
        "uiLanguage", "output", "microphone", "stageFontSize", "stageDark", "proxyMode", "proxyUrl", "hotkeysEnabled",
        "hotkeyHold", "hotkeyToggle", "hotkeyStage", "insertMode", "hotkeyReinsert", "updateChannel", "updatePrereleaseAuto",
        "profiles", "tourSeenVersion",
        // desktop.profiles[]
        "name", "process", "titlePattern", "stage", "pressEnter", "floatingButton", "enabled",
        // local
        "ollamaModel", "ollamaUrl", "ollamaMaxContext", "backend", "idleMinutes", "textEngine", "bundledModel", "servers", "textServer",
    ];

    private static readonly HashSet<string> Exact = Collect();
    private static readonly HashSet<string> Folded = new(Exact, StringComparer.OrdinalIgnoreCase);

    /// <summary>Alle bekannten Feldnamen in der Schreibweise des Formats (camelCase).</summary>
    public static IReadOnlySet<string> Known => Exact;

    /// <summary>
    /// Ist im Objekt (rekursiv, auch in Listen) ein Name doppelt ohne Groß/klein oder weicht ein Name nur in der Schreibweise
    /// von einem bekannten Feld ab? Exakt doppelte Namen meldet schon <see cref="JsonObject"/> selbst.
    /// </summary>
    public static bool HasCaseVariant(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (name, value) in o)
                {
                    if (!seen.Add(name) || (Folded.Contains(name) && !Exact.Contains(name)) || HasCaseVariant(value))
                    {
                        return true;
                    }
                }
                return false;
            case JsonArray a:
                return a.Any(HasCaseVariant);
            default:
                return false;
        }
    }

    /// <summary>
    /// Trifft <see cref="HasCaseVariant"/> nur Pfade in <c>policy.levels</c>? Nur für die Meldung: Abgelehnt wird die Datei so oder so,
    /// aber „Feldname in zweiter Schreibweise“ führte hier in die Irre. Steckt anderswo noch ein Köder, geht dessen Meldung vor.
    /// </summary>
    /// <param name="root">Datei, für die <see cref="HasCaseVariant"/> schon gilt.</param>
    public static bool OnlyPolicyPaths(JsonObject root)
    {
        var rest = root.DeepClone().AsObject();
        if (rest[SyncDocument.PolicySection] is not JsonObject policy || policy[PolicyLevels.LevelsField] is not JsonObject levels)
        {
            return false;
        }
        levels.Clear(); // leeren statt entfernen: Ein zweiter Abschnitt „Levels“ daneben ist selbst ein Köder
        return !HasCaseVariant(rest);
    }

    /// <summary>
    /// Trägt ein Name (auf jeder Ebene, außer unter <c>policy</c>, <c>secrets</c>, <c>android</c>) einen Punkt? Die Vorschau
    /// führt Pfade als Text mit Punkten (<see cref="SyncTree.Leaves"/>): <c>"output.pressEnter"</c> auf oberster Ebene oder
    /// <c>"a.b"</c> neben dem Objekt <c>a</c> trifft denselben Pfad wie das echte Feld und verdeckt dessen Zeile.
    /// </summary>
    public static bool HasDottedName(JsonObject root) =>
        root.Any(p => !DotsAllowed.Contains(p.Key, StringComparer.Ordinal) && (p.Key.Contains('.', StringComparison.Ordinal) || HasDot(p.Value)));

    private static bool HasDot(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => p.Key.Contains('.', StringComparison.Ordinal) || HasDot(p.Value)),
        JsonArray a => a.Any(HasDot),
        _ => false,
    };

    /// <summary>Namen aus den Vertragstypen (wie der Binder sie schreibt) plus <see cref="Untyped"/>.</summary>
    private static HashSet<string> Collect()
    {
        var names = new HashSet<string>(Untyped, StringComparer.Ordinal);
        var seen = new HashSet<Type>();
        // Kopie mit Reflexions-Resolver: dieselbe Namensregel wie der Binder, ohne dessen Optionen festzuschreiben.
        var options = new JsonSerializerOptions(SettingsJson.TypeInfoOptions) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        // LocalServer liegt im Core, steht aber im untypisierten Abschnitt local.servers.
        foreach (var root in new[] { typeof(WhisperLoomSettings), typeof(LocalServer) })
        {
            Collect(options, root, names, seen);
        }
        return names;
    }

    // Doku: learn.microsoft.com/dotnet/api/system.text.json.jsonserializeroptions.gettypeinfo und
    // learn.microsoft.com/dotnet/standard/serialization/system-text-json/custom-contracts (abgerufen 2026-12-09).
    private static void Collect(JsonSerializerOptions options, Type type, HashSet<string> names, HashSet<Type> seen)
    {
        if (!seen.Add(type))
        {
            return;
        }
        var info = options.GetTypeInfo(type);
        switch (info.Kind)
        {
            case JsonTypeInfoKind.Object:
                foreach (var p in info.Properties.Where(p => !p.IsExtensionData))
                {
                    names.Add(p.Name);
                    Collect(options, p.PropertyType, names, seen);
                }
                break;
            case JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary when info.ElementType is { } element:
                Collect(options, element, names, seen);
                break;
        }
    }
}
