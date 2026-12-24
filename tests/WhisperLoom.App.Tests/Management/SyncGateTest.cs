using System.Text.Json.Nodes;
using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Management;

/// <summary>Restpunkte aus PR #98: Was gilt, während der Abgleich die Firmen-Konfiguration gerade schreibt?</summary>
public sealed class SyncGateTest
{
    private const string OwnServer = "https://stt.example.test/v1";
    private const string CompanyKey = "test-key-not-real-1";

    /// <summary>
    /// „Stand vergessen“ (Neuladen ohne policy-fixed.json) fällt mitten in einen Abgleich. Dessen letztes Speichern darf den
    /// Wunsch nicht überschreiben, sonst antwortet der Server beim nächsten Mal 304.
    /// </summary>
    [Fact]
    public async Task Stand_vergessen_waehrend_eines_Abgleichs_wirkt_beim_naechsten()
    {
        using var r = new ManagementRig();
        var target = new HookTarget(r.Target);
        var service = Service(r, target);
        r.Server.AutoApprove = true;
        await JoinAsync(service);
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };

        target.BeforeSave = () =>
        {
            service.ForgetConfigVersion();
            return Task.CompletedTask;
        };
        Assert.Equal(SyncOutcome.Synced, await service.SyncAsync(CancellationToken.None));
        target.BeforeSave = null;

        Assert.Equal(SyncOutcome.Synced, await service.SyncAsync(CancellationToken.None)); // volle Konfiguration
        Assert.Null(r.Server.Requests.Last(q => q.Path == "/api/v1/config").IfNoneMatch);
        Assert.Equal(SyncOutcome.NotModified, await service.SyncAsync(CancellationToken.None)); // danach wieder normal
    }

    /// <summary>Ohne laufenden Abgleich ist der Stand sofort weg, auch auf der Platte (der nächste Start holt alles neu).</summary>
    [Fact]
    public async Task Stand_vergessen_ohne_laufenden_Abgleich_wirkt_sofort()
    {
        using var r = new ManagementRig();
        r.Server.AutoApprove = true;
        await r.JoinAsync();
        Assert.NotNull(r.Cache.ETag);

        r.Service.ForgetConfigVersion();

        Assert.Null(r.Cache.ETag);
        Assert.Null(new ManagementCache(r.F.DataDir).Load().ETag);
        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal(SyncOutcome.NotModified, await r.Service.SyncAsync(CancellationToken.None));
    }

    /// <summary>
    /// Verteilter Key: Sein Ziel gilt schon, während die neuen Einstellungen geschrieben werden. Stünde dort noch das alte Ziel,
    /// fände ein Diktat in diesem Moment keinen Key. Deshalb speichert der Abgleich die Ziele vor dem Anwenden.
    /// </summary>
    [Fact]
    public async Task Key_Ziele_gelten_schon_waehrend_des_Speicherns()
    {
        using var r = new ManagementRig();
        var target = new HookTarget(r.Target);
        var service = Service(r, target);
        r.Server.AutoApprove = true;
        r.Server.KeyMode = "distribute";
        await JoinAsync(service);
        Assert.Empty(service.KeyTargets);
        r.Server.Settings["stt"] = new JsonObject { ["providerId"] = "custom", ["baseUrl"] = OwnServer };
        r.Server.Secrets = new JsonObject { [SecretNames.Stt] = CompanyKey };

        KeyTarget? before = null;
        string? after = null;
        target.BeforeSave = () =>
        {
            before = service.KeyTargets.GetValueOrDefault(SecretNames.Stt);
            return Task.CompletedTask;
        };
        target.AfterSave = async () => after = await r.Secrets.GetAsync(SecretNames.Stt, CancellationToken.None);
        Assert.Equal(SyncOutcome.Synced, await service.SyncAsync(CancellationToken.None));

        Assert.Equal(new KeyTarget("custom", OwnServer), before);
        Assert.Equal(CompanyKey, after);
    }

    private static ManagementService Service(ManagementRig r, IManagedTarget target) =>
        new(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);

    private static async Task JoinAsync(ManagementService service) =>
        Assert.Equal(SyncOutcome.Synced, await service.JoinAsync(FakeManagementServer.Url, FakeManagementServer.Code, "PC-Test", CancellationToken.None));

    /// <summary>Echtes Ziel mit einem Eingriff direkt vor bzw. nach dem Schreiben der Konfiguration.</summary>
    private sealed class HookTarget(IManagedTarget inner) : IManagedTarget
    {
        public Func<Task>? BeforeSave { get; set; }

        public Func<Task>? AfterSave { get; set; }

        public WhisperLoomSettings Settings => inner.Settings;

        public PolicySettings Policy => inner.Policy;

        public async Task SaveAsync(WhisperLoomSettings settings, PolicySettings policy)
        {
            await (BeforeSave?.Invoke() ?? Task.CompletedTask);
            await inner.SaveAsync(settings, policy);
            await (AfterSave?.Invoke() ?? Task.CompletedTask);
        }

        public Task SaveStateAsync(WhisperLoomSettings settings) => inner.SaveStateAsync(settings);
    }
}
