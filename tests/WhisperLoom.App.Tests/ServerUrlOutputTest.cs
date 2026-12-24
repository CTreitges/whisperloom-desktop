using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests;

/// <summary>
/// Nutzer und Passwort einer Server-Adresse stehen weder auf stdout noch auf stderr, im Log oder in der Vorschau
/// (wie <see cref="ProxyCredentialsOutputTest"/> für den Proxy).
/// </summary>
public sealed class ServerUrlOutputTest : IDisposable
{
    private const string Secret = "https://anna:geheim@stt.example:8443/v1?key=geheim";
    private const string Unusable = "https://anna:geheim@stt.example:99999/v1";
    private const string Other = "https://anderer.example/v1";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-server-out-" + Guid.NewGuid().ToString("N"));

    public ServerUrlOutputTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Gespeicherte Adresse, Adresse der Datei.</summary>
    public static TheoryData<string, string> Cases => new() { { Secret, Other }, { Other, Secret }, { Other, Unusable }, { Unusable, Other } };

    private static WhisperLoomSettings With(string url) => new() { Stt = { ProviderId = "custom", BaseUrl = url } };

    private static string Content(string url, bool policy = false)
    {
        var file = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["stt"] = new JsonObject { ["providerId"] = "custom", ["baseUrl"] = url },
            ["providers"] = new JsonObject
            {
                ["custom"] = new JsonArray(new JsonObject { ["id"] = "studio", ["name"] = "Studio", ["protocol"] = "openai", ["baseUrl"] = url }),
            },
        };
        if (policy)
        {
            file["policy"] = new JsonObject { ["allowedProviders"] = new JsonArray("openai") };
        }
        return file.ToJsonString();
    }

    private static MemorySecretStore Keys()
    {
        var secrets = new MemorySecretStore();
        secrets.Values[SecretNames.Stt] = "test-key-not-real-1";
        return secrets;
    }

    private void AssertNoCredentials(string text)
    {
        var log = new AppLog(_dir).FilePath;
        var all = text + (File.Exists(log) ? File.ReadAllText(log) : "");
        Assert.DoesNotContain("geheim", all, StringComparison.Ordinal);
        Assert.DoesNotContain("anna", all, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Import_and_provision_print_no_credentials(string stored, string incoming)
    {
        var path = Path.Combine(_dir, "datei.json");
        foreach (var (verb, dryRun, policy) in new[] { ("import", true, false), ("import", false, false), ("provision", false, false), ("provision", false, true) })
        {
            File.WriteAllText(path, Content(incoming, policy));
            new SettingsStore(_dir).Save(With(stored));
            using var output = new StringWriter();
            using var errors = new StringWriter();

            await new SyncCommands(_dir, Keys(), output, errors).RunAsync(verb, path, dryRun, CancellationToken.None);

            var text = output.ToString() + errors;
            Assert.NotEqual("", text);
            AssertNoCredentials(text);
            if (verb == "import")
            {
                Assert.Contains("change stt.baseUrl", text, StringComparison.Ordinal);
            }
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(Cases))]
    public async Task The_preview_window_shows_no_credentials(string stored, string incoming)
    {
        using var f = new ControllerFixture(With(stored));
        var sync = new SyncViewModel(f.Controller, Keys());

        await sync.Preview(Content(incoming));

        Assert.Contains(sync.Changes, c => c.Path == "stt.baseUrl");
        AssertNoCredentials(string.Join("\n", sync.Changes.Select(c => c.Text)) + sync.Status);
    }

    [Fact]
    public async Task Join_prints_no_credentials()
    {
        using var server = new FakeManagementServer();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var code = await JoinCommand.RunAsync(_dir, "https://anna:geheim@wl.example.test", FakeManagementServer.Code, "PC", new MemorySecretStore(),
            new MemorySecretStore(), server.Client(), output, errors, CancellationToken.None);

        Assert.Equal(1, code);
        Assert.StartsWith("error ", errors.ToString(), StringComparison.Ordinal);
        AssertNoCredentials(output.ToString() + errors);
        Assert.Empty(server.Requests);
    }

    /// <summary>„=“ statt Leerzeichen ist ein Tippfehler: Die Meldung nennt den Schalter, nicht die Adresse oder den Firmencode dahinter.</summary>
    [Theory]
    [InlineData("--server=https://anna:geheim@wl.example.test", "--server")]
    [InlineData("--server:https://anna:geheim@wl.example.test", "--server")]
    [InlineData("--code=geheim", "--code")]
    public void An_unknown_switch_is_named_without_its_value(string argument, string shown)
    {
        var e = Assert.Throws<UsageException>(() => CommandLine.Parse(["join", argument]));

        Assert.Equal($"Unbekannter Schalter: {shown}", e.Message);
    }
}
