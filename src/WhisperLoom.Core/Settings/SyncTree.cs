using System.Text.Json.Nodes;
using WhisperLoom.Core.Api;

namespace WhisperLoom.Core.Settings;

/// <summary>JSON-Baum als Pfad → Blattwert (Objekte werden aufgelöst, Listen und Skalare sind Blätter).</summary>
internal static class SyncTree
{
    /// <summary>Feld mit einer Server-Adresse, in den Abschnitten und in Listeneinträgen (eigene Anbieter).</summary>
    public const string ServerUrlField = "baseUrl";

    public static Dictionary<string, JsonNode?> Leaves(JsonObject root)
    {
        var leaves = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        Walk(root, "", leaves);
        return leaves;
    }

    private static void Walk(JsonObject o, string prefix, Dictionary<string, JsonNode?> leaves)
    {
        foreach (var (name, value) in o)
        {
            var path = prefix + name;
            if (value is JsonObject child && child.Count > 0)
            {
                Walk(child, path + ".", leaves);
            }
            else
            {
                leaves[path] = value;
            }
        }
    }

    /// <summary>
    /// Mischt <paramref name="source"/> in <paramref name="target"/>: Objekte rekursiv, alles andere ersetzt.
    /// Felder, die <paramref name="skip"/> ablehnt, bleiben wie in <paramref name="target"/>; sie landen in <paramref name="skipped"/>.
    /// Ein Abschnitt mit abgelehnten Feldern darunter wird nicht durch einen Nicht-Objekt-Wert ersetzt.
    /// </summary>
    public static void Merge(JsonObject target, JsonObject source, string prefix, Func<string, bool> skip, List<string> skipped)
    {
        foreach (var (name, value) in source)
        {
            var path = prefix + name;
            if (value is JsonObject so && target[name] is JsonObject to)
            {
                Merge(to, so, path + ".", skip, skipped);
            }
            else if (value is JsonObject newObject && target[name] is null && !skip(path))
            {
                var created = new JsonObject();
                target[name] = created;
                Merge(created, newObject, path + ".", skip, skipped);
            }
            // Ersetzen eines Abschnitts durch Nicht-Objekt/null überschriebe auch gesperrte Felder darunter.
            else if (skip(path) || (target[name] is JsonObject existing && Leaves(existing).Keys.Any(k => skip(path + "." + k))))
            {
                if (!JsonNode.DeepEquals(target[name], value))
                {
                    skipped.Add(path);
                }
            }
            else
            {
                target[name] = value?.DeepClone();
            }
        }
    }

    /// <summary>
    /// Alter und neuer Blattwert für die Vorschau als JSON-Text. Lange Namen in Listen (eigene Modi, Profile, Anbieter) sind
    /// gekürzt. Alles andere bleibt ganz, ebenso Namen, die sich erst hinter der Kürzung unterscheiden: sonst versteckte die
    /// Vorschau, was sie zeigen soll. Server-Adressen in Listen stehen ohne Zugangsdaten da, auch als bloßer Text statt eines Eintrags.
    /// </summary>
    public static (string? Old, string? New) Show(JsonNode? old, JsonNode? incoming)
    {
        var shortened = Names(old).Concat(Names(incoming)).Select(n => n.Name).Distinct(StringComparer.Ordinal)
            .GroupBy(n => SyncImport.Shorten(n, SyncImport.ShownIdMax), StringComparer.Ordinal)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Single(), g => g.Key, StringComparer.Ordinal);
        return (Show(old, shortened), Show(incoming, shortened));
    }

    private static string? Show(JsonNode? node, Dictionary<string, string> shortened)
    {
        var shown = node?.DeepClone();
        foreach (var (entry, name) in Names(shown).ToList())
        {
            entry["name"] = shortened.GetValueOrDefault(name, name);
        }
        HideCredentials(shown);
        return shown?.ToJsonString();
    }

    private static void HideCredentials(JsonNode? node)
    {
        if (node is JsonArray list)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is JsonValue text && text.TryGetValue<string>(out var address) && address.Contains("://", StringComparison.Ordinal))
                {
                    list[i] = ServerUrlCheck.WithoutCredentials(address);
                }
                else
                {
                    HideCredentials(list[i]);
                }
            }
        }
        foreach (var (name, value) in (node as JsonObject)?.ToList() ?? [])
        {
            if (value is not null && name.Equals(ServerUrlField, StringComparison.OrdinalIgnoreCase))
            {
                node![name] = value is JsonValue v && v.TryGetValue<string>(out var url) ? ServerUrlCheck.WithoutCredentials(url) : "***";
            }
            else
            {
                HideCredentials(value);
            }
        }
    }

    private static IEnumerable<(JsonObject Entry, string Name)> Names(JsonNode? node) =>
        from entry in (node as JsonArray ?? []).OfType<JsonObject>()
        let name = entry["name"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null
        where name is not null
        select (entry, name);
}
