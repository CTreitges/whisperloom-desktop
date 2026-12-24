using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Security;

/// <summary>WL-CLISAFE (C): Namen aus einer fremden Datei in Vorschau und Warnungen, auch in der Oberfläche.</summary>
public sealed class ShownIdTest
{
    [Theory]
    [InlineData("a\u2028b\u2029c", "a b c")] // Zeilen- und Absatztrenner
    [InlineData("a\r\nb\tc\u0085d", "a b c d")] // Leerraum am Stück: ein Leerzeichen
    [InlineData("gnp\u202eexe.\u202c\u2066x\u2069", "gnpexe.x")] // Bidi
    [InlineData("\ufeffpass\u200bwort\u00ad\u2060", "passwort")] // ohne Breite
    [InlineData("x\u001b[8m\u0007\u009b\u007f", "x[8m")]
    [InlineData("\U000e0041x", "x")] // Tag-Zeichen
    [InlineData("\u2028\n", "")]
    public void Hidden_characters_are_removed(string id, string shown) => Assert.Equal(shown, SyncImport.ShownId(id));

    [Theory]
    [InlineData("Größe ÄÖÜ äöü ß „Text“ – … ← • §€ 日本語 👍🏽")]
    [InlineData("e-mail_2 (alt): 50 %, a/b & <c>!")]
    public void Normal_text_stays_readable(string id) => Assert.Equal(id, SyncImport.ShownId(id));

    [Fact]
    public void Length_is_still_limited_without_splitting_a_pair()
    {
        Assert.Equal(new string('a', 64) + "…", SyncImport.ShownId("\u202e" + new string('a', 65)));
        Assert.Equal(new string('a', 63) + "…", SyncImport.ShownId(new string('a', 63) + "👍b"));
    }
}
