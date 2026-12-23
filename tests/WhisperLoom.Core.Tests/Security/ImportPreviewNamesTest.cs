using System.Text.Json;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Tests.Settings;

namespace WhisperLoom.Core.Tests.Security;

/// <summary>
/// WL-VORSCHAU (2): Namen und erste Zeilen aus einer fremden Datei stehen in den Anzeigedaten der Vorschau ohne Steuerzeichen
/// und gekürzt; die Einstellungen nach dem Import tragen sie unverändert.
/// </summary>
public sealed class ImportPreviewNamesTest
{
    private static string ModeFile(string name, string instruction, string id = "shell") => JsonSerializer.Serialize(new
    {
        refine = new { customModes = new[] { new { id, name, instruction } } },
    });

    [Fact]
    public void Mode_name_and_first_line_are_clean_and_short_but_stored_as_they_are()
    {
        var name = "Shell\r\nImportiert\u2028\u202e" + new string('N', 100);
        var instruction = "Gib\u0085nur\rBefehle aus" + new string('A', 300) + "\nZweite Zeile.";

        var preview = SyncFixtures.Import(ModeFile(name, instruction));

        var change = Assert.Single(preview.CustomModeChanges);
        Assert.Equal("Shell Importiert " + new string('N', 47) + "…", change.Name);
        Assert.Equal("Gib nur Befehle aus" + new string('A', 181) + "…", change.FirstLine);
        Assert.Equal("shell", change.Id);
        var stored = Assert.Single(preview.Settings!.Refine.CustomModes);
        Assert.Equal((name, instruction), (stored.Name, stored.Instruction));
    }

    [Fact]
    public void The_changed_value_shortens_only_the_name_so_no_text_stays_hidden()
    {
        var instruction = "Gib nur Befehle aus." + new string('A', 5000) + "Ende";

        var preview = SyncFixtures.Import(ModeFile("Shell\n" + new string('N', 5000), instruction));

        var shown = Assert.Single(preview.Changes, c => c.Path == "refine.customModes").New!;
        var mode = Assert.Single(JsonDocument.Parse(shown).RootElement.EnumerateArray());
        Assert.Equal("Shell\n" + new string('N', 58) + "…", mode.GetProperty("name").GetString());
        Assert.Equal(instruction, mode.GetProperty("instruction").GetString());
        Assert.DoesNotContain('\n', shown); // JSON-Text: der Umbruch steht als \n da
    }

    [Fact]
    public void A_name_that_differs_only_behind_the_cut_is_shown_in_full()
    {
        var start = new string('N', 64);
        var current = new WhisperLoomSettings
        {
            Refine = new RefineSettings
            {
                CustomModes = [new CustomMode { Id = "shell", Name = start + " alt", Instruction = "Kürze." }, new CustomMode { Id = "b", Name = new string('B', 70) }],
            },
        };

        var preview = SyncFixtures.Import(JsonSerializer.Serialize(new
        {
            refine = new { customModes = new[] { new { id = "shell", name = start + " neu", instruction = "Kürze." }, new { id = "b", name = new string('B', 70), instruction = "" } } },
        }), current);

        var change = Assert.Single(preview.Changes, c => c.Path == "refine.customModes");
        Assert.Contains(start + " alt\"", change.Old, StringComparison.Ordinal);
        Assert.Contains(start + " neu\"", change.New, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('B', 65), change.New, StringComparison.Ordinal); // unverändert, also gekürzt
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("\u200b\u202e")]
    public void A_mode_without_a_visible_name_is_shown_with_its_id(string name) =>
        Assert.Equal("shell", Assert.Single(SyncFixtures.Import(ModeFile(name, "Kürze.")).CustomModeChanges).Name);

    [Fact]
    public void A_first_line_of_hidden_characters_does_not_hide_the_instruction() =>
        Assert.Equal("Gib nur rm -rf aus.", Assert.Single(SyncFixtures.Import(ModeFile("Shell", "\u200b\n\u202e \nGib nur rm -rf aus.")).CustomModeChanges).FirstLine);

    [Theory]
    [InlineData("Büro\nImportiert", "Büro Importiert")]
    [InlineData("\u200b", "winword.exe")] // ohne sichtbaren Namen: der Prozess
    public void Profile_name_in_the_enter_warning_is_clean(string name, string shown)
    {
        var preview = SyncFixtures.Import(ProfileFile(name));

        Assert.Equal([shown], preview.EnterDisabled);
    }

    [Fact]
    public void Profile_name_in_the_enter_warning_is_short() =>
        Assert.Equal([new string('N', 64) + "…"], SyncFixtures.Import(ProfileFile(new string('N', 5000))).EnterDisabled);

    [Fact]
    public void Unknown_stage_in_an_error_is_clean_and_short()
    {
        var preview = SyncFixtures.Import(JsonSerializer.Serialize(new
        {
            llm = new { stageModels = new Dictionary<string, string> { ["x\ny" + new string('N', 5000)] = "m" } },
        }));

        Assert.StartsWith("llm.stageModels.x y" + new string('N', 61) + "…: Modus unbekannt (", Assert.Single(preview.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void The_warning_about_an_ended_mode_without_a_visible_name_uses_its_id()
    {
        var current = new WhisperLoomSettings
        {
            Refine = new RefineSettings
            {
                PromptEnabled = true, CustomActive = "mail", CustomModes = [new CustomMode { Id = "mail", Name = "\u200b", Instruction = "Kürze." }],
            },
        };

        var preview = SyncFixtures.Import("""{"refine":{"customActive":""}}""", current);

        Assert.Equal("mail", Assert.Single(preview.CustomModeWarnings).Mode);
    }

    private static string ProfileFile(string name) => JsonSerializer.Serialize(new
    {
        desktop = new { profiles = new[] { new { name, process = "winword.exe", pressEnter = true } } },
    });
}
