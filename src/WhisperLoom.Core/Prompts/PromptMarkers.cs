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
/// </summary>
public static class PromptMarkers
{
    private static readonly string[] Names = ["diktat", "dictation", "auswahl", "selection", "anweisung", "instruction", "auftrag", "task"];

    /// <summary>Leerraum und unsichtbare Format-Zeichen (U+00AD gehört zu Cf).</summary>
    private const string Gap = @"[\s\p{Cf}]*";

    private static readonly Regex MarkerStart = new(
        "[<\uFF1C\uFE64](?=" + Gap + @"(?:[/\\]" + Gap + ")*"
        + "(?:" + string.Join("|", Names.Select(n => string.Join(@"\p{Cf}*", n.ToCharArray()))) + ")"
        + @"(?!\p{Cf}*[\p{L}\p{Nd}_]))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string Neutralize(string text) => MarkerStart.Replace(text, "‹");
}
