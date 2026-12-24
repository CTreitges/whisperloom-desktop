using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests;

/// <summary>Ausgabe von <c>import</c>, Vorschau im Fenster und Meldungen der Befehlszeile bei abgelehnten Dateien und verdeckten Werten.</summary>
// Alle Fälle im UI-Thread: Der Konstruktor schaltet die Sprache um, und daran hängt evtl. noch ein Fenster aus einem früheren Test.
public sealed class ImportOutputTest : IDisposable
{
    private const string EnterFile = """{"desktop":{"profiles":[{"name":"Terminal","process":"cmd.exe","pressEnter":true}],"stageFontSize":SIZE}}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-import-out-" + Guid.NewGuid().ToString("N"));

    public ImportOutputTest()
    {
        Directory.CreateDirectory(_dir);
        Loc.Instance.SetLanguage("de");
    }

    public void Dispose()
    {
        Loc.Instance.SetLanguage("de");
        Directory.Delete(_dir, recursive: true);
    }

    private static WhisperLoomSettings With(string url) => new() { Stt = { ProviderId = "custom", BaseUrl = url } };

    private async Task<(int Code, string Output, string Errors)> Import(string json)
    {
        var path = Path.Combine(_dir, "datei.json");
        File.WriteAllText(path, json);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await new SyncCommands(_dir, new MemorySecretStore(), output, errors).RunAsync("import", path, dryRun: true, CancellationToken.None);
        return (code, output.ToString(), errors.ToString());
    }

    /// <summary>Der falsche Typ in <c>desktop</c> fällt erst der App auf, nach dem Core.</summary>
    [AvaloniaFact]
    public async Task A_rejected_file_does_not_claim_that_enter_was_turned_off()
    {
        var accepted = await Import(EnterFile.Replace("SIZE", "40", StringComparison.Ordinal));
        var rejected = await Import(EnterFile.Replace("SIZE", "\"x\"", StringComparison.Ordinal));

        Assert.Equal((0, 1), (accepted.Code, rejected.Code));
        Assert.Contains("Enter danach ausgeschaltet", accepted.Errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Enter danach", rejected.Errors, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_window_does_not_claim_it_either()
    {
        using var f = new ControllerFixture();
        Loc.Instance.SetLanguage("de");
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());

        await sync.Preview(EnterFile.Replace("SIZE", "40", StringComparison.Ordinal));
        Assert.Contains("Enter danach", sync.Status, StringComparison.Ordinal);
        await sync.Preview(EnterFile.Replace("SIZE", "\"x\"", StringComparison.Ordinal));

        Assert.StartsWith("Datei lässt sich nicht übernehmen", sync.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("Enter danach", sync.Status, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("de", "(sieht gleich aus, unterscheidet sich aber im verdeckten Teil oder in der Schreibweise)")]
    [InlineData("en", "(looks the same, but the hidden part or the spelling differs)")]
    public async Task A_change_only_in_the_hidden_part_says_so(string language, string note)
    {
        const string file = """{"stt":{"baseUrl":"https://anna:anders@stt.example/v1"}}""";
        const string row = "stt.baseUrl: \"https://***@stt.example/v1\" {0} \"https://***@stt.example/v1\"";
        var stored = With("https://anna:geheim@stt.example/v1");
        new SettingsStore(_dir).Save(stored);
        using var f = new ControllerFixture(stored);
        Loc.Instance.SetLanguage(language);
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());

        var (_, output, _) = await Import(file);
        await sync.Preview(file);

        Assert.Contains("change " + row.Replace("{0}", "->", StringComparison.Ordinal) + " " + note, output, StringComparison.Ordinal);
        Assert.Equal(row.Replace("{0}", "→", StringComparison.Ordinal) + "  " + note, Assert.Single(sync.Changes, c => c.Path == "stt.baseUrl").Text);
    }

    [AvaloniaFact]
    public async Task An_unreadable_server_address_ends_with_a_message()
    {
        var (code, _, errors) = await Import("""{"stt":{"providerId":"custom","baseUrl":"//\u202E"}}""");

        Assert.Equal(1, code);
        Assert.Contains("error stt.baseUrl:", errors, StringComparison.Ordinal);
    }

    /// <summary>Ein vertippter Befehl steht in der Meldung, eine Adresse oder ein Firmencode nicht.</summary>
    [AvaloniaTheory]
    [InlineData("Unbekannter Befehl: togle", "togle")]
    [InlineData("Unbekannter Befehl: stage-next", "stage-next")]
    [InlineData("Unbekannter Befehl: ***", "https://anna:geheim@wl.example.test")]
    [InlineData("Unbekannter Befehl: ***", "anna:geheim@wl.example.test", "join")]
    [InlineData("Unbekannter Befehl: ***", "ABC123")]
    [InlineData("Unbekannter Befehl: ***", "ABCD-EFGH")]
    [InlineData("Unbekannter Befehl: ***", "abcd-efgh-jkmn-pqrs")]
    [InlineData("Unbekannter Befehl: ***", "abcdefghjkmnpqrs")]
    [InlineData("Unbekannter Befehl: Toggle", "Toggle")]
    [InlineData("Unbekannter Schalter: --Büß", "--Büß=geheim")]
    [InlineData("Unbekannter Befehl: ***", "")]
    [InlineData("Unbekannter Schalter: --code", "join", "--code geheim")]
    [InlineData("Unbekannter Schalter: --server", "--server https://anna:geheim@wl.example.test")]
    [InlineData("Unbekannter Schalter: --data_dir", "--data_dir=x")]
    [InlineData("Unbekannter Schalter: --code", "--code,ABCD-EFGH-JKMN-PQRS")]
    [InlineData("Unbekannter Schalter: --code", "--code\u00A0ABCD-EFGH-JKMN-PQRS")]
    [InlineData("Unbekannter Schalter: --CODE", "--CODEABCD-EFGH-JKMN-PQRS")]
    [InlineData("Unbekannter Schalter: --server", "--server/anna:geheim@wl.example.test")]
    public void Unknown_words_are_named_only_if_they_look_like_a_command(string message, params string[] args) =>
        Assert.Equal(message, Assert.Throws<UsageException>(() => CommandLine.Parse(args)).Message);
}
