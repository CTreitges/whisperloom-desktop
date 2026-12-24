using System.Text.RegularExpressions;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.Core.Prompts;

/// <summary>
/// Prompt „Umschreiben nach Anweisung“ (WLD-P5b, <c>Prompts/desktop/&lt;de|en&gt;/rewrite.txt</c>; Parität gegen Android
/// <c>select/RewritePrompt.kt</c> per <c>tools/check_prompt_parity.py</c>). System-Prompt = die Regeln; Nutzer-Nachricht = die gesprochene Anweisung und die
/// Markierung als zwei abgegrenzte Datenblöcke. Anweisungen in der Markierung gelten als Material (Spotlighting):
/// Markierungs-Tags im Text werden entschärft, damit er seinen Block nicht schließen kann.
/// Die Stufe (<c>mode</c>) spielt keine Rolle; die Pipeline ruft den Builder mit <see cref="RefineMode.Prompt"/>, damit die
/// Regeln danach nichts am Ergebnis ändern (keine Füllwort-Liste, keine Groß-Schreibung).
/// </summary>
public sealed partial class RewritePrompt(string instruction) : IRefinePromptBuilder
{
    public const string InstructionTagDe = "anweisung";
    public const string SelectionTagDe = "auswahl";
    public const string InstructionTagEn = "instruction";
    public const string SelectionTagEn = "selection";

    public string Instruction { get; } = instruction;

    /// <summary>Auch mit Zufallsteil (V5): „&lt;auswahl-k3f9q…&gt;…&lt;/auswahl-k3f9q…&gt;“.</summary>
    [GeneratedRegex(@"\A\s*<((?:auswahl|selection)(?:-[a-z0-9]+)?)>\s*(.*?)\s*</\1>\s*\z", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex WrappedOutput();

    public string Build(RefineMode mode, bool german, bool smartFillers, bool paragraphs = true, bool isShort = false) =>
        PromptTemplates.Load(german ? "desktop.de" : "desktop.en", "rewrite");

    /// <summary>Anweisung und Markierung (<paramref name="raw"/>) als Datenblöcke.</summary>
    public string UserText(string raw, bool german)
    {
        var (instructionTag, selectionTag) = german ? (InstructionTagDe, SelectionTagDe) : (InstructionTagEn, SelectionTagEn);
        return $"{Block(instructionTag, Instruction)}\n\n{Block(selectionTag, raw)}";
    }

    /// <summary>Wie <see cref="UserText(string, bool)"/>, die Tags mit dem Zufallsteil der Anfrage (Vertrag V5).</summary>
    public string UserText(string raw, bool german, string boundary)
    {
        var (instructionTag, selectionTag) = german ? (InstructionTagDe, SelectionTagDe) : (InstructionTagEn, SelectionTagEn);
        return $"{PromptBoundary.Block(instructionTag, boundary, Instruction)}\n\n{PromptBoundary.Block(selectionTag, boundary, raw)}";
    }

    /// <summary>Entschärft alle Prompt-Marker in einem Text: „&lt;/auswahl&gt;“ → „‹/auswahl&gt;“ (<see cref="PromptMarkers"/>).</summary>
    public static string Neutralize(string text) => PromptMarkers.Neutralize(text);

    /// <summary>Hat das Modell das Ergebnis doch in einen Block-Tag gepackt, kommt er weg.</summary>
    public static string CleanOutput(string output)
    {
        var match = WrappedOutput().Match(output);
        return match.Success ? match.Groups[2].Value : output.Trim();
    }

    private static string Block(string tag, string text) => $"<{tag}>\n{Neutralize(text)}\n</{tag}>";
}
