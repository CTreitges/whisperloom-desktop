using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Instance;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// <c>reload</c>, während sich die Werte der festen Pfade (<c>policy-fixed.json</c>) nicht lesen lassen: Der bisherige Stand gilt
/// weiter. Vorher galt, was jemand von Hand in settings.json geschrieben hatte.
/// </summary>
public sealed class ReloadFixedValuesTest : IDisposable
{
    private const string Fixed = "von der IT";
    private const string Edited = "von Hand";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-reloadfixed-" + Guid.NewGuid().ToString("N"));
    private readonly PolicyStore _policies;

    public ReloadFixedValuesTest()
    {
        Directory.CreateDirectory(_dir);
        _policies = new PolicyStore(_dir);
        var settings = With(Fixed, "de");
        new SettingsStore(_dir).Save(settings);
        _policies.Save(new PolicySettings { Locked = ["stt.vocabulary"] }, settings);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static WhisperLoomSettings With(string vocabulary, string language) => new() { Language = language, Stt = { Vocabulary = vocabulary } };

    private AppHost Host() => new(new AppOptions(_dir), new MemorySecretStore(), _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());

    private static (string Vocabulary, string Language, bool Locked) State(AppHost host) =>
        (host.Controller.Settings.Stt.Vocabulary, host.Controller.Settings.Language, host.Controller.Policy.IsLocked("stt.vocabulary"));

    private FileStream Block() => new(_policies.FixedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [AvaloniaTheory]
    [InlineData("gesperrt")]
    [InlineData("kaputt")]
    [InlineData("fehlt")]
    public async Task Without_the_fixed_values_the_current_state_stays(string problem)
    {
        var host = Host();
        new SettingsStore(_dir).Save(With(Edited, "en"));
        var content = File.ReadAllText(_policies.FixedPath);
        if (problem == "kaputt")
        {
            File.WriteAllText(_policies.FixedPath, "{ kaputt");
        }
        else if (problem == "fehlt")
        {
            File.Delete(_policies.FixedPath);
        }

        using (problem == "gesperrt" ? Block() : null)
        {
            Assert.Equal("error", (await host.ExecuteAsync("reload", [])).Message);
        }
        Assert.Equal((Fixed, "de", true), State(host));

        // Wieder lesbar: Der feste Wert gilt, das freie Feld kommt aus der Datei.
        File.WriteAllText(_policies.FixedPath, content);
        Assert.Equal("reloaded", (await host.ExecuteAsync("reload", [])).Message);
        Assert.Equal((Fixed, "en", true), State(host));
    }

    /// <summary>Nur ein Wert in der Datei ist unlesbar: Die übrigen gelten, und das Neuladen bleibt möglich.</summary>
    [AvaloniaFact]
    public async Task One_unreadable_value_does_not_stop_the_reload()
    {
        _policies.Save(new PolicySettings { Locked = ["stt.vocabulary", "desktop.stageFontSize"] }, With(Fixed, "de"));
        File.WriteAllText(_policies.FixedPath, $$"""{"stt.vocabulary":"{{Fixed}}","desktop.stageFontSize":"x"}""");
        var host = Host();
        new SettingsStore(_dir).Save(With(Edited, "en"));

        Assert.Equal("reloaded", (await host.ExecuteAsync("reload", [])).Message);

        Assert.Equal((Fixed, "en", true), State(host));
    }

    [AvaloniaFact]
    public async Task A_short_lock_only_delays_the_reload()
    {
        var host = Host();
        new SettingsStore(_dir).Save(With(Edited, "en"));

        Task<IpcResponse> reload;
        using (Block())
        {
            reload = host.ExecuteAsync("reload", []);
            Assert.False(reload.IsCompleted); // wartet, ohne den UI-Thread anzuhalten
        }

        Assert.Equal("reloaded", (await reload).Message);
        Assert.Equal((Fixed, "en", true), State(host));
    }

    [AvaloniaFact]
    public async Task A_save_during_the_wait_is_not_lost()
    {
        var host = Host();
        new SettingsStore(_dir).Save(With(Edited, "en"));

        Task<IpcResponse> reload;
        using (Block())
        {
            reload = host.ExecuteAsync("reload", []);
            Assert.False(reload.IsCompleted);
            await host.Controller.ApplySettingsAsync(With(Fixed, "fr"));
        }

        Assert.Equal("reloaded", (await reload).Message);
        Assert.Equal((Fixed, "fr", true), State(host));
    }

    /// <summary>Ohne feste Pfade fehlt nichts, auch wenn die Datei kaputt ist.</summary>
    [AvaloniaFact]
    public async Task A_policy_without_fixed_paths_does_not_need_the_file()
    {
        _policies.Save(new PolicySettings { UpdatesEnabled = false }, With(Fixed, "de"));
        File.WriteAllText(_policies.FixedPath, "{ kaputt");
        var host = Host();
        new SettingsStore(_dir).Save(With(Edited, "en"));

        Assert.Equal("reloaded", (await host.ExecuteAsync("reload", [])).Message);

        Assert.Equal((Edited, "en", false), State(host));
    }

    /// <summary>Beim Start gibt es keinen vorigen Stand: Es gilt wie bisher die Datei, die Sperre bleibt.</summary>
    [AvaloniaFact]
    public void At_startup_the_file_still_applies()
    {
        new SettingsStore(_dir).Save(With(Edited, "en"));
        File.WriteAllText(_policies.FixedPath, "{ kaputt");

        Assert.Equal((Edited, "en", true), State(Host()));
    }

    /// <summary>Unter Firmen-Verwaltung holt die App die festen Werte gleich neu, sonst bliebe jedes weitere Neuladen stehen.</summary>
    [AvaloniaFact]
    public async Task A_company_device_fetches_the_values_again()
    {
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        r.Server.Settings = new JsonObject { ["schemaVersion"] = 1, ["refine"] = new JsonObject { ["stage"] = "beautify" } };
        r.Server.Levels = new JsonObject { ["refine.stage"] = "fixed" };
        await r.JoinAsync();
        var host = new AppHost(new AppOptions(r.F.DataDir), r.User, _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());
        var synced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new ManagementService(new HostManagedTarget(host.Controller, host.Policies, f => Dispatcher.UIThread.InvokeAsync(f)), r.User, r.Company,
            r.Server.Api(), new ManagementCache(r.F.DataDir).Load(), host.Log);
        service.Changed += () => synced.TrySetResult();
        host.Manager = service;
        File.WriteAllText(host.Policies.FixedPath, "{ kaputt");

        Assert.Equal("error", (await host.ExecuteAsync("reload", [])).Message);
        await synced.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        Assert.Equal("beautify", (string?)JsonNode.Parse(File.ReadAllText(host.Policies.FixedPath))!["refine.stage"]);
        host.Manager = null;
        Assert.Equal("reloaded", (await host.ExecuteAsync("reload", [])).Message);
        Assert.Equal("beautify", host.Controller.Settings.Refine.Stage);
    }
}
