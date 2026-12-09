using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Features.Selection;
using WhisperLoom.App.Instance;
using WhisperLoom.App.Platform.Linux;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// EXTRA-CLI-IMPORT Nacharbeit Runde 1: Die Freischaltung von „Nach Anweisung“ gilt für jeden von außen gewählten
/// Stufen-String, der Text plus Anweisung ans Modell schickt (<c>instruct</c>, <c>instruction</c>, Groß/klein), über die eine
/// Liste in <see cref="ModeSlots"/>. Wege: Windows-CLI, Wähler/Tray (<see cref="InputFlow.ChooseSelectionAsync"/>), Linux-CLI,
/// Profil-Stufe. Unter IT-Sperre bleibt „Umschreiben …“ wie bisher frei.
/// </summary>
public sealed class ExtraCliImportUnlockPathsTest : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "wl-cli-unlock-" + Guid.NewGuid().ToString("N"));
    private readonly InsertRig _rig = new();
    private readonly FakePresenter _ui = new();
    private readonly FakeRewriter _rewriter = new();
    private readonly FakeDictationPipeline _pipeline = new() { RawText = "Mach es kürzer" };
    private readonly FakeRecorder _recorder = new();

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    /// <param name="itLock">IT sperrt die Stufe (Firmenvorgabe <c>refine.stage</c>); dann gilt „beautify“.</param>
    private AppHost Host(bool promptEnabled, bool itLock = false)
    {
        var stage = itLock ? "beautify" : "off";
        new SettingsStore(_data).Save(new WhisperLoomSettings { Refine = new RefineSettings { Stage = stage, PromptEnabled = promptEnabled } });
        var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste);
        var host = new AppHost(new AppOptions(_data), new MemorySecretStore(), _ => _pipeline, _recorder, sink);
        host.Controller.Rewriter = _rewriter;
        if (itLock)
        {
            host.Controller.Policy = new PolicySettings { Locked = ["refine.stage"] };
        }
        return host;
    }

    /// <summary>Wie <c>App.StartWindowsInput</c>.</summary>
    private (AppHost Host, InputFlow Flow) Windows(bool promptEnabled, bool itLock = false)
    {
        var host = Host(promptEnabled, itLock);
        _rig.Windows.Alive.Add(7);
        var flow = new InputFlow(host.Controller, new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste), _ui,
            () => _rig.Windows.Current, _ => { }, _ => new WindowInfo("notepad", "Unbenannt - Editor")) { Selection = SelectionTesting.Wiring(_rig) };
        host.ProcessSelection = (stage, tray) => tray ? flow.ProcessSelectionFromTrayAsync() : flow.ProcessSelectionFromCliAsync(stage);
        _rig.Keys.Selection = "Ein markierter Satz.";
        return (host, flow);
    }

    private static Task<IpcResponse> RunCliAsync(AppHost host, string stage)
    {
        var request = CommandLine.Parse(["process-selection", "--stage", stage]);
        return host.ExecuteAsync(request.Verb!, request.Args);
    }

    [AvaloniaTheory]
    [InlineData("instruct")]
    [InlineData("instruction")]
    [InlineData("Instruct")]
    [InlineData("INSTRUCTION")]
    [InlineData("prompt")]
    [InlineData("Prompt")]
    public async Task Windows_cli_without_unlock_sends_nothing_to_the_model(string stage)
    {
        var (host, flow) = Windows(promptEnabled: false);

        var response = await RunCliAsync(host, stage);

        Assert.False(response.Ok); // Exit 1
        Assert.Contains(response.Message, new[] { "mode-locked", "stage-unavailable" });
        Assert.Equal(DictationState.Idle, host.Controller.State);
        Assert.False(_recorder.Running);
        await flow.HandleAsync(HotkeyAction.Selection); // auch ein folgender Druck der Kombi schickt nichts
        Assert.Empty(_rewriter.Calls);
        Assert.Equal(0, _pipeline.Runs);
        Assert.Equal("", _rig.Keys.Target);
    }

    [AvaloniaFact]
    public async Task Picker_and_tray_cannot_choose_the_rewrite_without_unlock()
    {
        var (_, flow) = Windows(promptEnabled: false);

        await flow.HandleAsync(HotkeyAction.Selection); // Kombi (Tray „Markierung verarbeiten …“ führt in denselben Wähler)
        Assert.NotNull(flow.Picker);
        Assert.DoesNotContain(flow.Picker!.Options, o => o.Key == InputFlow.InstructionKey);
        // Was der Wähler bei einer Wahl aufruft (picker.Chosen), mit dem Schlüssel, den er ohne IT-Sperre nicht anbietet.
        Assert.Equal("mode-locked", await flow.ChooseSelectionAsync(InputFlow.InstructionKey));
        Assert.Empty(_rewriter.Calls);
        Assert.False(_recorder.Running);
    }

    [AvaloniaFact]
    public async Task Windows_cli_with_unlock_still_rewrites_via_instruction()
    {
        var (host, flow) = Windows(promptEnabled: true);

        var response = await RunCliAsync(host, InputFlow.InstructionKey);

        Assert.Equal(("instruction", true), (response.Message, response.Ok));
        await flow.HandleAsync(HotkeyAction.Selection);
        Assert.Equal(("Ein markierter Satz.", "Mach es kürzer"), (_rewriter.Calls.Single().Selection, _rewriter.Calls.Single().Instruction));
    }

    private sealed class XclipRunner : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct) =>
            Task.FromResult(new ProcessResult(0, "linux text", ""));

        public Task<int> RunUntilExitAsync(string file, IReadOnlyList<string> args, string stdin, TimeSpan timeout, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    [AvaloniaTheory]
    [InlineData("instruct", false)]
    [InlineData("instruction", false)]
    [InlineData("INSTRUCT", false)]
    [InlineData("instruct", true)]
    [InlineData("instruction", true)]
    public async Task Linux_cli_rewrites_by_instruction_only_with_unlock(string stage, bool promptEnabled)
    {
        // Angepasst in EXTRA-UI-SMALL (Nacharbeit Runde 1): unter Linux gilt der Vertrag wie unter Windows — freigeschaltet wie
        // „Prompt“ startet die Aufnahme der Anweisung (#79, U2), ohne Freischaltung „mode-locked“ und nichts ans Modell.
        var host = Host(promptEnabled);
        var flow = new LinuxSelectionFlow(host.Controller, new PrimarySelection(new XclipRunner(), _ => null),
            _ => throw new InvalidOperationException("kein Wähler bei --stage"), _ => { });
        host.ProcessSelection = (s, _) => flow.RunAsync(s); // wie App.StartLinuxInput

        var response = await RunCliAsync(host, stage);

        Assert.Equal(promptEnabled ? ("instruction", true) : ("mode-locked", false), (response.Message, response.Ok));
        Assert.Equal(promptEnabled, _recorder.Running);
        Assert.Empty(_rewriter.Calls);
        Assert.Equal("", _rig.Keys.Target);
        Assert.Equal(0, _pipeline.Runs);
    }

    [Fact]
    public void Profile_stage_falls_back_without_unlock()
    {
        using (var locked = new ControllerFixture(new WhisperLoomSettings { Refine = new RefineSettings { PromptEnabled = false } }))
        {
            foreach (var stage in new[] { "instruct", "prompt" })
            {
                Assert.NotEqual(stage, locked.Controller.ProfileStage(new AppProfile { Stage = stage }).Key());
            }
        }
        using var unlocked = new ControllerFixture(new WhisperLoomSettings { Refine = new RefineSettings { PromptEnabled = true } });
        Assert.Equal(RefineMode.Instruct, unlocked.Controller.ProfileStage(new AppProfile { Stage = "instruct" }));
    }

    [Theory]
    [InlineData("instruct", true)]
    [InlineData("instruction", true)]
    [InlineData("Instruction", true)]
    [InlineData("PROMPT", true)]
    [InlineData("custom", true)]
    [InlineData("polish", false)]
    public void Central_list_marks_every_key_that_needs_the_unlock(string key, bool locked)
    {
        Assert.Equal(locked, ModeSlots.IsLocked(new RefineSettings { PromptEnabled = false }, key));
        Assert.False(ModeSlots.IsLocked(new RefineSettings { PromptEnabled = true }, key));
    }

    // --- Vertrag V7: auch unter IT-Sperre nur mit Freischaltung ------------------------------------------------------

    [AvaloniaFact]
    public async Task It_lock_without_unlock_offers_no_rewrite_in_the_picker()
    {
        var (host, flow) = Windows(promptEnabled: false, itLock: true);

        await flow.HandleAsync(HotkeyAction.Selection); // Kombi bzw. Tray: derselbe Wähler
        Assert.Equal(["beautify"], flow.Picker!.Options.Select(o => o.Key));
        // Ziffer bzw. Wahl mit dem Schlüssel, den der Wähler nicht mehr anbietet.
        Assert.Equal("mode-locked", await flow.ChooseSelectionAsync(InputFlow.InstructionKey));
        Assert.Empty(_rewriter.Calls);
        Assert.False(_recorder.Running);
        Assert.Equal(DictationState.Idle, host.Controller.State);
    }

    [AvaloniaTheory]
    [InlineData("instruction")]
    [InlineData("instruct")]
    [InlineData("INSTRUCTION")]
    public async Task It_lock_without_unlock_cli_alias_sends_nothing_to_the_model(string stage)
    {
        var (host, flow) = Windows(promptEnabled: false, itLock: true);

        var response = await RunCliAsync(host, stage);

        Assert.False(response.Ok);
        Assert.Contains(response.Message, new[] { "mode-locked", "stage-unavailable" });
        Assert.False(_recorder.Running);
        await flow.HandleAsync(HotkeyAction.Selection);
        Assert.Empty(_rewriter.Calls);
        Assert.Equal("", _rig.Keys.Target);
    }

    [AvaloniaFact]
    public async Task It_lock_with_unlock_keeps_the_rewrite()
    {
        var (host, flow) = Windows(promptEnabled: true, itLock: true);

        await flow.HandleAsync(HotkeyAction.Selection);
        Assert.Equal(["beautify", InputFlow.InstructionKey], flow.Picker!.Options.Select(o => o.Key));
        Assert.Equal("instruction", await flow.ChooseSelectionAsync(InputFlow.InstructionKey));
        await flow.HandleAsync(HotkeyAction.Selection);
        Assert.Equal("Mach es kürzer", Assert.Single(_rewriter.Calls).Instruction);
        Assert.Equal(DictationState.Idle, host.Controller.State);
    }
}
