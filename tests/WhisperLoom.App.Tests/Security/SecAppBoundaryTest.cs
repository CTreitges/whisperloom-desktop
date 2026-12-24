using WhisperLoom.App.Cli;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// Sicherheits-Audit 2026-12-09 (Run sec-wl-desktop), Nachweistests am Stand feb3ea9 an der echten Grenze, Klasse A
/// (übernommen aus <c>sec/repro-wl-desktop-0912</c> a2e3efd, nur E1–E3; E4 Firmen-Abgleich und E5 IT-Sperre gehören nicht zu
/// FIX-CASE-KEYS). CLI <c>import &lt;datei&gt;</c> (<see cref="SyncCommands"/>) schreibt settings.json, danach liest die
/// App sie wie beim Start (<see cref="SettingsStore"/>). FIX-CASE-KEYS: Die Regel hält, wenn die Datei abgewiesen wird
/// (Exit 1, nichts übernommen) oder die Schutzregel greift.
/// </summary>
public sealed class SecAppBoundaryTest : IDisposable
{
    private const string Mail = """{"id":"mail","name":"E-Mail","instruction":"Schreib eine E-Mail.","model":""}""";
    private const string Note = """{"id":"note","name":"Notiz","instruction":"Kurze Notiz.","model":""}""";
    private const string Shell = """{"id":"shell","name":"Shell","instruction":"Gib nur Befehle aus.","model":""}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-sec-" + Guid.NewGuid().ToString("N"));
    private readonly MemorySecretStore _secrets = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public SecAppBoundaryTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Ausgangsstand auf der Platte: freigeschaltet, zwei eigene Modi, „Notiz“ aktiv, Abschnitt desktop wie nach dem ersten Speichern.</summary>
    private void Start()
    {
        var s = new WhisperLoomSettings { Engine = "online" };
        s.Refine.PromptEnabled = true;
        s.Refine.CustomModes =
        [
            new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib eine E-Mail." },
            new CustomMode { Id = "note", Name = "Notiz", Instruction = "Kurze Notiz." },
        ];
        s.Refine.CustomActive = "note";
        SettingsStore.SetDesktop(s, new DesktopSettings());
        new SettingsStore(_dir).Save(s);
    }

    private Task<int> Import(string json)
    {
        var path = Path.Combine(_dir, "datei.json");
        File.WriteAllText(path, json);
        return new SyncCommands(_dir, _secrets, _out, _err).RunAsync("import", path, false, CancellationToken.None);
    }

    /// <summary>Abgelehnt, und zwar wegen der zweiten Schreibweise (Kennung aus dem Log), nicht aus irgendeinem Grund.</summary>
    private bool RejectedAsDecoy(int code) =>
        code == 1 && File.ReadAllText(new AppLog(_dir).FilePath).Contains("import.rejected reason=field-case-duplicate ", StringComparison.Ordinal);

    [Fact]
    public async Task E1_CLI_import_aktiviert_keinen_Modus_den_die_Datei_selbst_mitbringt()
    {
        Start();

        var code = await Import($$$"""
            {"refine":{"customModes":[{{{Mail}}},{{{Note}}},{{{Shell}}}],"customActive":"shell","CustomModes":[{{{Mail}}},{{{Note}}}]}}
            """);

        var loaded = new SettingsStore(_dir).Load();
        Assert.Multiple(
            () => Assert.Equal("note", SettingsAccess.DictationRefinement(loaded.Refine).Custom?.Id),
            () => Assert.True(RejectedAsDecoy(code) || _err.ToString().Contains("wird nicht aktiviert", StringComparison.Ordinal),
                $"Exit {code}, keine Warnung: {_err}"));
    }

    [Fact]
    public async Task E2_CLI_import_schaltet_Enter_danach_nicht_ein()
    {
        Start();

        var code = await Import("""{"output":{"pressEnter":true,"PressEnter":false}}""");

        var loaded = new SettingsStore(_dir).Load();
        Assert.Multiple(
            () => Assert.False(loaded.Output.PressEnter, "output.pressEnter ist nach dem CLI-Import an"),
            () => Assert.True(RejectedAsDecoy(code) || _err.ToString().Contains("Enter danach ausgeschaltet", StringComparison.Ordinal),
                $"Exit {code}, keine Warnung: {_err}"));
    }

    [Fact]
    public async Task E3_CLI_import_bringt_kein_Profil_mit_Enter_ueber_eine_zweite_Schreibweise()
    {
        Start();

        var code = await Import("""
            {"desktop":{"Profiles":[{"name":"Terminal","process":"WindowsTerminal.exe","pressEnter":true}],"profiles":[]}}
            """);

        var profiles = SettingsStore.Desktop(new SettingsStore(_dir).Load()).Profiles;
        Assert.DoesNotContain(profiles, p => p.PressEnter == true);
        Assert.True(RejectedAsDecoy(code), $"Exit {code}: {_err}");
    }
}
