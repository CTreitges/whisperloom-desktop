using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Prompts;

namespace WhisperLoom.Core.Tests.Prompts;

/// <summary>
/// EXTRA-REWRITE: Die Umschreiben-Anweisung ist zeichengleich mit dem Android-Vertragstext (V5a).
/// Quelle der Kopien unter <c>Resources/</c>: Android <c>feat/wa-select</c> Kopf 5b06a9f (PR #63),
/// <c>app/src/test/resources/contract-rewrite-de.txt</c> sha256 9aa43f730c91e0113fd96e404837243e7dbe7a2e40749b1e741244c5f6fa6b09,
/// <c>contract-rewrite-en.txt</c> sha256 b67edbe9cfb18d6d98861d271e4853e92b2c1d22b0e2230d48c93d6b3792aafc.
/// Android schreibt den Begrenzer dort als <c>{b}</c>; der Test setzt einen festen Begrenzer auf beiden Seiten ein.
/// </summary>
public sealed class ExtraRewriteContractTest
{
    private const string FixedBoundary = "k3f9qa7m2x0p";

    [Theory]
    [InlineData(true, "de")]
    [InlineData(false, "en")]
    public void Built_system_prompt_equals_android_contract(bool german, string lang)
    {
        IRefinePromptBuilder builder = new RewritePrompt("mach es kürzer");

        var system = builder.Build(RefineMode.Prompt, german, smartFillers: false, paragraphs: true, isShort: false, FixedBoundary);

        Assert.Equal(Contract(lang).Replace("{b}", FixedBoundary, StringComparison.Ordinal), system);
    }

    [Fact]
    public void Contract_copies_are_the_android_texts()
    {
        // Schutz gegen versehentliches Ändern der Kopie: Anfang und Ende wie Android 5b06a9f.
        Assert.StartsWith("Du schreibst einen markierten Text nach einer gesprochenen Anweisung um.", Contract("de"));
        Assert.EndsWith("ohne die Markierungen <auswahl-{b}> und <anweisung-{b}>.", Contract("de"));
        Assert.StartsWith("You rewrite a selected text according to a spoken instruction.", Contract("en"));
        Assert.EndsWith("without the tags <selection-{b}> and <instruction-{b}>.", Contract("en"));
    }

    private static string Contract(string lang) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Resources", $"contract-rewrite-{lang}.txt"))
            .ReplaceLineEndings("\n");
}
