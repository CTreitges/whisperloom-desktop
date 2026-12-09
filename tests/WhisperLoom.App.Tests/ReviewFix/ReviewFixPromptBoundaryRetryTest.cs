using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Prompts;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// WD-FIXES Runde 3, Vertrag V5, Pflicht-Test 3: Steht der Zufallsteil im fremden Text (Diktat, Markierung, gesprochene
/// Anweisung, Anweisung des eigenen Modus) — auch in Großbuchstaben —, wird ein neuer erzeugt. Mit eingespeistem
/// Generator über <see cref="TextRefiner.Messages"/>, alle Wege. Braucht die V5-API (Generator-Parameter); der Rot-Lauf
/// ohne V5 endet deshalb mit einem Übersetzungsfehler (result.md, „Rot-Lauf“).
/// </summary>
public sealed class ReviewFixPromptBoundaryRetryTest
{
    private const string First = "aaaa1111bbbb";
    private const string Second = "cccc2222dddd";

    public static TheoryData<string, bool, string> Cases()
    {
        var data = new TheoryData<string, bool, string>();
        foreach (var way in new[] { "polish", "readable", "beautify", "summarize", "prompt", "instruct", "custom", "rewrite" })
        {
            foreach (var german in new[] { true, false })
            {
                data.Add(way, german, "raw");
                data.Add(way, german, "raw-upper");
            }
        }
        foreach (var german in new[] { true, false })
        {
            data.Add("custom", german, "custom-instruction");
            data.Add("rewrite", german, "spoken-instruction");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void V5_boundary_found_in_foreign_text_forces_a_new_one(string way, bool german, string where)
    {
        var calls = 0;
        string Next() => ++calls == 1 ? First : Second;
        var hit = where == "raw-upper" ? First.ToUpperInvariant() : First;
        var raw = where.StartsWith("raw", StringComparison.Ordinal) ? $"Text mit {hit} drin" : "Text ohne";
        var instruction = where.EndsWith("instruction", StringComparison.Ordinal) ? $"Mach {hit} kurz." : "Mach es kurz.";

        var (system, user) = Send(way, german, raw, instruction, Next);

        Assert.Equal(2, calls);
        Assert.Equal(Second, ReviewFixPromptBoundaryTest.BoundaryOf(user));
        Assert.Contains("-" + Second + ">", system, StringComparison.Ordinal);
        Assert.DoesNotContain("-" + First + ">", system + user, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("polish")]
    [InlineData("instruct")]
    [InlineData("custom")]
    [InlineData("rewrite")]
    public void V5_without_a_hit_the_first_boundary_is_used(string way)
    {
        var calls = 0;
        string Next() => ++calls == 1 ? First : Second;

        var (_, user) = Send(way, german: true, "Text ohne", "Mach es kurz.", Next);

        Assert.Equal(1, calls);
        Assert.Equal(First, ReviewFixPromptBoundaryTest.BoundaryOf(user));
    }

    private static (string System, string User) Send(string way, bool german, string raw, string instruction, Func<string> random)
    {
        var language = german ? "de" : "en";
        return way switch
        {
            "instruct" => TextRefiner.Messages(new RefinePrompt(), raw, language, new Refinement(RefineMode.Instruct), random),
            "custom" => TextRefiner.Messages(new RefinePrompt(), raw, language,
                Refinement.ForCustom(new CustomMode { Id = "kurz", Name = "Kurz", Instruction = instruction }), random),
            "rewrite" => TextRefiner.Messages(new RewritePrompt(instruction), raw, language, new Refinement(RefineMode.Prompt), random),
            _ => TextRefiner.Messages(new RefinePrompt(), raw, language, new Refinement(RefineModes.FromKey(way)), random),
        };
    }
}
