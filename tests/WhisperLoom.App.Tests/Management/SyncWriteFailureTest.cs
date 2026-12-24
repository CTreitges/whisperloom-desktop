using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// Todo 27: Scheitert das Schreiben der Firmen-Konfiguration, darf der ETag nicht als „erhalten“ gelten — sonst antwortet
/// der Server beim nächsten Abgleich 304 und die Vorgabe kommt nie an. Die Abgleich-Schleife läuft nach dem Fehler weiter.
/// </summary>
public sealed class SyncWriteFailureTest
{
    [Fact]
    public async Task Schreibfehler_beim_Firmen_Abgleich_ETag_nicht_gespeichert_naechster_Abgleich_holt_neu()
    {
        using var r = new ManagementRig();
        var target = new FailingTarget(r.Target);
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        r.Server.AutoApprove = true;
        Assert.Equal(SyncOutcome.Synced, await service.JoinAsync(FakeManagementServer.Url, FakeManagementServer.Code, "PC-Test", CancellationToken.None));

        // Neue Vorgabe der Firma; das Schreiben scheitert (z. B. Platte voll).
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        r.Server.Levels["refine.stage"] = "fixed";
        target.Fail = true;
        string? seen = null;
        service.Changed += () => seen = service.LastError;
        await Assert.ThrowsAsync<IOException>(() => service.SyncAsync(CancellationToken.None));
        Assert.Equal(ManagementTexts.ApplyFailed, seen); // Nr. 106: Die Seite „Firma“ schließt ihr Formular nur ohne Fehler.
        Assert.Null(r.Cache.ETag);
        Assert.Null(new ManagementCache(r.F.DataDir).Load().ETag); // auch auf der Platte

        // Nächster Abgleich: kein 304, die Vorgabe kommt an.
        target.Fail = false;
        Assert.Equal(SyncOutcome.Synced, await service.SyncAsync(CancellationToken.None));
        Assert.Equal("beautify", r.Settings.Refine.Stage);
        Assert.True(r.Policy.IsLocked("refine.stage"));
        Assert.Equal(SyncOutcome.NotModified, await service.SyncAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Abgleich_Schleife_endet_nicht_bei_Schreibfehler()
    {
        using var r = new ManagementRig();
        var target = new FailingTarget(r.Target);
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        r.Server.AutoApprove = true;
        await service.JoinAsync(FakeManagementServer.Url, FakeManagementServer.Code, "PC-Test", CancellationToken.None);
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        target.Fail = true;

        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => service.RunAsync(cts.Token));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (target.Failures == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
        Assert.Equal(1, target.Failures);
        await Task.WhenAny(run, Task.Delay(500));
        Assert.False(run.IsCompleted, "Schleife endete nach dem Schreibfehler: " + run.Exception?.InnerException?.Message);
        Assert.Equal(ManagementTexts.ApplyFailed, service.LastError);

        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(run.IsCompletedSuccessfully);
    }

    /// <summary>
    /// Review-Fund: Der Fehler der Schleife stand nur am Dienst. Die offene Seite „Firma“ zeigt ihn jetzt als Hinweis, eine neu
    /// gebaute Seite auch; der nächste gelungene Abgleich nimmt ihn weg.
    /// </summary>
    [AvaloniaFact]
    public async Task Seite_Firma_zeigt_den_Schreibfehler_bis_ein_Abgleich_gelingt()
    {
        using var r = new ManagementRig(uiThread: true);
        var target = new FailingTarget(r.Target);
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        r.Server.AutoApprove = true;
        await service.JoinAsync(FakeManagementServer.Url, FakeManagementServer.Code, "PC-Test", CancellationToken.None);
        var session = new SettingsViewModel(r.F.Controller, r.Secrets, new FakeAccessChecker(), ["USB-Mikrofon"]) { Company = service };
        using var page = new CompanyPageViewModel(session);
        var shown = page.Notice;
        Assert.Equal("", shown);
        page.PropertyChanged += (_, e) => shown = e.PropertyName == nameof(CompanyPageViewModel.Notice) ? page.Notice : shown;

        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        target.Fail = true;
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => service.RunAsync(cts.Token));
        await WaitUntil(() => shown.Length > 0);

        Assert.Equal(Loc.Instance["Company_Err_apply_failed"], shown);
        using (var rebuilt = new CompanyPageViewModel(session))
        {
            Assert.Equal(shown, rebuilt.Notice);
        }

        target.Fail = false;
        Assert.Equal(SyncOutcome.Synced, await service.SyncAsync(CancellationToken.None));
        await WaitUntil(() => shown.Length == 0);

        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Review-Fund: Beim ersten Beitritt per Provisioning (Adresse und Code aus der Datei) bleibt der Zustand nach dem
    /// Schreibfehler „none“. Der Hinweis erscheint auch dort, in der Gruppe „Mit Firma verbinden“.
    /// </summary>
    [AvaloniaFact]
    public async Task Seite_Firma_zeigt_den_Schreibfehler_auch_beim_ersten_Beitritt_per_Provisioning()
    {
        var provisioned = new WhisperLoomSettings();
        provisioned.Management.ServerUrl = FakeManagementServer.Url;
        provisioned.Management.Code = FakeManagementServer.Code;
        using var r = new ManagementRig(provisioned, uiThread: true);
        var target = new FailingTarget(r.Target) { Fail = true };
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        r.Server.AutoApprove = true;
        var session = new SettingsViewModel(r.F.Controller, r.Secrets, new FakeAccessChecker(), ["USB-Mikrofon"]) { Company = service };
        using var page = new CompanyPageViewModel(session);

        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => service.RunAsync(cts.Token));
        await WaitUntil(() => page.Notice.Length > 0);

        Assert.Equal(("none", Loc.Instance["Company_Err_apply_failed"]), (r.Settings.Management.State, page.Notice));
        Assert.True(page.ShowConnect);

        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Review-Fund: Scheitert schon der erste Beitritt am Speichern (Token oder Einstellungen), endet die Schleife wie früher.
    /// Liefe sie weiter, meldete sie das Gerät in jedem Intervall neu an und holte ein von der IT gelöschtes zurück.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Abgleich_Schleife_endet_wenn_der_erste_Beitritt_nicht_gespeichert_werden_kann(bool tokenFails)
    {
        var provisioned = new WhisperLoomSettings();
        provisioned.Management.ServerUrl = FakeManagementServer.Url;
        provisioned.Management.Code = FakeManagementServer.Code;
        using var r = new ManagementRig(provisioned);
        var store = new FailingStore(r.User) { Fail = tokenFails };
        var target = new FailingTarget(r.Target) { Fail = !tokenFails };
        var service = new ManagementService(target, store, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        r.Server.AutoApprove = true;

        await service.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Single(r.Server.Devices);
        Assert.Equal((ManagementTexts.ApplyFailed, "none"), (service.LastError, r.Settings.Management.State));
    }

    /// <summary>Review-Fund: Ein zu langes Intervall hielte Sperre und Widerruf auf bzw. ließe die Schleife an der Wartezeit enden.</summary>
    [Theory]
    [InlineData(59, 900)]
    [InlineData(60, 60)]
    [InlineData(86_400, 86_400)]
    [InlineData(4_294_968, 86_400)]
    [InlineData(int.MaxValue, 86_400)]
    public void Intervall_des_Servers_ist_hoechstens_ein_Tag(int sent, int expected)
    {
        using var f = new ControllerFixture();
        var cache = new ManagementCache(f.DataDir);

        cache.Save(null, new JsonObject { ["syncIntervalSec"] = sent });
        Assert.Equal(expected, cache.SyncIntervalSec);

        // Datei einer älteren Version: dort steht der Wert des Servers ungekürzt.
        File.WriteAllText(cache.FilePath, new JsonObject { ["syncIntervalSec"] = sent }.ToJsonString());
        Assert.Equal(expected, new ManagementCache(f.DataDir).Load().SyncIntervalSec);
    }

    /// <summary>Review-Fund: Ohne Zugriff auf die Logdatei warf das Log aus dem Fehlerzweig der Schleife und beendete sie.</summary>
    [Fact]
    public void Log_ohne_Zugriff_auf_die_Datei_wirft_nicht()
    {
        using var f = new ControllerFixture();
        Directory.CreateDirectory(f.Log.FilePath); // ein Ordner an der Stelle der Datei: „Zugriff verweigert“

        Assert.Null(Record.Exception(() => f.Log.Event("test")));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition());
    }

    /// <summary>Key-Ablage, deren Speichern auf Wunsch mit IOException scheitert.</summary>
    private sealed class FailingStore(ISecretStore inner) : ISecretStore
    {
        public bool Fail { get; set; }

        public string Kind => inner.Kind;

        public Task<string?> GetAsync(string name, CancellationToken ct) => inner.GetAsync(name, ct);

        public Task SetAsync(string name, string value, CancellationToken ct) =>
            Fail ? throw new IOException("Platte voll (Test)") : inner.SetAsync(name, value, ct);

        public Task DeleteAsync(string name, CancellationToken ct) => inner.DeleteAsync(name, ct);
    }

    /// <summary>Echtes Ziel, dessen Speichern auf Wunsch mit IOException scheitert.</summary>
    private sealed class FailingTarget(IManagedTarget inner) : IManagedTarget
    {
        public bool Fail { get; set; }

        public int Failures { get; private set; }

        public WhisperLoomSettings Settings => inner.Settings;

        public PolicySettings Policy => inner.Policy;

        public Task SaveAsync(WhisperLoomSettings settings, PolicySettings policy)
        {
            if (Fail)
            {
                Failures++;
                throw new IOException("Platte voll (Test)");
            }
            return inner.SaveAsync(settings, policy);
        }

        public Task SaveStateAsync(WhisperLoomSettings settings) => inner.SaveStateAsync(settings);
    }
}
