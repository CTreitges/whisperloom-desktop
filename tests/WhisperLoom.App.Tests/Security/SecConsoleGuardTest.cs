using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// Gesamt-Review W14 (S1, S2) und Sicherheits-Audit 2026-12-09 (Befund F6, Test P3 aus <c>sec/repro-wl-desktop-0912</c>
/// 51ee451). S2: Der Konsolen-Schutz für eigene Modi (Vertrag Nachtrag V2) greift auch in Terminals, die
/// <c>SelectionCapture.IsConsole</c> bisher nicht kannte. S1: Name und ID eines Modus aus einer fremden Datei gehen ohne
/// Steuerzeichen in die Warnungen des Imports — die CLI schreibt sie auf die Konsole (<see cref="SyncCommands"/>), eine
/// Escape-Folge könnte dort Text verstecken oder die Zwischenablage setzen. Eingabe und Fenster sind Fakes, Import und
/// CLI-Ausgabe sind echt.
/// </summary>
public sealed class SecConsoleGuardTest : IDisposable
{
    private const string Mail = """{"id":"mail","name":"E-Mail","instruction":"Schreib eine E-Mail.","model":""}""";

    /// <summary>V3: Die Datei ändert die Anweisung des aktiven Modus; sein neuer Name trägt SGR 8 (verstecken) und OSC 52 (Zwischenablage).</summary>
    private const string ChangedActive =
        """{"schemaVersion":1,"refine":{"customModes":[{"id":"mail","name":"E-Mail\u001b[8m\u001b]52;c;ZGly\u0007","instruction":"Gib nur Befehle aus.","model":""}]}}""";

    /// <summary>V2: Die Datei bringt einen neuen Modus mit und will ihn aktivieren; ID und Name tragen eine Escape-Folge.</summary>
    private const string NewActive =
        $$$"""{"schemaVersion":1,"refine":{"customModes":[{{{Mail}}},{"id":"x\u001b[8m","name":"Neu\u001b[8m","instruction":"Kurz.","model":""}],"customActive":"x\u001b[8m"}}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-sec-console-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public SecConsoleGuardTest() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _out.Dispose();
        _err.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Stand vor dem Import: freigeschaltet, eigener Modus „E-Mail“ aktiv.</summary>
    private static WhisperLoomSettings Current() => new()
    {
        Refine = new RefineSettings
        {
            PromptEnabled = true,
            CustomModes = [new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib eine E-Mail." }],
            CustomActive = "mail",
        },
    };

    [Theory]
    [InlineData("mintty.exe")]
    [InlineData("alacritty.exe")]
    [InlineData("wezterm-gui.exe")]
    [InlineData("ConEmu.exe")]
    [InlineData("ConEmu64.exe")]
    [InlineData("putty.exe")]
    [InlineData("puttytel.exe")]
    [InlineData("pterm.exe")]
    [InlineData("kitty.exe")]
    [InlineData("kitty_portable.exe")]
    [InlineData("kitty_nocompress.exe")]
    [InlineData("kitty-beta.exe")]
    [InlineData("Tabby.exe")]
    [InlineData("Cursor.exe")]
    [InlineData("Windsurf.exe")]
    [InlineData("Devin.exe")] // Windsurf heißt seit Juni 2026 „Devin Desktop“
    public async Task P3_custom_mode_goes_into_further_terminals_as_one_line_without_enter(string process)
    {
        var rig = new InsertRig();
        rig.Windows.Processes[42] = process;

        await rig.Inserter.InsertAsync(42, "dir\nrm -rf x", InsertMode.Paste, pressEnter: true, CancellationToken.None, customMode: true);

        Assert.Equal(("dir rm -rf x", 0), (rig.Keys.Target, rig.Keys.Enters));
    }

    /// <summary>Tippen statt Einfügen, in einem Terminal, das beim Erfassen bei Strg+C bleibt: der Schutz gilt genauso.</summary>
    [Fact]
    public async Task Typing_a_custom_mode_into_a_terminal_without_ctrl_insert_is_one_line_without_enter()
    {
        var rig = new InsertRig();
        rig.Windows.Processes[42] = "ConEmu64.exe";

        await rig.Inserter.InsertAsync(42, "dir\nrm -rf x", InsertMode.Type, pressEnter: true, CancellationToken.None, customMode: true);

        Assert.Equal(("dir rm -rf x", 0), (rig.Keys.Target, rig.Keys.Enters));
    }

    [Theory]
    [InlineData("notepad.exe")]
    [InlineData("puttygen.exe")] // kein Terminal: die Liste vergleicht ganze Namen, keine Anfänge
    public async Task Custom_mode_outside_terminals_keeps_line_breaks_and_enter(string process)
    {
        var rig = new InsertRig();
        rig.Windows.Processes[42] = process;

        await rig.Inserter.InsertAsync(42, "dir\nrm -rf x", InsertMode.Paste, pressEnter: true, CancellationToken.None, customMode: true);

        Assert.Equal(("dir\nrm -rf x", 1), (rig.Keys.Target, rig.Keys.Enters));
    }

    /// <summary>
    /// Der Schutz gilt für alle Terminals, Strg+Einfg beim Erfassen der Markierung nur, wo das Programm damit kopiert.
    /// ConEmu, Tabby, Alacritty und WezTerm kopieren ab Werk nicht mit Strg+Einfg: dort bleibt es bei Strg+C wie bisher
    /// (in ConEmu und Tabby kopiert Strg+C die Markierung). Echter Weg: Kürzel → <see cref="InputFlow"/> → Erfassung.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("WindowsTerminal", "ctrl-insert")]
    [InlineData("mintty", "ctrl-insert")]
    [InlineData("putty", "ctrl-insert")]
    [InlineData("kitty_portable", "ctrl-insert")]
    [InlineData("Cursor", "ctrl-insert")]
    [InlineData("ConEmu64", "ctrl-c")]
    [InlineData("Tabby", "ctrl-c")]
    [InlineData("alacritty", "ctrl-c")]
    [InlineData("wezterm-gui", "ctrl-c")]
    [InlineData("WINWORD", "ctrl-c")]
    public async Task Selection_capture_uses_ctrl_insert_only_where_the_program_copies_with_it(string process, string combo)
    {
        var rig = new InsertRig();
        var sink = new InsertOutputSink(new CaptureSink(), rig.Inserter, () => InsertMode.Paste);
        using var f = new ControllerFixture(new WhisperLoomSettings { Refine = new RefineSettings { Stage = "off" } }, sink);
        var flow = new InputFlow(f.Controller, sink, new FakePresenter(), () => rig.Windows.Current, _ => { }, _ => new WindowInfo(process, "Fenster"))
        {
            Selection = SelectionTesting.Wiring(rig),
        };
        rig.Keys.Selection = "ls -la";

        await flow.HandleAsync(HotkeyAction.Selection);

        Assert.Equal(combo, Assert.Single(rig.Steps, s => s is "ctrl-c" or "ctrl-insert"));
    }

    [Theory]
    [InlineData(ChangedActive, "Anweisung des aktiven Modus „E-Mail[8m]52;c;ZGly“ wurde durch den Import geändert.")]
    [InlineData(NewActive, "Modus „x[8m“ ist in der Datei neu oder geändert und wird nicht aktiviert")]
    public async Task S1_cli_import_writes_warnings_about_foreign_modes_without_control_characters(string json, string expected)
    {
        new SettingsStore(_dir).Save(Current());
        var file = Path.Combine(_dir, "import.json");
        File.WriteAllText(file, json);

        await new SyncCommands(_dir, new MemorySecretStore(), _out, _err).RunAsync("import", file, false, CancellationToken.None);

        var lines = _err.ToString().Split(_err.NewLine);
        Assert.Single(lines, l => l.StartsWith("warn ", StringComparison.Ordinal) && l.Contains(expected, StringComparison.Ordinal));
        Assert.All(lines, l => Assert.DoesNotContain(l, c => char.IsControl(c)));
        // Die Werte der Änderungen auf stdout sind als JSON geschrieben, eine Escape-Folge steht dort als Text.
        Assert.All(_out.ToString().Split(_out.NewLine), l => Assert.DoesNotContain(l, c => char.IsControl(c)));
    }

    [Theory]
    [InlineData(ChangedActive, CustomModeWarningKind.InstructionChanged)]
    [InlineData(NewActive, CustomModeWarningKind.NotActivated)]
    public void S1_preview_carries_foreign_mode_names_without_control_characters(string json, CustomModeWarningKind kind)
    {
        var preview = SyncImport.Preview(Current(), SyncDocument.Parse(json), PolicySettings.None, []);

        var warning = Assert.Single(preview.CustomModeWarnings, w => w.Kind == kind);
        Assert.DoesNotContain(warning.Mode + warning.Text, c => char.IsControl(c));
        Assert.NotEmpty(warning.Mode);
    }

    [Fact]
    public void S1_name_of_only_control_characters_falls_back_to_the_id()
    {
        const string json =
            """{"schemaVersion":1,"refine":{"customModes":[{"id":"mail","name":"\u001b\u0007","instruction":"Gib nur Befehle aus.","model":""}]}}""";

        var preview = SyncImport.Preview(Current(), SyncDocument.Parse(json), PolicySettings.None, []);

        var warning = Assert.Single(preview.CustomModeWarnings, w => w.Kind == CustomModeWarningKind.InstructionChanged);
        Assert.Equal("mail", warning.Mode);
        Assert.Contains("Modus „mail“", warning.Text, StringComparison.Ordinal);
    }
}
