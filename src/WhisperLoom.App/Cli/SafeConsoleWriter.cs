using System.Text;
using WhisperLoom.Core.Text;

namespace WhisperLoom.App.Cli;

/// <summary>
/// Schreiber für stdout und stderr der Befehlszeile (<see cref="SafeConsole"/>): Texte können aus einer fremden Datei
/// stammen und bringen keine Steuerzeichen ins Terminal. Eine Zeile bleibt eine Zeile — Umbrüche setzt nur
/// <c>WriteLine</c>, mehrzeilige eigene Texte schreibt der Aufrufer Zeile für Zeile.
/// </summary>
internal sealed class SafeConsoleWriter(TextWriter inner) : TextWriter
{
    public override Encoding Encoding => inner.Encoding;

    // Alle übrigen Write- und WriteLine-Überladungen von TextWriter laufen über diese sechs.
    public override void Write(char value) => inner.Write(Clean(value.ToString(), Encoding));

    public override void Write(string? value) => inner.Write(Clean(value, Encoding));

    public override void Write(char[] buffer, int index, int count) => inner.Write(Clean(new string(buffer, index, count), Encoding));

    public override void WriteLine() => inner.WriteLine();

    public override Task WriteLineAsync() => inner.WriteLineAsync();

    public override void WriteLine(string? value) => inner.WriteLine(Clean(value, Encoding));

    public override void Flush() => inner.Flush();

    /// <summary>
    /// Sichtbarer Text (<see cref="VisibleText.Clean"/>), der auch in <paramref name="encoding"/> keine Steuer-Bytes ergibt:
    /// Die OEM-Codepages 437, 850 und 858 schreiben „←“ als ESC und „•“ als BEL. Solche Zeichen werden zu „?“, wie jedes
    /// andere, das die Codepage nicht darstellt.
    /// </summary>
    internal static string Clean(string? text, Encoding encoding)
    {
        var clean = VisibleText.Clean(text ?? "");
        if (!HasControlByte(clean, encoding))
        {
            return clean;
        }
        var safe = new StringBuilder(clean.Length);
        foreach (var rune in clean.EnumerateRunes())
        {
            var part = rune.ToString();
            safe.Append(HasControlByte(part, encoding) ? "?" : part);
        }
        return safe.ToString();
    }

    /// <summary>UTF-16 und UTF-32 haben Null-Bytes in jedem Zeichen; dort zählen nur die Zeichen selbst.</summary>
    private static bool HasControlByte(string text, Encoding encoding) =>
        encoding.CodePage is not (1200 or 1201 or 12000 or 12001) && encoding.GetBytes(text).Any(b => b is < 0x20 or 0x7F);
}
