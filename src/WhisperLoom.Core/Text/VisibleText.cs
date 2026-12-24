using System.Globalization;
using System.Text;

namespace WhisperLoom.Core.Text;

/// <summary>
/// Fremder Text (Namen aus einer Import-Datei) für eine einzelne Zeile Anzeige, in der Befehlszeile und in der Vorschau:
/// nur Zeichen, die man sieht. Umlaute, Satzzeichen, Pfeile und Emoji bleiben.
/// </summary>
public static class VisibleText
{
    /// <summary>
    /// Zeilen- und Absatztrenner und Tabs werden zu je einem Leerzeichen. Steuerzeichen (C0, DEL, C1) und Formatzeichen
    /// (Bidi, ohne Breite, BOM, Tags) fallen weg, ein halbes Surrogat-Paar wird zu U+FFFD.
    /// </summary>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var clean = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (!IsHidden(rune))
            {
                clean.Append(rune.ToString());
            }
            else if (Rune.IsWhiteSpace(rune))
            {
                clean.Append(' ');
            }
        }
        return clean.ToString();
    }

    /// <summary>
    /// <see cref="Clean"/> für Anzeigen, die umbrechen: Leerraum am Stück wird ein Leerzeichen, auch Zeichen, die nur leer
    /// aussehen. Sonst schiebt fremder Text sich an den Anfang der nächsten Zeile und sieht dort wie eine eigene Meldung aus.
    /// </summary>
    public static string OneLine(string text)
    {
        var line = new StringBuilder();
        foreach (var c in Clean(text))
        {
            if (!IsBlank(c))
            {
                line.Append(c);
            }
            else if (line.Length > 0 && line[^1] != ' ')
            {
                line.Append(' ');
            }
        }
        return line.ToString().TrimEnd();
    }

    /// <summary>Leerraum, dazu leeres Braille-Muster und Hangul-Füllzeichen (Unicode führt sie als Symbol bzw. Buchstaben).</summary>
    private static bool IsBlank(char c) => char.IsWhiteSpace(c) || c is '\u2800' or '\u115F' or '\u1160' or '\u3164' or '\uFFA0';

    private static bool IsHidden(Rune rune) => Rune.GetUnicodeCategory(rune)
        is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
