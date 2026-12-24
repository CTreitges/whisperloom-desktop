using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Services;

/// <summary>
/// Laden beim Start der App: Eine kaputte settings.json hält ihn nicht auf. Im Abschnitt <c>desktop</c> fallen nur die unlesbaren
/// Felder auf den Standard, der Rest der Datei gilt. Ist etwas anderes unlesbar, gelten überall die Standardwerte, und ohne
/// gewählte Erkennung (<see cref="WhisperLoomSettings.Engine"/> leer) startet kein Diktat: Einzeln gerettete Zugänge zeigten sonst
/// womöglich auf ein anderes Ziel. Die gespeicherten Keys sperrt dann <see cref="Secrets.KeyLock"/>, auch über Neustarts. Das nächste
/// Speichern ersetzt die Datei, deshalb liegt vorher eine Kopie daneben.
/// </summary>
internal static class SettingsRecovery
{
    /// <summary>Name der Kopie im Datenordner. Liegt dort schon eine andere, trägt die neue Datum und Uhrzeit im Namen.</summary>
    public const string CopyName = "settings.broken.json";

    /// <summary>Lokalisierungs-Schlüssel des Hinweises: Ein Teil gilt nicht.</summary>
    public const string NoticeKey = "Settings_Recovered";

    /// <summary>Wie <see cref="NoticeKey"/>, wenn überall die Standardwerte gelten.</summary>
    public const string ResetKey = "Settings_Reset";

    /// <summary>Wie <see cref="NoticeKey"/>, wenn sich keine Kopie anlegen ließ.</summary>
    public const string NoCopyKey = "Settings_NoCopy";

    /// <summary>Wie <see cref="ResetKey"/>, wenn sich keine Kopie anlegen ließ.</summary>
    public const string ResetNoCopyKey = "Settings_ResetNoCopy";

    /// <returns>Notice = Hinweis, wenn etwas unlesbar war (<see cref="NoticeKey"/> u. a.), sonst null; Broken = etwas war unlesbar; Reset = überall Standardwerte.</returns>
    /// <param name="now">Uhrzeit für den Namen einer zweiten Kopie; Tests geben sie vor.</param>
    public static (WhisperLoomSettings Settings, bool Broken, bool Reset, string? Notice) Load(SettingsStore store, AppLog log, DateTime? now = null)
    {
        string reason;
        try
        {
            var settings = store.Load();
            if (settings.Extra?.TryGetValue(DesktopSettings.SectionName, out var section) != true || DesktopSection.Split(section).Broken.Count == 0)
            {
                return (settings, false, false, null);
            }
            reason = "desktop";
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            reason = e.GetType().Name;
        }
        var copied = Copy(store.FilePath, now ?? DateTime.Now);
        if (!copied)
        {
            store.BeforeReplace = () =>
            {
                if (File.Exists(store.FilePath) && !Copy(store.FilePath, now ?? DateTime.Now))
                {
                    throw new IOException("Keine Kopie der unlesbaren settings.json möglich, deshalb nicht ersetzt.");
                }
            };
        }
        var recovered = WithoutBrokenFields(store);
        log.Event("settings", ("status", recovered is null ? "unreadable" : "recovered"), ("errorClass", reason), ("copy", copied));
        return recovered is null
            ? (new WhisperLoomSettings(), true, true, copied ? ResetKey : ResetNoCopyKey)
            : (recovered, true, false, copied ? NoticeKey : NoCopyKey);
    }

    /// <summary>Legt eine Kopie an, wenn es noch keine gleiche gibt: Bis die App speichert, liest jeder Start dieselbe kaputte Datei.</summary>
    private static bool Copy(string path, DateTime now)
    {
        var folder = Path.GetDirectoryName(path)!;
        try
        {
            var content = File.ReadAllBytes(path);
            if (Directory.GetFiles(folder, "settings.broken*.json").Any(copy => File.ReadAllBytes(copy).AsSpan().SequenceEqual(content)))
            {
                return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nicht vergleichbar: lieber eine Kopie zu viel.
        }
        foreach (var name in new[] { CopyName, string.Create(CultureInfo.InvariantCulture, $"settings.broken-{now:yyyyMMdd-HHmmss}.json") })
        {
            try
            {
                File.Copy(path, Path.Combine(folder, name));
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Name belegt: der nächste. Geht keiner, startet die App trotzdem, mit eigenem Hinweis, und versucht es vor dem Speichern noch einmal.
            }
        }
        return false;
    }

    /// <summary>Die Datei ohne die unlesbaren Felder in <c>desktop</c>; null = auch sonst nicht lesbar.</summary>
    private static WhisperLoomSettings? WithoutBrokenFields(SettingsStore store)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(store.FilePath));
            var root = new JsonObject();
            foreach (var field in document.RootElement.EnumerateObject())
            {
                if (root.ContainsKey(field.Name))
                {
                    return null; // doppelter Abschnitt: Welcher gemeint war, ist offen
                }
                root[field.Name] = field.NameEquals(DesktopSettings.SectionName)
                    ? DesktopSection.Split(field.Value).Readable
                    : JsonNode.Parse(field.Value.GetRawText());
            }
            return SettingsStore.Complete(root.ToJsonString(), store.EngineLocked);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
