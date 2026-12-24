using Avalonia.Headless.XUnit;
using WhisperLoom.App.Features.Rewrite;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests;

/// <summary>
/// Manche lokalen Text-Server melden als Modellnamen den Pfad der Modelldatei, unter Windows also auch den Benutzernamen.
/// Im Log steht davon nur der Dateiname.
/// </summary>
public sealed class LogModelNameTest
{
    private const string ModelPath = @"C:\Users\Muster\modelle\klein.gguf";

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("gemma3:4b", "gemma3:4b")]
    [InlineData("openai/gpt-oss-120b", "openai/gpt-oss-120b")] // Hersteller/Modell ist kein Pfad
    [InlineData(ModelPath, "klein.gguf")]
    [InlineData("C:/Users/Muster/klein.gguf", "klein.gguf")]
    [InlineData(@"\\server\muster\klein.gguf", "klein.gguf")]
    [InlineData("/home/muster/modelle/klein", "klein")]
    [InlineData("/home/muster/modelle/klein/", "klein")]
    [InlineData("/klein.gguf", "klein.gguf")]
    [InlineData("~/klein.gguf", "klein.gguf")]
    [InlineData("./klein.gguf", "klein.gguf")]
    [InlineData("muster/klein.gguf", "klein.gguf")]
    [InlineData("muster/klein.gguf:Q4", "klein.gguf:Q4")]
    [InlineData("muster/klein.safetensors", "klein.safetensors")]
    [InlineData("muster/klein.BIN", "klein.BIN")]
    [InlineData("hersteller/modell-GGUF:Q4", "hersteller/modell-GGUF:Q4")]
    [InlineData(@"muster\klein", "klein")]
    [InlineData("file:///home/muster/klein.gguf", "klein.gguf")]
    public void Nur_der_Dateiname_eines_Pfads(string? model, string? logged) => Assert.Equal(logged, AppLog.ModelName(model));

    /// <summary>Alle fünf Logzeilen mit einem Modellnamen: Diktat, neu verarbeiten (Ergebnis und Verlauf), Markierung, Umschreiben.</summary>
    [AvaloniaFact]
    public async Task Keine_Logzeile_enthaelt_den_Pfad_der_Modelldatei()
    {
        var model = new PathModel();
        using var f = new ControllerFixture(new WhisperLoomSettings { Refine = new RefineSettings { Stage = "polish", PromptEnabled = true } }, pipeline: model);
        f.Controller.Rewriter = model;

        f.Controller.Start();
        await f.Controller.StopAsync();
        Assert.Equal("done", await f.Controller.ReprocessAsync("beautify"));
        var entry = (await f.History.ListAsync(CancellationToken.None))[0];
        Assert.Equal("saved", (await f.Controller.ReprocessVersionAsync(entry.Id, "summarize")).Code);
        Assert.Equal("done", await f.Controller.ProcessSelectionAsync("Hallo", "polish"));
        f.Controller.Start();
        Assert.Equal("done", await f.Controller.StopAndRewriteAsync("Hallo"));

        var lines = f.LogText.Split('\n').Where(l => l.Contains(" model=", StringComparison.Ordinal)).ToList();
        Assert.Equal(["dictation", "reprocess", "reprocess", "selection", "rewrite"], lines.Select(l => l.Split(' ')[1]));
        Assert.All(lines, l => Assert.Contains(" model=klein.gguf ", l, StringComparison.Ordinal));
        Assert.DoesNotContain("Muster", f.LogText, StringComparison.Ordinal);
    }

    /// <summary>Erkennung und Verbesserung mit einem Modell, das sich mit seinem Pfad meldet.</summary>
    private sealed class PathModel : IDictationPipeline, ISelectionRewriter
    {
        public Task<DictationResult> RunAsync(DictationRequest request, CancellationToken ct) =>
            Task.FromResult(new DictationResult("Hallo", "de", request.Audio.DurationMs, Refined(request.Refinement), "Test", SttId: "test"));

        public Task<RefinedText> RefineAsync(string raw, string language, Refinement refinement, CancellationToken ct) =>
            Task.FromResult(Refined(refinement));

        public Task<RefinedText> RewriteAsync(string selection, string instruction, string language, CancellationToken ct) =>
            Task.FromResult(Refined(new Refinement(RefineMode.Prompt)));

        private static RefinedText Refined(Refinement refinement) => new(refinement, "Hallo.", Model: ModelPath);
    }
}
