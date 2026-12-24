using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Output;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.History;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// Sicherheits-Audit 2026-12-09 (sec-wl-desktop), Befund F7: Steuerzeichen im Ausgabetext. Der Text geht hier direkt an die
/// Ausgabe-Stellen der App (Tastensender, Zwischenablage beim Einfügen, Zwischenablage-Senke) – wie ein alter Verlaufseintrag
/// oder ein Text, der nicht frisch aus der Pipeline kommt. Eingabe und Fenster sind die Fakes der vorhandenen Tests.
/// </summary>
public sealed class SecOutputControlCharsTest
{
    /// <summary>Beispiel aus dem Audit: SI (U+000F), ESC, Rückschritt.</summary>
    private const string Dirty = "echo a\u000f\u001b\u0008b";

    [Fact]
    public async Task P4_Steuerzeichen_gehen_nicht_als_Tasten_in_eine_Konsole()
    {
        var rig = new InsertRig();
        rig.Windows.Processes[42] = "cmd.exe";

        await rig.Inserter.InsertAsync(42, Dirty, InsertMode.Type, pressEnter: false, CancellationToken.None, customMode: true);

        Assert.DoesNotContain(rig.Keys.Target, char.IsControl);
        Assert.Equal("echo ab", rig.Keys.Target);
    }

    [Fact]
    public async Task Einfuegen_bringt_den_bereinigten_Text_ins_Ziel_und_in_die_Zwischenablage()
    {
        var rig = new InsertRig();

        var outcome = await rig.Inserter.InsertAsync(
            42, "eins\u2028zwei\u202e\u001b", InsertMode.Paste, pressEnter: false, CancellationToken.None, alwaysCopy: true);

        Assert.Equal(InsertOutcome.Pasted, outcome);
        Assert.Equal("eins zwei", rig.Keys.Target); // was Strg+V ins Ziel brachte
        Assert.Equal("eins zwei", rig.Clipboard.Text); // was danach in der Zwischenablage bleibt („immer kopieren“)
    }

    /// <summary>
    /// Review-Fund: „Erneut einfügen“ eines alten Eintrags geht ohne Textregeln und ohne eigenen Modus in die Konsole. Aus einem
    /// Zeilentrenner darf dabei kein Zeilenumbruch werden, sonst führt sie die erste Zeile aus.
    /// </summary>
    [Theory]
    [InlineData("befehl1\u2028befehl2")]
    [InlineData("befehl1\u2029befehl2")]
    [InlineData("befehl1\u0085befehl2")]
    [InlineData("befehl1\u000bbefehl2")]
    [InlineData("befehl1\u000cbefehl2")]
    public async Task Einfuegen_in_eine_Konsole_macht_aus_Zeilentrennern_keinen_Umbruch(string old)
    {
        var rig = new InsertRig();
        rig.Windows.Processes[42] = "cmd.exe";

        var outcome = await rig.Inserter.InsertAsync(42, old, InsertMode.Paste, pressEnter: false, CancellationToken.None);

        Assert.Equal(InsertOutcome.Pasted, outcome);
        Assert.Equal("befehl1 befehl2", rig.Keys.Target);
    }

    [Fact]
    public async Task Nur_Zwischenablage_und_Ausweichweg_kopieren_den_bereinigten_Text()
    {
        var rig = new InsertRig();

        Assert.Equal(InsertOutcome.ClipboardOnly, await rig.Inserter.InsertAsync(42, Dirty, InsertMode.ClipboardOnly, pressEnter: false, CancellationToken.None));
        Assert.Equal("echo ab", rig.Clipboard.Text);

        rig.Clipboard.Text = "alt";
        Assert.Equal(InsertOutcome.TargetGone, await rig.Inserter.InsertAsync(IntPtr.Zero, Dirty, InsertMode.Paste, pressEnter: false, CancellationToken.None));
        Assert.Equal("echo ab", rig.Clipboard.Text);
    }

    [Fact]
    public async Task Zwischenablage_Senke_gibt_den_bereinigten_Text_an_das_Werkzeug()
    {
        var runner = new RecordingRunner();
        var sink = new ClipboardOutputSink(runner, [("fake-copy", [])]);

        await sink.WriteAsync(Dirty + "\u2029Ende", CancellationToken.None);

        Assert.Equal("echo ab Ende", runner.Stdin);
    }

    [Fact]
    public async Task Zeilentrenner_werden_beim_Tippen_in_eine_Konsole_zu_einer_Zeile()
    {
        var rig = new InsertRig();
        rig.Windows.Processes[42] = "cmd.exe";

        await rig.Inserter.InsertAsync(42, "dir\u2028del x\u0085y", InsertMode.Type, pressEnter: false, CancellationToken.None);

        Assert.Equal("dir del x y", rig.Keys.Target);
    }

    [Fact]
    public async Task Text_nur_aus_Steuerzeichen_wird_zu_leerem_Text()
    {
        var rig = new InsertRig();

        Assert.Equal(InsertOutcome.Empty, await rig.Inserter.InsertAsync(42, "\u001b\u0007", InsertMode.Type, pressEnter: true, CancellationToken.None));
        Assert.Equal(("", 0, "alt"), (rig.Keys.Target, rig.Keys.Enters, rig.Clipboard.Text));

        var runner = new RecordingRunner();
        await new ClipboardOutputSink(runner, [("fake-copy", [])]).WriteAsync("\u001b\u0007", CancellationToken.None);
        Assert.Equal("", runner.Stdin); // wie „nichts erkannt“: leerer Text, keine Steuerzeichen
    }

    [Fact]
    public async Task Einfuegen_zaehlt_die_entfernten_Steuerzeichen()
    {
        var rig = new InsertRig();

        await rig.Inserter.InsertAsync(42, Dirty + "\u2028", InsertMode.Paste, pressEnter: false, CancellationToken.None);
        Assert.Equal(4, rig.Inserter.LastControlChars);

        await rig.Inserter.InsertAsync(42, "sauber\n", InsertMode.Paste, pressEnter: false, CancellationToken.None);
        Assert.Equal(0, rig.Inserter.LastControlChars);
    }

    [Fact]
    public async Task Ausgabedatei_bekommt_den_bereinigten_Text()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wl-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var file = Path.Combine(dir, "out.txt");
            await new FileOutputSink(file).WriteAsync(Dirty + "\u2029Ende\n", CancellationToken.None);
            Assert.Equal("echo ab Ende\n", await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // AppHost läuft auf dem UI-Thread (setzt die UI-Sprache, an der Bindungen hängen).
    [AvaloniaFact]
    public async Task Kopieren_aus_dem_Verlauf_zaehlt_und_prueft_den_bereinigten_Text()
    {
        using var f = new ControllerFixture();
        var sink = new CaptureSink();
        var host = new AppHost(new AppOptions(f.DataDir), new MemorySecretStore(), _ => f.Pipeline, f.Recorder, sink);

        Assert.False(await host.CopyTextAsync("\u001b\u0007")); // nichts übrig: weder „kopiert“ noch eine geleerte Zwischenablage
        Assert.Empty(sink.Written);
        Assert.Equal((0, 0), host.CopyCount);

        Assert.True(await host.CopyTextAsync(Dirty));
        Assert.Equal(["echo ab"], sink.Written);
        Assert.Contains(" copy status=ok chars=7\n", f.LogText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Neu_verarbeiten_uebernimmt_den_alten_Rohtext_bereinigt()
    {
        using var f = new ControllerFixture(new WhisperLoomSettings { Refine = new RefineSettings { Stage = "off" } });
        const string raw = Dirty + "\u2028dir"; // der Zeilentrenner wird kein Umbruch: eingefügt in eine Konsole liefe sonst die erste Zeile
        var old = new HistoryEntry(FileHistoryStore.NewId(f.Now), f.Now, "de", 1000, raw, raw, Refinement.Off, "Fake-STT");
        await f.History.AddAsync(old, CancellationToken.None);
        f.Now = f.Now.AddMinutes(1);

        Assert.Equal("done", await f.Controller.ReprocessAsync("polish", old.Id));

        Assert.Equal("echo ab dir", f.Controller.LastRaw);
        var history = await f.History.ListAsync(CancellationToken.None);
        Assert.Equal(["echo ab dir", raw], history.Select(e => e.Raw)); // der alte Eintrag bleibt, wie er ist
    }

    [AvaloniaFact]
    public async Task Diktat_Log_nennt_nur_die_Zahl_der_Steuerzeichen()
    {
        using var f = new ControllerFixture(pipeline: new CountingPipeline());

        f.Controller.Start();
        Assert.Equal("done", await f.Controller.StopAsync());

        var line = Assert.Single(f.LogText.Split('\n'), l => l.Contains(" dictation status=ok ", StringComparison.Ordinal));
        Assert.Contains(" controlChars=3 ", line, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", f.LogText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Liefert ein Diktat, dessen Antworten drei Steuerzeichen enthielten.</summary>
    private sealed class CountingPipeline : IDictationPipeline
    {
        public Task<DictationResult> RunAsync(DictationRequest request, CancellationToken ct) => Task.FromResult(
            new DictationResult("geheimer text", "de", 1000, new RefinedText(request.Refinement, "Geheimer Text.", ControlChars: 3), "Fake-STT"));

        public Task<RefinedText> RefineAsync(string raw, string language, Refinement refinement, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    [AvaloniaFact]
    public async Task Buehne_kopiert_Rohtext_und_Ergebnis_ohne_Steuerzeichen()
    {
        using var f = new ControllerFixture(new WhisperLoomSettings());
        f.Controller.LastRaw = Dirty;
        f.Controller.LastResult = "eins\u202ezwei";
        var window = new StageWindow(new StageViewModel(f.Controller));
        window.Show();

        Click(window, "CopyRawButton");
        Assert.Equal("echo ab", await window.Clipboard!.TryGetTextAsync());

        Click(window, "CopyResultButton");
        Assert.Equal("einszwei", await window.Clipboard!.TryGetTextAsync());
        window.Close();
    }

    private static void Click(StageWindow window, string button)
    {
        window.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Steht für wl-copy bzw. xclip: merkt sich, was es über die Standardeingabe bekäme.</summary>
    private sealed class RecordingRunner : IProcessRunner
    {
        public string? Stdin { get; private set; }

        public Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<int> RunUntilExitAsync(string file, IReadOnlyList<string> args, string stdin, TimeSpan timeout, CancellationToken ct)
        {
            Stdin = stdin;
            return Task.FromResult(0);
        }
    }
}
