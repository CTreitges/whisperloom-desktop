using System.Reflection;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// Todo 01a2a18a: Fehlende Zugriffsrechte ergeben bei <c>key</c>, <c>update</c>, <c>join</c> und <c>export</c> eine Meldung und
/// Exit 1. Ein Ordner an der Stelle der Datei wirft unter Windows und Linux dieselbe <see cref="UnauthorizedAccessException"/>
/// wie eine gesperrte Datei, und <see cref="File.Exists(string)"/> liefert dabei false wie bei einem gesperrten Datenordner.
/// </summary>
public sealed class DataFolderAccessTest : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-access-" + Guid.NewGuid().ToString("N"));
    private readonly MemorySecretStore _secrets = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public DataFolderAccessTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Deny(string file) => Directory.CreateDirectory(Path.Combine(_dir, file));

    [Fact]
    public async Task Key_refuses_without_access_to_the_policy()
    {
        Deny("policy.json");

        var code = await KeyCommand.RunAsync("set", SecretNames.Stt, () => "test-key-not-real-1", _secrets, _dir, _out, _err, CancellationToken.None);

        Assert.Equal((1, ""), (code, _out.ToString()));
        Assert.StartsWith("error policy.json ist unlesbar (UnauthorizedAccessException)", _err.ToString(), StringComparison.Ordinal);
        Assert.Empty(_secrets.Values);
    }

    [Theory]
    [InlineData("set")]
    [InlineData("delete")]
    public async Task Key_reports_a_key_store_without_access(string action)
    {
        var code = await KeyCommand.RunAsync(action, SecretNames.Stt, () => "test-key-not-real-1", new DeniedStore(), _dir, _out, _err, CancellationToken.None);

        Assert.Equal((1, "", "Zugriff verweigert (Test)"), (code, _out.ToString(), _err.ToString().Trim()));
    }

    [Fact]
    public void Update_refuses_without_access_to_the_policy()
    {
        Deny("policy.json");
        var run = typeof(Program).GetMethod("RunUpdate", BindingFlags.NonPublic | BindingFlags.Static)!;
        var before = Console.Error;
        Console.SetError(_err);
        try
        {
            // --feed mit leerem Ordner: Auch ohne die Prüfung ginge nichts ins Netz.
            Assert.Equal(1, run.Invoke(null, [CommandLine.Parse(["update", "--feed", _dir, "--data-dir", _dir])]));
        }
        finally
        {
            Console.SetError(before);
        }

        Assert.StartsWith("update: policy.json unlesbar (UnauthorizedAccessException)", _err.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("policy.json")]
    public async Task Join_reports_missing_access_before_it_sends_the_code(string file)
    {
        Deny(file);
        var server = new FakeManagementServer();

        var code = await JoinCommand.RunAsync(_dir, FakeManagementServer.Url, FakeManagementServer.Code, "PC-3", _secrets, new MemorySecretStore(),
            server.Client(), _out, _err, CancellationToken.None);

        Assert.Equal((1, "", "error settings.json bzw. policy.json unlesbar (UnauthorizedAccessException)"), (code, _out.ToString(), _err.ToString().Trim()));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Export_does_not_write_default_values_for_settings_it_cannot_read()
    {
        Deny("settings.json");
        var target = Path.Combine(_dir, "export.json");

        var code = await new SyncCommands(_dir, _secrets, _out, _err).RunAsync("export", target, false, CancellationToken.None);

        Assert.Equal((1, ""), (code, _out.ToString()));
        Assert.StartsWith("error ", _err.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void A_missing_file_or_folder_still_means_defaults()
    {
        foreach (var dir in new[] { _dir, Path.Combine(_dir, "fehlt") })
        {
            Assert.Equal("online", new SettingsStore(dir).Load().Engine);
            Assert.False(new PolicyStore(dir).Load().IsActive);
        }
    }

    // AppHost läuft auf dem UI-Thread (setzt die UI-Sprache, an der Bindungen hängen).
    [AvaloniaFact]
    public async Task A_running_app_keeps_its_settings_when_reload_has_no_access()
    {
        var store = new SettingsStore(_dir);
        var settings = new WhisperLoomSettings { Engine = "online" };
        settings.Stt.Vocabulary = "Kubernetes";
        store.Save(settings);
        var host = new AppHost(new AppOptions(_dir), _secrets, _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());
        File.Delete(store.FilePath);
        Deny("settings.json");

        var reload = await host.ExecuteAsync("reload", []);

        Assert.Equal("error", reload.Message);
        Assert.Equal("Kubernetes", host.Controller.Settings.Stt.Vocabulary);
    }

    [Fact]
    public async Task Provision_does_not_list_a_default_the_user_has_changed()
    {
        const string first = """{"refine":{"stage":"polish"},"history":{"size":25},"policy":{"levels":{"refine.stage":"default"}}}""";
        const string second = """{"refine":{"stage":"summarize"},"history":{"size":100},"policy":{"levels":{"refine.stage":"default"}}}""";
        Assert.Equal(0, await Provision(_dir, first));
        var store = new SettingsStore(_dir);
        var own = store.Load();
        own.Refine.Stage = "beautify";
        own.Management.Overrides = ["refine.stage"];
        store.Save(own);
        _out.GetStringBuilder().Clear();

        Assert.Equal(0, await Provision(_dir, second));

        Assert.Equal("beautify", store.Load().Refine.Stage);
        var lines = Lines();
        Assert.Contains("setting history.size", lines);
        Assert.DoesNotContain("setting refine.stage", lines);
        Assert.Contains("default refine.stage", lines);
    }

    [Fact]
    public async Task Provision_on_a_managed_device_lists_only_what_it_changed()
    {
        using var r = new ManagementRig();
        r.Server.AutoApprove = true;
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        r.Server.Levels["refine.stage"] = "fixed";
        await r.JoinAsync();
        r.F.Store.Save(r.Settings);

        var code = await Provision(r.F.DataDir,
            """{"refine":{"stage":"off"},"polish":{"trailingSpace":false},"management":{"allowLeave":false},"policy":{"lockSettings":true}}""");

        Assert.Equal(0, code);
        Assert.Equal(["setting polish.trailingSpace", "ok provision (Speicher)"], Lines());
        Assert.Equal(("beautify", false), (r.F.Store.Load().Refine.Stage, r.F.Store.Load().Polish.TrailingSpace));
    }

    private Task<int> Provision(string dir, string json)
    {
        var path = Path.Combine(dir, "it.json");
        File.WriteAllText(path, json);
        return new SyncCommands(dir, _secrets, _out, _err).RunAsync("provision", path, false, CancellationToken.None);
    }

    private string[] Lines() => _out.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private sealed class DeniedStore : ISecretStore
    {
        public string Kind => "Test";

        public Task<string?> GetAsync(string name, CancellationToken ct) => throw new UnauthorizedAccessException("Zugriff verweigert (Test)");

        public Task SetAsync(string name, string value, CancellationToken ct) => throw new UnauthorizedAccessException("Zugriff verweigert (Test)");

        public Task DeleteAsync(string name, CancellationToken ct) => throw new UnauthorizedAccessException("Zugriff verweigert (Test)");
    }
}
