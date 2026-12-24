using System.Globalization;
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

    /// <summary>Grund der Ablehnung (<see cref="SyncFormatException.Code"/>): leerer Eintrag (<c>null</c>) in einer Liste.</summary>
    public const string EmptyEntry = "list-empty-entry";

    /// <summary>Grund der Ablehnung: Text oder Feldname mit einem halben Zeichenpaar (z. B. <c>"\ud800"</c>).</summary>
    public const string BrokenText = "text-broken-character";

    /// <summary>Grund der Ablehnung: Zahl, deren Hochzahl nicht in 32 Bit passt (z. B. <c>1e99999999999</c>).</summary>
    public const string HugeExponent = "number-exponent";

    /// <summary>Ist es eine Provisioning-Datei (mit Keys oder Richtlinie)?</summary>
    public bool IsProvisioning => Secrets.Count > 0 || Policy is not null;

    /// <summary>
    /// Durchläuft alle Objekte, Listen und Texte. Dabei werfen doppelte Eigenschaften <see cref="ArgumentException"/> und halbe
    /// Zeichenpaare <see cref="InvalidOperationException"/>, sonst erst beim späteren Lesen.
    /// </summary>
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
            case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                _ = v.GetValue<string>();
                break;
        }
    }

    /// <summary>
    /// Leerer Eintrag in einer Liste, die die App kennt? Dort wird jeder Eintrag benutzt, ein <c>null</c> führte zum Absturz.
    /// Listen mit unbekanntem Namen (neuere Version) bleiben ungeprüft.
    /// </summary>
    private static bool HasEmptyEntry(string name, JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => HasEmptyEntry(p.Key, p.Value)),
        JsonArray a => (a.Contains(null) && SyncFieldNames.Known.Contains(name)) || a.Any(e => HasEmptyEntry("", e)),
        _ => false,
    };

    /// <summary>
    /// Zahl mit einer Hochzahl außerhalb von 32 Bit? <see cref="JsonNode.DeepEquals"/> wirft daran
    /// <see cref="ArgumentOutOfRangeException"/> (gemessen mit .NET 9.0.10), die Vorschau vergleicht damit jedes Feld.
    /// </summary>
    private static bool HasHugeExponent(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => HasHugeExponent(p.Value)),
        JsonArray a => a.Any(HasHugeExponent),
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => v.ToJsonString() is var text && text.IndexOfAny(['e', 'E']) is >= 0 and var at
            && !int.TryParse(text.AsSpan(at + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
        _ => false,
    };

    /// <summary>Liest eine fremde Datei (Import, Provisioning, Firmen-Server); lehnt Namen in zweiter Schreibweise ab.</summary>
    /// <exception cref="SyncFormatException">Kein JSON-Objekt, falscher Typ in secrets/policy, leerer Listeneintrag, kaputter Text, unlesbare Zahl.</exception>
    /// <exception cref="NotSupportedException">Schema einer neueren Version.</exception>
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
        catch (InvalidOperationException)
        {
            // Halbes Zeichenpaar im Namen oder Wert; beides nicht nennen (könnte ein Key sein).
            throw new SyncFormatException(
                "Die Datei enthält einen Text mit einem unvollständigen Zeichen. Nichts übernommen; eine mit „Exportieren“ erzeugte Datei wählen.",
                BrokenText);
        }
        if (node is not JsonObject root)
        {
            throw new SyncFormatException("Die Datei muss ein JSON-Objekt sein.");
        }
        // FIX-CASE-KEYS: vor Migration, Regeln und Merge, damit Regel, Binder und App dieselben Felder sehen.
        var caseVariant = checkFieldNames && SyncFieldNames.HasCaseVariant(root);
        if (caseVariant && !SyncFieldNames.OnlyPolicyPaths(root))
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
        if (caseVariant)
        {
            throw new SyncFormatException(
                "policy.levels nennt einen Pfad in anderer Groß-/Kleinschreibung als das Feld (z. B. „Language“ statt „language“). Nichts übernommen; Pfade wie die Feldnamen schreiben.",
                SyncFieldNames.PolicyPathCase);
        }
        if (checkFieldNames && root.Any(p => p.Key != AndroidSection && HasEmptyEntry(p.Key, p.Value)))
        {
            throw new SyncFormatException(
                "Die Datei enthält eine Liste mit einem leeren Eintrag (null). Nichts übernommen; eine mit „Exportieren“ erzeugte Datei wählen.",
                EmptyEntry);
        }
        // Auch unter „android“: Dort gespeichert, scheiterten daran später das Einstellungsfenster und der Start der App.
        if (checkFieldNames && HasHugeExponent(root))
        {
            throw new SyncFormatException(
                "Die Datei enthält eine Zahl mit einer viel zu großen Hochzahl. Nichts übernommen; eine mit „Exportieren“ erzeugte Datei wählen.",
                HugeExponent);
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
