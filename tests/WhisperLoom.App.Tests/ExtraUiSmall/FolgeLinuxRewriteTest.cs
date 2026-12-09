using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Audio;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Design;
using WhisperLoom.App.Features.Selection;
using WhisperLoom.App.Tests.Features;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Linux;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tray;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.ExtraUiSmall;

/// <summary>
/// FOLGE-LINUX-REWRITE: Unter Linux merkt sich <see cref="LinuxSelectionFlow"/> die Markierung, solange die Anweisung
/// aufgenommen wird. Endet diese Aufnahme auf einem anderen Weg als dem nächsten <c>toggle</c> (Verb <c>cancel</c>, Verb
/// <c>stop</c>, Tray, Fehlgriff zu kurz), darf die alte Markierung das nächste Diktat nicht kapern: Ein Start per Verb
/// <c>start</c> oder Tray und danach <c>toggle</c> gibt das Diktat normal aus. Echter Ablauf wie <c>App.StartLinuxInput</c>:
/// <see cref="AppHost.ExecuteAsync"/> mit den Verben, Wähler-Fenster mit Ziffer 4, Tray-Eintrag „Aufnahme starten“.
/// </summary>
public sealed class FolgeLinuxRewriteTest : IDisposable
{
    private const string Instruction = "mach daraus eine Liste";
    private const string Dictation = "normales Diktat ohne Markierung";

    private readonly string _data = Path.Combine(Path.GetTempPath(), "wl-folge-rewrite-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDictationPipeline _pipeline = new() { RawText = Instruction };
    private readonly FakeRewriter _rewriter = new();
    private readonly CaptureSink _sink = new();
    private readonly LengthRecorder _recorder = new();

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    /// <summary>Rekorder mit einstellbarer Länge (16 000 Samples = 1 s; unter 0,3 s verwirft der Controller als Fehlgriff).</summary>
    private sealed class LengthRecorder : IAudioRecorder
    {
        public int Samples { get; set; } = 16_000;

        public bool Running { get; private set; }

        public double Level => Running ? 0.6 : 0;

        public void Start(string? microphone) => Running = true;

        public void Pause() => Running = false;

        public void Resume() => Running = true;

        public AudioBuffer Stop()
        {
            Running = false;
            return new AudioBuffer(new short[Samples]);
        }

        public void Cancel() => Running = false;
    }

    private sealed class Runner(string selection) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct) =>
            Task.FromResult(new ProcessResult(0, selection, ""));

        public Task<int> RunUntilExitAsync(string file, IReadOnlyList<string> args, string stdin, TimeSpan timeout, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    /// <summary>Wie <c>App.StartLinuxInput</c>: Primärauswahl, echtes Wähler-Fenster (Ziffer 4 = „Nach Anweisung“), <c>toggle</c> schließt ab.</summary>
    private AppHost Host()
    {
        Loc.Instance.SetLanguage("de");
        new SettingsStore(_data).Save(new WhisperLoomSettings { Refine = new RefineSettings { Stage = "off", PromptEnabled = true } });
        var host = new AppHost(new AppOptions(_data), new MemorySecretStore(), _ => _pipeline, _recorder, _sink);
        host.Controller.Rewriter = _rewriter;
        var flow = new LinuxSelectionFlow(host.Controller, new PrimarySelection(new Runner("alte Markierung"), _ => null), PickDigit4, _ => { });
        host.ProcessSelection = (stage, _) => flow.RunAsync(stage);
        host.FinishInstruction = flow.FinishInstructionAsync;
        return host;
    }

    private static Task<string?> PickDigit4(StagePickerViewModel picker)
    {
        var done = new TaskCompletionSource<string?>();
        picker.Chosen += key => done.TrySetResult(key);
        picker.Cancelled += () => done.TrySetResult(null);
        var window = new SelectionPickerWindow(noActivate: false) { DataContext = picker, Width = 320, Height = 420 };
        window.Show();
        ModesUiKit.Settle(window);
        window.View.Focus();
        window.KeyPress(Key.D4, RawInputModifiers.None, PhysicalKey.Digit4, "4");
        window.Close();
        return done.Task;
    }

    private static async Task<string> Verb(AppHost host, params string[] argv)
    {
        var request = CommandLine.Parse(argv);
        return (await host.ExecuteAsync(request.Verb!, request.Args)).Message;
    }

    /// <summary>Markieren → Wähler → Ziffer 4: die Aufnahme der Anweisung läuft.</summary>
    private static async Task StartInstructionAsync(AppHost host)
    {
        Assert.Equal("instruction", await Verb(host, "process-selection"));
        Assert.True(host.Controller.IsRecording);
    }

    /// <summary>Nach dem Start einer normalen Aufnahme: <c>toggle</c> gibt das Diktat aus, nichts wird umgeschrieben.</summary>
    private async Task AssertToggleDictatesNormallyAsync(AppHost host)
    {
        Assert.True(host.Controller.IsRecording);
        _pipeline.RawText = Dictation;
        Assert.Equal("done", await Verb(host, "toggle"));
        Assert.Empty(_rewriter.Calls);
        Assert.Equal(Dictation, _sink.Written[^1]);
        Assert.DoesNotContain(_sink.Written, w => w.StartsWith("[rewrite]", StringComparison.Ordinal));
        Assert.Equal(DictationState.Idle, host.Controller.State);
    }

    [AvaloniaFact]
    public async Task FolgeLinuxRewrite_cancel_then_start_verb_then_toggle_dictates_normally()
    {
        var host = Host();
        await StartInstructionAsync(host);

        Assert.Equal("cancelled", await Verb(host, "cancel"));
        Assert.Equal("recording", await Verb(host, "start"));

        await AssertToggleDictatesNormallyAsync(host);
    }

    [AvaloniaFact]
    public async Task FolgeLinuxRewrite_stop_verb_then_start_verb_then_toggle_dictates_normally()
    {
        var host = Host();
        await StartInstructionAsync(host);

        Assert.Equal("done", await Verb(host, "stop")); // Aufnahme normal beendet (Bühne/Verb), nicht per toggle
        Assert.Equal("recording", await Verb(host, "start"));

        await AssertToggleDictatesNormallyAsync(host);
    }

    [AvaloniaFact]
    public async Task FolgeLinuxRewrite_cancel_then_tray_start_then_toggle_dictates_normally()
    {
        var host = Host();
        var tray = new TrayMenu(host.Controller, _ => { });
        var trayToggle = (IAsyncRelayCommand)((NativeMenuItem)tray.Menu.Items[0]).Command!;
        await StartInstructionAsync(host);

        Assert.Equal("cancelled", await Verb(host, "cancel"));
        await trayToggle.ExecuteAsync(null); // Tray „Aufnahme starten“

        await AssertToggleDictatesNormallyAsync(host);
    }

    [AvaloniaFact]
    public async Task FolgeLinuxRewrite_tray_stop_then_start_verb_then_toggle_dictates_normally()
    {
        var host = Host();
        var tray = new TrayMenu(host.Controller, _ => { });
        var trayToggle = (IAsyncRelayCommand)((NativeMenuItem)tray.Menu.Items[0]).Command!;
        await StartInstructionAsync(host);

        await trayToggle.ExecuteAsync(null); // Tray „Aufnahme beenden“ während der Anweisung
        Assert.False(host.Controller.IsRecording);
        Assert.Equal("recording", await Verb(host, "start"));

        await AssertToggleDictatesNormallyAsync(host);
    }

    [AvaloniaFact]
    public async Task FolgeLinuxRewrite_too_short_instruction_then_start_verb_then_toggle_dictates_normally()
    {
        var host = Host();
        await StartInstructionAsync(host);

        _recorder.Samples = 1_000; // < 0,3 s: Fehlgriff, die Aufnahme wird verworfen
        Assert.Equal("too-short", await Verb(host, "stop"));
        _recorder.Samples = 16_000;
        Assert.Equal("recording", await Verb(host, "start"));

        await AssertToggleDictatesNormallyAsync(host);
    }

    [AvaloniaFact]
    public async Task FolgeLinuxRewrite_cancel_then_toggle_start_then_toggle_dictates_normally()
    {
        // Kürzel der Desktop-Umgebung auf „toggle“: Start und Stopp beide per toggle.
        var host = Host();
        await StartInstructionAsync(host);

        Assert.Equal("cancelled", await Verb(host, "cancel"));
        Assert.Equal("recording", await Verb(host, "toggle"));

        await AssertToggleDictatesNormallyAsync(host);
    }

    [AvaloniaFact]
    public async Task FolgeLinuxRewrite_pause_and_resume_keep_the_instruction()
    {
        // Gegenprobe: Pause/Weiter beenden die Anweisungs-Aufnahme nicht; der nächste toggle schreibt die Markierung um.
        var host = Host();
        await StartInstructionAsync(host);

        Assert.Equal("paused", await Verb(host, "pause"));
        Assert.Equal("recording", await Verb(host, "resume"));
        Assert.Equal("done", await Verb(host, "toggle"));

        Assert.Equal(("alte Markierung", Instruction), (_rewriter.Calls.Single().Selection, _rewriter.Calls.Single().Instruction));
        Assert.Equal("[rewrite] " + Instruction, _sink.Written[^1]);
    }
}
