using System.Text.RegularExpressions;
using WhisperLoom.Core.Output;

namespace WhisperLoom.Core.Tests.Output;

/// <summary>
/// Bereinigung des Ausgabetexts (Sicherheits-Audit F7): was verschwindet, was zum Zeilenumbruch wird, was bleibt. Die Fälle
/// stehen als Escape-Folgen da (<see cref="Regex.Unescape"/>), damit kein Steuerzeichen in Testnamen und Berichten landet.
/// </summary>
public class OutputTextTest
{
    [Theory]
    [InlineData(@"echo a\u000f\u001b\u0008b", "echo ab")] // Beispiel aus dem Audit: SI, ESC, Rückschritt
    [InlineData(@"a\u0000b\u007fc", "abc")] // NUL, DEL
    [InlineData(@"rot\u009b31m", "rot31m")] // C1: CSI
    [InlineData(@"eins\u2028zwei\u2029drei\u0085vier", @"eins\nzwei\ndrei\nvier")] // Zeilentrenner wie Zeilenumbruch
    [InlineData(@"Umsatz\u000bKosten\u000cSeite 2", @"Umsatz\nKosten\nSeite 2")] // weicher Umbruch, Seitenvorschub: Wörter kleben nicht
    [InlineData(@"abc\u202edef\u202c", "abcdef")] // Bidi: Überschreibung und ihr Ende
    [InlineData(@"\u2066a\u2067b\u2068c\u2069\u200e\u200f\u061c", "abc")] // Bidi: Isolate und Richtungsmarken
    [InlineData(@"\u001b\u0007", "")] // nur Steuerzeichen: nichts bleibt
    public void Entfernt_Steuerzeichen_und_macht_Zeilentrenner_zum_Umbruch(string text, string expected) =>
        Assert.Equal(Regex.Unescape(expected), OutputText.Clean(Regex.Unescape(text)));

    /// <summary>
    /// An der Ausgabe-Stelle entsteht nie ein neuer Zeilenumbruch: jeder Zeilentrenner wird zum Leerzeichen, echte Umbrüche bleiben.
    /// </summary>
    [Theory]
    [InlineData(@"eins\u2028zwei\u2029drei\u0085vier\u000bfünf\u000csechs", "eins zwei drei vier fünf sechs")]
    [InlineData(@"eins\nzwei\u2028drei\u001b", @"eins\nzwei drei")]
    public void An_der_Ausgabe_werden_Zeilentrenner_zum_Leerzeichen(string text, string expected) =>
        Assert.Equal(Regex.Unescape(expected), OutputText.CleanForOutput(Regex.Unescape(text)));

    [Theory]
    [InlineData(@"echo a\u000f\u001b\u0008b", 3)]
    [InlineData(@"eins\u2028zwei\u202e", 2)] // ersetzte Zeilentrenner zählen mit
    [InlineData(@"Zeile 1\r\nZeile 2\tmit Tab", 0)]
    [InlineData("", 0)]
    public void Zaehlt_was_die_Bereinigung_entfernt_oder_ersetzt(string text, int expected) =>
        Assert.Equal(expected, OutputText.CountControlChars(Regex.Unescape(text)));

    [Theory]
    [InlineData("Hallo Welt.")]
    [InlineData(@"Zeile 1\nZeile 2\r\nZeile 3\tmit Tab")]
    [InlineData(@"Größe 5\u00a0kg, Silben\u00adtrennung")] // geschütztes Leerzeichen, weiches Trennzeichen
    [InlineData(@"\ud83d\udc68\u200d\ud83d\udc69\u200d\ud83d\udc67")] // Emoji-Familie: Verbinder ohne Breite
    [InlineData(@"\u0645\u06cc\u200c\u062e\u0648\u0627\u0647\u0645")] // Persisch: Trenner ohne Breite
    [InlineData("")]
    public void Laesst_alles_andere_unveraendert(string escaped)
    {
        var text = Regex.Unescape(escaped);
        Assert.Same(text, OutputText.Clean(text)); // nichts zu tun: derselbe String
        Assert.Same(text, OutputText.CleanForOutput(text));
    }
}
