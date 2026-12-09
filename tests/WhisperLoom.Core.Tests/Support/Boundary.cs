using System.Text.RegularExpressions;

namespace WhisperLoom.Core.Tests.Support;

/// <summary>
/// Zufalls-Begrenzer (Vertrag V5) für Tests, die den gesendeten Prompt wörtlich vergleichen: <see cref="Strip(string)"/>
/// nimmt den Zufallsteil aus allen Tags und prüft dabei, dass eine Anfrage nur EINEN Zufallsteil nutzt.
/// </summary>
public static partial class Boundary
{
    [GeneratedRegex("<(/?)(diktat|dictation|auswahl|selection|anweisung|instruction|auftrag|task)-([a-z0-9]{10,})>")]
    private static partial Regex Suffixed();

    public static string Strip(string text) => Strip(text, out _);

    /// <summary>Tags ohne Zufallsteil; <paramref name="boundary"/> = der gemeinsame Zufallsteil (null, wenn keiner).</summary>
    public static string Strip(string text, out string? boundary)
    {
        var found = Suffixed().Matches(text).Select(m => m.Groups[3].Value).Distinct().ToList();
        Assert.True(found.Count <= 1, $"mehrere Zufallsteile in einer Nachricht: {string.Join(", ", found)}");
        boundary = found.SingleOrDefault();
        return Suffixed().Replace(text, m => $"<{m.Groups[1].Value}{m.Groups[2].Value}>");
    }

    /// <summary>
    /// Vertragsform V5a: der gemeinsame Zufallsteil überall (Tags und Begrenzer-Satz) als „{b}“, wie die Android-Tests
    /// mit <c>boundary = "{b}"</c> vergleichen.
    /// </summary>
    public static (string System, string User) Placeholder((string System, string User) messages)
    {
        Strip(messages);
        Strip(messages.System, out var a);
        Strip(messages.User, out var b);
        var boundary = a ?? b;
        return boundary is null
            ? messages
            : (messages.System.Replace(boundary, "{b}", StringComparison.Ordinal), messages.User.Replace(boundary, "{b}", StringComparison.Ordinal));
    }

    /// <summary>System und Nutzer-Nachricht ohne Zufallsteil; beide nutzen denselben.</summary>
    public static (string System, string User) Strip((string System, string User) messages)
    {
        var system = Strip(messages.System, out var a);
        var user = Strip(messages.User, out var b);
        Assert.True(a is null || b is null || a == b, $"System und Nutzer-Nachricht mit verschiedenen Zufallsteilen: {a} / {b}");
        return (system, user);
    }
}
