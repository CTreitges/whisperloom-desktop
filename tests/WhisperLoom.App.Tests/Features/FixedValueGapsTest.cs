using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// Kompass 01a2a815: In <c>policy-fixed.json</c> fehlt ein fester Wert, hat den falschen Typ oder steht doppelt da. Vorher galt still, was
/// jemand in settings.json geschrieben hatte, oder die App startete nicht.
/// </summary>
public sealed class FixedValueGapsTest : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-fixedgaps-" + Guid.NewGuid().ToString("N"));

    public FixedValueGapsTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private AppHost Host() => new(new AppOptions(_dir), new MemorySecretStore(), _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());

    /// <summary>Feste Werte „beautify“ und „von der IT“, danach ändert jemand settings.json von Hand.</summary>
    private void Tamper(string fixedValues)
    {
        var it = new WhisperLoomSettings { Stt = { Vocabulary = "von der IT" }, Refine = { Stage = "beautify" } };
        new PolicyStore(_dir).Save(new PolicySettings { Locked = ["stt.vocabulary", "refine.stage"] }, it);
        File.WriteAllText(new PolicyStore(_dir).FixedPath, fixedValues);
        new SettingsStore(_dir).Save(new WhisperLoomSettings { Stt = { Vocabulary = "von Hand" }, Refine = { Stage = "off" } });
    }

    /// <summary>Ein falscher Wert verhindert den Start nicht mehr, und die übrigen festen Werte gelten trotzdem.</summary>
    [AvaloniaTheory]
    [InlineData("""{"stt.vocabulary":5,"refine.stage":"beautify"}""", "beautify")]
    [InlineData("""{"refine.stage":"beautify","stt.vocabulary":{"a":1}}""", "beautify")]
    [InlineData("""{"refine.stage":"beautify","stt.vocabulary":"a","stt.vocabulary":"b"}""", "off")]
    [InlineData("""{"refine.stage":"beautify","stt.vocabulary":"\ud800"}""", "off")]
    public void A_wrong_value_does_not_stop_the_start(string fixedValues, string stage)
    {
        Tamper(fixedValues);

        var host = Host();

        Assert.Equal((stage, "von Hand"), (host.Controller.Settings.Refine.Stage, host.Controller.Settings.Stt.Vocabulary));
        Assert.True(host.Controller.Policy.IsLocked("stt.vocabulary"));
        Assert.Contains("policy.fixed restored=-1", File.ReadAllText(host.Log.FilePath), StringComparison.Ordinal);
    }

    /// <summary>Läuft die App schon, behält sie beim Neuladen den Stand mit allen festen Werten.</summary>
    [AvaloniaTheory]
    [InlineData("""{"stt.vocabulary":5,"refine.stage":"beautify"}""")]
    [InlineData("""{"refine.stage":"beautify","stt.vocabulary":"a","stt.vocabulary":"b"}""")]
    public async Task A_wrong_value_keeps_the_running_state(string fixedValues)
    {
        Tamper("""{"stt.vocabulary":"von der IT","refine.stage":"beautify"}""");
        var host = Host();
        File.WriteAllText(host.Policies.FixedPath, fixedValues);

        Assert.Equal("error", (await host.ExecuteAsync("reload", [])).Message);

        Assert.Equal(("beautify", "von der IT"), (host.Controller.Settings.Refine.Stage, host.Controller.Settings.Stt.Vocabulary));
    }

    /// <summary>Unter Firmen-Verwaltung kommt die ganze Konfiguration gleich neu, und der feste Wert gilt wieder.</summary>
    [AvaloniaTheory]
    [InlineData("""{}""", "reloaded")]
    [InlineData("""{"stt.providerId":"custom"}""", "reloaded")]
    [InlineData("""{"refine.stage":5}""", "error")]
    [InlineData("""{"refine.stage":"off","refine.stage":"off"}""", "error")]
    public async Task A_company_device_fetches_the_values_again(string fixedValues, string answer)
    {
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        r.Server.Settings = new JsonObject { ["schemaVersion"] = 1, ["refine"] = new JsonObject { ["stage"] = "beautify" } };
        r.Server.Levels = new JsonObject { ["refine.stage"] = "fixed" };
        await r.JoinAsync();
        var (host, synced) = Company(r);
        var edited = new SettingsStore(r.F.DataDir).Load();
        edited.Refine.Stage = "off";
        new SettingsStore(r.F.DataDir).Save(edited);
        File.WriteAllText(host.Policies.FixedPath, fixedValues);

        Assert.Equal(answer, (await host.ExecuteAsync("reload", [])).Message);
        await synced.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Null(r.Server.Requests.Last(q => q.Path == "/api/v1/config").IfNoneMatch); // volle Konfiguration, kein „unverändert“
        Assert.Equal("beautify", host.Controller.Settings.Refine.Stage);
        Assert.Equal("beautify", (string?)JsonNode.Parse(File.ReadAllText(host.Policies.FixedPath))!["refine.stage"]);
    }

    /// <summary>
    /// Der neue Stand gilt, nur das Leeren des Verlaufs scheiterte: Trotzdem gleich abgleichen. Nach einem <c>join</c> aus einem zweiten
    /// Prozess käme sonst bis zum Neustart auch keine Sperre an.
    /// </summary>
    [AvaloniaFact]
    public async Task A_reload_that_only_fails_at_the_history_still_syncs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux löscht auch eine geöffnete Datei.");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        await r.JoinAsync();
        var (host, synced) = Company(r);
        var other = new SettingsStore(r.F.DataDir).Load();
        other.History.Enabled = false;
        new SettingsStore(r.F.DataDir).Save(other);
        var folder = Directory.CreateDirectory(Path.Combine(r.F.DataDir, "history")).FullName;
        var requests = r.Server.Requests.Count;

        using (new FileStream(Path.Combine(folder, "offen.txt"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.Equal("error", (await host.ExecuteAsync("reload", [])).Message);
            Assert.False(host.Controller.Settings.History.Enabled);
            await synced.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }

        Assert.True(r.Server.Requests.Count > requests);
    }

    /// <summary>Laufende App an der Firma von <paramref name="r"/>; das Signal kommt nach dem ersten Abgleich von hier.</summary>
    private static (AppHost Host, Task Synced) Company(ManagementRig r)
    {
        var host = new AppHost(new AppOptions(r.F.DataDir), r.User, _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());
        var synced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new ManagementService(new HostManagedTarget(host.Controller, host.Policies, f => Dispatcher.UIThread.InvokeAsync(f)), r.User, r.Company,
            r.Server.Api(), new ManagementCache(r.F.DataDir).Load(), host.Log);
        service.Changed += () => synced.TrySetResult();
        host.Manager = service;
        return (host, synced.Task);
    }
}
