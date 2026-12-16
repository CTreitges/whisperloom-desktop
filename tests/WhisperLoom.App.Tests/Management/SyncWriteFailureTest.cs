using System.Text.Json.Nodes;
using WhisperLoom.App.Management;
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
        await Assert.ThrowsAsync<IOException>(() => service.SyncAsync(CancellationToken.None));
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
        Assert.Equal("apply_failed", service.LastError); // Seite „Firma“ zeigt den Fehler

        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(run.IsCompletedSuccessfully);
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
