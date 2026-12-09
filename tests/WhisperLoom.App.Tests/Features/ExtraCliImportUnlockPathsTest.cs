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

    private AppHost Host(bool promptEnabled)
    {
        new SettingsStore(_data).Save(new WhisperLoomSettings { Refine = new RefineSettings { Stage = "off", PromptEnabled = promptEnabled } });
        var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste);
        var host = new AppHost(new AppOptions(_data), new MemorySecretStore(), _ => _pipeline, _recorder, sink);
        host.Controller.Rewriter = _rewriter;
        return host;
    }

    /// <summary>Wie <c>App.StartWindowsInput</c>.</summary>
    private (AppHost Host, InputFlow Flow) Windows(bool promptEnabled)
    {
        var host = Host(promptEnabled);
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
    public async Task Linux_cli_never_rewrites_by_instruction(string stage, bool promptEnabled)
    {
        var host = Host(promptEnabled);
        var flow = new LinuxSelectionFlow(host.Controller, new PrimarySelection(new XclipRunner(), _ => null),
            _ => throw new InvalidOperationException("kein Wähler bei --stage"), _ => { });
        host.ProcessSelection = (s, _) => flow.RunAsync(s); // wie App.StartLinuxInput

        var response = await RunCliAsync(host, stage);

        Assert.Equal(("stage-unavailable", false), (response.Message, response.Ok));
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
    [InlineData("instruct", false, true)]
    [InlineData("instruction", false, true)]
    [InlineData("Instruction", false, true)]
    [InlineData("PROMPT", false, true)]
    [InlineData("custom", false, true)]
    [InlineData("polish", false, false)]
    [InlineData("instruction", true, false)] // IT-Sperre: „Umschreiben …“ wie bisher frei
    [InlineData("instruct", true, true)]
    public void Central_list_marks_every_key_that_needs_the_unlock(string key, bool stageLocked, bool locked)
    {
        Assert.Equal(locked, ModeSlots.IsLocked(new RefineSettings { PromptEnabled = false }, key, stageLocked));
        Assert.False(ModeSlots.IsLocked(new RefineSettings { PromptEnabled = true }, key, stageLocked));
    }
}
