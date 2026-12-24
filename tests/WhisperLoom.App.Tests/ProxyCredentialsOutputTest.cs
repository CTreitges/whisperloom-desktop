using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests;

/// <summary>FIX-PROXY: Nutzer und Passwort einer Proxy-Adresse stehen weder auf stdout noch auf stderr noch in der Vorschau.</summary>
public sealed class ProxyCredentialsOutputTest : IDisposable
{
    private const string Other = "http://anderer.example:8080";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-proxy-out-" + Guid.NewGuid().ToString("N"));

    public ProxyCredentialsOutputTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Gespeicherte Adresse, Adresse der Datei. Die letzte Zeile ist als neuer Wert ungültig, die Liste erscheint trotzdem.</summary>
    public static TheoryData<string, string> Cases => new()
    {
        { "http://nutzer:geheim@proxy.example:3128", Other },
        { "nutzer:geheim@proxy.example:3128", Other },
        { Other, "http://nutzer:geheim@proxy.example:3128" },
        { Other, "nutzer:geheim@proxy.example:3128" },
    };

    private static WhisperLoomSettings With(string url)
    {
        var settings = new WhisperLoomSettings { Stt = { ProviderId = "groq" } };
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = "manual", ProxyUrl = url });
        return settings;
    }

    private static string File_(string url) => new JsonObject
    {
        ["schemaVersion"] = 1, ["desktop"] = new JsonObject { ["proxyMode"] = "manual", ["proxyUrl"] = url },
    }.ToJsonString();

    private static void AssertNoCredentials(string text)
    {
        Assert.DoesNotContain("geheim", text, StringComparison.Ordinal);
        Assert.DoesNotContain("nutzer", text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Import_und_Provisioning_geben_keine_Zugangsdaten_aus(string stored, string incoming)
    {
        var path = Path.Combine(_dir, "datei.json");
        File.WriteAllText(path, File_(incoming));
        foreach (var (verb, dryRun) in new[] { ("import", true), ("import", false), ("provision", false) })
        {
            new SettingsStore(_dir).Save(With(stored));
            var secrets = new MemorySecretStore();
            secrets.Values[SecretNames.Stt] = "test-key-not-real-1";
            using var output = new StringWriter();
            using var errors = new StringWriter();

            await new SyncCommands(_dir, secrets, output, errors).RunAsync(verb, path, dryRun, CancellationToken.None);

            var text = output.ToString() + errors;
            Assert.Contains("desktop.proxyUrl", text, StringComparison.Ordinal);
            AssertNoCredentials(text);
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(Cases))]
    public async Task Die_Vorschau_im_Fenster_zeigt_keine_Zugangsdaten(string stored, string incoming)
    {
        using var f = new ControllerFixture(With(stored));
        var secrets = new MemorySecretStore();
        secrets.Values[SecretNames.Stt] = "test-key-not-real-1";
        var sync = new SyncViewModel(f.Controller, secrets);

        await sync.Preview(File_(incoming));

        var row = Assert.Single(sync.Changes, c => c.Path == "desktop.proxyUrl");
        Assert.Contains("***@proxy.example:3128", row.Text, StringComparison.Ordinal);
        AssertNoCredentials(string.Join("\n", sync.Changes.Select(c => c.Text)) + sync.Status);
    }
}
