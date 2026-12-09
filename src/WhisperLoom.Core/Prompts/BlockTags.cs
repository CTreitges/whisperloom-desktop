using System.Text.RegularExpressions;

namespace WhisperLoom.Core.Prompts;

/// <summary>
/// Entschärft Block-Markierungen im nicht vertrauenswürdigen Text: die spitzen Klammern eines Markers werden zu „‹…›“
/// („&lt;/diktat&gt;“ → „‹/diktat›“). Ersetzen statt Löschen: Löschen in einem Durchgang setzte aus
/// „&lt;/dik&lt;/diktat&gt;tat&gt;“ einen echten Marker zusammen. Welche Tags gelten, bestimmt das Muster des Prompts.
/// </summary>
internal static class BlockTags
{
    public static string Neutralize(Regex tags, string text) => tags.Replace(text, m => "‹" + m.Value[1..^1] + "›");
}
