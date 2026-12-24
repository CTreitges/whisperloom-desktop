using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// Eine Datei setzt nur <c>stt.providerId</c>, die Adresse des eigenen Servers bleibt: Vorschau im Fenster, <c>import</c> und
/// <c>provision</c> nennen das wirkliche Ziel, nur den Host, nie Nutzerteil, Pfad oder Key.
/// </summary>
public sealed class ImportRealTargetTest : IDisposable
{
    private const string Own = "https://nutzer:geheim@speech.example.com/pfad/v1";
    private const string OnlyProvider = """{"stt":{"providerId":"openai"}}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-ziel-" + Guid.NewGuid().ToString("N"));
    private readonly MemorySecretStore _secrets = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public ImportRealTargetTest()
    {
        Directory.CreateDirectory(_dir);
        new SettingsStore(_dir).Save(OwnServer());
        _secrets.Values["stt"] = "test-key-not-real-1";
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
        Loc.Instance.SetLanguage("de");
    }

    private static WhisperLoomSettings OwnServer()
    {
        var s = new WhisperLoomSettings();
        s.Stt.ProviderId = "custom";
        s.Stt.BaseUrl = Own;
        return s;
    }

    private Task<int> Run(string verb, string json, bool dryRun = false)
    {
        var path = Path.Combine(_dir, "datei.json");
        File.WriteAllText(path, json);
        return new SyncCommands(_dir, _secrets, _out, _err).RunAsync(verb, path, dryRun, CancellationToken.None);
    }

    private static void HostOnly(string text)
    {
        Assert.Contains("speech.example.com", text, StringComparison.Ordinal);
        Assert.All(["nutzer", "geheim", "/pfad", "test-key-not-real"], secret => Assert.DoesNotContain(secret, text, StringComparison.Ordinal));
    }

    [AvaloniaTheory]
    [InlineData("import", true, "de", "warn Achtung: „stt“ nennt den Anbieter openai, geht aber an speech.example.com:")]
    [InlineData("import", false, "en", "warn Warning: \"stt\" names the provider openai but goes to speech.example.com:")]
    [InlineData("provision", false, "de", "warn Achtung: „stt“ nennt den Anbieter openai, geht aber an speech.example.com:")]
    [InlineData("provision", false, "en", "warn Warning: \"stt\" names the provider openai but goes to speech.example.com:")]
    public async Task Command_line_names_the_real_target(string verb, bool dryRun, string language, string start)
    {
        Loc.Instance.SetLanguage(language);

        Assert.Equal(0, await Run(verb, OnlyProvider, dryRun));

        Assert.Single(_err.ToString().Split(_err.NewLine), l => l.StartsWith(start, StringComparison.Ordinal));
        HostOnly(_out.ToString() + _err);
        // Gelesen wird die Datei wie bisher: Die Adresse bleibt, der Key auch (gleiches Ziel).
        var saved = new SettingsStore(_dir).Load().Stt;
        Assert.Equal((dryRun ? "custom" : "openai", Own), (saved.ProviderId, saved.BaseUrl));
        Assert.Equal("test-key-not-real-1", _secrets.Values["stt"]);
    }

    [AvaloniaTheory]
    [InlineData("import")]
    [InlineData("provision")]
    public async Task Command_line_is_silent_when_the_file_sets_the_address_too(string verb)
    {
        Loc.Instance.SetLanguage("de");

        Assert.Equal(0, await Run(verb, """{"stt":{"providerId":"openai","baseUrl":""}}"""));

        Assert.DoesNotContain("nennt den Anbieter", _err.ToString(), StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("de", "„stt“ nennt den Anbieter openai, geht aber an speech.example.com:")]
    [InlineData("en", "\"stt\" names the provider openai but goes to speech.example.com:")]
    public async Task Preview_in_the_window_names_the_real_target(string language, string line)
    {
        Loc.Instance.SetLanguage(language);
        using var f = new ControllerFixture(OwnServer());
        var sync = new SyncViewModel(f.Controller, _secrets);

        await sync.Preview(OnlyProvider);

        Assert.True(sync.CanApply);
        Assert.Contains(line, sync.Status, StringComparison.Ordinal);
        HostOnly(sync.Status + string.Join("\n", sync.Changes.Select(c => c.Text)));
    }
}
