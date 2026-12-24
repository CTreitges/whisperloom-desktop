using System.Text;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Management;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.App.Tests;

/// <summary>
/// Sind alle Einstellungen verloren (settings.json außerhalb von <c>desktop</c> unlesbar), geht kein gespeicherter Key und kein
/// Diktat an das Standard-Ziel, auch nicht nach Speichern und Neustart, bis der Nutzer den Key neu eingibt.
/// </summary>
public sealed class KeyLockTest : IDisposable
{
    private const string Old = "test-key-not-real-OLD";
    private const string New = "test-key-not-real-NEW";
    private const string Broken = """{"language":5,"stt":{"providerId":"custom","baseUrl":"https://mein.example/v1"}}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-keylock-" + Guid.NewGuid().ToString("N"));
    private readonly string _prefix = $"WhisperLoom-Test-keylock-{Guid.NewGuid():N}:";
    private readonly MemorySecretStore _memory = new();

    public KeyLockTest() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        var store = RawStore();
        foreach (var name in new[] { SecretNames.Stt, SecretNames.Llm, SecretNames.Device })
        {
            store.DeleteAsync(name, CancellationToken.None).GetAwaiter().GetResult();
        }
        Directory.Delete(_dir, recursive: true);
    }

    private string SettingsFile => Path.Combine(_dir, "settings.json");

    /// <summary>Die Ablage selbst, ohne Sperre: was wirklich gespeichert ist.</summary>
    private ISecretStore RawStore() => SecretStoreFactory.CreateAsync(_dir, _prefix, CancellationToken.None).GetAwaiter().GetResult();

    private async Task<AppHost> Start(string? audio = null) => await AppHost.CreateAsync(
        new AppOptions(_dir, TestAudio: audio ?? Path.Combine(_dir, "kein.wav"), OutputFile: Path.Combine(_dir, "aus.txt"), SecretPrefix: _prefix),
        f => f(), CancellationToken.None);

    private static async Task Stop(AppHost host)
    {
        if (host.Local is { } local)
        {
            await local.DisposeAsync();
        }
    }

    private static Task Save(AppHost host) =>
        host.Controller.ApplySettingsAsync(SettingsJson.Deserialize(SettingsJson.Serialize(host.Controller.Settings)));

    private static Task<string?> Key(AppHost host, string name = SecretNames.Stt) => host.Secrets.GetAsync(name, CancellationToken.None);

    private LockedSecretStore Locked(Func<bool>? registered = null) => new(_memory, new KeyLock(_dir), registered);

    private void Engage(string content = Broken)
    {
        File.WriteAllText(SettingsFile, content);
        new KeyLock(_dir).Engage(SettingsFile);
    }

    [AvaloniaTheory]
    [InlineData(Broken)]
    [InlineData("{\"language\":")]
    [InlineData("""{"engine":"offline","engine":"online"}""")]
    [InlineData("""{"stt":{"baseUrl":"https://mein.example/v1"},"stt":{}}""")]
    public async Task Gespeicherte_Keys_bleiben_nach_Speichern_und_Neustart_gesperrt(string json)
    {
        await RawStore().SetAsync(SecretNames.Stt, Old, CancellationToken.None);
        await RawStore().SetAsync(SecretNames.Llm, Old, CancellationToken.None);
        File.WriteAllText(SettingsFile, json);

        var host = await Start();
        Assert.Equal(("Settings_Reset", null, null), (host.StartNotice, await Key(host), host.Controller.Settings.Engine));
        Assert.False(await host.Secrets.ExistsAsync(SecretNames.Stt, CancellationToken.None));
        await Save(host);
        await Stop(host);

        host = await Start();
        Assert.Equal((null, null, null), (host.StartNotice, await Key(host), await Key(host, SecretNames.Llm)));
        Assert.Null(host.Controller.Settings.Engine);

        // Neu eingegeben gilt genau dieser Key, auch nach dem nächsten Start; der andere bleibt gesperrt und gespeichert.
        await host.Secrets.SetAsync(SecretNames.Stt, New, CancellationToken.None);
        Assert.Equal((New, null), (await Key(host), await Key(host, SecretNames.Llm)));
        await Stop(host);
        host = await Start();
        Assert.Equal((New, null, "online"), (await Key(host), await Key(host, SecretNames.Llm), host.Controller.Settings.Engine));
        Assert.Equal(Old, await RawStore().GetAsync(SecretNames.Llm, CancellationToken.None));
        await Stop(host);
    }

    /// <summary>Den Server hat die IT festgelegt, er braucht keinen Key: Auch dorthin geht vor der Bestätigung keine Aufnahme.</summary>
    [AvaloniaFact]
    public async Task Kein_Diktat_geht_hinaus_bis_der_Key_neu_eingegeben_ist()
    {
        await using var server = new FakeServer();
        var keys = new List<string>();
        server.Map("/v1/audio/transcriptions", r =>
        {
            keys.Add(r.Headers.FirstOrDefault(h => h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)).Value ?? "");
            return new FakeResponse(200, """{"text":"hallo"}""");
        });
        var company = new WhisperLoomSettings();
        (company.Stt.ProviderId, company.Stt.BaseUrl, company.Stt.Model) = ("custom", server.Url("/v1"), "whisper-1");
        new PolicyStore(_dir).Save(new PolicySettings { Locked = ["stt.providerId", "stt.baseUrl", "stt.model"] }, company);
        await RawStore().SetAsync(SecretNames.Stt, Old, CancellationToken.None);
        File.WriteAllText(SettingsFile, Broken);
        var audio = Path.Combine(_dir, "ton.wav");
        File.WriteAllBytes(audio, Tone());

        for (var start = 0; start < 2; start++)
        {
            var host = await Start(audio);
            await Dictate(host);
            Assert.Equal("Error_NotConfigured", host.Controller.LastErrorKey);
            await Save(host);
            await Stop(host);
        }
        Assert.Empty(keys);

        var again = await Start(audio);
        await again.Secrets.SetAsync(SecretNames.Stt, New, CancellationToken.None);
        await Dictate(again);
        Assert.Null(again.Controller.LastErrorKey);
        Assert.Equal(["Bearer " + New], keys);
        await Stop(again);
    }

    private static async Task Dictate(AppHost host)
    {
        host.Controller.Start();
        await host.Controller.StopAsync();
    }

    /// <summary>Zwei Sekunden Ton, 16 kHz mono.</summary>
    private static byte[] Tone()
    {
        const int rate = 16000;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.ASCII);
        w.Write("RIFF"u8);
        w.Write(36 + rate * 4);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(rate);
        w.Write(rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(rate * 4);
        for (var i = 0; i < rate * 2; i++)
        {
            w.Write((short)(Math.Sin(i * 0.1) * 9000));
        }
        return stream.ToArray();
    }

    /// <summary>Nur ein Key eingegeben, sonst nichts gespeichert: Der nächste Start liest dieselbe kaputte Datei und sperrt ihn nicht wieder.</summary>
    [AvaloniaFact]
    public async Task Derselbe_kaputte_Stand_sperrt_einen_neuen_Key_nicht_noch_einmal()
    {
        File.WriteAllText(SettingsFile, Broken);
        var host = await Start();
        await host.Secrets.SetAsync(SecretNames.Stt, New, CancellationToken.None);
        await Stop(host);

        host = await Start();
        Assert.Equal(("Settings_Reset", New), (host.StartNotice, await Key(host)));
        await Stop(host);

        // Eine andere kaputte Datei ist ein neuer Verlust.
        File.WriteAllText(SettingsFile, "{");
        host = await Start();
        Assert.Null(await Key(host));
        await Stop(host);
    }

    /// <summary>
    /// Zwischen zwei gleichen kaputten Dateien (nach einem Absturz leer, unreparierte Kopie zurückgelegt) hat der Nutzer ein Ziel
    /// eingestellt und den Key dafür eingegeben: Der zweite Verlust sperrt ihn wieder.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("", true)]
    [InlineData(Broken, true)]
    [InlineData(Broken, false)]
    public async Task Dieselbe_kaputte_Datei_sperrt_nach_einem_heilen_Stand_wieder(string json, bool savedByApp)
    {
        File.WriteAllText(SettingsFile, json);
        var host = await Start();
        await host.Secrets.SetAsync(SecretNames.Stt, New, CancellationToken.None);
        if (savedByApp)
        {
            await Save(host);
        }
        await Stop(host);
        if (!savedByApp)
        {
            File.WriteAllText(SettingsFile, """{"stt":{"providerId":"custom","baseUrl":"https://mein.example/v1"}}"""); // von Hand repariert
            host = await Start();
            Assert.Equal(New, await Key(host));
            await Stop(host);
        }

        File.WriteAllText(SettingsFile, json);
        host = await Start();

        Assert.Equal(("Settings_Reset", null, null), (host.StartNotice, await Key(host), host.Controller.Settings.Engine));
        await Stop(host);
    }

    /// <summary>Platte beim Start voll, später wieder frei: Ohne geschriebene Sperre ersetzt die App settings.json nicht.</summary>
    [AvaloniaFact]
    public async Task Eine_nicht_schreibbare_Sperre_geht_beim_Speichern_nicht_verloren()
    {
        await RawStore().SetAsync(SecretNames.Stt, Old, CancellationToken.None);
        File.WriteAllText(SettingsFile, Broken);
        var obstacle = new KeyLock(_dir).FilePath;
        Directory.CreateDirectory(obstacle);
        var host = await Start();
        Assert.Equal((null, null), (await Key(host), host.Controller.Settings.Engine));

        var error = await Record.ExceptionAsync(() => Save(host));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString() ?? "gespeichert");
        // Kürzel, Tray und Overlay wechseln den Modus trotzdem: Er gilt für diesen Lauf, die App läuft weiter.
        Assert.Equal("beautify", host.Controller.SetStage("beautify").Key());
        host.Controller.NextMode();
        var settings = host.Controller.Settings;
        settings.Refine.PromptEnabled = true;
        settings.Refine.CustomModes.Add(new CustomMode { Id = "mail", Name = "Mail", Instruction = "Schreib das als E-Mail." });
        Assert.Equal("custom:mail", host.Controller.SelectMode("custom:mail"));
        var desktop = SettingsStore.Desktop(settings);
        desktop.Profiles.Add(new AppProfile { Name = "Editor", Process = "editor" });
        SettingsStore.SetDesktop(settings, desktop);
        Assert.Equal("beautify", host.Controller.SetProfileStage(0, "beautify").Key());
        Assert.Equal(Broken, File.ReadAllText(SettingsFile));
        Assert.Contains("settings.save status=error", File.ReadAllText(Path.Combine(_dir, "logs", "whisperloom.log")), StringComparison.Ordinal);

        Directory.Delete(obstacle);
        await Save(host);
        await Stop(host);
        host = await Start();
        Assert.Equal((null, null, null), (host.StartNotice, await Key(host), host.Controller.Settings.Engine));
        await Stop(host);
    }

    /// <summary>
    /// Die Sperrdatei ist beim Speichern kurz in fremder Hand (Virenscanner): Bliebe die alte Prüfsumme stehen, gäbe dieselbe kaputte
    /// Datei den neuen Key beim nächsten Mal frei.
    /// </summary>
    [Fact]
    public void Ohne_lesbare_Sperrdatei_wird_nicht_gespeichert()
    {
        Engage("{}");
        var store = new SettingsStore(_dir);
        using (new FileStream(new KeyLock(_dir).FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => store.Save(new WhisperLoomSettings()));
            Assert.Equal("{}", File.ReadAllText(SettingsFile));
        }
        store.Save(new WhisperLoomSettings());
        Assert.NotEqual("{}", File.ReadAllText(SettingsFile));
    }

    /// <summary>Während der Sperre geht auch noch ein Feld in <c>desktop</c> kaputt: Die Erkennung bleibt ungewählt.</summary>
    [AvaloniaFact]
    public async Task Ein_kaputtes_Desktop_Feld_waehlt_keine_Erkennung()
    {
        Engage();
        File.WriteAllText(SettingsFile, """{"desktop":{"stageFontSize":"x"}}""");

        var host = await Start();

        Assert.Equal(("Settings_Recovered", null), (host.StartNotice, host.Controller.Settings.Engine));
        await Stop(host);
    }

    /// <summary>
    /// Neu bei der Firma angemeldet: Sie legt das Ziel fest, ein eigener Key lässt sich dort nicht eingeben. Vor dem ersten Abgleich
    /// stammt das festgelegte Ziel noch von früher, womöglich von einer anderen Firma.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("approved", 1L, null)]
    [InlineData("approved", 0L, "Error_NotConfigured")]
    [InlineData("pending", 1L, "Error_NotConfigured")]
    public async Task Ein_wieder_angemeldetes_Firmengeraet_diktiert(string state, long lastSync, string? error)
    {
        await using var server = new FakeServer();
        server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo"}"""));
        var company = new WhisperLoomSettings();
        (company.Stt.ProviderId, company.Stt.BaseUrl, company.Stt.Model) = ("custom", server.Url("/v1"), "whisper-1");
        (company.Management.ServerUrl, company.Management.State, company.Management.DeviceId) = ("https://firma.example.test", state, "d_1");
        company.Management.LastSync = lastSync;
        new PolicyStore(_dir).Save(new PolicySettings { Locked = ["stt.providerId", "stt.baseUrl", "stt.model"] }, company);
        await RawStore().SetAsync(SecretNames.Stt, Old, CancellationToken.None);
        Engage();
        File.WriteAllText(SettingsFile, SettingsJson.Serialize(company));
        var audio = Path.Combine(_dir, "ton.wav");
        File.WriteAllBytes(audio, Tone());

        var host = await Start(audio);
        await Dictate(host);

        Assert.Equal(error, host.Controller.LastErrorKey);
        Assert.Null(await Key(host));
        await Stop(host);
    }

    [AvaloniaTheory]
    [InlineData("{}")]
    [InlineData("""{"desktop":{"stageFontSize":"x"}}""")]
    public async Task Ohne_Verlust_des_Ziels_gibt_es_keine_Sperre(string json)
    {
        await RawStore().SetAsync(SecretNames.Stt, Old, CancellationToken.None);
        File.WriteAllText(SettingsFile, json);

        var host = await Start();

        Assert.Equal((Old, "online"), (await Key(host), host.Controller.Settings.Engine));
        Assert.False(File.Exists(new KeyLock(_dir).FilePath));
        await Stop(host);
    }

    /// <summary>Die Befehle teilen die Sperre mit der App: Ein Key der Datei bzw. aus <c>key set</c> gilt, ein alter nicht.</summary>
    [Fact]
    public async Task Befehle_geben_nur_den_Key_frei_den_sie_schreiben()
    {
        _memory.Values[SecretNames.Stt] = _memory.Values[SecretNames.Llm] = _memory.Values["custom:labor"] = Old;
        Engage();
        File.WriteAllText(SettingsFile, "{}");
        var file = Path.Combine(_dir, "it.json");
        File.WriteAllText(file, $$$"""{"schemaVersion":1,"stt":{"providerId":"groq"},"secrets":{"stt":"{{{New}}}"}}""");

        Assert.Equal(0, await new SyncCommands(_dir, Locked(), TextWriter.Null, TextWriter.Null).RunAsync("provision", file, false, CancellationToken.None));

        Assert.Equal((New, null, null), (await Locked().GetAsync(SecretNames.Stt, CancellationToken.None),
            await Locked().GetAsync(SecretNames.Llm, CancellationToken.None), await Locked().GetAsync("custom:labor", CancellationToken.None)));

        Assert.Equal(0, await KeyCommand.RunAsync("set", SecretNames.Llm, () => New, Locked(), _dir, TextWriter.Null, TextWriter.Null, CancellationToken.None));
        Assert.Equal(New, await Locked().GetAsync(SecretNames.Llm, CancellationToken.None));
    }

    /// <summary>Die Adresse der alten Firma ist verloren: Ihr Token ginge sonst an die nächste, die eine Datei setzt.</summary>
    [Fact]
    public async Task Das_Geraete_Token_geht_nicht_an_eine_andere_Firma()
    {
        _memory.Values[SecretNames.Device] = "wld_old-token-not-real";
        Engage();
        using var r = new ManagementRig(new WhisperLoomSettings { Management = { ServerUrl = FakeManagementServer.Url, Code = FakeManagementServer.Code } });
        r.Server.AutoApprove = true;
        var user = Locked(() => CompanySecretStore.IsManaged(r.Settings.Management));
        var service = new ManagementService(r.Target, user, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);

        Assert.Equal(SyncOutcome.Synced, await service.SyncAsync(CancellationToken.None));

        Assert.Single(r.Server.Devices); // mit dem Code angemeldet, nicht mit dem alten Token gefragt
        Assert.NotEqual("wld_old-token-not-real", await user.GetAsync(SecretNames.Device, CancellationToken.None));
        Assert.Equal(SyncOutcome.NotModified, await service.SyncAsync(CancellationToken.None));
    }

    /// <summary>settings.json von Hand wiederhergestellt: Das Gerät bleibt angemeldet.</summary>
    [Fact]
    public async Task Ein_angemeldetes_Geraet_behaelt_sein_Token()
    {
        _memory.Values[SecretNames.Device] = _memory.Values[SecretNames.Stt] = Old;
        Engage();

        Assert.Null(await Locked(() => false).GetAsync(SecretNames.Device, CancellationToken.None));
        Assert.Equal(Old, await Locked(() => true).GetAsync(SecretNames.Device, CancellationToken.None));
        Assert.Null(await Locked(() => true).GetAsync(SecretNames.Stt, CancellationToken.None));
    }

    /// <summary>Dasselbe in der App, wie sie wirklich zusammengesetzt ist: Nur das Token des angemeldeten Geräts ist frei.</summary>
    [AvaloniaTheory]
    [InlineData("https://firma.example.test", Old)]
    [InlineData("", null)]
    public async Task Die_App_gibt_das_Token_nur_einem_angemeldeten_Geraet(string serverUrl, string? token)
    {
        await RawStore().SetAsync(SecretNames.Device, Old, CancellationToken.None);
        await RawStore().SetAsync(SecretNames.Stt, Old, CancellationToken.None);
        Engage();
        var settings = new WhisperLoomSettings();
        (settings.Management.ServerUrl, settings.Management.State, settings.Management.DeviceId) = (serverUrl, serverUrl.Length > 0 ? "approved" : "none", "d_1");
        File.WriteAllText(SettingsFile, SettingsJson.Serialize(settings));

        var host = await Start();

        Assert.Equal((token, null), (await Key(host, SecretNames.Device), await Key(host)));
        await Stop(host);
    }

    /// <summary>Im Zweifel gesperrt: Sperrdatei kaputt oder nicht schreibbar.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"source":"x","lifted":"stt"}""")]
    [InlineData("""{"source":"x","lifted":[5]}""")]
    [InlineData("""{"source":"x","lifted":["stt"],"lifted":["stt"]}""")]
    public async Task Eine_kaputte_Sperrdatei_sperrt_alles(string content)
    {
        _memory.Values[SecretNames.Stt] = Old;
        File.WriteAllText(new KeyLock(_dir).FilePath, content);

        Assert.Null(await Locked().GetAsync(SecretNames.Stt, CancellationToken.None));

        await Locked().SetAsync(SecretNames.Stt, New, CancellationToken.None);
        Assert.Equal(New, await Locked().GetAsync(SecretNames.Stt, CancellationToken.None));
    }

    [Fact]
    public void Laesst_sich_die_Sperre_nicht_schreiben_gilt_sie_fuer_diesen_Lauf()
    {
        File.WriteAllText(SettingsFile, Broken);
        File.WriteAllText(Path.Combine(_dir, "datei"), "");
        var keys = new KeyLock(Path.Combine(_dir, "datei")); // eine Datei an der Stelle des Ordners

        keys.Engage(SettingsFile);

        Assert.True(keys.Holds(SecretNames.Stt));
        keys.Lift(SecretNames.Stt);
        Assert.False(keys.Holds(SecretNames.Stt));
        Assert.True(keys.Holds(SecretNames.Llm));
    }

    [Fact]
    public async Task Die_Sperrdatei_enthaelt_keinen_Key()
    {
        Engage();
        await Locked().SetAsync(SecretNames.Stt, New, CancellationToken.None);

        var content = File.ReadAllText(new KeyLock(_dir).FilePath);
        Assert.Contains("\"stt\"", content, StringComparison.Ordinal);
        Assert.DoesNotContain("test-key", content, StringComparison.Ordinal);
    }
}
