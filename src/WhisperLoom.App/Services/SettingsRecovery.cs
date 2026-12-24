using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Services;

/// <summary>
/// Laden beim Start der App: Eine kaputte settings.json hält ihn nicht auf. Im Abschnitt <c>desktop</c> fallen nur die unlesbaren
/// Felder auf den Standard, der Rest der Datei gilt; ist auch der unlesbar, gelten überall die Standardwerte. Das nächste Speichern
/// ersetzt die Datei, deshalb liegt vorher eine Kopie daneben. Die Befehle (<c>import</c>, <c>provision</c>, <c>join</c>) nehmen
/// diesen Weg nicht: Sie brechen mit einer Meldung ab und lassen die Datei, wie sie ist.
/// </summary>
internal static class SettingsRecovery
{
    /// <summary>Name der Kopie im Datenordner; eine ältere wird ersetzt.</summary>
    public const string CopyName = "settings.broken.json";

    /// <summary>Lokalisierungs-Schlüssel des Hinweises.</summary>
    public const string NoticeKey = "Settings_Recovered";

    /// <returns>Notice = <see cref="NoticeKey"/>, wenn etwas unlesbar war und die Kopie liegt; Broken = etwas war unlesbar.</returns>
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
        return (recovered ?? new WhisperLoomSettings(), true, copied ? NoticeKey : null);
    }

    private static bool Copy(string path)
    {
        try
        {
            File.Copy(path, Path.Combine(Path.GetDirectoryName(path)!, CopyName), overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false; // die App startet trotzdem
        }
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
                root[field.Name] = field.NameEquals(DesktopSettings.SectionName)
                    ? DesktopSection.Split(field.Value).Readable
                    : JsonNode.Parse(field.Value.GetRawText());
            }
            return SettingsStore.Complete(root.ToJsonString());
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException or IOException)
        {
            return null;
        }
    }
}
