using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.Core.Tests.Pipeline;

/// <summary>
/// Diktat mit eigenem Modus durch die echte Textverbesserung gegen den lokalen Fake: eigene Anweisung im System-Prompt,
/// Modell je Modus, Standardmodell, leere Anweisung, Sperre wie „Prompt“.
/// </summary>
public sealed class CustomModesRefineTest : IAsyncLifetime
{
    private readonly CustomModesFake _f = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public async Task Dictation_goes_out_with_the_own_instruction_and_the_model_of_the_mode()
    {
        _f.Activate("kunden-mail", "Schreib das als freundliche Kunden-E-Mail.", model: "mode-model");
        _f.H.Settings.Llm.StageModels["polish"] = "polish-model";

        var result = await _f.DictateAsync();

        var chat = Assert.Single(_f.Chats);
        Assert.Equal("mode-model", CustomModesFake.Model(chat));
        Assert.Contains("<anweisung>\nSchreib das als freundliche Kunden-E-Mail.\n</anweisung>", CustomModesFake.System(chat), StringComparison.Ordinal);
        Assert.StartsWith("Du bearbeitest einen diktierten Text nach einer festen Anweisung", CustomModesFake.System(chat), StringComparison.Ordinal);
        Assert.Equal("<diktat>\nalso äh das Angebot kommt morgen\n</diktat>", CustomModesFake.User(chat));
        Assert.Equal("Fertiger Text.", result.Result.Text.TrimEnd());
        Assert.Equal("mode-model", result.Result.Model);
        Assert.Null(result.Result.Skipped);
    }

    [Fact]
    public async Task Mode_without_model_uses_the_polish_model_then_the_access_model()
    {
        _f.Activate("kurz", "Fasse in einem Satz zusammen.");
        _f.H.Settings.Llm.StageModels["polish"] = "polish-model";
        _f.H.Settings.Llm.StageModels["prompt"] = "prompt-model";
        await _f.DictateAsync();
        Assert.Equal("polish-model", CustomModesFake.Model(_f.Last));

        _f.H.Settings.Llm.StageModels.Clear();
        await _f.DictateAsync();
        Assert.Equal("access-model", CustomModesFake.Model(_f.Last));
    }

    [Fact]
    public async Task English_dictation_gets_the_english_frame_and_tags()
    {
        _f.H.Settings.Language = "en";
        _f.Spoken = "uh the offer comes tomorrow";
        _f.Activate("mail", "Write this as a friendly customer email.");

        await _f.DictateAsync();

        Assert.Contains("<instruction>\nWrite this as a friendly customer email.\n</instruction>", CustomModesFake.System(_f.Last), StringComparison.Ordinal);
        Assert.Equal("<dictation>\nuh the offer comes tomorrow\n</dictation>", CustomModesFake.User(_f.Last));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n ")]
    public async Task Empty_instruction_gives_a_hint_and_no_call(string instruction)
    {
        _f.Activate("leer", instruction);

        var result = await _f.DictateAsync();

        Assert.Empty(_f.Chats);
        Assert.Equal(CustomModeRules.MsgNoInstruction, result.Result.Skipped);
        Assert.Equal(CustomModeRules.EmptyInstructionClass, result.Result.SkippedClass);
        Assert.Contains("Angebot kommt morgen", result.Result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Locked_mode_is_not_used_and_with_stage_off_nothing_is_called()
    {
        _f.Activate("mail", "Schreib das als E-Mail.", unlocked: false);
        _f.H.Settings.Refine.Stage = "off";

        var result = await _f.DictateAsync();

        Assert.Empty(_f.Chats);
        Assert.Null(result.Result.Refinement.Custom);
        Assert.Equal(RefineMode.Off, result.Result.Refinement.Mode);
    }

    [Fact]
    public async Task Locked_mode_falls_back_to_the_stored_stage_without_the_instruction()
    {
        _f.Activate("mail", "Schreib das als E-Mail.", unlocked: false);
        _f.H.Settings.Refine.Stage = "polish";

        await _f.DictateAsync();

        Assert.DoesNotContain("Schreib das als E-Mail.", CustomModesFake.System(_f.Last), StringComparison.Ordinal);
        Assert.Equal("<diktat>\nalso äh das Angebot kommt morgen\n</diktat>", CustomModesFake.User(_f.Last));
    }

    [Fact]
    public async Task Active_id_without_mode_uses_the_stage()
    {
        _f.Activate("mail", "Schreib das als E-Mail.");
        _f.H.Settings.Refine.CustomActive = "gone";
        _f.H.Settings.Refine.Stage = "off";

        await _f.DictateAsync();

        Assert.Empty(_f.Chats);
    }

    [Fact]
    public async Task Long_answer_of_a_mode_is_accepted_without_length_check()
    {
        _f.Activate("ausbau", "Formuliere daraus einen ausführlichen Absatz.");
        _f.Answer = () => string.Join(' ', Enumerable.Repeat("Wort", 120));

        var result = await _f.DictateAsync();

        Assert.Null(result.Result.Skipped);
        Assert.StartsWith("Wort Wort", result.Result.Text, StringComparison.Ordinal);
    }
}
