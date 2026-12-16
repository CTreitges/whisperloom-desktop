using WhisperLoom.App.Output;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Tests.Windows;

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
        Assert.Equal("eins\nzwei", rig.Keys.Target); // was Strg+V ins Ziel brachte
        Assert.Equal("eins\nzwei", rig.Clipboard.Text); // was danach in der Zwischenablage bleibt („immer kopieren“)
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

        Assert.Equal("echo ab\nEnde", runner.Stdin);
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
