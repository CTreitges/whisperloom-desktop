using System.Text;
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

    /// <summary>Kaputte Bytes ablehnen statt durch U+FFFD zu ersetzen: Das stünde sonst in Firmenname und Keys.</summary>
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Body als JSON-Objekt; null, wenn er leer, kein Objekt oder nicht vollständig lesbar ist. Immer UTF-8 (Vertrag §1), der
    /// Zeichensatz im Header zählt nicht: <c>ReadAsStringAsync</c> wirft bei einem, den es nicht kennt.
    /// </summary>
    public static JsonObject? Parse(byte[] body)
    {
        try
        {
            var text = Utf8.GetString(body).TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            if (JsonNode.Parse(text, documentOptions: Strict) is not JsonObject json)
            {
                return null;
            }
            _ = json.ToJsonString(); // halbe Unicode-Zeichen ("\ud800") fallen sonst erst beim Lesen bzw. Speichern auf
            return json;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// Aus einer Antwort, die <see cref="Parse"/> ablehnt, nur die Sperre von Gerät oder Firma (403 mit Fehlercode bzw. Zustand
    /// <c>blocked</c>). Ein kaputtes Byte in Meldung oder Firmenname darf sie nicht aufhalten, sonst blieben die Zugänge der Firma
    /// auf dem Gerät. Nur diese Richtung: Freigabe, Widerruf (löscht das Token) und Werte brauchen eine lesbare Antwort.
    /// </summary>
    public static JsonObject? BlockOnly(int status, byte[] body)
    {
        try
        {
            using var json = JsonDocument.Parse(Encoding.UTF8.GetString(body).TrimStart('\uFEFF'));
            string? Field(string name) => json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty(name, out var v)
                && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            return status switch
            {
                403 when Field("error") is "device_blocked" or "tenant_blocked" => new JsonObject { ["error"] = Field("error") },
                200 when Field("state") == "blocked" => new JsonObject { ["state"] = "blocked" },
                _ => null,
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ist es eine vollständige Konfiguration (<c>docs/server-api.md</c> §3.3)? Pflicht sind <c>keyMode</c>, <c>settings</c>,
    /// <c>policy.levels</c>, im Proxy-Modus <c>proxy.baseUrl</c> und im Verteilt-Modus <c>secrets</c>: Fehlten sie, fielen still
    /// Sperren, Zugang bzw. Keys der Firma weg. Der Rest darf fehlen (oder <c>null</c> sein), aber keinen anderen Typ haben.
    /// </summary>
    public static bool IsConfig(JsonObject json)
    {
        var keyMode = Text(json["keyMode"]);
        var proxyUrl = (json["proxy"] as JsonObject)?["baseUrl"];
        return keyMode is "proxy" or "distribute"
            && json["settings"] is JsonObject
            && (json["policy"] as JsonObject)?["levels"] is JsonObject
            && (keyMode == "proxy" ? Text(proxyUrl) is { Length: > 0 } : json["secrets"] is JsonObject)
            && (json["secrets"] as JsonObject ?? []).All(s => Text(s.Value) is { Length: <= MaxKeyLength })
            && Optional(json["secrets"], JsonValueKind.Object)
            && Optional(json["tenantName"], JsonValueKind.String)
            && Optional(json["syncIntervalSec"], JsonValueKind.Number)
            && Optional(json["proxy"], JsonValueKind.Object)
            && Optional(proxyUrl, JsonValueKind.String);
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;

    private static bool Optional(JsonNode? node, JsonValueKind kind) => node is null || node.GetValueKind() == kind;
}
