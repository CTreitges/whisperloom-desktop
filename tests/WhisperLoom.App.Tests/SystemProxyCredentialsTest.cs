using System.Collections.Concurrent;
using System.Net;
using WhisperLoom.App.Services;
using WhisperLoom.App.Updates;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.App.Tests;

/// <summary>
/// FIX-PROXYCRED B2: Steht der System-Proxy samt Zugangsdaten in <c>HTTPS_PROXY</c> (Notlösung aus <c>docs/proxy.md</c>) und lehnt
/// er sie mit 407 ab, nennt .NET in der Ausnahme die ganze Adresse. Nutzer und Passwort stehen trotzdem weder in der Meldung noch
/// im Verlauf noch im Log noch in der Ausgabe von <c>update</c>. Lokaler Proxy, Attrappen-Zugangsdaten.
/// </summary>
public sealed class SystemProxyCredentialsTest : IAsyncDisposable
{
    private static readonly string[] Variables = ["HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "NO_PROXY"];

    private readonly IWebProxy _before = HttpClient.DefaultProxy;
    private readonly FakeServer _proxy = new();
    private readonly FakeServer _stt = new();
    private readonly ConcurrentQueue<FakeRequest> _seen = new();

    public SystemProxyCredentialsTest()
    {
        FakeResponse Reject(FakeRequest r)
        {
            _seen.Enqueue(r);
            return new FakeResponse(407, "", "Proxy-Authenticate: Basic realm=\"firma\"\r\n");
        }
        _proxy.Map("llm.invalid", Reject);
        _proxy.Map("feed.invalid", Reject);
        _stt.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo welt"}"""));
    }

    public async ValueTask DisposeAsync()
    {
        HttpClient.DefaultProxy = _before;
        await _proxy.DisposeAsync();
        await _stt.DisposeAsync();
    }

    /// <summary>Gewöhnliches Passwort; eines mit kodiertem <c>@</c>, <c>/</c>, Leerzeichen und <c>'</c>, das .NET in der Meldung teils entschlüsselt.</summary>
    public static TheoryData<string> Credentials => ["nutzer:geheim", "nutzer%40firma:geheim%40x%2Fgeheim%20y%27geheim"];

    /// <summary>
    /// Der System-Proxy, den .NET aus der Umgebung baut. Es liest sie nur einmal je Prozess, deshalb hier noch einmal über denselben
    /// internen Weg; die Umgebung des Testprozesses steht danach wieder wie vorher.
    /// </summary>
    // Doku: github.com/dotnet/runtime v10.0.0, System.Net.Http/src/System/Net/Http/SocketsHttpHandler/SystemProxyInfo.Windows.cs und HttpEnvironmentProxy.cs (abgerufen 2026-12-23)
    private void UseEnvironmentProxy(string credentials)
    {
        var names = Variables.Concat(Variables.Select(v => v.ToLowerInvariant())).ToArray();
        var saved = names.Select(Environment.GetEnvironmentVariable).ToArray();
        try
        {
            foreach (var name in names)
            {
                Environment.SetEnvironmentVariable(name, null);
            }
            Environment.SetEnvironmentVariable("HTTPS_PROXY", $"http://{credentials}@127.0.0.1:{_proxy.Port}");
            var construct = typeof(HttpClient).Assembly.GetType("System.Net.Http.SystemProxyInfo", throwOnError: true)!.GetMethod("ConstructSystemProxy")!;
            HttpClient.DefaultProxy = (IWebProxy)construct.Invoke(null, null)!;
        }
        finally
        {
            foreach (var (name, value) in names.Zip(saved))
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
        // Voraussetzung des Befunds: Der System-Proxy nennt seine Zugangsdaten in der Adresse.
        Assert.Contains("geheim", HttpClient.DefaultProxy.GetProxy(new Uri("https://llm.invalid/"))!.UserInfo, StringComparison.Ordinal);
    }

    private void AssertOnlyHost(string text)
    {
        Assert.Contains("407", text, StringComparison.Ordinal);
        Assert.Contains($"127.0.0.1:{_proxy.Port}", text, StringComparison.Ordinal);
        AssertNoCredentials(text);
    }

    private static void AssertNoCredentials(string text)
    {
        Assert.DoesNotContain("geheim", text, StringComparison.Ordinal);
        Assert.DoesNotContain("nutzer", text, StringComparison.Ordinal);
    }

    /// <summary>Die Anmeldung selbst bleibt: Der Proxy bekommt Nutzer und Passwort weiterhin, nur die Meldung nennt sie nicht.</summary>
    [Theory]
    [MemberData(nameof(Credentials))]
    public async Task Die_Meldung_nennt_keine_Zugangsdaten(string credentials)
    {
        UseEnvironmentProxy(credentials);
        using var http = HttpClients.Create(new DesktopSettings());

        var e = await Assert.ThrowsAsync<ApiNetworkException>(() =>
            Http.PostAsync(http, "https://llm.invalid/v1", "test-key-not-real-1", [], "application/json", null, CancellationToken.None));

        AssertOnlyHost(e.Message);
        AssertNoCredentials(e.ToString());
        Assert.True(e.IsRetryable());
        Assert.Contains(_seen, r => r.Header("Proxy-Authorization")?.StartsWith("Basic ", StringComparison.Ordinal) == true);
    }

    [Theory]
    [MemberData(nameof(Credentials))]
    public async Task Verlauf_und_Log_nennen_keine_Zugangsdaten(string credentials)
    {
        UseEnvironmentProxy(credentials);
        var settings = new WhisperLoomSettings { Engine = "online", Language = "de" };
        settings.Stt.ProviderId = "custom";
        settings.Stt.BaseUrl = _stt.Url("/v1");
        settings.Stt.Model = "whisper-1";
        settings.Llm.ProviderId = "custom";
        settings.Llm.BaseUrl = "https://llm.invalid/v1";
        settings.Llm.Model = "test";
        settings.Refine.Stage = "polish";
        using var pipeline = new AppPipeline(() => settings, new MemorySecretStore(), new ModelCache());
        using var f = new ControllerFixture(settings, pipeline: pipeline);

        f.Controller.Start();
        await f.Controller.StopAsync();

        var file = File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(f.DataDir, "history"), "*.json", SearchOption.AllDirectories)));
        AssertOnlyHost(file);
        Assert.Contains("hallo welt", file, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("refineSkipped=True", f.LogText, StringComparison.Ordinal);
        AssertNoCredentials(f.LogText);
    }

    /// <summary>Echter Feed-Abruf von Velopack mit eigenem <see cref="HttpClient"/> über den System-Proxy.</summary>
    private sealed class FeedClient(VelopackUpdateClient inner) : IUpdateClient
    {
        public bool IsInstalled => true;
        public string? CurrentVersion => "1.0.0";
        public async Task<UpdateRelease?> CheckAsync(string channel, CancellationToken ct) => (await inner.ListAsync(channel, ct)).FirstOrDefault();
        public Task<IReadOnlyList<UpdateRelease>> ListAsync(string channel, CancellationToken ct) => inner.ListAsync(channel, ct);
        public Task DownloadAsync(UpdateRelease release, bool downgrade, CancellationToken ct, Action<int>? progress = null) => Task.CompletedTask;
        public void ApplyAndRestart(UpdateRelease release) { }
        public void ApplyAndExit(UpdateRelease release) { }
    }

    [Theory]
    [MemberData(nameof(Credentials))]
    public async Task Die_Ausgabe_von_update_nennt_keine_Zugangsdaten(string credentials)
    {
        UseEnvironmentProxy(credentials);
        using var f = new ControllerFixture();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var code = await UpdateCommand.RunAsync(new FeedClient(new VelopackUpdateClient("https://feed.invalid/wl", [])), PolicySettings.None, f.Log, output, error,
            CancellationToken.None);

        Assert.Equal(1, code);
        AssertOnlyHost(error.ToString());
        AssertNoCredentials(output + f.LogText);
    }
}
