using System.Text.RegularExpressions;

namespace WhisperLoom.Core.Prompts;

/// <summary>
/// Eine Entschärfung für alle Prompt-Rahmen (<see cref="RefinePrompt.UserText"/>, <see cref="InstructPrompt"/>,
/// <see cref="RewritePrompt"/>): jedes „&lt;“, dem nach optionalen Leerzeichen und optionalem „/“ ein Marker-Name folgt,
/// wird „‹“ — auch ohne zugehöriges „&gt;“. So schließt fremder Text keinen Block und öffnet keinen neuen, auch nicht mit
/// Attributen wie <c>&lt;/auswahl a="&lt;"&gt;</c> oder offen am Zeilenende. Ersetzen statt Löschen: Löschen setzte aus
/// „&lt;/dik&lt;/diktat&gt;tat&gt;“ einen echten Marker zusammen. Marker = alle Tags der Desktop-Rahmen; dass dadurch auch
/// „&lt;Auftrag 4711&gt;“ zu „‹Auftrag 4711&gt;“ wird, ist gewollt (WD-FIXES X-1).
/// </summary>
public static partial class PromptMarkers
{
    [GeneratedRegex(@"<(?=\s*/?\s*(?:diktat|dictation|auswahl|selection|anweisung|instruction|auftrag|task)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex MarkerStart();

    public static string Neutralize(string text) => MarkerStart().Replace(text, "‹");
}
