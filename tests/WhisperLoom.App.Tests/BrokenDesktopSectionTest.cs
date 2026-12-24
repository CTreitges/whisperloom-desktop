using System.Text;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.Pill;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests;

/// <summary>
/// Ein kaputter Abschnitt <c>desktop</c> in settings.json hält den Start nicht auf: Nur die unlesbaren Felder fallen auf den
/// Standard, und die alte Datei bleibt als Kopie, auch nachdem die App gespeichert hat.
/// </summary>
public sealed class BrokenDesktopSectionTest : IDisposable
{
    private const string Proxy = "http://proxy.example:3128";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-desktop-" + Guid.NewGuid().ToString("N"));

    public BrokenDesktopSectionTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string SettingsFile => Path.Combine(_dir, "settings.json");

    private string CopyFile => Path.Combine(_dir, "settings.broken.json");

    private string LogText => File.ReadAllText(Path.Combine(_dir, "logs", "whisperloom.log"));

    /// <summary>Halbes Zeichenpaar, doppeltes Feld (auch in einem Profil), falscher Typ und null: jeweils neben gesunden Feldern.</summary>
    public static TheoryData<string> BrokenFields =>
    [
        "\"microphone\":\"\\ud800\"",
        "\"microphone\":\"A\",\"microphone\":\"B\"",
        "\"\\ud800\":1",
        "\"neuesFeld\":\"\\ud800\"",
        "\"stageFontSize\":\"x\"",
        "\"stageFontSize\":null",
        "\"tourSeenVersion\":1.5",
        "\"profiles\":[{\"process\":\"a.exe\",\"process\":\"b.exe\"}]",
        "\"profiles\":[{\"stage\":5}]",
    ];

    private async Task<AppHost> Start()
    {
        var options = new AppOptions(_dir, TestAudio: Path.Combine(_dir, "kein.wav"), OutputFile: Path.Combine(_dir, "aus.txt"),
            SecretPrefix: "WhisperLoom-Test-desktop:");
        return await AppHost.CreateAsync(options, f => f(), CancellationToken.None);
    }

    private static async Task Stop(AppHost host)
    {
        if (host.Local is { } local)
        {
            await local.DisposeAsync();
        }
    }

    private byte[] Write(string json)
    {
        File.WriteAllText(SettingsFile, json);
        return File.ReadAllBytes(SettingsFile);
    }

    [AvaloniaTheory]
    [MemberData(nameof(BrokenFields))]
    public async Task Die_App_startet_und_behaelt_alles_Lesbare(string field)
    {
        var before = Write($$$"""{"language":"en","desktop":{"proxyMode":"manual","proxyUrl":"{{{Proxy}}}",{{{field}}},"hotkeyToggle":"Ctrl+F9"}}""");

        var host = await Start();

        Assert.NotNull(host.Manager);
        var desktop = SettingsStore.Desktop(host.Controller.Settings);
        Assert.Equal("en", host.Controller.Settings.Language);
        Assert.Equal((ProxyMode.Manual, Proxy), (HttpClients.Proxy(desktop).Mode, desktop.ProxyUrl));
        Assert.Equal(("Ctrl+F9", "", DesktopSettings.DefaultStageFontSize), (desktop.HotkeyToggle, desktop.Microphone, desktop.StageFontSize));
        Assert.Equal("Settings_Recovered", host.StartNotice);
        Assert.Contains("settings status=recovered", LogText, StringComparison.Ordinal);

        // Das erste Speichern ersetzt settings.json, die Kopie bleibt Byte für Byte die alte Datei.
        await host.Controller.ApplySettingsAsync(SettingsJson.Deserialize(SettingsJson.Serialize(host.Controller.Settings)));
        Assert.NotEqual(before, File.ReadAllBytes(SettingsFile));
        Assert.Equal(before, File.ReadAllBytes(CopyFile));
        await Stop(host);

        var again = await Start();
        Assert.Null(again.StartNotice);
        Assert.Equal(before, File.ReadAllBytes(CopyFile));
        await Stop(again);
    }

    /// <summary>Die kaputte Proxy-Adresse selbst, dazu ein Abschnitt, der gar kein Objekt ist.</summary>
    [AvaloniaTheory]
    [InlineData("{\"proxyMode\":\"manual\",\"proxyUrl\":\"\\ud800\"}")]
    [InlineData("{\"proxyMode\":\"manual\",\"proxyUrl\":\"http://a.example:1\",\"proxyUrl\":\"http://b.example:2\"}")]
    [InlineData("5")]
    [InlineData("[]")]
    [InlineData("null")]
    public async Task Ohne_lesbare_Adresse_gilt_der_System_Proxy(string section)
    {
        var before = Write($$"""{"language":"en","desktop":{{section}}}""");

        var host = await Start();

        Assert.Equal(ProxyMode.System, HttpClients.Proxy(SettingsStore.Desktop(host.Controller.Settings)).Mode);
        Assert.Equal("en", host.Controller.Settings.Language);
        Assert.Equal("Settings_Recovered", host.StartNotice);
        Assert.Equal(before, File.ReadAllBytes(CopyFile));
        await Stop(host);
    }

    /// <summary>Auch sonst unlesbar: überall Standardwerte wie bisher, die Datei bleibt jetzt als Kopie.</summary>
    [AvaloniaTheory]
    [InlineData("{\"language\":")]
    [InlineData("{\"stt\":{\"vocabulary\":\"\\ud800\"},\"desktop\":{}}")]
    [InlineData("[]")]
    public async Task Eine_ganz_unlesbare_Datei_bleibt_als_Kopie(string json)
    {
        var before = Write(json);

        var host = await Start();

        Assert.NotNull(host.Manager);
        Assert.Equal("Settings_Recovered", host.StartNotice);
        Assert.Contains("settings status=unreadable", LogText, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(CopyFile));
        await Stop(host);
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("{\"language\":\"en\"}")]
    [InlineData("{\"desktop\":{\"proxyMode\":\"off\",\"neuesFeld\":{\"a\":null},\"profiles\":[{\"process\":\"a.exe\",\"pressEnter\":null}]}}")]
    public async Task Eine_gesunde_Datei_bekommt_weder_Kopie_noch_Hinweis(string? json)
    {
        if (json is not null)
        {
            Write(json);
        }

        var host = await Start();

        Assert.Null(host.StartNotice);
        Assert.False(File.Exists(CopyFile));
        await Stop(host);
    }

    /// <summary>
    /// Der von der IT gesperrte Proxy gilt auch dann, wenn ein anderes Feld kaputt ist oder die Adresse selbst fehlt. Vorher fiel
    /// der ganze Abschnitt auf den Standard, also still auf den System-Proxy.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("{\"proxyMode\":\"manual\",\"proxyUrl\":\"http://proxy.example:3128\",\"stageFontSize\":\"x\"}")]
    [InlineData("{\"proxyMode\":\"manual\",\"proxyUrl\":\"\\ud800\"}")]
    [InlineData("null")]
    public async Task Ein_gesperrter_Proxy_bleibt(string section)
    {
        var company = new WhisperLoomSettings();
        SettingsStore.SetDesktop(company, new DesktopSettings { ProxyMode = "manual", ProxyUrl = Proxy });
        new PolicyStore(_dir).Save(new PolicySettings { Locked = ["desktop.proxyMode", "desktop.proxyUrl"] }, company);
        Write($$"""{"desktop":{{section}}}""");

        var host = await Start();

        var used = HttpClients.Proxy(SettingsStore.Desktop(host.Controller.Settings));
        Assert.Equal((ProxyMode.Manual, Proxy), (used.Mode, used.Address));
        await Stop(host);
    }

    /// <summary>Unter Verwaltung fehlen mit den Feldern auch Vorgaben der Firma: Ohne ETag holt der nächste Abgleich alles neu.</summary>
    [AvaloniaFact]
    public async Task Unter_Verwaltung_holt_der_naechste_Abgleich_alles_neu()
    {
        var cache = Path.Combine(_dir, "management-cache.json");
        File.WriteAllText(cache, """{"etag":"\"1\""}""");
        Write("""{"management":{"serverUrl":"http://localhost:1","state":"approved"},"desktop":{"proxyUrl":5}}""");

        var host = await Start();

        Assert.Equal("http://localhost:1", host.Controller.Settings.Management.ServerUrl);
        Assert.Null(new ManagementCache(_dir).Load().ETag);
        await Stop(host);
    }

    /// <summary>Die Befehle reparieren nichts: Sie melden die unlesbare Datei und lassen sie stehen.</summary>
    [Theory]
    [InlineData("import", "{\"desktop\":{\"microphone\":\"\\ud800\"}}")]
    [InlineData("import", "{\"desktop\":{\"microphone\":\"A\",\"microphone\":\"B\"}}")]
    [InlineData("provision", "{\"desktop\":{\"microphone\":\"\\ud800\"}}")]
    [InlineData("export", "{\"desktop\":{\"microphone\":\"\\ud800\"}}")]
    public async Task Ein_Befehl_meldet_die_unlesbare_Datei_und_aendert_nichts(string verb, string json)
    {
        var before = Write(json);
        var file = Path.Combine(_dir, "datei.json");
        File.WriteAllText(file, """{"schemaVersion":1,"language":"en"}""", new UTF8Encoding(false));
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var code = await new SyncCommands(_dir, new MemorySecretStore(), output, errors).RunAsync(verb, file, dryRun: false, CancellationToken.None);

        Assert.Equal(1, code);
        Assert.Contains("error settings.json", errors.ToString(), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(SettingsFile));
        Assert.False(File.Exists(CopyFile));
    }

    [AvaloniaTheory]
    [InlineData("de", "Ein Teil der Einstellungen war nicht lesbar")]
    [InlineData("en", "Some settings could not be read")]
    public void Der_Hinweis_ist_eine_Warnung_und_nennt_die_Kopie(string language, string start)
    {
        try
        {
            Loc.Instance.SetLanguage(language);
            Assert.StartsWith(start, Loc.Instance["Settings_Recovered"], StringComparison.Ordinal);
            Assert.Contains("settings.broken.json", Loc.Instance["Settings_Recovered"], StringComparison.Ordinal);
            Assert.Equal(HintTone.Warning, InputFlow.ToneOf("Settings_Recovered"));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }
}
