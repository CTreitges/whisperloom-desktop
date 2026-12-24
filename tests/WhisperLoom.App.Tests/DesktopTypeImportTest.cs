using System.Text;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests;

/// <summary>
/// Ein falscher Typ im Abschnitt <c>desktop</c> einer fremden Datei: Import und Provisioning lehnen sie mit Meldung ab. Vorher
/// nahmen sie die Datei an, danach galten für den ganzen Abschnitt Standardwerte, also still der System-Proxy statt des eigenen
/// oder gesperrten.
/// </summary>
public sealed class DesktopTypeImportTest : IDisposable
{
    private const string Proxy = "http://proxy.example:3128";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-desktoptype-" + Guid.NewGuid().ToString("N"));

    public DesktopTypeImportTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Abschnitt der Datei und der Pfad, den die Meldung nennt.</summary>
    public static TheoryData<string, string> Wrong => new()
    {
        { "{\"stageFontSize\":\"geheim\"}", "desktop.stageFontSize" },
        { "{\"stageFontSize\":null}", "desktop.stageFontSize" },
        { "{\"stageFontSize\":1e999}", "desktop.stageFontSize" },
        { "{\"stageFontSize\":\"NaN\"}", "desktop.stageFontSize" },
        { "{\"tourSeenVersion\":99999999999}", "desktop.tourSeenVersion" },
        { "{\"hotkeysEnabled\":\"true\"}", "desktop.hotkeysEnabled" },
        { "{\"proxyMode\":null}", "desktop.proxyMode" },
        { "{\"proxyUrl\":null}", "desktop.proxyUrl" },
        { "{\"uiLanguage\":[\"geheim\"]}", "desktop.uiLanguage" },
        { "{\"profiles\":[{\"process\":\"a.exe\",\"stage\":5}]}", "desktop.profiles" },
        { "{\"profiles\":{}}", "desktop.profiles" },
        { "null", "desktop" },
        { "\"geheim\"", "desktop" },
        { "[]", "desktop" },
    };

    private static WhisperLoomSettings WithProxy()
    {
        var settings = new WhisperLoomSettings();
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = "manual", ProxyUrl = Proxy, HotkeyToggle = "Ctrl+F9" });
        return settings;
    }

    private static string FileWith(string section) => $$"""{"schemaVersion":1,"language":"en","desktop":{{section}}}""";

    private async Task<(int Code, string Output, string Errors)> Run(string verb, string json, bool dryRun = false)
    {
        var file = Path.Combine(_dir, "datei.json");
        File.WriteAllText(file, json, new UTF8Encoding(false));
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var secrets = new MemorySecretStore();
        secrets.Values[SecretNames.Stt] = "test-key-not-real-1";
        var code = await new SyncCommands(_dir, secrets, output, errors).RunAsync(verb, file, dryRun, CancellationToken.None);
        Assert.Equal("test-key-not-real-1", secrets.Values[SecretNames.Stt]);
        return (code, output.ToString(), errors.ToString());
    }

    [Theory]
    [MemberData(nameof(Wrong))]
    public async Task Import_und_Provisioning_lehnen_die_Datei_ab_und_aendern_nichts(string section, string path)
    {
        new SettingsStore(_dir).Save(WithProxy());
        var before = File.ReadAllBytes(Path.Combine(_dir, "settings.json"));
        foreach (var (verb, dryRun) in new[] { ("import", true), ("import", false), ("provision", false) })
        {
            var (code, output, errors) = await Run(verb, FileWith(section), dryRun);

            Assert.Equal(1, code);
            Assert.Contains(Loc.Instance.Format("Sync_DesktopType", path), errors, StringComparison.Ordinal);
            Assert.DoesNotContain("geheim", output + errors, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllBytes(Path.Combine(_dir, "settings.json")));
            Assert.False(File.Exists(Path.Combine(_dir, "policy.json")));
        }
    }

    /// <summary>Eine abgelehnte Datei ändert kein Ziel: Der Hinweis auf die gespeicherte Server-Adresse gehört dann nicht dazu.</summary>
    [Fact]
    public async Task Eine_abgelehnte_Datei_meldet_kein_Ziel()
    {
        var settings = WithProxy();
        settings.Stt.ProviderId = "custom";
        settings.Stt.BaseUrl = "https://speech.example.com/v1";
        new SettingsStore(_dir).Save(settings);
        const string file = """{"schemaVersion":1,"stt":{"providerId":"openai"},"desktop":{"stageFontSize":"x"}}""";

        var (code, output, errors) = await Run("import", file);

        Assert.Equal(1, code);
        Assert.Contains(Loc.Instance.Format("Sync_DesktopType", "desktop.stageFontSize"), errors, StringComparison.Ordinal);
        Assert.DoesNotContain("speech.example.com", output + errors, StringComparison.Ordinal);
        // Gegenprobe: Ohne den falschen Typ steht der Hinweis da.
        Assert.Contains("speech.example.com", (await Run("import", file.Replace("\"x\"", "40"), dryRun: true)).Errors, StringComparison.Ordinal);
    }

    /// <summary>Dasselbe für den gespeicherten Key: Er bleibt, also kündigt <c>provision</c> seine Löschung nicht an.</summary>
    [Fact]
    public async Task Eine_abgelehnte_Datei_kuendigt_keine_Loeschung_an()
    {
        var settings = WithProxy();
        settings.Stt.ProviderId = "groq";
        new SettingsStore(_dir).Save(settings);
        const string file = """{"schemaVersion":1,"stt":{"providerId":"openai"},"desktop":{"stageFontSize":"x"}}""";
        Assert.Equal(SecretNames.Stt, Assert.Single(Provisioning.Plan(settings, SyncDocument.Parse(file), [SecretNames.Stt]).DroppedKeys).Name);

        var (code, _, errors) = await Run("provision", file);

        Assert.Equal(1, code);
        Assert.Contains(Loc.Instance.Format("Sync_DesktopType", "desktop.stageFontSize"), errors, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.stt", errors, StringComparison.Ordinal);
    }

    /// <summary>Auch unter Sperre: Vorher schaltete die Datei den gesperrten Proxy ab, obwohl sie ihn gar nicht nannte.</summary>
    [Fact]
    public async Task Ein_gesperrter_Proxy_bleibt()
    {
        new SettingsStore(_dir).Save(WithProxy());
        new PolicyStore(_dir).Save(new PolicySettings { Locked = ["desktop.proxyMode", "desktop.proxyUrl"] }, WithProxy());

        var (code, _, _) = await Run("import", FileWith("{\"stageFontSize\":\"x\"}"));

        Assert.Equal(1, code);
        var used = HttpClients.Proxy(SettingsStore.Desktop(new SettingsStore(_dir).Load()));
        Assert.Equal((ProxyMode.Manual, Proxy), (used.Mode, used.Address));
    }

    /// <summary>Unbekannte Felder (neuere Version) und fehlende Werte in Profilen gelten wie bisher.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"neuesFeld\":{\"a\":[1,null]},\"nochEins\":null}")]
    [InlineData("{\"stageFontSize\":40,\"tourSeenVersion\":1,\"hotkeyRewrite\":\"\"}")]
    [InlineData("{\"profiles\":[{\"process\":\"a.exe\",\"stage\":null,\"pressEnter\":null}]}")]
    public async Task Gueltige_Abschnitte_kommen_weiter_an(string section)
    {
        new SettingsStore(_dir).Save(WithProxy());

        var (code, _, errors) = await Run("import", FileWith(section));

        Assert.True(code == 0, errors);
        var settings = new SettingsStore(_dir).Load();
        Assert.Equal(("en", Proxy, "Ctrl+F9"), (settings.Language, SettingsStore.Desktop(settings).ProxyUrl, SettingsStore.Desktop(settings).HotkeyToggle));
    }

    [Fact]
    public async Task Ein_eigener_Export_kommt_an()
    {
        new SettingsStore(_dir).Save(WithProxy());

        Assert.Equal(0, (await Run("import", SyncExport.ToJson(WithProxy()))).Code);
        Assert.Equal(0, (await Run("provision", FileWith(JsonSerializer.Serialize(new DesktopSettings(), SettingsStore.DesktopJson)))).Code);
    }

    [AvaloniaTheory]
    [InlineData("de", "• „desktop.stageFontSize“ hat einen falschen Typ")]
    [InlineData("en", "• \"desktop.stageFontSize\" has the wrong type")]
    public async Task Die_Vorschau_im_Fenster_nennt_das_Feld_und_laesst_nichts_uebernehmen(string language, string expected)
    {
        using var f = new ControllerFixture(WithProxy());
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());
        try
        {
            Loc.Instance.SetLanguage(language);

            await sync.Preview(FileWith("{\"stageFontSize\":\"geheim\"}"));

            Assert.Contains(expected, sync.Status, StringComparison.Ordinal);
            Assert.DoesNotContain("geheim", sync.Status, StringComparison.Ordinal);
            Assert.Empty(sync.Changes);
            Assert.False(sync.ApplyCommand.CanExecute(null));
            Assert.Equal(Proxy, SettingsStore.Desktop(f.Controller.Settings).ProxyUrl);
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }
}
