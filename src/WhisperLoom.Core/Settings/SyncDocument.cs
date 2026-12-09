using System.Text.Json;
using System.Text.Json.Nodes;

namespace WhisperLoom.Core.Settings;

/// <summary>Datei im Sync-Format ist ungültig. Die Meldung nennt Pfade, nie Werte (Keys!).</summary>
/// <param name="code">Kennung für Übersetzung und Log (z. B. <see cref="SyncFieldNames.CaseDuplicate"/>); null = sonstiger Fehler.</param>
public sealed class SyncFormatException(string message, string? code = null) : Exception(message)
{
    public string? Code { get; } = code;
}

/// <summary>
/// Eine gelesene Datei im Format v1 (<c>docs/settings-format.md</c>), schon migriert: die Einstellungen als JSON
/// (ohne <c>secrets</c>/<c>policy</c>), dazu die Provisioning-Zusätze getrennt.
/// </summary>
/// <param name="Settings">Einstellungen samt <c>desktop</c>, <c>android</c> und unbekannten Feldern der obersten Ebene.</param>
/// <param name="Secrets">Provisioning: Anbieter-ID bzw. Zugangsname → Key; leer ohne <c>secrets</c>.</param>
/// <param name="Policy">Provisioning: Abschnitt <c>policy</c> oder null.</param>
/// <param name="RetiredModels">TD-A4 (additiv): Pfade, deren abgeschaltetes Modell beim Lesen auf den Nachfolger ging (nur
/// Abschnitte mit eigenem <c>providerId</c>).</param>
public sealed record SyncDocument(
    JsonObject Settings, IReadOnlyDictionary<string, string> Secrets, JsonObject? Policy, IReadOnlyList<string>? RetiredModels = null)
{
    public const string SecretsSection = "secrets";
    public const string PolicySection = "policy";
    public const string DesktopSection = "desktop";
    public const string AndroidSection = "android";

    /// <summary>Ist es eine Provisioning-Datei (mit Keys oder Richtlinie)?</summary>
    public bool IsProvisioning => Secrets.Count > 0 || Policy is not null;

    /// <exception cref="SyncFormatException">Kein JSON-Objekt, falscher Typ in secrets/policy.</exception>
    /// <exception cref="NotSupportedException">Schema einer neueren Version.</exception>
    /// <summary>Durchläuft alle Objekte und Listen; doppelte Eigenschaften werfen dabei <see cref="ArgumentException"/>.</summary>
    private static void Materialize(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (_, value) in o) Materialize(value);
                break;
            case JsonArray a:
                foreach (var value in a) Materialize(value);
                break;
        }
    }

    /// <summary>Liest eine fremde Datei (Import, Provisioning, Firmen-Server); lehnt Namen in zweiter Schreibweise ab.</summary>
    public static SyncDocument Parse(string json) => Parse(json, checkFieldNames: true);

    /// <param name="checkFieldNames">false nur für eigene Einstellungen (<see cref="SyncImport.ApplyPolicy"/>): Eine schon
    /// gespeicherte Datei mit zweiter Schreibweise darf das Speichern im Einstellungsfenster nicht blockieren.</param>
    internal static SyncDocument Parse(string json, bool checkFieldNames)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            // JsonObject prüft doppelte Eigenschaften erst beim ersten Zugriff: jetzt alles einmal durchlaufen.
            Materialize(node);
        }
        catch (JsonException e)
        {
            // Nur Zeile/Position, nicht der Text: die Datei kann Keys enthalten.
            throw new SyncFormatException($"Die Datei ist kein lesbares JSON (Zeile {e.LineNumber + 1}, Position {e.BytePositionInLine + 1}). Eine mit „Exportieren“ erzeugte Datei wählen.");
        }
        catch (ArgumentException)
        {
            // JsonObject wirft beim Zugriff auf doppelte Eigenschaften; den Namen nicht nennen (könnte ein Key sein).
            throw new SyncFormatException("Die Datei enthält eine Eigenschaft doppelt. Eine mit „Exportieren“ erzeugte Datei wählen.");
        }
        if (node is not JsonObject root)
        {
            throw new SyncFormatException("Die Datei muss ein JSON-Objekt sein.");
        }
        // FIX-CASE-KEYS: vor Migration, Regeln und Merge, damit Regel, Binder und App dieselben Felder sehen.
        if (checkFieldNames && SyncFieldNames.HasCaseVariant(root))
        {
            // Den Namen nicht nennen (könnte ein Key sein).
            throw new SyncFormatException(
                "Die Datei enthält einen Feldnamen in zweiter Schreibweise (nur Groß-/Kleinschreibung anders). Nichts übernommen; eine mit „Exportieren“ erzeugte Datei wählen.",
                SyncFieldNames.CaseDuplicate);
        }
        // F2/F10: ein Name mit Punkt verdeckt in der Vorschau die Zeile des echten Feldes.
        if (checkFieldNames && SyncFieldNames.HasDottedName(root))
        {
            throw new SyncFormatException(
                "Die Datei enthält einen Feldnamen mit Punkt (z. B. „output.pressEnter“ als eigenes Feld). Nichts übernommen; eine mit „Exportieren“ erzeugte Datei wählen.",
                SyncFieldNames.DottedName);
        }
        SyncMigration.Migrate(root);
        // Teil-Datei: nur Abschnitte mit eigenem providerId; den Rest stellt SyncImport.Merge auf dem vollen Stand um.
        var retired = WhisperLoom.Core.Settings.RetiredModels.Apply(root, context: null);

        var secrets = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root[SecretsSection] is { } s)
        {
            if (s is not JsonObject so)
            {
                throw new SyncFormatException("secrets muss ein Objekt sein (Anbieter → Key).");
            }
            foreach (var (name, value) in so)
            {
                if (value is not JsonValue v || !v.TryGetValue<string>(out var key) || string.IsNullOrWhiteSpace(key))
                {
                    throw new SyncFormatException($"secrets.{name} muss ein nicht leerer Text sein.");
                }
                if (key.Trim().Any(char.IsWhiteSpace))
                {
                    throw new SyncFormatException($"secrets.{name} enthält Leerraum.");
                }
                secrets[name] = key.Trim();
            }
        }
        JsonObject? policy = null;
        if (root[PolicySection] is { } p)
        {
            policy = p as JsonObject ?? throw new SyncFormatException("policy muss ein Objekt sein.");
        }
        root.Remove(SecretsSection);
        root.Remove(PolicySection);
        return new SyncDocument(root, secrets, policy, retired);
    }
}
