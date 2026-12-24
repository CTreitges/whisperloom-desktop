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
    [InlineData("")]
    [InlineData("{\"schemaVersion\":99,\"language\":\"en\"}")]
    [InlineData("[]")]
    public async Task Eine_ganz_unlesbare_Datei_bleibt_als_Kopie(string json)
    {
        var before = Write(json);

        var host = await Start();

        Assert.NotNull(host.Manager);
        Assert.Equal("Settings_Reset", host.StartNotice);
        Assert.Contains("settings status=unreadable", LogText, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(CopyFile));
        await Stop(host);
    }

    /// <summary>
    /// Ist außerhalb von <c>desktop</c> etwas unlesbar, wird nichts einzeln gerettet: Der Key ginge sonst z. B. an den
    /// Standard-Anbieter statt an den eigenen Server. Ohne gewählte Erkennung (<c>engine</c> leer) startet kein Diktat.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("\"language\":\"\\ud800\"")]
    [InlineData("\"stt\":{\"providerId\":\"\\ud800\",\"baseUrl\":\"https://mein.example\"}")]
    [InlineData("\"engine\":5")]
    [InlineData("\"management\":{\"serverUrl\":\"http://localhost:1\",\"state\":5}")]
    [InlineData("\"\\ud800\":1")]
    public async Task Ein_anderer_kaputter_Abschnitt_setzt_alles_zurueck_und_sperrt_das_Diktat(string broken)
    {
        var before = Write($$$"""{{{{broken}}},"desktop":{"proxyMode":"manual","proxyUrl":"{{{Proxy}}}"}}""");

        var host = await Start();

        var settings = host.Controller.Settings;
        Assert.Null(settings.Engine);
        Assert.Equal((new WhisperLoomSettings().Stt.ProviderId, "", ""), (settings.Stt.ProviderId, settings.Stt.BaseUrl, settings.Management.ServerUrl));
        Assert.Equal(ProxyMode.System, HttpClients.Proxy(SettingsStore.Desktop(settings)).Mode);
        Assert.Equal("Settings_Reset", host.StartNotice);
        Assert.Equal(before, File.ReadAllBytes(CopyFile));
        await Stop(host);
    }

    /// <summary>Lässt sich keine Kopie anlegen, startet die App trotzdem, sagt es und speichert erst, wenn die Kopie liegt.</summary>
    [Theory]
    [InlineData("""{"desktop":{"stageFontSize":"x"}}""", "Settings_NoCopy")]
    [InlineData("""{"language":""", "Settings_ResetNoCopy")]
    public void Ohne_Kopie_gibt_es_einen_eigenen_Hinweis(string json, string notice)
    {
        var store = new SettingsStore(_dir);
        Write(json);
        Directory.CreateDirectory(CopyFile);
        Directory.CreateDirectory(Path.Combine(_dir, "settings.broken-20261224-101112.json"));

        var loaded = SettingsRecovery.Load(store, new AppLog(_dir), new DateTime(2026, 12, 24, 10, 11, 12));

        Assert.Equal((true, notice), (loaded.Broken, loaded.Notice));
        Assert.Contains("copy=False", LogText, StringComparison.Ordinal);
        Assert.Throws<IOException>(() => store.Save(loaded.Settings));
        Assert.Equal(json, File.ReadAllText(SettingsFile));

        Directory.Delete(CopyFile);
        store.Save(loaded.Settings);
        Assert.Equal(json, File.ReadAllText(CopyFile));
        Assert.NotEqual(json, File.ReadAllText(SettingsFile));
        File.Delete(CopyFile);
        store.Save(loaded.Settings); // nur einmal
        Assert.False(File.Exists(CopyFile));
    }

    /// <summary>Der Name der Kopie ist belegt: Dann trägt sie Datum und Uhrzeit, und eine frühere Kopie bleibt.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ein_belegter_Name_verhindert_die_Kopie_nicht(bool folder)
    {
        if (folder)
        {
            Directory.CreateDirectory(CopyFile);
        }
        else
        {
            File.WriteAllText(CopyFile, "frühere Kopie");
        }
        var before = Write("""{"desktop":{"stageFontSize":"x"}}""");

        var host = await Start();

        Assert.Equal("Settings_Recovered", host.StartNotice);
        Assert.Equal(before, File.ReadAllBytes(Assert.Single(Directory.GetFiles(_dir, "settings.broken-*.json"))));
        Assert.Equal(folder, !File.Exists(CopyFile));
        await Stop(host);
    }

    /// <summary>Solange die App nichts speichert, liest jeder Start dieselbe kaputte Datei: Es bleibt bei einer Kopie, auch neben einer früheren.</summary>
    [Fact]
    public void Mehrere_Starts_ohne_Speichern_legen_nur_eine_Kopie_an()
    {
        File.WriteAllText(CopyFile, "frühere Kopie");
        var before = Write("""{"desktop":{"stageFontSize":"x"}}""");

        for (var minute = 1; minute <= 3; minute++)
        {
            var loaded = SettingsRecovery.Load(new SettingsStore(_dir), new AppLog(_dir), new DateTime(2026, 12, 24, 10, minute, 0));
            Assert.Equal("Settings_Recovered", loaded.Notice);
        }

        Assert.Equal(before, File.ReadAllBytes(Assert.Single(Directory.GetFiles(_dir, "settings.broken-*.json"))));
        Assert.Equal("frühere Kopie", File.ReadAllText(CopyFile));
    }

    /// <summary>Feste Werte der Firma, die selbst unlesbar sind, kommen nicht bei jedem Start zurück und werden nicht neu festgehalten.</summary>
    [AvaloniaFact]
    public async Task Ein_unlesbarer_fester_Wert_schaltet_den_gesperrten_Proxy_nicht_ab()
    {
        new PolicyStore(_dir).Save(new PolicySettings { Locked = ["desktop"] });
        File.WriteAllText(new PolicyStore(_dir).FixedPath,
            $$"""{"desktop.proxyMode":"manual","desktop.proxyUrl":"{{Proxy}}","desktop.stageFontSize":"x"}""");
        Write("{}");

        var host = await Start();

        var used = HttpClients.Proxy(SettingsStore.Desktop(host.Controller.Settings));
        Assert.Equal((ProxyMode.Manual, Proxy), (used.Mode, used.Address));
        Assert.DoesNotContain("stageFontSize", SettingsJson.Serialize(host.Controller.Settings), StringComparison.Ordinal);
        Assert.Contains("policy.fixed restored=-1", LogText, StringComparison.Ordinal);
        await Stop(host);

        var broken = SettingsJson.Deserialize($$$"""{"desktop":{"proxyMode":"manual","proxyUrl":"{{{Proxy}}}","stageFontSize":"x"}}""");
        new PolicyStore(_dir).Save(new PolicySettings { Locked = ["desktop"] }, broken);
        var kept = File.ReadAllText(new PolicyStore(_dir).FixedPath);
        Assert.Contains("desktop.proxyUrl", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("stageFontSize", kept, StringComparison.Ordinal);
    }

    /// <summary>
    /// Kommt der falsche Typ erst im Betrieb in die Datei (von Hand, danach ein Befehl), wechselt die laufende App nicht mehr still
    /// auf den System-Proxy.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("\"x\"")]
    [InlineData("1e999")]
    [InlineData("\"NaN\"")]
    public async Task Neuladen_behaelt_den_eigenen_Proxy(string size)
    {
        var json = $$$"""{"desktop":{"proxyMode":"manual","proxyUrl":"{{{Proxy}}}","hotkeyToggle":"Ctrl+F9"}}""";
        Write(json);
        var host = await Start();
        Assert.Null(host.StartNotice);
        Write(json.Replace("\"hotkeyToggle\"", $"\"stageFontSize\":{size},\"hotkeyToggle\"", StringComparison.Ordinal));

        Assert.Equal("reloaded", (await host.ExecuteAsync("reload", [])).Message);

        var desktop = SettingsStore.Desktop(host.Controller.Settings);
        Assert.Equal((ProxyMode.Manual, "Ctrl+F9"), (HttpClients.Proxy(desktop).Mode, desktop.HotkeyToggle));
        SettingsStore.SetDesktop(host.Controller.Settings, desktop); // unendlich ließ sich nicht schreiben
        await Stop(host);

        var again = await Start();
        Assert.Equal("Settings_Recovered", again.StartNotice);
        await Stop(again);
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
    [InlineData("de", "Settings_Recovered", "Ein Teil der Einstellungen", "settings.broken")]
    [InlineData("en", "Settings_Recovered", "Some settings", "settings.broken")]
    [InlineData("de", "Settings_Reset", "Die Einstellungen waren nicht lesbar, überall", "settings.broken")]
    [InlineData("en", "Settings_Reset", "The settings could not be read, the defaults", "settings.broken")]
    [InlineData("de", "Settings_NoCopy", "Ein Teil der Einstellungen", "alten Datei")]
    [InlineData("en", "Settings_NoCopy", "Some settings", "old file")]
    [InlineData("de", "Settings_ResetNoCopy", "Die Einstellungen waren nicht lesbar, überall", "alten Datei")]
    [InlineData("en", "Settings_ResetNoCopy", "The settings could not be read, the defaults", "old file")]
    public void Jeder_Hinweis_ist_eine_Warnung_und_sagt_wo_die_alte_Datei_ist(string language, string key, string start, string file)
    {
        try
        {
            Loc.Instance.SetLanguage(language);
            Assert.StartsWith(start, Loc.Instance[key], StringComparison.Ordinal);
            Assert.Contains(file, Loc.Instance[key], StringComparison.Ordinal);
            Assert.Equal(HintTone.Warning, InputFlow.ToneOf(key));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }
}
