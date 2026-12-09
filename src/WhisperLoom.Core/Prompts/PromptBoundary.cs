using System.Security.Cryptography;

namespace WhisperLoom.Core.Prompts;

/// <summary>
/// Zufalls-Begrenzer je Anfrage (Vertrag V5 in contract-slots.md): Alle Marker-Tags einer Anfrage heißen
/// <c>&lt;diktat-&lt;zufall&gt;&gt;</c> usw. Fremder Text kennt den Zufallsteil nicht und kann den Block deshalb nicht
/// schließen. <see cref="PromptMarkers"/> (V4) bleibt als zweite Schicht.
/// Die Vorlagen-Dateien nennen den Begrenzer selbst (Wortlaut V5a aus Android): <see cref="Placeholder"/> steht dort, wo
/// Kotlin <c>$b</c> schreibt; <see cref="InTemplate"/> setzt den Zufallsteil der Anfrage ein.
/// </summary>
public static class PromptBoundary
{
    /// <summary>Länge des Zufallsteils (Vertrag: mindestens 10; Android nutzt 12).</summary>
    public const int Length = 12;

    /// <summary>Platzhalter für den Zufallsteil in den Vorlagen (<c>&lt;diktat-{{b}}&gt;</c>, „{{b}}“).</summary>
    public const string Placeholder = "{{b}}";

    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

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

    /// <summary>Vorlage mit dem Zufallsteil der Anfrage an jeder Stelle von <see cref="Placeholder"/>.</summary>
    public static string InTemplate(string template, string boundary) =>
        template.Replace(Placeholder, boundary, StringComparison.Ordinal);
}
