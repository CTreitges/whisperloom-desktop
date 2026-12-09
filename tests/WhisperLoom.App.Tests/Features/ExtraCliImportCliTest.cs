using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Instance;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// EXTRA-CLI-IMPORT (A): <c>WhisperLoom process-selection --stage instruct</c> prüft dieselbe Freischaltung wie der Wähler
/// (Vertrag: „Nach Anweisung“ freigeschaltet wie „Prompt“). Weg wie in der App: Befehlszeile → <see cref="AppHost.ExecuteAsync"/>
/// (IPC-Verb, Exit = <c>Ok ? 0 : 1</c>) → <see cref="InputFlow.ProcessSelectionFromCliAsync"/>, verdrahtet wie
/// <c>App.StartWindowsInput</c>.
/// </summary>
public sealed class ExtraCliImportCliTest : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "wl-cli-import-" + Guid.NewGuid().ToString("N"));
    private readonly InsertRig _rig = new();
    private readonly FakePresenter _ui = new();
    private readonly FakeRewriter _rewriter = new();
    private readonly FakeDictationPipeline _pipeline = new() { RawText = "Mach es kürzer" };
    private readonly FakeRecorder _recorder = new();

    public void Dispose() => Directory.Delete(_data, recursive: true);

    private (AppHost Host, InputFlow Flow) Start(bool promptEnabled)
    {
        new SettingsStore(_data).Save(new WhisperLoomSettings { Refine = new RefineSettings { Stage = "off", PromptEnabled = promptEnabled } });
        var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste);
        var host = new AppHost(new AppOptions(_data), new MemorySecretStore(), _ => _pipeline, _recorder, sink);
        host.Controller.Rewriter = _rewriter;
        _rig.Windows.Alive.Add(7);
        var flow = new InputFlow(host.Controller, sink, _ui, () => _rig.Windows.Current, _ => { },
            _ => new WindowInfo("notepad", "Unbenannt - Editor")) { Selection = SelectionTesting.Wiring(_rig) };
        // Wie App.StartWindowsInput.
        host.ProcessSelection = (stage, tray) => tray ? flow.ProcessSelectionFromTrayAsync() : flow.ProcessSelectionFromCliAsync(stage);
        return (host, flow);
    }

    private static Task<IpcResponse> RunCliAsync(AppHost host, params string[] args)
    {
        var request = CommandLine.Parse(args);
        return host.ExecuteAsync(request.Verb!, request.Args);
    }

    [AvaloniaFact]
    public async Task Instruct_without_unlock_fails_with_a_hint_and_sends_nothing_to_the_model()
    {
        var (host, flow) = Start(promptEnabled: false);
        _rig.Keys.Selection = "Ein markierter Satz.";

        var response = await RunCliAsync(host, "process-selection", "--stage", "instruct");

        Assert.Equal(("mode-locked", false), (response.Message, response.Ok)); // Exit 1
        Assert.Equal(Loc.Instance["Nav_ModesLockedHint"], _ui.Hints[^1].Message);
        Assert.Equal(DictationState.Idle, host.Controller.State);
        Assert.False(_recorder.Running);
        Assert.False(_ui.Overlay);
        // Auch ein folgender Druck der Kombi schickt die Markierung nicht ans Modell.
        await flow.HandleAsync(HotkeyAction.Selection);
        Assert.Empty(_rewriter.Calls);
        Assert.Equal(0, _pipeline.Runs);
        Assert.Equal("", _rig.Keys.Target);
    }

    [AvaloniaFact]
    public async Task Instruct_with_unlock_rewrites_as_before()
    {
        var (host, flow) = Start(promptEnabled: true);
        _rig.Keys.Selection = "Ein markierter Satz.";

        var response = await RunCliAsync(host, "process-selection", "--stage", "instruct");

        Assert.Equal(("instruction", true), (response.Message, response.Ok));
        Assert.Equal(DictationState.Recording, host.Controller.State);
        await flow.HandleAsync(HotkeyAction.Selection);
        var call = Assert.Single(_rewriter.Calls);
        Assert.Equal(("Ein markierter Satz.", "Mach es kürzer"), (call.Selection, call.Instruction));
    }

    [AvaloniaFact]
    public async Task Other_stages_behave_as_before_without_unlock()
    {
        var (host, _) = Start(promptEnabled: false);
        _rig.Keys.Selection = "per CLI";

        var polish = await RunCliAsync(host, "process-selection", "--stage", "polish");
        Assert.Equal(("done", true), (polish.Message, polish.Ok));
        Assert.Equal("[polish] per CLI", _rig.Keys.Target);

        // „Prompt“ war schon vorher gesperrt (Stufenliste), eigene Modi ebenso: unverändert „stage-unavailable“.
        foreach (var stage in new[] { "prompt", "custom" })
        {
            var locked = await RunCliAsync(host, "process-selection", "--stage", stage);
            Assert.Equal(("stage-unavailable", false), (locked.Message, locked.Ok));
        }
        // Vierter Fall (review-1): „Umschreiben …“ (InstructionKey) schickt wie „instruct“ Text plus Anweisung ans Modell.
        var instruction = await RunCliAsync(host, "process-selection", "--stage", InputFlow.InstructionKey);
        Assert.Equal(("mode-locked", false), (instruction.Message, instruction.Ok));
        Assert.Equal(DictationState.Idle, host.Controller.State);
        Assert.Empty(_rewriter.Calls);
    }
}
