using System.Text.RegularExpressions;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.Core.Prompts;

/// <summary>
/// Nachrichten für „Nach Anweisung“ und eigene Modi (Vertrag <c>contract-slots.md</c>, Konzept §3 und §5).
/// <list type="bullet">
/// <item>„Nach Anweisung“: System = Vorlage <c>Prompts/&lt;lang&gt;/instruct.txt</c> (wörtlich aus dem Vertrag); das Diktat
/// ist die Anweisung und steht in beiden Sprachen zwischen <c>&lt;anweisung&gt;</c>-Tags (so nennt es die Vorlage).</item>
/// <item>Eigener Modus: System = Rahmen <c>Prompts/&lt;lang&gt;/custom.txt</c> (wortgleich Android
/// <c>RefinePrompt.custom</c>) mit der Anweisung des Modus im Block <c>&lt;auftrag&gt;</c>/<c>&lt;task&gt;</c>
/// (vertrauenswürdig); das Diktat ist Material und steht getrennt in der Nutzer-Nachricht (nicht vertrauenswürdig,
/// Spotlighting wie bei „Prompt“).</item>
/// </list>
/// Block-Tags im Text werden entschärft, damit er seinen Block nicht schließen kann.
/// </summary>
public static partial class InstructPrompt
{
    public const string InstructionTagDe = "anweisung";
    public const string TaskTagDe = "auftrag";
    public const string TaskTagEn = "task";
    public const string DictationTagDe = "diktat";
    public const string DictationTagEn = "dictation";

    /// <summary>Marke für den Auftrags-Block in <c>custom.txt</c>.</summary>
    private const string TaskSlot = "{{TASK}}";

    /// <summary>System-Prompt und Nutzer-Nachricht für <see cref="RefineMode.Instruct"/> (mit oder ohne eigenen Modus).</summary>
    /// <remarks>
    /// Vertrag V5: alle Tags tragen einen neuen Zufallsteil (<see cref="PromptBoundary"/>), der weder im Diktat noch in der
    /// Anweisung des Modus vorkommt; <paramref name="random"/> ersetzt den Generator nur in Tests.
    /// </remarks>
    public static (string System, string User) Messages(string raw, bool german, Refinement refinement, Func<string>? random = null)
    {
        var lang = german ? "de" : "en";
        var boundary = PromptBoundary.Create(random, raw, refinement.Custom?.Instruction);
        if (refinement.Custom is not { } custom)
        {
            return (PromptBoundary.InTemplate(PromptTemplates.Load(lang, "instruct"), boundary),
                PromptBoundary.Block(InstructionTagDe, boundary, raw));
        }
        var (taskTag, dictationTag) = german ? (TaskTagDe, DictationTagDe) : (TaskTagEn, DictationTagEn);
        // Die Vorlage hat an der Stelle des Auftrags-Blocks die Marke {{TASK}} (Kotlin
        // "PromptMarkers.wrap(TAG_TASK_DE, b, instruction.trim())"). Erst den Begrenzer der Vorlage, dann den Block einsetzen.
        var system = PromptBoundary.InTemplate(PromptTemplates.Render(lang, "custom", p: false), boundary)
            .Replace(TaskSlot, PromptBoundary.Block(taskTag, boundary, custom.Instruction.Trim()), StringComparison.Ordinal);
        return (system, PromptBoundary.Block(dictationTag, boundary, raw));
    }

    /// <summary>Entschärft alle Prompt-Marker: „&lt;diktat&gt;“ → „‹diktat&gt;“ (<see cref="PromptMarkers"/>).</summary>
    public static string Neutralize(string text) => PromptMarkers.Neutralize(text);
}
