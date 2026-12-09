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

    [GeneratedRegex(@"<\s*/?\s*(?:anweisung|instruction|auftrag|task|diktat|dictation)\b[^<>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTag();

    /// <summary>System-Prompt und Nutzer-Nachricht für <see cref="RefineMode.Instruct"/> (mit oder ohne eigenen Modus).</summary>
    public static (string System, string User) Messages(string raw, bool german, Refinement refinement)
    {
        var lang = german ? "de" : "en";
        if (refinement.Custom is not { } custom)
        {
            return (PromptTemplates.Load(lang, "instruct"), Block(InstructionTagDe, raw));
        }
        var (taskTag, dictationTag) = german ? (TaskTagDe, DictationTagDe) : (TaskTagEn, DictationTagEn);
        // Die Vorlage enthält den leeren Block „<auftrag>\n</auftrag>“; die Anweisung kommt dazwischen (Kotlin
        // "<auftrag>\n${instruction.trim()}\n</auftrag>").
        var emptyBlock = $"<{taskTag}>\n</{taskTag}>";
        var system = PromptTemplates.Render(lang, "custom", p: false)
            .Replace(emptyBlock, Block(taskTag, custom.Instruction.Trim()), StringComparison.Ordinal);
        return (system, Block(dictationTag, raw));
    }

    /// <summary>Entschärft die Block-Tags beider Sprachen: „&lt;diktat&gt;“ → „‹diktat›“.</summary>
    public static string Neutralize(string text) => BlockTag().Replace(text, m => "‹" + m.Value[1..^1] + "›");

    private static string Block(string tag, string text) => $"<{tag}>\n{Neutralize(text)}\n</{tag}>";
}
