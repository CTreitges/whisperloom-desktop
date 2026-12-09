using Avalonia.Headless.XUnit;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// Vertrag Nachtrag V2 (Konzept §5): Text aus einem eigenen Modus geht in Konsolen und Terminals ohne automatisches Enter
/// und mit Zeilenumbrüchen als Leerzeichen hinaus — beim Tippen und beim Einfügen, gleiche Erkennung wie beim Tippen von
/// Umbrüchen (<c>SelectionCapture.IsConsole</c>). Nachbarwege: „Nach Anweisung“ und eingebaute Modi bleiben, wie sie
/// waren; außerhalb von Konsolen ändert sich nichts. Echter Weg: Diktat → <see cref="Services.DictationController"/> →
/// <see cref="InsertOutputSink"/> → <see cref="TextInserter"/> (nur Eingabe und Fenster sind Fakes).
/// </summary>
public sealed class CustomModesTerminalTest : IDisposable
{
    private const string Raw = "dir\r\nrm -rf x\nexit";

    private readonly InsertRig _rig = new();
    private ControllerFixture? _f;

    public void Dispose() => _f?.Dispose();

    private static WhisperLoomSettings Settings(bool custom, string stage = "polish") => new()
    {
        Output = new OutputSettings { PressEnter = true },
        Refine = new RefineSettings
        {
            Stage = stage,
            PromptEnabled = true,
            CustomModes = [new CustomMode { Id = "befehl", Name = "Befehl", Instruction = "Mach daraus Befehle." }],
            CustomActive = custom ? "befehl" : "",
        },
    };

    private async Task<string> DictateAsync(WhisperLoomSettings settings, string process, InsertMode mode)
    {
        _rig.Windows.Processes[42] = process;
        var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => mode, () => _f!.Controller.Settings.Output);
        _f = new ControllerFixture(settings, sink);
        _f.Pipeline.RawText = Raw;
        sink.Arm(42);
        _f.Controller.Start();
        await _f.Controller.StopAsync();
        return _rig.Keys.Target;
    }

    [AvaloniaTheory]
    [InlineData("cmd.exe", InsertMode.Paste)]
    [InlineData("WindowsTerminal.exe", InsertMode.Paste)]
    [InlineData("powershell", InsertMode.Type)]
    public async Task Custom_mode_into_a_console_has_no_enter_and_one_line(string process, InsertMode mode)
    {
        var sent = await DictateAsync(Settings(custom: true), process, mode);

        Assert.DoesNotContain('\n', sent);
        Assert.DoesNotContain('\r', sent);
        Assert.EndsWith("dir rm -rf x exit", sent, StringComparison.Ordinal);
        Assert.Equal(0, _rig.Keys.Enters);
    }

    [AvaloniaTheory]
    [InlineData("instruct")]
    [InlineData("polish")]
    public async Task Instruct_and_builtin_modes_into_a_console_paste_as_before(string stage)
    {
        var sent = await DictateAsync(Settings(custom: false, stage), "cmd.exe", InsertMode.Paste);

        Assert.EndsWith(Raw, sent, StringComparison.Ordinal);
        Assert.Equal(1, _rig.Keys.Enters);
    }

    [AvaloniaFact]
    public async Task Custom_mode_outside_consoles_keeps_line_breaks_and_enter()
    {
        var sent = await DictateAsync(Settings(custom: true), "notepad.exe", InsertMode.Paste);

        Assert.EndsWith(Raw, sent, StringComparison.Ordinal);
        Assert.Equal(1, _rig.Keys.Enters);
    }

    [Fact]
    public async Task Inserter_drops_enter_and_line_breaks_only_for_custom_mode_in_a_console()
    {
        var builtin = new InsertRig();
        _rig.Windows.Processes[42] = builtin.Windows.Processes[42] = "cmd.exe";

        await _rig.Inserter.InsertAsync(42, "a\nb", InsertMode.Paste, pressEnter: true, CancellationToken.None, customMode: true);
        await builtin.Inserter.InsertAsync(42, "a\nb", InsertMode.Paste, pressEnter: true, CancellationToken.None);

        Assert.Equal(("a b", 0), (_rig.Keys.Target, _rig.Keys.Enters));
        Assert.Equal(("a\nb", 1), (builtin.Keys.Target, builtin.Keys.Enters));
    }
}
