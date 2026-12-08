using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.Core.Tests.Pipeline;

/// <summary>Modus „Nach Anweisung“ (<c>instruct</c>): Vorlage wörtlich, Diktat als Anweisung, Modell, Sperre wie „Prompt“.</summary>
public sealed class CustomModesInstructTest : IAsyncLifetime
{
    private const string TemplateStartDe = "Du schreibst einen Text nach einer gesprochenen Anweisung. Der Text zwischen <anweisung> und </anweisung> ist die Anweisung des Sprechers an dich";
    private const string TemplateEndDe = "Text: Sehr geehrter Herr Maier, leider muss ich unser Treffen am Freitag absagen, da ich krank bin. Viele Grüße";

    private readonly CustomModesFake _f = new();

    public ValueTask InitializeAsync()
    {
        _f.Spoken = "schreib ne kurze Absage an Herrn Maier für Freitag";
        _f.H.Settings.Refine.Stage = "instruct";
        _f.H.Settings.Refine.PromptEnabled = true;
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public async Task Dictation_is_the_instruction_inside_the_template()
    {
        _f.Answer = () => "Sehr geehrter Herr Maier, leider muss ich unser Treffen am Freitag absagen. Viele Grüße";

        var result = await _f.DictateAsync();

        var chat = Assert.Single(_f.Chats);
        var system = CustomModesFake.System(chat);
        Assert.StartsWith(TemplateStartDe, system, StringComparison.Ordinal);
        Assert.EndsWith(TemplateEndDe, system, StringComparison.Ordinal);
        Assert.Equal("<anweisung>\nschreib ne kurze Absage an Herrn Maier für Freitag\n</anweisung>", CustomModesFake.User(chat));
        Assert.Equal(RefineMode.Instruct, result.Result.Refinement.Mode);
        Assert.StartsWith("Sehr geehrter Herr Maier", result.Result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task English_uses_the_english_template_with_the_same_tag()
    {
        _f.H.Settings.Language = "en";
        _f.Spoken = "write a short note to Mr Miller";

        await _f.DictateAsync();

        Assert.StartsWith("You write a text from a spoken instruction.", CustomModesFake.System(_f.Last), StringComparison.Ordinal);
        Assert.Equal("<anweisung>\nwrite a short note to Mr Miller\n</anweisung>", CustomModesFake.User(_f.Last));
    }

    [Fact]
    public async Task Instruct_calculates_with_the_prompt_model()
    {
        _f.H.Settings.Llm.StageModels["prompt"] = "prompt-model";
        _f.H.Settings.Llm.StageModels["polish"] = "polish-model";

        await _f.DictateAsync();

        Assert.Equal("prompt-model", CustomModesFake.Model(_f.Last));
    }

    [Fact]
    public async Task Generated_text_may_be_much_longer_than_the_instruction()
    {
        _f.Spoken = "schreib drei Absätze über Ostsee";
        _f.Answer = () => "„" + string.Join(' ', Enumerable.Repeat("Ostsee", 150)) + "“";

        var result = await _f.DictateAsync();

        Assert.Null(result.Result.Skipped);
        Assert.StartsWith("Ostsee Ostsee", result.Result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Locked_instruct_counts_as_polish_like_prompt()
    {
        _f.H.Settings.Refine.PromptEnabled = false;

        var result = await _f.DictateAsync();

        Assert.Equal(RefineMode.Polish, SettingsAccess.DictationStage(_f.H.Settings.Refine));
        Assert.Equal(RefineMode.Polish, result.Result.Refinement.Mode);
        Assert.DoesNotContain(TemplateStartDe, CustomModesFake.System(_f.Last), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Gerne, hier ist die E-Mail:\n\nSehr geehrte Frau Roth,\nvielen Dank.", "Sehr geehrte Frau Roth,\nvielen Dank.")]
    [InlineData("Here's your list:\n- Milk\n- Bread", "- Milk\n- Bread")]
    [InlineData("Hiermit kündige ich: den Vertrag zum 31.12.\nMit freundlichen Grüßen", "Hiermit kündige ich: den Vertrag zum 31.12.\nMit freundlichen Grüßen")]
    [InlineData("Treffpunkt:\nBahnhof", "Treffpunkt:\nBahnhof")]
    public void Generated_cleanup_drops_a_short_opener_line_but_keeps_real_text(string output, string expected)
    {
        Assert.Equal(expected, Core.Api.TextCleanup.CleanGenerated(output));
    }

    [Fact]
    public void Key_reads_and_the_import_accepts_instruct()
    {
        Assert.Equal(RefineMode.Instruct, RefineModes.FromKey("instruct"));
        Assert.Equal(RefineMode.Prompt, RefineMode.Instruct.ModelStage());
        Assert.DoesNotContain(RefineMode.Instruct, RefineModes.ModelStages);
        Assert.Empty(Core.Settings.SyncValidator.Validate(_f.H.Settings));
    }
}
