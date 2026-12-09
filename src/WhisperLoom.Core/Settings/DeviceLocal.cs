using System.Text.Json.Nodes;

namespace WhisperLoom.Core.Settings;

/// <summary>
/// Felder, die nur für dieses Gerät gelten (X-10, WD-FIXES; Frage F6, Default a): Export, Import, Sync und Provisioning
/// lassen sie weg; beim Import bleibt der lokale Wert. Heute nur <c>desktop.tourSeenVersion</c> — sonst käme die
/// Einstiegs-Tour auf einem neuen Gerät mit übernommener Datei nie.
/// </summary>
public static class DeviceLocal
{
    private static readonly (string Section, string Field)[] Fields = [(SyncDocument.DesktopSection, "tourSeenVersion")];

    /// <summary>Entfernt die gerätelokalen Felder aus <paramref name="root"/> (Groß-/Kleinschreibung egal, wie die App liest).</summary>
    public static void Strip(JsonObject root)
    {
        foreach (var (section, field) in Fields)
        {
            foreach (var o in root.Where(p => p.Key.Equals(section, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).OfType<JsonObject>().ToList())
            {
                SyncImport.RemoveIgnoringCase(o, field);
            }
        }
    }
}
