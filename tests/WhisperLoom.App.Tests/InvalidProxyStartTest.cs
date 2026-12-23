using System.Net;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.Pill;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests;

/// <summary>WL-PROXY: Eine kaputte Proxy-Adresse in settings.json verhindert den Start nicht; es gilt der System-Proxy.</summary>
public sealed class InvalidProxyStartTest : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-proxy-" + Guid.NewGuid().ToString("N"));

    public InvalidProxyStartTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Absolute URIs (<c>/etc/proxy</c>: nur unter Linux), aus denen <c>WebProxy</c> keine Adresse baut, und Schemas, die der Handler nicht kennt.</summary>
    public static TheoryData<string> Broken =>
        ["C:\\x", "\\\\host\\share", "javascript:alert(1)", "file:///C:/x", "ftp://proxy.example:21", "/etc/proxy"];

    private async Task<AppHost> Start(string mode, string url)
    {
        var settings = new WhisperLoomSettings();
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = mode, ProxyUrl = url });
        new SettingsStore(_dir).Save(settings);
        var options = new AppOptions(_dir, TestAudio: Path.Combine(_dir, "kein.wav"), OutputFile: Path.Combine(_dir, "aus.txt"),
            SecretPrefix: "WhisperLoom-Test-proxy:");
        return await AppHost.CreateAsync(options, f => f(), CancellationToken.None);
    }

    private static async Task Stop(AppHost host)
    {
        if (host.Local is { } local)
        {
            await local.DisposeAsync();
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(Broken))]
    public async Task Die_App_startet_mit_kaputter_Adresse(string url)
    {
        var host = await Start("manual", url);

        Assert.NotNull(host.Manager);
        // Der Wert bleibt stehen, damit der Nutzer ihn im Fenster sieht und korrigiert.
        Assert.Equal(url, SettingsStore.Desktop(host.Controller.Settings).ProxyUrl);
        await Stop(host);
    }

    /// <summary>Hinweis und Log beim Start, wie <c>App.StartAsync</c> sie auslöst; die Adresse (Zugangsdaten) steht nie im Log.</summary>
    [AvaloniaFact]
    public async Task Start_mit_kaputter_Adresse_zeigt_einen_Hinweis_und_steht_ohne_Adresse_im_Log()
    {
        var host = await Start("manual", "ftp://nutzer:geheim@proxy.example");
        var shown = new List<string>();

        host.WatchProxy(shown.Add);

        Assert.Equal(["Proxy_Invalid"], shown);
        Assert.Contains("proxy mode=manual used=system reason=invalid", LogText, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", LogText, StringComparison.Ordinal);
        Assert.DoesNotContain("nutzer", LogText, StringComparison.Ordinal);
        Assert.DoesNotContain("proxy.example", LogText, StringComparison.Ordinal);
        await Stop(host);
    }

    [AvaloniaTheory]
    [InlineData("system", "C:\\x")]
    [InlineData("off", "C:\\x")]
    [InlineData("manual", "http://proxy.example:3128")]
    public async Task Ohne_Rueckfall_kein_Hinweis_und_kein_Log(string mode, string url)
    {
        var host = await Start(mode, url);
        var shown = new List<string>();

        host.WatchProxy(shown.Add);

        Assert.Empty(shown);
        Assert.DoesNotContain(" proxy ", LogText, StringComparison.Ordinal);
        await Stop(host);
    }

    /// <summary>„Eigener Proxy“ ohne Adresse ist im Fenster erlaubt: kein Hinweis, aber der System-Proxy steht im Log.</summary>
    [AvaloniaFact]
    public async Task Leere_Adresse_steht_nur_im_Log()
    {
        var host = await Start("manual", "");
        var shown = new List<string>();

        host.WatchProxy(shown.Add);

        Assert.Empty(shown);
        Assert.Contains("proxy mode=manual used=system reason=empty", LogText, StringComparison.Ordinal);
        await Stop(host);
    }

    /// <summary>Im Betrieb (Neuladen, Abgleich, Fenster) meldet sich der Rückfall einmal je Wechsel, nicht bei jedem Speichern.</summary>
    [AvaloniaFact]
    public async Task Spaeterer_Wechsel_meldet_sich_einmal()
    {
        var host = await Start("system", "C:\\x");
        var shown = new List<string>();
        host.WatchProxy(shown.Add);

        await Apply(host, "manual", "C:\\x");
        await Apply(host, "manual", "C:\\x");
        Assert.Equal(["Proxy_Invalid"], shown);

        await Apply(host, "manual", "http://proxy.example:3128");
        await Apply(host, "manual", "\\\\host\\share");
        Assert.Equal(2, shown.Count);
        await Stop(host);
    }

    [AvaloniaFact]
    public void Hinweis_ist_eine_Warnung_und_in_beiden_Sprachen_da()
    {
        Assert.Equal(HintTone.Warning, InputFlow.ToneOf(HttpClients.InvalidAddressKey));
        try
        {
            Loc.Instance.SetLanguage("de");
            Assert.StartsWith("Proxy-Adresse ungültig", Loc.Instance[HttpClients.InvalidAddressKey], StringComparison.Ordinal);
            Loc.Instance.SetLanguage("en");
            Assert.StartsWith("Proxy address is invalid", Loc.Instance[HttpClients.InvalidAddressKey], StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    /// <summary>Das Fenster zeigt den Fehler an der Zeile, speichert andere Werte weiter und nimmt eine gültige Adresse an.</summary>
    [AvaloniaFact]
    public async Task Einstellungsfenster_nennt_die_kaputte_Adresse_und_sperrt_nichts()
    {
        var settings = new WhisperLoomSettings();
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = "manual", ProxyUrl = "C:\\x" });
        using var f = new ControllerFixture(settings);
        var vm = new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()) { AutoSave = true };

        Assert.Equal(Loc.Instance["Proxy_Invalid"], vm.Errors["desktop.proxyUrl"]);

        vm.Vocabulary = "Kubernetes";
        await vm.Pending;
        Assert.Equal("Kubernetes", f.Controller.Settings.Stt.Vocabulary);

        vm.ProxyUrl = "http://proxy.example:3128";
        await vm.Pending;
        Assert.Equal("", vm.Errors["desktop.proxyUrl"]);
        Assert.Equal("http://proxy.example:3128", SettingsStore.Desktop(f.Controller.Settings).ProxyUrl);
    }

    private string LogText => File.Exists(Path.Combine(_dir, "logs", "whisperloom.log")) ? File.ReadAllText(Path.Combine(_dir, "logs", "whisperloom.log")) : "";

    private static async Task Apply(AppHost host, string mode, string url)
    {
        var settings = SettingsJson.Deserialize(SettingsJson.Serialize(host.Controller.Settings));
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = mode, ProxyUrl = url });
        await host.Controller.ApplySettingsAsync(settings);
    }

    [Theory]
    [MemberData(nameof(Broken))]
    public void Kaputte_Adresse_gilt_als_System_Proxy(string url)
    {
        var desktop = new DesktopSettings { ProxyMode = "manual", ProxyUrl = url };

        using var client = HttpClients.Create(desktop);

        Assert.Equal(new HttpProxyOptions(ProxyMode.System), HttpClients.Proxy(desktop));
    }

    /// <summary>Was bisher als eigener Proxy lief, läuft weiter — auch Formen, die das Fenster für neue Eingaben ablehnt.</summary>
    [Theory]
    [InlineData("http://proxy.example:3128", "http://proxy.example:3128/")]
    [InlineData("https://proxy.example", "https://proxy.example/")]
    [InlineData("http://[::1]:3128", "http://[::1]:3128/")]
    [InlineData("proxy.example:3128", "http://proxy.example:3128/")]
    [InlineData("socks5://proxy.example:1080", "socks5://proxy.example:1080/")]
    public void Nutzbare_Adresse_bleibt_der_eigene_Proxy(string url, string expected)
    {
        var options = HttpClients.Proxy(new DesktopSettings { ProxyMode = "manual", ProxyUrl = url });
        using var handler = (SocketsHttpHandler)Http.CreateHandler(options);

        Assert.Equal((ProxyMode.Manual, url), (options.Mode, options.Address));
        Assert.Equal(expected, Assert.IsType<WebProxy>(handler.Proxy).Address?.ToString());
    }
}
