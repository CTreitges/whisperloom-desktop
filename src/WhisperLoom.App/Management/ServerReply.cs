using System.Text.Json;
using System.Text.Json.Nodes;

namespace WhisperLoom.App.Management;

/// <summary>
/// Grenze zu den Antworten des Firmen-Servers (WL-DUPFIELD): Was hier durchkommt, lässt sich danach ohne Ausnahme lesen,
/// kopieren und im <see cref="ManagementCache"/> ablegen. Alles andere gilt als unlesbar (null), bevor etwas geschrieben ist.
/// </summary>
internal static class ServerReply
{
    /// <summary>
    /// Doppelte Felder lehnt der Parser im ganzen Baum ab; <see cref="JsonObject"/> würfe sonst erst beim ersten Zugriff.
    /// Eine Ebene weniger als der Standard (64), weil der Zwischenspeicher die Konfiguration eine Ebene tiefer ablegt.
    /// </summary>
    // Doku: learn.microsoft.com/dotnet/api/system.text.json.jsondocumentoptions.allowduplicateproperties (abgerufen 2026-12-23)
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false, MaxDepth = 63 };

    /// <summary>Felder der Konfiguration (<c>docs/server-api.md</c> §3.3), die die App selbst liest: Typ und ob Pflicht.</summary>
    private static readonly (string Name, JsonValueKind Kind, bool Required)[] ConfigShape =
    [
        ("tenantName", JsonValueKind.String, false), ("keyMode", JsonValueKind.String, false),
        ("syncIntervalSec", JsonValueKind.Number, false), ("proxy", JsonValueKind.Object, false), ("secrets", JsonValueKind.Object, false),
        // Ohne Werte oder Richtlinie fielen alle Vorgaben und Sperren der Firma weg.
        ("settings", JsonValueKind.Object, true), ("policy", JsonValueKind.Object, true),
    ];

    /// <summary>Body als JSON-Objekt; null, wenn er leer, kein Objekt oder nicht vollständig lesbar ist.</summary>
    public static JsonObject? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        try
        {
            if (JsonNode.Parse(text, documentOptions: Strict) is not JsonObject json)
            {
                return null;
            }
            _ = json.ToJsonString(); // halbe Unicode-Zeichen ("\ud800") fallen sonst erst beim Lesen bzw. Speichern auf
            return json;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Haben alle direkt gelesenen Felder den erwarteten Typ? <c>null</c> zählt wie ein fehlendes Feld.</summary>
    public static bool IsConfig(JsonObject json) =>
        ConfigShape.All(f => Is(json[f.Name], f.Kind, f.Required)) && Is((json["proxy"] as JsonObject)?["baseUrl"], JsonValueKind.String, false);

    private static bool Is(JsonNode? node, JsonValueKind kind, bool required) =>
        node is null ? !required : node.GetValueKind() == kind;
}
