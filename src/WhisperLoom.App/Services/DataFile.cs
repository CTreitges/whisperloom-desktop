namespace WhisperLoom.App.Services;

/// <summary>Dateien im Datenordner lesen.</summary>
internal static class DataFile
{
    /// <summary>
    /// Inhalt, oder null, wenn es die Datei nicht gibt. <see cref="File.Exists(string)"/> taugt dafür nicht: Es liefert auch bei
    /// fehlenden Rechten auf den Ordner false, und dann gälten still die Standardwerte bzw. keine Richtlinie.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">Kein Zugriff auf Datei oder Ordner.</exception>
    // Doku: learn.microsoft.com/dotnet/api/system.io.file.exists (Remarks, abgerufen 2026-12-24)
    public static string? ReadOrNull(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
