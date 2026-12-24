using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.History;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// Verlauf aus, aber das Leeren scheitert (Datei gerade offen): Die alten Diktate dürfen nicht bis zum nächsten Start liegen bleiben.
/// Das nächste Übernehmen von Einstellungen holt es nach, auch der nächste Abgleich mit der Firma.
/// </summary>
public sealed class HistoryClearRetryTest
{
    private static readonly DateTimeOffset At = new(2026, 10, 30, 12, 0, 0, TimeSpan.Zero);

    private static HistoryEntry Entry => new(FileHistoryStore.NewId(At), At, "de", 1000, "geheim", "geheim", new Refinement(RefineMode.Off), "Test");

    private static WhisperLoomSettings With(WhisperLoomSettings from, bool history, string vocabulary = "")
    {
        var s = SettingsJson.Deserialize(SettingsJson.Serialize(from));
        (s.History.Enabled, s.Stt.Vocabulary) = (history, vocabulary);
        return s;
    }

    private static DictationController Controller(ControllerFixture f, IHistoryStore history) =>
        new(f.Recorder, f.Pipeline, f.Sink, history, f.Log, new WhisperLoomSettings(), f.Store.Save, () => f.Now);

    [Fact]
    public async Task The_next_sync_clears_a_history_the_company_switched_off()
    {
        using var r = new ManagementRig();
        var history = new StubbornHistory(r.F.History);
        var controller = Controller(r.F, history);
        var service = new ManagementService(new HostManagedTarget(controller, r.Policies, f => f()), r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        r.Server.AutoApprove = true;
        Assert.Equal(SyncOutcome.Synced, await service.JoinAsync(FakeManagementServer.Url, FakeManagementServer.Code, "PC-Test", CancellationToken.None));
        await history.AddAsync(Entry, CancellationToken.None);

        r.Server.Settings["history"] = new JsonObject { ["enabled"] = false };
        r.Server.Levels["history.enabled"] = "fixed";
        history.Fail = true;
        await Assert.ThrowsAsync<IOException>(() => service.SyncAsync(CancellationToken.None));
        Assert.False(controller.Settings.History.Enabled);
        Assert.Single(await history.ListAsync(CancellationToken.None));

        // Noch immer gesperrt: Der Abgleich selbst gelingt trotzdem, mit voller Konfiguration und mit 304, und bleibt dran.
        Assert.Equal(SyncOutcome.Synced, await service.SyncAsync(CancellationToken.None));
        Assert.Equal(SyncOutcome.NotModified, await service.SyncAsync(CancellationToken.None));
        Assert.Equal((3, true), (history.Clears, service.LastError is null));
        Assert.Single(await history.ListAsync(CancellationToken.None));

        history.Fail = false;
        Assert.Equal(SyncOutcome.NotModified, await service.SyncAsync(CancellationToken.None));
        Assert.Empty(await history.ListAsync(CancellationToken.None));
        var clears = history.Clears;
        Assert.Equal(SyncOutcome.NotModified, await service.SyncAsync(CancellationToken.None));
        Assert.Equal(clears, history.Clears); // erledigt, nicht bei jedem Abgleich wieder
    }

    [Fact]
    public async Task A_later_clearing_keeps_the_last_dictation_made_since()
    {
        using var f = new ControllerFixture();
        var history = new StubbornHistory(f.History) { Fail = true };
        var controller = Controller(f, history);
        await controller.ToggleAsync();
        await controller.ToggleAsync();
        Assert.NotEqual("", controller.LastResult);
        await Assert.ThrowsAsync<IOException>(() => controller.ApplySettingsAsync(With(controller.Settings, history: false)));
        Assert.Equal(("", ""), (controller.LastRaw, controller.LastResult)); // auch wenn das Leeren scheitert

        await controller.ToggleAsync();
        await controller.ToggleAsync();
        var last = controller.LastResult;
        Assert.NotEqual("", last);
        history.Fail = false;
        await controller.ApplySettingsAsync(With(controller.Settings, history: false, "neu"));

        Assert.Empty(await history.ListAsync(CancellationToken.None));
        Assert.Equal(last, controller.LastResult); // „erneut einfügen“ geht weiter
    }

    /// <summary>Gegenstück: Wieder eingeschaltet, bleibt der Verlauf stehen.</summary>
    [Fact]
    public async Task A_history_switched_on_again_is_kept()
    {
        using var f = new ControllerFixture();
        var history = new StubbornHistory(f.History) { Fail = true };
        var controller = Controller(f, history);
        await history.AddAsync(Entry, CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(() => controller.ApplySettingsAsync(With(controller.Settings, history: false)));
        history.Fail = false;

        await controller.ApplySettingsAsync(With(controller.Settings, history: true));
        await controller.ApplySettingsAsync(With(controller.Settings, history: true, "neu"));

        Assert.Single(await history.ListAsync(CancellationToken.None));
    }

    [AvaloniaFact]
    public async Task A_history_that_could_not_be_cleared_at_startup_goes_with_the_next_save()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux löscht auch eine geöffnete Datei.");
        var dir = Directory.CreateTempSubdirectory("wl-clear-").FullName;
        try
        {
            new SettingsStore(dir).Save(With(new WhisperLoomSettings(), history: false));
            var folder = Directory.CreateDirectory(Path.Combine(dir, "history")).FullName;
            AppHost host;
            using (new FileStream(Path.Combine(folder, "offen.txt"), FileMode.Create, FileAccess.Write, FileShare.None))
            {
                host = new AppHost(new AppOptions(dir), new MemorySecretStore(), _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());
            }
            Assert.True(Directory.Exists(folder));

            await host.Controller.ApplySettingsAsync(With(host.Controller.Settings, history: false, "neu"));

            Assert.False(Directory.Exists(folder));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Echter Verlauf, dessen Leeren auf Wunsch scheitert.</summary>
    private sealed class StubbornHistory(IHistoryStore inner) : IHistoryStore
    {
        public bool Fail { get; set; }

        public int Clears { get; private set; }

        public Task AddAsync(HistoryEntry entry, CancellationToken ct) => inner.AddAsync(entry, ct);

        public Task<IReadOnlyList<HistoryEntry>> ListAsync(CancellationToken ct) => inner.ListAsync(ct);

        public Task<HistoryEntry?> GetAsync(string id, CancellationToken ct) => inner.GetAsync(id, ct);

        public Task<bool> DeleteAsync(string id, CancellationToken ct) => inner.DeleteAsync(id, ct);

        public Task ClearAsync(CancellationToken ct)
        {
            Clears++;
            return Fail ? Task.FromException(new IOException("Verlauf nicht zugreifbar (Test)")) : inner.ClearAsync(ct);
        }
    }
}
