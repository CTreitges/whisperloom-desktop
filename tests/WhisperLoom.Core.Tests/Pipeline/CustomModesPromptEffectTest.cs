using WhisperLoom.Core.Contracts;

namespace WhisperLoom.Core.Tests.Pipeline;

/// <summary>
/// PFLICHT:prompt-wirkung: je Beispiel echte Pipeline gegen den lokalen Fake. „vorher“ = was ohne die Änderung herauskam
/// (Schlüssel <c>instruct</c> bzw. <c>customActive</c> unbekannt → gespeicherte Stufe „Aus“: Rohtext mit Regeln, keine
/// Anfrage), „nachher“ = Anfrage mit Vorlage bzw. eigener Anweisung, Antwort des Fakes (typische Modell-Antwort mit
/// Vorrede bzw. Anführungszeichen) nach der Nacharbeit. Schreibt je Fall eine Zeile <c>- PW-&lt;n&gt; …</c> ins Testprotokoll.
/// </summary>
public sealed class CustomModesPromptEffectTest
{
    public static TheoryData<int, string, string, string, string, string, string> Cases => new()
    {
        { 1, "instruct", "de", "", "schreib ne kurze höfliche Absage an Herrn Maier für Freitag äh ich bin krank",
            "Hier ist der Text:\n\nSehr geehrter Herr Maier, leider muss ich unser Treffen am Freitag absagen, da ich krank bin. Viele Grüße",
            "Sehr geehrter Herr Maier, leider muss ich unser Treffen am Freitag absagen, da ich krank bin. Viele Grüße" },
        { 2, "instruct", "de", "", "mach mir ne Einkaufsliste mit Milch Brot und Eiern",
            "„- Milch\n- Brot\n- Eier“", "- Milch\n- Brot\n- Eier" },
        { 3, "instruct", "en", "", "write a two sentence thank you note to Anna for the flowers uh",
            "\"Dear Anna, thank you so much for the beautiful flowers. They made my day.\"",
            "Dear Anna, thank you so much for the beautiful flowers. They made my day." },
        { 4, "eigene", "de", "Schreib das als freundliche Kunden-E-Mail.", "äh sagen Sie dem Kunden dass die Lieferung sich um zwei Tage verschiebt",
            "Gerne, hier ist die E-Mail:\n\nSehr geehrte Damen und Herren,\n\nleider verschiebt sich Ihre Lieferung um zwei Tage. Wir bitten um Ihr Verständnis.\n\nFreundliche Grüße",
            "Sehr geehrte Damen und Herren,\n\nleider verschiebt sich Ihre Lieferung um zwei Tage. Wir bitten um Ihr Verständnis.\n\nFreundliche Grüße" },
        { 5, "eigene", "de", "Mach daraus eine Stichpunkt-Liste.", "also wir müssen das Angebot prüfen den Termin bestätigen und die Rechnung schicken",
            "- Angebot prüfen\n- Termin bestätigen\n- Rechnung schicken", "- Angebot prüfen\n- Termin bestätigen\n- Rechnung schicken" },
        { 6, "eigene", "de", "Übersetze ins Englische.", "das Meeting ist äh auf Donnerstag verschoben",
            "„The meeting has been moved to Thursday.“", "The meeting has been moved to Thursday." },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Example_before_and_after(int n, string kind, string language, string instruction, string spoken, string answer, string expected)
    {
        await using var f = new CustomModesFake { Spoken = spoken, Answer = () => answer };
        f.H.Settings.Language = language;
        f.H.Settings.Refine.Stage = "off";

        var before = (await f.DictateAsync()).Result.Text.Trim();
        Assert.Empty(f.Chats);

        if (kind == "instruct")
        {
            f.H.Settings.Refine.Stage = "instruct";
            f.H.Settings.Refine.PromptEnabled = true;
        }
        else
        {
            f.Activate("pw-" + n, instruction);
        }
        var after = (await f.DictateAsync()).Result;

        var chat = Assert.Single(f.Chats);
        if (kind == "instruct")
        {
            Assert.Contains("<anweisung>", CustomModesFake.System(chat), StringComparison.Ordinal);
            Assert.Equal($"<anweisung>\n{spoken}\n</anweisung>", CustomModesFake.User(chat));
        }
        else
        {
            Assert.Contains($"\n{instruction}\n</anweisung>", CustomModesFake.System(chat), StringComparison.Ordinal);
        }
        Assert.Equal(RefineMode.Instruct, after.Refinement.Mode);
        Assert.Equal(expected, after.Text.Trim());

        var label = kind == "instruct" ? "instruct" : $"eigene (Anweisung „{instruction}“)";
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"- PW-{n} {(kind == "instruct" ? "instruct" : "eigene")} — Eingabe: {Line(spoken)} [{language}; {label}] — vorher: {Line(before)} — nachher: {Line(after.Text.Trim())}");
    }

    private static string Line(string text) => text.Replace("\n", " ⏎ ", StringComparison.Ordinal);
}
