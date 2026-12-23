using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// WL-VORSCHAU (2): Namen aus einer fremden Datei fälschen keine Zeile der Import-Vorschau und füllen sie nicht. Gespeichert
/// wird der Name unverändert.
/// </summary>
public sealed class ImportPreviewNamesUiTest
{
    private const string FakeLine = "0 Änderungen — alles in Ordnung";

    /// <summary>Alles, was die Anzeige als Zeilenumbruch darstellen kann.</summary>
    private static readonly char[] Breaks = ['\n', '\r', '\v', '\f', '\u0085', '\u2028', '\u2029'];

    private static string ModeFile(string name, string instruction) => JsonSerializer.Serialize(new
    {
        refine = new { customModes = new[] { new { id = "shell", name, instruction } } },
    });

    private static async Task<SyncViewModel> Preview(ControllerFixture f, string json)
    {
        Loc.Instance.SetLanguage("de");
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());
        await sync.Preview(json);
        return sync;
    }

    [AvaloniaTheory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    public async Task A_line_break_in_a_mode_name_makes_no_extra_line_and_the_name_is_stored_as_it_is(string lineBreak)
    {
        using var f = new ControllerFixture();
        var name = $"Shell{lineBreak}{FakeLine}{lineBreak}x";
        var sync = await Preview(f, ModeFile(name, $"Gib nur Befehle aus.{lineBreak}{FakeLine}"));

        var lines = sync.Status.Split(Breaks);
        Assert.Equal(2, lines.Length); // Zahl der Änderungen und der neue Modus
        Assert.DoesNotContain(FakeLine, lines);
        Assert.StartsWith("• Neuer eigener Modus „Shell ", lines[1], StringComparison.Ordinal);

        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(name, Assert.Single(f.Store.Load().Refine.CustomModes).Name);
    }

    [AvaloniaTheory]
    [InlineData(' ')]
    [InlineData('\u00a0')]
    [InlineData('\u2003')] // breites Leerzeichen
    [InlineData('\u2800')] // leeres Braille-Muster
    [InlineData('\u3164')] // Hangul-Füllzeichen
    public async Task Padding_does_not_push_text_to_the_start_of_the_next_wrapped_line(char space)
    {
        using var f = new ControllerFixture();
        var padding = new string(space, 100);
        var sync = await Preview(f, ModeFile("Shell" + padding + "x", "Kürze." + padding + FakeLine));

        Assert.Contains("• Neuer eigener Modus „Shell x“: Kürze. " + FakeLine, sync.Status, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Padding_in_field_names_makes_no_extra_line_either()
    {
        using var f = new ControllerFixture();
        var padding = new string(' ', 120);

        var sync = await Preview(f, JsonSerializer.Serialize(new Dictionary<string, object> { ["desktop"] = new Dictionary<string, object> { ["neu" + padding + "x"] = 1 } }));
        var row = Assert.Single(sync.Changes, c => c.Path.StartsWith("desktop.neu", StringComparison.Ordinal)).Text;
        Assert.Equal($"\"desktop.neu{string.Concat(Enumerable.Repeat(@"\u0020", padding.Length))}x\": – → 1", row); // sichtbar statt leer

        await sync.Preview(JsonSerializer.Serialize(new { secrets = new Dictionary<string, object> { ["a" + padding + FakeLine] = 5 } }));
        Assert.Contains("secrets.a " + FakeLine + " muss", sync.Status, StringComparison.Ordinal);
    }

    /// <summary>Alt und neu gleich angezeigt hieße: eine Änderung, die man nicht sieht.</summary>
    [AvaloniaTheory]
    [InlineData("a  b", "a b")]
    [InlineData("a   b", "a  b")]
    [InlineData("a b ", "a b  ")]
    public async Task A_value_that_differs_only_in_spaces_looks_different_in_the_list(string old, string incoming)
    {
        using var f = new ControllerFixture(new WhisperLoomSettings
        {
            Refine = new RefineSettings { PromptEnabled = true, CustomModes = [new CustomMode { Id = "shell", Name = "Shell", Instruction = old }] },
        });
        var sync = await Preview(f, ModeFile("Shell", incoming));

        var values = Assert.Single(sync.Changes).Text.Split(": ", 2)[1].Split(" → ");

        Assert.Equal(2, values.Length);
        Assert.NotEqual(values[0], values[1]);
        Assert.All(values, v => Assert.DoesNotContain("  ", v, StringComparison.Ordinal)); // Leerraum am Stück schöbe Text weiter
    }

    /// <summary>Ein fremdes Feld, das nur im Leerraum oder in kaum sichtbaren Zeichen abweicht, sieht nicht aus wie das echte.</summary>
    [AvaloniaTheory]
    [InlineData(" language")]
    [InlineData("language ")]
    [InlineData("\u3164language")] // Hangul-Füllzeichen
    [InlineData("\u2800language")] // leeres Braille-Muster
    [InlineData("lang\u200buage")] // ohne Breite
    [InlineData("language\ufe0f")] // Variantenauswahl, unsichtbar
    [InlineData("l\u0430nguage")] // kyrillisches a
    public async Task A_field_name_that_only_looks_like_a_real_one_is_shown_differently_in_the_list(string name)
    {
        using var f = new ControllerFixture(new WhisperLoomSettings { Language = "de" });
        var sync = await Preview(f, JsonSerializer.Serialize(new Dictionary<string, object> { ["language"] = "en", [name] = "fr" }));

        Assert.Equal(["language", name], sync.Changes.Select(c => c.Path).Order(StringComparer.Ordinal).OrderBy(p => p != "language"));
        Assert.StartsWith("language: \"de\" → \"en\"", Assert.Single(sync.Changes, c => c.Text.StartsWith("language", StringComparison.Ordinal)).Text, StringComparison.Ordinal);
        Assert.StartsWith("\"", sync.Changes.Single(c => c.Path == name).Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Two_unknown_fields_that_differ_only_in_spaces_look_different_in_the_list()
    {
        using var f = new ControllerFixture();
        var sync = await Preview(f, """{"desktop":{"a b":1,"a  b":1,"\"a  b\"":1,"a\\u0020\\u0020b":1}}""");

        var rows = sync.Changes.Where(c => c.Path.StartsWith("desktop.", StringComparison.Ordinal)).Select(c => c.Text).ToList();

        Assert.Equal(4, rows.Count);
        Assert.Equal(4, rows.Distinct(StringComparer.Ordinal).Count());
    }

    [AvaloniaFact]
    public async Task Only_messages_of_the_app_start_with_a_bullet()
    {
        using var f = new ControllerFixture();
        var sync = await Preview(f, ModeFile("Shell • " + FakeLine, "Kürze. • " + FakeLine));

        var lines = sync.Status.Split(Breaks);
        Assert.False(lines[0].Contains('•'));
        Assert.All(lines[1..], l => Assert.Equal(0, l.LastIndexOf('•')));
    }

    [AvaloniaFact]
    public async Task A_very_long_mode_name_and_instruction_are_shortened_in_the_preview_only()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture();
        var name = new string('N', 5000);
        var instruction = new string('A', 5000);
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 1100, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        SettingsUi.Show(window, "system");
        var sync = window.Settings!.Sync;
        await sync.Preview(ModeFile(name, instruction));
        Dispatcher.UIThread.RunJobs();

        Assert.Contains($"Neuer eigener Modus „{new string('N', 64)}…“: {new string('A', 200)}…", sync.Status, StringComparison.Ordinal);
        Assert.InRange(sync.Status.Length, 1, 500);
        // Auch in der Liste gekürzt; die Anweisung steht dort ganz, damit nichts verborgen bleibt.
        var row = Assert.Single(sync.Changes);
        Assert.DoesNotContain(new string('N', 65), row.Text, StringComparison.Ordinal);
        Assert.Contains(instruction, row.Text, StringComparison.Ordinal);
        window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus").BringIntoView();
        HelpButtonTest.Snap(window, "WL-VORSCHAU-2.png");

        await sync.ApplyCommand.ExecuteAsync(null);

        var saved = Assert.Single(f.Store.Load().Refine.CustomModes);
        Assert.Equal((name, instruction), (saved.Name, saved.Instruction));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_profile_name_makes_no_extra_line_and_is_shortened()
    {
        using var f = new ControllerFixture();
        var sync = await Preview(f, JsonSerializer.Serialize(new
        {
            desktop = new { profiles = new[] { new { name = "Büro\n" + FakeLine + "\n" + new string('N', 5000), process = "winword.exe", pressEnter = true } } },
        }));

        var lines = sync.Status.Split(Breaks);
        Assert.DoesNotContain(FakeLine, lines);
        var warning = Assert.Single(lines, l => l.StartsWith("• Profil „Büro " + FakeLine, StringComparison.Ordinal));
        Assert.InRange(warning.Length, 1, 250);
    }

    [AvaloniaFact]
    public async Task A_field_name_makes_no_extra_row_in_the_list_of_changes()
    {
        using var f = new ControllerFixture();
        const string fake = "language: \"de\" → \"de\""; // ohne Punkt, sonst lehnt SyncFieldNames die Datei ab
        var sync = await Preview(f, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["desktop"] = new Dictionary<string, object> { ["x\n" + fake + "\u2028y"] = 1 },
        }));

        Assert.All(sync.Changes, c => Assert.DoesNotContain(c.Text, ch => Breaks.Contains(ch)));
        // Als JSON-Text: weder Umbruch noch Anführungszeichen oder Pfeil aus dem Namen sehen aus wie die der App.
        var row = Assert.Single(sync.Changes, c => c.Path.StartsWith("desktop.x", StringComparison.Ordinal)).Text;
        Assert.StartsWith(@"""desktop.x\nlanguage: \u0022de\u0022 \u2192 \u0022de\u0022\u2028y"": ", row, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("""{"llm":{"stageModels":{"NAME":"m"}}}""", "llm.stageModels.")]
    [InlineData("""{"secrets":{"NAME":5}}""", "secrets.")]
    [InlineData("""{"llm":{"stageModels":{"NAME":5}}}""", "Falscher Typ bei $.llm.stageModels['")]
    public async Task Error_texts_with_foreign_names_stay_on_their_line(string json, string expected)
    {
        using var f = new ControllerFixture();
        var sync = await Preview(f, json.Replace("NAME", "x\\n" + FakeLine + "\\n", StringComparison.Ordinal));

        Assert.False(sync.CanApply);
        Assert.DoesNotContain(FakeLine, sync.Status.Split(Breaks));
        Assert.Contains(sync.Status.Split(Breaks), l => l.Contains(expected + "x " + FakeLine, StringComparison.Ordinal));
    }
}
