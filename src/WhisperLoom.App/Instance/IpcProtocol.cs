using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WhisperLoom.App.Instance;

/// <summary>Ein Befehl an die laufende Instanz. Enthält nie Keys (die setzt <c>key set</c> im eigenen Prozess).</summary>
public sealed record IpcRequest(string Verb, IReadOnlyList<string> Args);

/// <summary>Antwort der Instanz. <see cref="Status"/> ist der Stand nach dem Befehl (wie <c>status --json</c>).</summary>
public sealed record IpcResponse(bool Ok, string Message, JsonObject? Status = null);

/// <summary>Eine JSON-Zeile je Nachricht, UTF-8. Anfrage → Antwort, dann schließt der Client.</summary>
internal static class IpcProtocol
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Obergrenze einer Anfrage (Verb und kurze Argumente), damit ein fremder Client keinen Speicher füllt.</summary>
    public const int MaxRequestBytes = 64 * 1024;

    /// <summary>
    /// Obergrenze einer Antwort. Sie trägt den Status und darin viermal den letzten Text (<c>lastRaw</c>, <c>lastResult</c>,
    /// <c>history.latest.raw</c> und <c>.text</c>); JSON schreibt Umlaute und andere Nicht-ASCII-Zeichen als \uXXXX, also
    /// bis zu 6 Bytes je Zeichen. Die längste Markierung eines Bereichs (200 000 Zeichen, <c>UiaSelectionSource.MaxChars</c>)
    /// braucht so höchstens 4,8 MB; 16 MiB lassen gut das Dreifache zu und begrenzen trotzdem, was eine fremde
    /// Gegenstelle dem Client an Speicher abverlangen kann. Mehrere Bereiche, der Strg+C-Rückfall und die Primärauswahl
    /// unter Linux haben keine eigene Grenze: Wird die Antwort dadurch zu lang, meldet die CLI das (siehe
    /// <c>Program.Forward</c>), statt den Befehl zu wiederholen.
    /// </summary>
    public const int MaxResponseBytes = 16 * 1024 * 1024;

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken ct)
    {
        var line = JsonSerializer.Serialize(message, Options) + "\n";
        await stream.WriteAsync(Encoding.UTF8.GetBytes(line), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Liest eine Nachricht bis zum Zeilenende, höchstens bis zur Obergrenze ihrer Art.</summary>
    /// <returns>null bei leerem Strom, ungültiger oder zu langer Nachricht.</returns>
    public static async Task<T?> ReadAsync<T>(Stream stream, CancellationToken ct) where T : class
    {
        var maxBytes = typeof(T) == typeof(IpcResponse) ? MaxResponseBytes : MaxRequestBytes;
        using var line = new MemoryStream();
        // Blockweise: eine lange Antwort Byte für Byte zu lesen, hieße Millionen einzelner Lesevorgänge an der Pipe.
        // Nach dem Zeilenende kommt nichts mehr (eine Nachricht je Richtung), ein Rest im Block entfällt.
        var block = new byte[16 * 1024];
        int read, end;
        do
        {
            read = await stream.ReadAsync(block, ct).ConfigureAwait(false);
            end = Array.IndexOf(block, (byte)'\n', 0, read);
            var length = end < 0 ? read : end;
            if (line.Length + length > maxBytes)
            {
                return null;
            }
            line.Write(block, 0, length);
        }
        while (read > 0 && end < 0);
        if (line.Length == 0)
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<T>(line.GetBuffer().AsSpan(0, (int)line.Length), Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
