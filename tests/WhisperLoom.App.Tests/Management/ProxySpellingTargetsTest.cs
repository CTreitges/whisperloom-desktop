using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// FIX-PROXY: <c>own-key-targets.json</c> aus früheren Versionen. Aus <c>proxy.example:3128</c> wurde dort das Ziel
/// <c>Proxy proxy.example://</c>, ohne Port. Nach dem Update bleibt der Key für genau den Proxy frei, der beim Update
/// eingestellt war, und für keinen anderen.
/// </summary>
public sealed class ProxySpellingTargetsTest : IDisposable
{
    private const string Own = "test-key-not-real-1";
    private const string OldForm = "proxy.example:3128";
    private const string NewForm = "http://proxy.example:3128";
    private const string OldTarget = "Proxy proxy.example://";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-proxy-targets-" + Guid.NewGuid().ToString("N"));
    private readonly MemorySecretStore _secrets = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public ProxySpellingTargetsTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static WhisperLoomSettings Managed(string url, string mode = "manual")
    {
        var settings = new WhisperLoomSettings { Stt = { ProviderId = "groq" } };
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = mode, ProxyUrl = url });
        settings.Management.ServerUrl = "https://firma.example.test";
        settings.Management.State = "approved";
        settings.Management.KeyMode = "distribute";
        return settings;
    }

    /// <summary>Stand eines Geräts vor dem Update: Einstellungen, eigener Key und dessen Ziele in alter Schreibweise.</summary>
    private OwnKeyTargets BeforeUpdate(string url = OldForm, string target = OldTarget, string mode = "manual")
    {
        new SettingsStore(_dir).Save(Managed(url, mode));
        _secrets.Values[SecretNames.Stt] = Own;
        var own = new OwnKeyTargets(_dir);
        WriteTargets(own, target);
        return own;
    }

    private static void WriteTargets(OwnKeyTargets own, string target)
    {
        var provider = Assert.Single(KeyRoutes.OriginsOf(Managed("", "system"), SecretNames.Stt));
        File.WriteAllText(own.FilePath, new JsonObject { [SecretNames.Stt] = new JsonArray(provider, target) }.ToJsonString());
    }

    private async Task StartAppAsync()
    {
        var options = new AppOptions(_dir, TestAudio: Path.Combine(_dir, "kein.wav"), OutputFile: Path.Combine(_dir, "aus.txt"),
            SecretPrefix: "WhisperLoom-Test-proxy-targets:");
        var host = await AppHost.CreateAsync(options, f => f(), CancellationToken.None);
        if (host.Local is { } local)
        {
            await local.DisposeAsync();
        }
    }

    private Task<int> Run(string verb, string url)
    {
        var path = Path.Combine(_dir, "it.json");
        var desktop = new JsonObject { ["proxyMode"] = "manual", ["proxyUrl"] = url };
        File.WriteAllText(path, new JsonObject { ["schemaVersion"] = 1, ["desktop"] = desktop }.ToJsonString());
        return new SyncCommands(_dir, _secrets, _out, _err).RunAsync(verb, path, dryRun: false, CancellationToken.None);
    }

    private bool KeyUsable(OwnKeyTargets own) =>
        _secrets.Values.ContainsKey(SecretNames.Stt) && own.Allows(new SettingsStore(_dir).Load(), SecretNames.Stt);

    [Fact]
    public void Ohne_Aenderung_bleibt_der_Key_nach_dem_Update_nutzbar() => Assert.True(KeyUsable(BeforeUpdate()));

    /// <summary>Update, App startet, danach verteilt die IT die neue Schreibweise.</summary>
    [AvaloniaFact]
    public async Task Nach_dem_Start_gilt_das_Ziel_fuer_die_neue_Schreibweise_und_nur_fuer_diesen_Proxy()
    {
        var own = BeforeUpdate();

        await StartAppAsync();

        Assert.True(own.Allows(Managed(NewForm), SecretNames.Stt));
        Assert.True(own.Allows(Managed(OldForm), SecretNames.Stt));
        Assert.False(own.Allows(Managed("http://proxy.example:8080"), SecretNames.Stt));
        Assert.False(own.Allows(Managed("proxy.example:8080"), SecretNames.Stt));
        Assert.False(own.Allows(Managed("http://anderer.example:3128"), SecretNames.Stt));
        Assert.False(own.Allows(Managed("https://proxy.example:3128"), SecretNames.Stt));
        Assert.False(own.Allows(Managed("socks5://proxy.example:3128"), SecretNames.Stt));
    }

    [AvaloniaFact]
    public async Task Ziele_eines_anderen_Proxys_bleiben_beim_Start_wie_sie_sind()
    {
        var own = BeforeUpdate(target: "Proxy frueher.example://");
        var before = File.ReadAllText(own.FilePath);

        await StartAppAsync();

        Assert.Equal(before, File.ReadAllText(own.FilePath));
        Assert.False(own.Allows(Managed(OldForm), SecretNames.Stt));
        Assert.False(own.Allows(Managed(NewForm), SecretNames.Stt));
        Assert.False(own.Allows(Managed("http://frueher.example:3128"), SecretNames.Stt));
    }

    /// <summary>Beim Update steht der Modus auf „System“. Danach ergänzt die IT <c>http://</c>, und der Nutzer schaltet zurück.</summary>
    [AvaloniaFact]
    public async Task Auch_ein_gerade_nicht_genutzter_Proxy_bekommt_beim_Start_die_neue_Schreibweise()
    {
        var own = BeforeUpdate(mode: "system");

        await StartAppAsync();

        Assert.True(own.Allows(Managed(NewForm), SecretNames.Stt));
        Assert.False(own.Allows(Managed("http://proxy.example:8080"), SecretNames.Stt));
        Assert.False(own.Allows(Managed("http://anderer.example:3128"), SecretNames.Stt));
    }

    /// <summary>Von Hand verdorbene Zieldatei: Die App startet, eigene Keys bleiben zurückgehalten.</summary>
    [AvaloniaFact]
    public async Task Doppelte_Namen_in_der_Zieldatei_verhindern_den_Start_nicht()
    {
        var own = BeforeUpdate();
        File.WriteAllText(own.FilePath, """{"stt":["https://a.example"],"stt":["https://b.example"]}""");

        await StartAppAsync();

        Assert.Empty(own.Load());
        Assert.False(own.Allows(Managed(OldForm), SecretNames.Stt));
    }

    /// <summary>
    /// Zieldatei nicht schreibbar (Windows: Schreibschutz): Der Abgleich übernimmt die Konfiguration trotzdem. Der Key bleibt
    /// dann gespeichert, geht aber nicht hinaus.
    /// </summary>
    [Fact]
    public async Task Nicht_schreibbare_Zieldatei_haelt_den_Abgleich_nicht_auf()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Unter Linux ersetzt File.Move auch eine schreibgeschützte Datei.");
        using var r = await JoinedAsync();
        var file = new OwnKeyTargets(r.F.DataDir).FilePath;
        r.Server.Settings["desktop"] = new JsonObject { ["proxyMode"] = "manual", ["proxyUrl"] = NewForm };
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        }
        finally
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Assert.Equal(NewForm, SettingsStore.Desktop(r.Settings).ProxyUrl);
        Assert.Contains("own_key_targets status=upgrade_failed errorClass=UnauthorizedAccessException", r.F.LogText, StringComparison.Ordinal);
        Assert.True(r.User.Values.ContainsKey(SecretNames.Stt));
        Assert.Null(await r.Secrets.GetAsync(SecretNames.Stt, CancellationToken.None));
    }

    /// <summary>Update und neue IT-Datei in einem Zug: Die App lief dazwischen nicht.</summary>
    [Theory]
    [InlineData("provision", OldForm, OldTarget)]
    [InlineData("import", OldForm, OldTarget)]
    [InlineData("provision", "nutzer:geheim@proxy.example:3128", "Proxy nutzer://")]
    public async Task Neue_Schreibweise_direkt_nach_dem_Update_behaelt_den_Key(string verb, string before, string target)
    {
        var own = BeforeUpdate(before, target);

        Assert.True(await Run(verb, NewForm) == 0, _err.ToString());

        Assert.Equal(NewForm, SettingsStore.Desktop(new SettingsStore(_dir).Load()).ProxyUrl);
        Assert.True(KeyUsable(own));
        Assert.False(own.Allows(Managed("http://proxy.example:8080"), SecretNames.Stt));
    }

    [Theory]
    [InlineData("provision", "http://proxy.example:8080")]
    [InlineData("import", "http://proxy.example:8080")]
    [InlineData("provision", "http://anderer.example:3128")]
    [InlineData("import", "https://proxy.example:3128")]
    public async Task Ein_anderer_Proxy_bekommt_den_Key_nicht(string verb, string url)
    {
        var own = BeforeUpdate();

        Assert.True(await Run(verb, url) == 0, _err.ToString());

        Assert.False(_secrets.Values.ContainsKey(SecretNames.Stt));
        Assert.False(own.Allows(new SettingsStore(_dir).Load(), SecretNames.Stt));
    }

    [Fact]
    public async Task Ohne_Firmen_Verwaltung_entsteht_keine_Zieldatei()
    {
        var settings = Managed(OldForm);
        settings.Management = new ManagementSettings();
        new SettingsStore(_dir).Save(settings);
        _secrets.Values[SecretNames.Stt] = Own;

        Assert.Equal(0, await Run("provision", NewForm));

        Assert.True(_secrets.Values.ContainsKey(SecretNames.Stt));
        Assert.False(File.Exists(new OwnKeyTargets(_dir).FilePath));
    }

    /// <summary>Der Abgleich liefert die neue Schreibweise: Key bleibt gespeichert und geht weiter hinaus. Anderer Port: nicht.</summary>
    [Theory]
    [InlineData(NewForm, Own)]
    [InlineData("http://proxy.example:8080", "")]
    public async Task Abgleich_mit_neuer_Schreibweise(string url, string key)
    {
        using var r = await JoinedAsync();
        r.Server.Settings["desktop"] = new JsonObject { ["proxyMode"] = "manual", ["proxyUrl"] = url };

        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));

        Assert.Equal(url, SettingsStore.Desktop(r.Settings).ProxyUrl);
        var keys = await SettingsAccess.KeysAsync(r.Secrets, CancellationToken.None, r.Settings);
        Assert.Equal(key, SettingsAccess.Stt(r.Settings, keys).ApiKey);
        Assert.Equal(key.Length > 0, r.User.Values.ContainsKey(SecretNames.Stt));
    }

    /// <summary>Angebundenes Gerät mit Zielen einer früheren Version, ohne App-Start dazwischen (z. B. <c>join</c> nach dem Update).</summary>
    private static async Task<ManagementRig> JoinedAsync()
    {
        var settings = Managed(OldForm);
        settings.Management = new ManagementSettings();
        var r = new ManagementRig(settings);
        r.Server.AutoApprove = true;
        r.Server.KeyMode = "distribute";
        r.Server.Secrets = [];
        r.User.Values[SecretNames.Stt] = Own;
        await r.JoinAsync();
        WriteTargets(new OwnKeyTargets(r.F.DataDir), OldTarget);
        return r;
    }
}
