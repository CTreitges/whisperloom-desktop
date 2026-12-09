using Avalonia.Headless.XUnit;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// X-5 (WD-FIXES, Vertrag Nachtrag V2): „Erneut einfügen“ und Einfügen aus dem Tray-Verlauf kannten den Modus des Textes
/// nicht — ein Ergebnis eines eigenen Modus ging in Konsolen mehrzeilig hinaus. Jetzt führt der Verlauf die Kennung des
/// eigenen Modus mit (additiv), und beide Wege wenden die Konsolen-Regel an. Echter Weg: Diktat → Verlauf (Datei) →
/// <see cref="InputFlow.ReinsertAsync"/> bzw. <see cref="InputFlow.InsertRecentAsync"/> → <see cref="InsertOutputSink"/> →
/// <see cref="TextInserter"/> (nur Eingabe und Fenster sind Fakes). Nachbarwege: eingebaute Modi und Nicht-Konsolen bleiben.
/// </summary>
public sealed class ReviewFixReinsertModeTest : IDisposable
{
    private const string Raw = "dir\r\nrm -rf x\nexit";

    private readonly InsertRig _rig = new();
    private ControllerFixture? _f;
    private InputFlow? _flow;

    public void Dispose() => _f?.Dispose();

    private async Task DictateAsync(string process, bool custom)
    {
        _rig.Windows.Processes[42] = process;
        if (_f is null)
        {
            var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste, () => _f!.Controller.Settings.Output);
            _f = new ControllerFixture(new WhisperLoomSettings
            {
                Output = new OutputSettings { PressEnter = false },
                Refine = new RefineSettings
                {
                    Stage = "polish",
                    PromptEnabled = true,
                    CustomModes = [new CustomMode { Id = "befehl", Name = "Befehl", Instruction = "Mach daraus Befehle." }],
                },
            }, sink);
            _f.Pipeline.RawText = Raw;
            _flow = new InputFlow(_f.Controller, sink, new FakePresenter(), () => _rig.Windows.Current, _ => { });
            sink.Arm(42);
        }
        _f.Controller.Settings.Refine.CustomActive = custom ? "befehl" : "";
        await _flow!.HandleAsync(HotkeyAction.Toggle);
        await _flow.HandleAsync(HotkeyAction.Toggle);
    }

    private async Task<string> AppendedAsync(Func<Task<string>> insert)
    {
        var before = _rig.Keys.Target.Length;
        Assert.NotEqual("busy", await insert());
        return _rig.Keys.Target[before..];
    }

    [AvaloniaFact]
    public async Task X5_reinsert_of_a_custom_mode_result_into_a_console_is_one_line()
    {
        await DictateAsync("cmd.exe", custom: true);

        var sent = await AppendedAsync(() => _flow!.ReinsertAsync());

        Assert.EndsWith("dir rm -rf x exit", sent, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', sent);
        Assert.Equal(0, _rig.Keys.Enters);
    }

    [AvaloniaFact]
    public async Task X5_tray_history_insert_of_an_older_custom_entry_reads_the_mode_from_the_file()
    {
        await DictateAsync("cmd.exe", custom: true);
        _f!.Now += TimeSpan.FromMinutes(1); // eindeutige Reihenfolge im Verlauf (gleiche Zeit → Reihenfolge offen)
        await DictateAsync("cmd.exe", custom: false); // letztes Ergebnis ist jetzt eingebaut
        var history = await _f!.Controller.RecentAsync();
        var older = history[1];

        Assert.Equal("befehl", older.Refinement.Custom?.Id);
        var sent = await AppendedAsync(() => _flow!.InsertRecentAsync(older.Text));

        Assert.DoesNotContain('\n', sent);
        Assert.DoesNotContain('\r', sent);
    }

    [AvaloniaFact]
    public async Task X5_builtin_result_and_non_console_keep_line_breaks()
    {
        await DictateAsync("cmd.exe", custom: false);
        Assert.Contains('\n', await AppendedAsync(() => _flow!.ReinsertAsync()));

        await DictateAsync("notepad.exe", custom: true);
        Assert.Contains('\n', await AppendedAsync(() => _flow!.ReinsertAsync()));
    }

    [AvaloniaFact]
    public async Task X5_history_keeps_all_other_fields_of_existing_entries()
    {
        await DictateAsync("notepad.exe", custom: false);
        var old = new HistoryEntry("1700000000000-abcdef01", DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000), "de", 1234,
            "roh", "fertig", new Refinement(RefineMode.Summarize, SmartFillers: true, Paragraphs: false), "Test-STT", "m1", "kein Netz",
            [new HistoryVersion("summarize", "fertig", DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000), "m1")], HistoryEntry.SourceSelection);
        await _f!.History.AddAsync(old, CancellationToken.None);

        await DictateAsync("notepad.exe", custom: true);
        var reread = await _f.History.GetAsync(old.Id, CancellationToken.None);

        Assert.NotNull(reread);
        Assert.Equal(old.Refinement, reread.Refinement);
        Assert.Null(reread.Refinement.Custom);
        Assert.Equal((old.Raw, old.Text, old.Language, old.DurationMs, old.SttLabel, old.Model, old.Skipped, old.Source),
            (reread.Raw, reread.Text, reread.Language, reread.DurationMs, reread.SttLabel, reread.Model, reread.Skipped, reread.Source));
        Assert.Equal(old.Versions!.Single().Text, reread.Versions!.Single().Text);
    }
}
