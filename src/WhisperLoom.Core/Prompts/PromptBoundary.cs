using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WhisperLoom.Core.Prompts;

/// <summary>
/// Zufalls-Begrenzer je Anfrage (Vertrag V5 in contract-slots.md): Alle Marker-Tags einer Anfrage heißen
/// <c>&lt;diktat-&lt;zufall&gt;&gt;</c> usw. Fremder Text kennt den Zufallsteil nicht und kann den Block deshalb nicht
/// schließen. <see cref="PromptMarkers"/> (V4) bleibt als zweite Schicht.
/// Bis V5a (Vorlagen-Wortlaut aus Android) bleiben die Vorlagen-Dateien unverändert; <see cref="InTemplate"/> setzt den
/// Zufallsteil beim Bauen in ihre Tag-Namen ein (Platzhalter-Stufe).
/// </summary>
public static partial class PromptBoundary
{
    /// <summary>Länge des Zufallsteils (Vertrag: mindestens 10).</summary>
    public const int Length = 12;

    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>Die Marker-Namen aus V4, die eine Vorlage nutzen kann.</summary>
    [GeneratedRegex("<(/?)(diktat|dictation|auswahl|selection|anweisung|instruction|auftrag|task)>")]
    private static partial Regex TemplateTag();

    /// <summary>Neuer Zufallsteil aus dem kryptografischen Generator, <c>[a-z0-9]</c>.</summary>
    public static string Random() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>
    /// Zufallsteil für eine Anfrage: neu erzeugt, solange einer der fremden Texte ihn enthält (Groß/klein egal).
    /// <paramref name="next"/> ersetzt den Generator nur in Tests.
    /// </summary>
    public static string Create(Func<string>? next, params string?[] foreign)
    {
        next ??= Random;
        while (true)
        {
            var boundary = next();
            if (!foreign.Any(text => text?.Contains(boundary, StringComparison.OrdinalIgnoreCase) == true))
            {
                return boundary;
            }
        }
    }

    /// <summary>Tag-Name mit Zufallsteil: „diktat“ → „diktat-k3f9q…“.</summary>
    public static string Tag(string name, string boundary) => $"{name}-{boundary}";

    /// <summary>Fremder Text als Block mit Zufallsteil, Marker darin entschärft (V4).</summary>
    public static string Block(string name, string boundary, string text)
    {
        var tag = Tag(name, boundary);
        return $"<{tag}>\n{PromptMarkers.Neutralize(text)}\n</{tag}>";
    }

    /// <summary>Platzhalter-Stufe bis V5a: „&lt;diktat&gt;“ und „&lt;/diktat&gt;“ einer Vorlage bekommen den Zufallsteil.</summary>
    public static string InTemplate(string template, string boundary) =>
        TemplateTag().Replace(template, m => $"<{m.Groups[1].Value}{Tag(m.Groups[2].Value, boundary)}>");
}
