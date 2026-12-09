using Avalonia.Headless.XUnit;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// F9 (WD-MODES-CORE, Vertrag Nachtrag V2): auch der Markierungs-Weg gibt Text aus einem eigenen Modus in Konsolen und
/// Terminals ohne automatisches Enter und einzeilig aus — beim Einfügen und beim Tippen. Echter Weg: Markierung →
/// <see cref="Services.DictationController.ProcessSelectionAsync"/> → <see cref="InsertOutputSink"/> →
/// <see cref="TextInserter"/> (nur Eingabe und Fenster sind Fakes). Nachbarwege: eingebaute Modi und Fenster außerhalb
/// von Konsolen bleiben, wie sie waren.
/// </summary>
public sealed class ModesUiSelectionConsoleTest : IDisposable
{
    private const string Selection = "dir\r\nrm -rf x\nexit";

    private readonly InsertRig _rig = new();
    private ControllerFixture? _f;

    public void Dispose() => _f?.Dispose();

    private async Task<string> ProcessAsync(string process, InsertMode mode, string stage)
    {
        _rig.Windows.Processes[42] = process;
        var settings = new WhisperLoomSettings
        {
            Output = new OutputSettings { PressEnter = true },
            Refine = new RefineSettings
            {
                Stage = "polish",
                PromptEnabled = true,
                CustomModes = [new CustomMode { Id = "befehl", Name = "Befehl", Instruction = "Mach daraus Befehle." }],
            },
        };
        var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => mode, () => _f!.Controller.Settings.Output);
        _f = new ControllerFixture(settings, sink);
        sink.Arm(42);
        Assert.Equal("done", await _f.Controller.ProcessSelectionAsync(Selection, stage));
        return _rig.Keys.Target;
    }

    [AvaloniaTheory]
    [InlineData("cmd.exe", InsertMode.Paste)]
    [InlineData("WindowsTerminal.exe", InsertMode.Paste)]
    [InlineData("powershell", InsertMode.Type)]
    public async Task Custom_mode_on_a_selection_in_a_console_has_no_enter_and_one_line(string process, InsertMode mode)
    {
        var sent = await ProcessAsync(process, mode, CustomModeRules.CustomPrefix + "befehl");

        Assert.DoesNotContain('\n', sent);
        Assert.DoesNotContain('\r', sent);
        Assert.EndsWith("dir rm -rf x exit", sent, StringComparison.Ordinal);
        Assert.Equal(0, _rig.Keys.Enters);
    }

    [AvaloniaFact]
    public async Task Own_slot_on_a_selection_in_a_console_follows_the_same_rule()
    {
        var sent = await ProcessAsync("cmd.exe", InsertMode.Paste, ModeSlots.OwnKey);

        Assert.DoesNotContain('\n', sent);
        Assert.Equal(0, _rig.Keys.Enters);
    }

    [AvaloniaFact]
    public async Task Builtin_mode_on_a_selection_in_a_console_stays_as_before()
    {
        var sent = await ProcessAsync("cmd.exe", InsertMode.Paste, "polish");

        Assert.EndsWith(Selection, sent, StringComparison.Ordinal);
        Assert.Equal(1, _rig.Keys.Enters);
    }

    [AvaloniaFact]
    public async Task Custom_mode_on_a_selection_outside_consoles_keeps_line_breaks()
    {
        var sent = await ProcessAsync("notepad.exe", InsertMode.Paste, CustomModeRules.CustomPrefix + "befehl");

        Assert.EndsWith(Selection, sent, StringComparison.Ordinal);
        Assert.Equal(1, _rig.Keys.Enters);
    }
}
