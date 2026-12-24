using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.App.Localization;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Services;

/// <summary>
/// Der Abschnitt <c>desktop</c> ist im Core untypisiert. Die App liest ihn als Ganzes (<see cref="SettingsStore.Desktop"/>): Ein
/// einziges Feld mit falschem Typ machte alle anderen zu Standardwerten, auch einen eigenen oder gesperrten Proxy. Deshalb prüft
/// diese Klasse jedes Feld einzeln, mit demselben Leser wie die App.
/// </summary>
internal static class DesktopSection
{
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    private static readonly HashSet<string> Known = new(
        typeof(DesktopSettings).GetProperties().Where(p => p.Name != nameof(DesktopSettings.Extra)).Select(p => p.Name), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Die lesbaren Felder von <paramref name="section"/> und die Namen der übrigen: falscher Typ, <c>null</c> in einem bekannten Feld,
    /// doppeltes Feld oder halbes Zeichenpaar (<c>\ud800</c>) darin. Ein leerer Name steht für einen unlesbaren Namen bzw. den ganzen Abschnitt, wenn er
    /// kein Objekt ist.
    /// </summary>
    public static (JsonObject Readable, IReadOnlyList<string> Broken) Split(JsonElement section)
    {
        var readable = new JsonObject();
        var broken = new List<string>();
        if (section.ValueKind != JsonValueKind.Object)
        {
            return (readable, [""]);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in section.EnumerateObject())
        {
            var name = NameOf(field);
            if (name is null || !seen.Add(name) || !IsReadable(name, field.Value))
            {
                // Doppelt: Welcher Wert gemeint war, ist offen. Dann gilt keiner.
                broken.Add(name ?? "");
                if (name is not null)
                {
                    readable.Remove(name);
                }
                continue;
            }
            readable[name] = JsonNode.Parse(field.Value.GetRawText());
        }
        return (readable, broken);
    }

    /// <summary>
    /// Ist <paramref name="value"/> ein unlesbarer Wert für das Feld <paramref name="path"/> (<c>desktop.stageFontSize</c>) bzw. den ganzen
    /// Abschnitt? Für feste Werte der Firma; andere Pfade sind immer in Ordnung.
    /// </summary>
    public static bool IsBroken(string path, JsonNode? value)
    {
        const string prefix = DesktopSettings.SectionName + ".";
        if (path == DesktopSettings.SectionName)
        {
            return value is not JsonObject;
        }
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || path.IndexOf('.', prefix.Length) >= 0)
        {
            return false;
        }
        using var field = JsonDocument.Parse(value?.ToJsonString() ?? "null");
        return !IsReadable(path[prefix.Length..], field.RootElement);
    }

    /// <summary>
    /// Meldungen zu <c>desktop</c> einer fremden Datei (Import, Provisioning), übersetzt und ohne den Wert; leer = in Ordnung. Der
    /// Firmen-Abgleich streicht solche Felder schon vorher (<c>ConfigFields</c>).
    /// </summary>
    public static IReadOnlyList<string> Errors(SyncDocument file)
    {
        if (!file.Settings.TryGetPropertyValue(DesktopSettings.SectionName, out var node))
        {
            return [];
        }
        using var section = JsonDocument.Parse(node?.ToJsonString() ?? "null");
        return [.. Split(section.RootElement).Broken.Select(name =>
            Loc.Instance.Format("Sync_DesktopType", name.Length == 0 ? DesktopSettings.SectionName : $"{DesktopSettings.SectionName}.{name}"))];
    }

    /// <summary>
    /// Lehnt die Vorschau ab, wenn <paramref name="file"/> einen falschen Typ in <c>desktop</c> mitbringt. Ohne Änderungsliste, wie der Core
    /// bei einem falschen Typ: Sie zeigte sonst den Wert.
    /// </summary>
    public static ImportPreview Check(ImportPreview preview, SyncDocument file) => Errors(file) is { Count: > 0 } errors
        ? preview with { Settings = null, Changes = [], Errors = [.. preview.Errors, .. errors], DroppedKeys = [], DictationTargets = [], KeptAddresses = [], EnterDisabled = [] }
        : preview;

    /// <summary>Wie <see cref="Check(ImportPreview, SyncDocument)"/> für das Provisioning.</summary>
    public static ProvisioningPlan Check(ProvisioningPlan plan, SyncDocument file) => Errors(file) is { Count: > 0 } errors
        ? plan with { Settings = null, Changes = [], Errors = [.. plan.Errors, .. errors], DroppedKeys = [] }
        : plan;

    /// <summary>Feldname; null = unlesbar (halbes Zeichenpaar).</summary>
    private static string? NameOf(JsonProperty field)
    {
        try
        {
            return field.Name;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsReadable(string name, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return !Known.Contains(name);
        }
        try
        {
            using var strict = JsonDocument.Parse(value.GetRawText(), Strict);
            // Schreiben scheitert an halben Zeichenpaaren, Lesen am falschen Typ, erneutes Schreiben an 1e999 (unendlich).
            var single = new JsonObject { [name] = JsonNode.Parse(value.GetRawText()) }.ToJsonString();
            return JsonSerializer.Serialize(JsonSerializer.Deserialize<DesktopSettings>(single, SettingsStore.DesktopJson), SettingsStore.DesktopJson) != "null";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }
}
