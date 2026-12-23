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

    private static bool IsHidden(Rune rune) => Rune.GetUnicodeCategory(rune)
        is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
