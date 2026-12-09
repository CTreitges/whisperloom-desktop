using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.ReviewFix;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// EXTRA-CLI-IMPORT (B), Vertrag Nachtrag V8: Ein Import darf die Freischaltung von „Nach Anweisung“ (<c>refine.promptEnabled</c>)
/// mitbringen; schaltet er sie ein, warnt die Vorschau eigens („Dieser Import schaltet ‚Nach Anweisung‘ frei.“), nicht nur als
/// Feldänderung. Wege: <c>WhisperLoom sync import|provision</c> und die Sync-Seite (Vorschau, erst „Übernehmen“ speichert).
/// </summary>
public sealed class ExtraCliImportV8Test : IDisposable
{
    private const string Unlock = """{"schemaVersion":1,"refine":{"promptEnabled":true}}""";
    private readonly string _data = Path.Combine(Path.GetTempPath(), "wl-cli-v8-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _err = new();

    public void Dispose()
    {
        _err.Dispose();
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    private async Task<(int Code, WhisperLoomSettings After)> RunAsync(string verb, bool unlockedBefore, string json)
    {
        Directory.CreateDirectory(_data);
        var before = new WhisperLoomSettings { Refine = new RefineSettings { Stage = "beautify", PromptEnabled = unlockedBefore } };
        before.Output.PressEnter = true;
        before.History.Size = 50;
        new SettingsStore(_data).Save(before);
        var file = Path.Combine(_data, "import.json");
        File.WriteAllText(file, json);
        var code = await new SyncCommands(_data, new MemorySecretStore(), TextWriter.Null, _err).RunAsync(verb, file, false, CancellationToken.None);
        return (code, new SettingsStore(_data).Load());
    }

    [Theory]
    [InlineData("import")]
    [InlineData("provision")]
    public async Task Import_that_unlocks_is_accepted_and_warns(string verb)
    {
        var (code, after) = await RunAsync(verb, unlockedBefore: false, Unlock);

        Assert.Equal(0, code);
        Assert.True(after.Refine.PromptEnabled); // darf mitkommen
        Assert.Contains("warn Dieser Import schaltet ‚Nach Anweisung‘ frei.", _err.ToString(), StringComparison.Ordinal);
        // Daten-Erhalt: alles andere bleibt.
        Assert.Equal(("beautify", true, 50), (after.Refine.Stage, after.Output.PressEnter, after.History.Size));
    }

    [Fact]
    public async Task Already_unlocked_or_not_unlocking_gives_no_warning()
    {
        await RunAsync("import", unlockedBefore: true, Unlock);
        await RunAsync("import", unlockedBefore: false, """{"schemaVersion":1,"refine":{"stage":"polish"}}""");

        Assert.DoesNotContain("Nach Anweisung", _err.ToString(), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Sync_page_preview_shows_the_warning_and_saves_only_on_apply()
    {
        using var f = new ControllerFixture(new WhisperLoomSettings { Refine = new RefineSettings { Stage = "beautify", PromptEnabled = false } });
        var window = ReviewFixGesamtTest.OpenSettings(f, "system");
        var vm = window.Settings!;

        await vm.Sync.Preview(Unlock);
        Dispatcher.UIThread.RunJobs();
        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus").Text!;

        Assert.Contains(Loc.Instance["Fix_SyncUnlockEnabled"], status, StringComparison.Ordinal);
        Assert.False(f.Store.Load().Refine.PromptEnabled); // ohne Bestätigung keine Übernahme
        await vm.Sync.ApplyCommand.ExecuteAsync(null);
        Assert.True(f.Store.Load().Refine.PromptEnabled);
        window.Close();
    }
}
