using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;

namespace WhisperLoom.App.Tests.Help;

/// <summary>
/// Hilfe- und Tour-Texte nennen die Bezeichnungen, die die Oberfläche zeigt (Gesamt-Review W14, Todo 01a25be9): Knopf
/// „Server oder Anbieter hinzufügen …“, englische Modi-Namen, „Nach Anweisung“ unter Linux, Tour-Schritt „tray“ auch unter
/// Linux, keine Leichen im Katalog.
/// </summary>
public sealed class HelpTextsMatchUiTest
{
    private static T InLanguage<T>(string language, Func<T> read)
    {
        var before = Loc.Instance.Language;
        Loc.Instance.SetLanguage(language);
        try
        {
            return read();
        }
        finally
        {
            Loc.Instance.SetLanguage(before); // andere Tests erwarten ihre Sprache
        }
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public void Providers_help_names_the_add_connection_button(string language)
    {
        var (body, labels) = InLanguage(language, () => (Loc.Instance["Help_providers_Body"],
            new[] { Loc.Instance["Nav_AddConnection"], Loc.Instance["Nav_AddWithKey"], Loc.Instance["Nav_AddOwnServer"], Loc.Instance["Nav_AddLocal"] }));

        foreach (var label in labels)
        {
            Assert.Contains(label, body);
        }
        Assert.DoesNotContain("→ Anbieter hinzufügen", body);
        Assert.DoesNotContain("→ Add provider", body);
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public void Modes_help_uses_the_names_of_the_modes_page(string language)
    {
        var (text, names) = InLanguage(language, () => (
            string.Join("\n", Loc.Instance["Help_modes_Body"], Loc.Instance["HelpShot_modes_1"], Loc.Instance["HelpShot_modes_2"]),
            new[] { Loc.Instance["Modes_SlotsGroup"], Loc.Instance["Modes_ResetSlots"], Loc.Instance["Modes_CustomGroup"], Loc.Instance["Modes_Own"] }));

        foreach (var name in names)
        {
            Assert.Contains(name, text);
        }
        Assert.DoesNotContain("Own modes", text);
        Assert.DoesNotContain("Visible places", text);
        Assert.DoesNotContain("“Restore default”", text);
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public void Selection_help_explains_instruction_and_its_unlock_on_linux(string language)
    {
        var (body, instruct) = InLanguage(language, () => (Loc.Instance["Help_selection_Body"], Loc.Instance["Stage_instruct"]));
        var start = body.IndexOf("## Linux", StringComparison.Ordinal);
        Assert.True(start >= 0, "Abschnitt „## Linux“ fehlt");
        var linux = body[start..];

        Assert.Contains(instruct, linux);
        Assert.Contains("toggle", linux);
        Assert.Contains("Prompt", linux); // freigeschaltet über den Schalter für „Prompt“
    }

    [AvaloniaTheory]
    [InlineData("de", "Uhr", "Pfeil")]
    [InlineData("en", "clock", "arrow")]
    public void Tray_tour_step_names_windows_places_only_as_windows(string language, string clock, string arrow)
    {
        // Der Schritt „tray“ läuft auch unter Linux (TourCatalog, WindowsOnly = false).
        var texts = InLanguage(language, () => new[] { Loc.Instance["Tour_tray_Text"], Loc.Instance["Tour_tray_1"], Loc.Instance["Tour_tray_2"] });

        foreach (var text in texts.Where(t => t.Contains(clock, StringComparison.Ordinal) || t.Contains(arrow, StringComparison.Ordinal)))
        {
            Assert.Contains("Windows", text);
        }
    }

    [AvaloniaTheory]
    [InlineData("Modes_LockedHint")] // doppelt zu Nav_ModesLockedHint
    [InlineData("Modes_GoToText")]
    [InlineData("Providers_Add")] // seit WD-MENU nur noch Nav_AddConnection
    public void Unused_strings_are_gone(string key)
    {
        foreach (var language in new[] { "de", "en" })
        {
            Assert.Equal($"!{key}!", InLanguage(language, () => Loc.Instance[key]));
        }
    }

    [Fact]
    public void Linux_shortcuts_doc_speaks_of_modes_and_offers_instruction()
    {
        var doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "linux-shortcuts.md"));

        Assert.DoesNotContain("Stufe", doc);
        Assert.DoesNotContain("stage picker", doc);
        Assert.DoesNotContain("„Nach Anweisung umschreiben“ und direktes Ersetzen", doc);
        Assert.Contains("„Nach Anweisung“", doc);
        Assert.Contains("“By instruction”", doc);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WhisperLoom.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repo-Wurzel nicht gefunden");
    }
}
