using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WhisperLoom.Core.Prompts;

/// <summary>
/// Eine Entschärfung für alle Prompt-Rahmen (<see cref="RefinePrompt.UserText"/>, <see cref="InstructPrompt"/>,
/// <see cref="RewritePrompt"/>): jedes „&lt;“, dem nach optionalen Leerzeichen und optionalem „/“ ein Marker-Name folgt,
/// wird „‹“ — auch ohne zugehöriges „&gt;“. So schließt fremder Text keinen Block und öffnet keinen neuen, auch nicht mit
/// Attributen wie <c>&lt;/auswahl a="&lt;"&gt;</c> oder offen am Zeilenende. Ersetzen statt Löschen: Löschen setzte aus
/// „&lt;/dik&lt;/diktat&gt;tat&gt;“ einen echten Marker zusammen. Marker = alle Tags der Desktop-Rahmen; dass dadurch auch
/// „&lt;Auftrag 4711&gt;“ zu „‹Auftrag 4711&gt;“ wird, ist gewollt (WD-FIXES X-1).
/// Härtung (WD-FIXES G4, Vertrag V4 in contract-slots.md): öffnend zählen „&lt;“, „＜“ (U+FF1C) und „﹤“ (U+FE64);
/// Leerraum und unsichtbare Format-Zeichen (Kategorie Cf, z. B. U+200B, U+200D, U+2060, U+FEFF, U+00AD) vor und in den
/// Buchstaben des Namens zählen nicht, ebenso beliebig viele „/“ oder „\“. Nach dem Namen gilt eine Wortgrenze (Cf
/// übersprungen). Ersetzt wird nur das öffnende Zeichen; „List&lt;Task&gt;“ wird bewusst „List‹Task&gt;“.
/// Runde 2 (WD-FIXES K1, R1): Cf gilt für alle Codepoints, auch außerhalb der BMP (Tag-Zeichen U+E0000–E007F u. a., in
/// UTF-16 Surrogatpaare, die <c>\p{Cf}</c> nicht trifft). Groß/klein ohne Kultur über feste Zeichenklassen, dabei auch
/// „İ“/„ı“ (U+0130/U+0131) für i, Kelvin-Zeichen (U+212A) für k und langes s (U+017F) für s.
/// </summary>
public static class PromptMarkers
{
    private static readonly string[] Names = ["diktat", "dictation", "auswahl", "selection", "anweisung", "instruction", "auftrag", "task"];

    /// <summary>Ein Format-Zeichen (Cf): BMP über <c>\p{Cf}</c> (U+00AD gehört dazu), sonst als Surrogatpaar.</summary>
    private static readonly string Format = BuildFormat();

    private static readonly string Gap = @"(?:\s|" + Format + ")*";

    private static readonly Regex MarkerStart = new(
        "[<＜﹤](?=" + Gap + @"(?:[/\\]" + Gap + ")*"
        + "(?:" + string.Join("|", Names.Select(n => string.Join(Format + "*", n.Select(Letter)))) + ")"
        + "(?!" + Format + @"*[\p{L}\p{Nd}_]))",
        RegexOptions.Compiled);

    public static string Neutralize(string text) => MarkerStart.Replace(text, "‹");

    /// <summary>Buchstabe des Namens, groß und klein, ohne Kultur (R1).</summary>
    private static string Letter(char c) => c switch
    {
        'i' => "[iIİı]",
        'k' => "[kKK]",
        's' => "[sSſ]",
        _ => "[" + c + char.ToUpperInvariant(c) + "]",
    };

    /// <summary>
    /// <c>(?:\p{Cf}|\uD834[\uDD73-\uDD7A]|…)</c>: Die .NET-Regex prüft Kategorien je UTF-16-Einheit, ein Surrogat hat Cs.
    /// Die Paare werden aus den Unicode-Daten der Laufzeit abgeleitet, je hohem Surrogat eine Klasse der niedrigen (K1).
    /// </summary>
    private static string BuildFormat()
    {
        var byHigh = new SortedDictionary<char, List<char>>();
        for (var cp = 0x10000; cp <= 0x10FFFF; cp++)
        {
            if (Rune.GetUnicodeCategory(new Rune(cp)) != UnicodeCategory.Format)
            {
                continue;
            }
            var pair = char.ConvertFromUtf32(cp);
            if (!byHigh.TryGetValue(pair[0], out var lows))
            {
                byHigh[pair[0]] = lows = [];
            }
            lows.Add(pair[1]);
        }
        var sb = new StringBuilder(@"(?:\p{Cf}");
        foreach (var (high, lows) in byHigh)
        {
            sb.Append('|').Append(Escape(high)).Append('[');
            for (var i = 0; i < lows.Count; i++)
            {
                var start = i;
                while (i + 1 < lows.Count && lows[i + 1] == lows[i] + 1)
                {
                    i++;
                }
                sb.Append(Escape(lows[start]));
                if (i > start)
                {
                    sb.Append('-').Append(Escape(lows[i]));
                }
            }
            sb.Append(']');
        }
        return sb.Append(')').ToString();
    }

    private static string Escape(char c) => @"\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture);
}
