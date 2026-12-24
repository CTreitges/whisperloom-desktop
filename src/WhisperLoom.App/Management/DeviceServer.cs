using WhisperLoom.App.Services;

namespace WhisperLoom.App.Management;

/// <summary>
/// Adresse des Firmen-Servers, der das gespeicherte Geräte-Token ausgestellt hat, in <c>&lt;Datenordner&gt;/device-server.txt</c>. Token und
/// Einstellungen speichert ein Beitritt nacheinander, und <c>join</c> läuft in einem zweiten Prozess: Dazwischen kennt die laufende App das
/// neue Token schon, den neuen Server noch nicht. Wird bei jedem Zugriff frisch gelesen, beide Prozesse teilen die Datei.
/// </summary>
public sealed class DeviceServer(string dataDir)
{
    public string FilePath { get; } = Path.Combine(dataDir, "device-server.txt");

    /// <summary>
    /// Stammt das Token von einem anderen Server als <paramref name="serverUrl"/>? Fehlt die Angabe (Beitritt mit einer älteren Version),
    /// gilt es als eigenes. Ist sie gerade nicht lesbar, als fremdes: Dann bleibt es liegen, bis sie wieder lesbar ist.
    /// </summary>
    public bool IsOther(string serverUrl)
    {
        try
        {
            return DataFile.ReadOrNull(FilePath)?.Trim() is { Length: > 0 } issuer && !Normal(issuer).Equals(Normal(serverUrl), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Vor dem Token aufrufen: Wer das neue Token sieht, findet dann auch den neuen Server.</summary>
    public void Save(string serverUrl)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = $"{FilePath}.{Guid.NewGuid():N}.tmp"; // CLI und App schreiben womöglich zugleich
        File.WriteAllText(tmp, serverUrl);
        File.Move(tmp, FilePath, overwrite: true);
    }

    public void Clear() => File.Delete(FilePath);

    private static string Normal(string url) => EnrollInput.NormalizeServer(url).Url ?? url.Trim();
}
