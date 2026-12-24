using WhisperLoom.Core.Contracts;

namespace WhisperLoom.Core.Tests.Pipeline;

/// <summary>Kompass 01a2a777: Die Pipeline erkennt, wenn die KI den Rohtext unverändert zurückgibt.</summary>
public sealed class UnchangedAnswerTest : IAsyncLifetime
{
    private readonly CustomModesFake _f = new();

    public ValueTask InitializeAsync()
    {
        _f.Spoken = "Ich komme morgen um zehn vorbei.";
        _f.H.Settings.Refine.Stage = "polish";
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Theory]
    [InlineData("Ich komme morgen um zehn vorbei.", RefineNotice.Unchanged)]
    [InlineData(" Ich komme  morgen um zehn vorbei.\n", RefineNotice.Unchanged)] // nur Leerraum
    [InlineData("Ich komme morgen um zehn vorbei!", RefineNotice.None)]
    [InlineData("Ich komme morgen\num zehn vorbei.", RefineNotice.None)] // ein Umbruch ist zu sehen
    public async Task An_answer_equal_to_the_raw_text_is_marked(string answer, RefineNotice expected)
    {
        _f.Answer = () => answer;

        var result = await _f.DictateAsync();

        Assert.True(result.Result.Refined);
        Assert.Equal(expected, result.Result.Notice);
    }

    /// <summary>Ohne Absätze wird ein Umbruch wieder zum Leerzeichen: Zu sehen ist keine Änderung.</summary>
    [Fact]
    public async Task Without_paragraphs_a_line_break_is_no_change()
    {
        _f.H.Settings.Refine.ParagraphsPolish = false;
        _f.Answer = () => "Ich komme morgen\num zehn vorbei.";

        Assert.Equal(RefineNotice.Unchanged, (await _f.DictateAsync()).Result.Notice);
    }

    [Fact]
    public async Task Without_a_mode_there_is_no_notice()
    {
        _f.H.Settings.Refine.Stage = "off";

        Assert.Equal(RefineNotice.None, (await _f.DictateAsync()).Result.Notice);
    }
}
