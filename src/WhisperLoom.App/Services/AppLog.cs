using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WhisperLoom.App.Services;

/// <summary>
/// Log nur mit Metadaten (zum Beispiel Dauer, Anbieter, Status, Programm, in das eingefügt wird, Fehlerklasse oder -code) in <c>&lt;Datenordner&gt;/logs/whisperloom.log</c>.
/// Es gibt bewusst keine Methode für freien Text: Werte sind Zahlen oder kurze Kennungen, nie Diktattext, Keys
/// oder Header. Längere oder mehrzeilige Werte werden verworfen.
/// </summary>
public sealed partial class AppLog
{
    private const int MaxValueLength = 64;
    private readonly object _gate = new();

    public AppLog(string dataDir)
    {
        FilePath = Path.Combine(dataDir, "logs", "whisperloom.log");
    }

    public string FilePath { get; }

    public void Event(string name, params (string Key, object? Value)[] fields)
    {
        var line = new StringBuilder();
        line.Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)).Append(' ').Append(name);
        foreach (var (key, value) in fields)
        {
            line.Append(' ').Append(key).Append('=').Append(Format(value));
        }
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, line.Append('\n').ToString());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Ein Log darf die App nie anhalten, auch nicht ohne Schreibrecht auf den Ordner.
            }
        }
    }

    /// <summary>
    /// Modellname fürs Log. Manche lokalen Server melden den Pfad der Modelldatei, darin steht oft der Benutzername: Dann bleibt nur
    /// der Teil nach dem letzten Trennzeichen. „Hersteller/Modell“ ist kein Pfad und bleibt ganz.
    /// </summary>
    internal static string? ModelName(string? model)
    {
        if (model is null)
        {
            return null;
        }
        var parts = model.Split('/', '\\');
        var vendorAndModel = parts.Length == 2 && parts[0].Length > 0 && parts[0][0] is not ('.' or '~') && !parts[0].EndsWith(':')
            && !model.Contains('\\') && !ModelFile().IsMatch(model);
        return parts.Length == 1 || vendorAndModel ? model : parts.LastOrDefault(p => p.Length > 0) ?? "";
    }

    /// <summary>Endung einer Modelldatei, auch mit Zusatz wie <c>klein.gguf:Q4</c>.</summary>
    [GeneratedRegex(@"\.(gguf|ggml|safetensors|bin|onnx|pth?)(:|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ModelFile();

    internal static string Format(object? value)
    {
        var text = value switch
        {
            null => "-",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "-",
        };
        return text.Length > MaxValueLength || text.Any(char.IsWhiteSpace) ? "(verworfen)" : text;
    }
}
