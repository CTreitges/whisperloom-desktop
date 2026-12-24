using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Services;

/// <summary>
/// Laden beim Start der App: Eine kaputte settings.json hält ihn nicht auf. Im Abschnitt <c>desktop</c> fallen nur die unlesbaren
/// Felder auf den Standard, ebenso in den anderen Abschnitten; so bleiben Firmen-Anbindung, Key-Ziele und „Verlauf aus“, wo es
/// geht. Nur eine Datei, die kein JSON-Objekt ist oder aus einer neueren Version stammt, setzt alles zurück. Das nächste Speichern
/// ersetzt die Datei, deshalb liegt vorher eine Kopie daneben.
/// </summary>
internal static class SettingsRecovery
{
    /// <summary>Name der Kopie im Datenordner. Liegt dort schon eine andere, bleibt sie, und die neue trägt Datum und Uhrzeit im Namen.</summary>
    public const string CopyName = "settings.broken.json";

    /// <summary>Lokalisierungs-Schlüssel des Hinweises: Ein Teil gilt nicht.</summary>
    public const string NoticeKey = "Settings_Recovered";

    /// <summary>Wie <see cref="NoticeKey"/>, wenn überall die Standardwerte gelten.</summary>
    public const string ResetKey = "Settings_Reset";

    /// <summary>Wie <see cref="NoticeKey"/>, wenn sich keine Kopie anlegen ließ.</summary>
    public const string NoCopyKey = "Settings_NoCopy";

    /// <returns>Notice = Hinweis, wenn etwas unlesbar war (<see cref="NoticeKey"/> u. a.), sonst null; Broken = etwas war unlesbar.</returns>
    public static (WhisperLoomSettings Settings, bool Broken, string? Notice) Load(SettingsStore store, AppLog log)
    {
        string reason;
        try
        {
            var settings = store.Load();
            if (settings.Extra?.TryGetValue(DesktopSettings.SectionName, out var section) != true || DesktopSection.Split(section).Broken.Count == 0)
            {
                return (settings, false, null);
            }
            reason = "desktop";
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            reason = e.GetType().Name;
        }
        var copied = Copy(store.FilePath);
        var recovered = WithoutBrokenFields(store);
        log.Event("settings", ("status", recovered is null ? "unreadable" : "recovered"), ("errorClass", reason), ("copy", copied));
        return (recovered ?? new WhisperLoomSettings(), true, !copied ? NoCopyKey : recovered is null ? ResetKey : NoticeKey);
    }

    private static bool Copy(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        foreach (var name in new[] { CopyName, string.Create(CultureInfo.InvariantCulture, $"settings.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json") })
        {
            var copy = Path.Combine(folder, name);
            try
            {
                if (!File.Exists(copy))
                {
                    File.Copy(path, copy);
                    return true;
                }
                if (File.ReadAllBytes(copy).AsSpan().SequenceEqual(File.ReadAllBytes(path)))
                {
                    return true; // schon beim letzten Start gesichert
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Name belegt (Ordner, gesperrt): der nächste; geht keiner, startet die App trotzdem, mit eigenem Hinweis.
            }
        }
        return false;
    }

    /// <summary>Die Datei ohne ihre unlesbaren Teile; null = kein JSON-Objekt oder Datei einer neueren Version.</summary>
    private static WhisperLoomSettings? WithoutBrokenFields(SettingsStore store)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(store.FilePath));
            var root = new JsonObject();
            foreach (var field in document.RootElement.EnumerateObject())
            {
                if (DesktopSection.NameOf(field) is not { } name)
                {
                    continue;
                }
                if (name == DesktopSettings.SectionName)
                {
                    root[name] = DesktopSection.Split(field.Value).Readable;
                }
                else if (Readable(name, field.Value) is { } kept)
                {
                    root[name] = kept;
                }
            }
            return SettingsStore.Complete(root.ToJsonString());
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    /// <summary>Feld der obersten Ebene, bei einem Abschnitt ohne dessen unlesbare Felder; null = nichts davon lesbar.</summary>
    private static JsonNode? Readable(string name, JsonElement value)
    {
        if (Reads(name, JsonNode.Parse(value.GetRawText())))
        {
            return JsonNode.Parse(value.GetRawText());
        }
        if (value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var kept = new JsonObject();
        foreach (var field in value.EnumerateObject())
        {
            if (DesktopSection.NameOf(field) is { } child && Reads(name, new JsonObject { [child] = JsonNode.Parse(field.Value.GetRawText()) }))
            {
                kept[child] = JsonNode.Parse(field.Value.GetRawText());
            }
        }
        return kept;
    }

    /// <exception cref="NotSupportedException">Schema einer neueren Version.</exception>
    private static bool Reads(string name, JsonNode? value)
    {
        try
        {
            SettingsStore.Complete(new JsonObject { [name] = value }.ToJsonString());
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return false;
        }
    }
}
