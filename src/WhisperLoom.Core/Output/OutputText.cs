using System.Text;

namespace WhisperLoom.Core.Output;

/// <summary>
/// Bereinigung des Ausgabetexts (Sicherheits-Audit F7): Steuerzeichen aus einem Modell-Ergebnis oder von einem fremden Server
/// erreichen weder das Zielfenster noch die Zwischenablage. In einer Shell können einzelne Steuerzeichen wie Enter wirken,
/// Bidi-Steuerzeichen lassen Text anders aussehen, als er ist. OS-frei; gilt für jede Ausgabe (Tippen, Einfügen,
/// Zwischenablage) und den fertigen Text im Verlauf.
/// </summary>
public static class OutputText
{
    /// <summary>
    /// Entfernt C0- und C1-Steuerzeichen samt NUL und DEL (Zeilenumbruch und Tab bleiben) und die Bidi-Steuerzeichen.
    /// U+000B, U+000C, U+0085, U+2028 und U+2029 werden zum Zeilenumbruch: Sie trennen Text (U+000B steht für den weichen
    /// Umbruch in PowerPoint), ersatzlos gestrichen klebten die Wörter zusammen. Und die Regeln für Zeilenumbrüche (Konsole:
    /// eine Zeile) gelten so auch für sie. Alles andere bleibt, auch Zeichen ohne Breite, die Emoji und manche Schriften brauchen.
    /// </summary>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Any(c => IsLineSeparator(c) || IsRemoved(c)))
        {
            return text; // Normalfall: nichts zu tun
        }
        var clean = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (IsLineSeparator(c))
            {
                clean.Append('\n');
            }
            else if (!IsRemoved(c))
            {
                clean.Append(c);
            }
        }
        return clean.ToString();
    }

    /// <summary>LINE TABULATION, FORM FEED, NEXT LINE, LINE SEPARATOR, PARAGRAPH SEPARATOR.</summary>
    private static bool IsLineSeparator(char c) => c is '\u000b' or '\u000c' or '\u0085' or '\u2028' or '\u2029';

    /// <summary>Kategorie Cc (U+0000–U+001F, U+007F–U+009F) außer Zeilenumbruch und Tab, dazu <see cref="IsBidiControl"/>.</summary>
    private static bool IsRemoved(char c) => (char.IsControl(c) && c is not ('\n' or '\r' or '\t')) || IsBidiControl(c);

    // Doku: unicode.org/Public/UCD/latest/ucd/PropList.txt, Bidi_Control, 12 Zeichen (Unicode 18.0, abgerufen 2026-12-16).
    private static bool IsBidiControl(char c) =>
        c is '\u061c' or '\u200e' or '\u200f' or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069');
}
