using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Output;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Features;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// Stellen, die eigene Modi übergingen (Gesamt-Review W14, Todo 01a25bea): Etikett auf der Bühne, <c>reprocess</c>, Auswahl
/// „Aktiver eigener Modus“ unter IT-Sperre, Umschreiben ohne Freischaltung. Unter IT-Sperre gewinnt immer die Sperre.
/// </summary>
public sealed class CustomModeGapsTest : IDisposable
{
    private static readonly PolicySettings ItLock = new() { Locked = ["refine.stage"] };

    private readonly RecordingPipeline _pipeline = new();
    private ControllerFixture? _f;

    public CustomModeGapsTest() => Loc.Instance.SetLanguage("de");

    public void Dispose() => _f?.Dispose();

    private ControllerFixture Fixture(string stage, string active = "", bool unlocked = true, PolicySettings? policy = null)
    {
        var settings = ModesUiKit.Settings(customs: 2, unlocked);
        (settings.Refine.Stage, settings.Refine.CustomActive) = (stage, active);
        _f = new ControllerFixture(settings, pipeline: _pipeline);
        if (policy is not null)
        {
            _f.Controller.Policy = policy;
        }
        return _f;
    }

    // --- 1. Etikett am Ergebnis --------------------------------------------------------------------------------------------

    [AvaloniaTheory]
    [InlineData("off", "m1", false, "Modus 1 · KI")]
    [InlineData("polish", "", false, "Glätten · KI")]
    [InlineData("off", "", false, "")]
    [InlineData("off", "m1", true, "")] // die IT hat „Aus“ festgelegt
    [InlineData("polish", "m1", true, "Glätten · KI")]
    public void Result_badge_names_the_mode_that_applies(string stage, string active, bool locked, string expected)
    {
        var f = Fixture(stage, active, policy: locked ? ItLock : null);
        using var vm = new StageViewModel(f.Controller, () => { }, () => { });

        Assert.Equal((expected, expected.Length > 0), (vm.ResultBadge, vm.HasResultBadge));
    }

    // --- 2. reprocess ------------------------------------------------------------------------------------------------------

    private async Task<ControllerFixture> DictatedAsync(string stage, string active = "", bool unlocked = true, PolicySettings? policy = null)
    {
        var f = Fixture(stage, active, unlocked, policy);
        f.Controller.Start();
        await f.Controller.StopAsync();
        f.Now = f.Now.AddMinutes(1);
        return f;
    }

    [AvaloniaTheory]
    [InlineData("custom:m2", "m2")]
    [InlineData("custom", "m1")] // „Eigene“ ohne aktiven: der erste
    public async Task Reprocess_accepts_a_custom_mode(string argument, string id)
    {
        var f = await DictatedAsync("off");

        Assert.Equal("done", await f.Controller.ReprocessAsync(argument));

        Assert.Equal(id, _pipeline.LastRefinement?.Custom?.Id);
        Assert.True(f.Controller.LastResultCustom); // erneut einfügen: in Konsolen einzeilig, ohne Enter
        Assert.Equal("", f.Controller.Settings.Refine.CustomActive); // gewählt ist damit nichts
        Assert.DoesNotContain("custom:m", f.LogText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Reprocess_accepts_by_instruction_when_unlocked()
    {
        var f = await DictatedAsync("off");

        Assert.Equal("done", await f.Controller.ReprocessAsync("instruct"));

        Assert.Equal(RefineMode.Instruct, _pipeline.LastRefinement?.Mode);
    }

    [AvaloniaFact]
    public async Task Reprocess_refuses_unknown_and_locked_modes()
    {
        var f = await DictatedAsync("off", unlocked: false);
        foreach (var stage in new[] { "custom:m1", "custom", "instruct", "prompt" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => f.Controller.ReprocessAsync(stage));
        }

        f.Controller.Settings.Refine.PromptEnabled = true;
        await Assert.ThrowsAsync<ArgumentException>(() => f.Controller.ReprocessAsync("custom:gibt-es-nicht"));

        f.Controller.Policy = ItLock;
        Assert.Equal("stage-locked", await f.Controller.ReprocessAsync("custom:m1"));
        Assert.Equal("stage-locked", await f.Controller.ReprocessAsync("instruct"));
    }

    [AvaloniaTheory]
    [InlineData("off", "m2", false, RefineMode.Instruct, "m2")]
    [InlineData("instruct", "", false, RefineMode.Instruct, null)]
    [InlineData("beautify", "m2", true, RefineMode.Beautify, null)] // IT-Sperre vor eigenem Modus
    public async Task Reprocess_verb_without_argument_uses_the_mode_that_applies(string stage, string active, bool locked, RefineMode mode, string? id)
    {
        var data = Path.Combine(Path.GetTempPath(), "wl-reprocess-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        try
        {
            var settings = ModesUiKit.Settings(customs: 2);
            (settings.Refine.Stage, settings.Refine.CustomActive) = (stage, active);
            new SettingsStore(data).Save(settings);
            var host = new AppHost(new AppOptions(data), new MemorySecretStore(), _ => _pipeline, new FakeRecorder(), new CaptureSink());
            if (locked)
            {
                host.Controller.Policy = ItLock;
            }
            host.Controller.Start();
            await host.Controller.StopAsync();

            var request = CommandLine.Parse(["reprocess"]); // wie „WhisperLoom reprocess“
            Assert.Equal("done", (await host.ExecuteAsync(request.Verb!, request.Args)).Message);

            Assert.Equal((mode, id), (_pipeline.LastRefinement!.Mode, _pipeline.LastRefinement.Custom?.Id));
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    /// <summary>Senke wie das Einfügen unter Windows: erfährt, ob der Text aus einem eigenen Modus stammt.</summary>
    private sealed class AwareSink : IOutputSink, ICustomModeAwareOutput
    {
        public List<bool> CustomMode { get; } = [];

        public string Kind => "Test";

        public Task WriteAsync(string text, CancellationToken ct) => WriteAsync(text, false, ct);

        public Task WriteAsync(string text, bool customMode, CancellationToken ct)
        {
            CustomMode.Add(customMode);
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task Reprocess_tells_the_output_that_the_text_comes_from_a_custom_mode()
    {
        var sink = new AwareSink();
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 2), sink, pipeline: _pipeline);
        f.Controller.Start();
        await f.Controller.StopAsync();
        sink.CustomMode.Clear();

        Assert.Equal("done", await f.Controller.ReprocessAsync("custom:m1"));
        Assert.Equal("done", await f.Controller.ReprocessAsync("polish"));

        Assert.Equal([true, false], sink.CustomMode);
    }

    // --- 3. Seite „Modi“ unter IT-Sperre -----------------------------------------------------------------------------------

    /// <returns>Auswahl bedienbar, sichtbarer Sperrhinweis (null = keiner), gezeigte Auswahl; zuletzt der Hinweis nach einem Sprachwechsel.</returns>
    private static async Task<(bool Enabled, string? Hint, string Shown, string? English)> ChooseAsync(ControllerFixture f, string id)
    {
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 900, Height = 1100 };
        window.Show();
        SettingsUi.Show(window, "modes");
        var page = (ModesPageViewModel)window.Shell!.SelectedPage!;
        page.Active = page.ActiveChoices.Single(c => c.Value == id);
        await window.Settings!.Pending;
        ModesUiKit.Settle(window);
        var (enabled, hint, shown) = (ModesUiKit.Named<ComboBox>(window, "ActiveBox").IsEnabled, Hint(), page.Active!.Value);
        Loc.Instance.SetLanguage("en");
        ModesUiKit.Settle(window);
        var english = Hint();
        Loc.Instance.SetLanguage("de");
        window.Close();
        return (enabled, hint, shown, english);

        string? Hint() => window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "ActiveLockedHint" && t.IsVisible)?.Text;
    }

    [AvaloniaFact]
    public async Task Under_it_lock_no_custom_mode_is_noted_for_later()
    {
        var f = Fixture("polish", policy: ItLock);

        var (enabled, hint, shown, _) = await ChooseAsync(f, "m2");

        Assert.Equal((false, Loc.Instance["Modes_ActiveLocked"], ""), (enabled, hint, shown));
        Assert.Equal("", f.Controller.Settings.Refine.CustomActive);
        f.Controller.Policy = PolicySettings.None; // die Sperre fällt weg
        Assert.Equal("polish", f.Controller.ActiveModeKey);
    }

    /// <summary>Ein schon vorher aktiver Modus bleibt gespeichert; die Seite sagt, dass er nach der Sperre wieder gilt.</summary>
    [AvaloniaFact]
    public async Task Under_it_lock_the_page_names_the_mode_that_applies_again_later()
    {
        var f = Fixture("polish", "m1", policy: ItLock);

        var (enabled, hint, shown, english) = await ChooseAsync(f, "m2");

        Assert.Equal((false, ""), (enabled, shown));
        Assert.EndsWith("gilt wieder „Modus 1“.", hint, StringComparison.Ordinal);
        Assert.EndsWith("“Modus 1” applies again.", english, StringComparison.Ordinal);
        Assert.Equal("m1", f.Controller.Settings.Refine.CustomActive);
    }

    [AvaloniaFact]
    public async Task Without_lock_the_choice_is_saved_as_before()
    {
        var f = Fixture("polish");

        var (enabled, hint, shown, _) = await ChooseAsync(f, "m2");

        Assert.Equal((true, null, "m2"), (enabled, hint, shown));

        Assert.Equal("m2", f.Store.Load().Refine.CustomActive);
    }

    // --- 4. Umschreiben nur freigeschaltet, für jeden Aufrufer ---------------------------------------------------------------

    [AvaloniaTheory]
    [InlineData(false, "error", 0)]
    [InlineData(true, "done", 1)]
    public async Task Rewriting_needs_the_unlock_even_when_a_caller_does_not_ask(bool unlocked, string expected, int calls)
    {
        var f = Fixture("polish", unlocked: unlocked);
        var rewriter = new FakeRewriter();
        f.Controller.Rewriter = rewriter;
        f.Controller.Start();

        Assert.Equal(expected, await f.Controller.StopAndRewriteAsync("markierter Text"));

        Assert.Equal(calls, rewriter.Calls.Count);
        Assert.Equal(unlocked ? null : "Nav_ModesLockedHint", f.Controller.LastErrorKey);
        Assert.False(f.Controller.IsRecording);
    }
}
