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

    /// <summary>
    /// Längster Key bzw. längstes Geräte-Token in Zeichen. Mehr nimmt der Windows Credential Manager nicht an (2560 Byte,
    /// UTF-16); beim Schreiben bräche der Abgleich dann zwischen zwei Keys ab.
    /// </summary>
    // Doku: learn.microsoft.com/windows/win32/api/wincred/ns-wincred-credentialw (CredentialBlobSize, abgerufen 2026-12-23)
    public const int MaxKeyLength = 1280;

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

    /// <summary>
    /// Ist es eine vollständige Konfiguration (<c>docs/server-api.md</c> §3.3)? Pflicht sind <c>keyMode</c>, <c>settings</c>,
    /// <c>policy.levels</c> und im Verteilt-Modus <c>secrets</c>: Fehlten sie, fielen still alle Sperren bzw. Keys der Firma
    /// weg. Der Rest darf fehlen (oder <c>null</c> sein), aber keinen anderen Typ haben.
    /// </summary>
    public static bool IsConfig(JsonObject json)
    {
        var keyMode = json["keyMode"] is JsonValue k && k.TryGetValue<string>(out var mode) ? mode : "";
        return keyMode is "proxy" or "distribute"
            && json["settings"] is JsonObject
            && (json["policy"] as JsonObject)?["levels"] is JsonObject
            && (json["secrets"] is JsonObject secrets ? secrets.All(s => IsKey(s.Value)) : json["secrets"] is null && keyMode == "proxy")
            && Optional(json["tenantName"], JsonValueKind.String)
            && Optional(json["syncIntervalSec"], JsonValueKind.Number)
            && Optional(json["proxy"], JsonValueKind.Object)
            && Optional((json["proxy"] as JsonObject)?["baseUrl"], JsonValueKind.String);
    }

    private static bool IsKey(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var key) && key.Length <= MaxKeyLength;

    private static bool Optional(JsonNode? node, JsonValueKind kind) => node is null || node.GetValueKind() == kind;
}
