using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// WL-VORSCHAU (3): <c>http://</c> zum Firmen-Server warnt auch ohne Fenster — bei <c>WhisperLoom join</c> und bei
/// <c>management.serverUrl</c> in <c>WhisperLoom provision</c> — mit demselben Text wie der Beitreten-Dialog, ohne abzubrechen.
/// </summary>
public sealed class HttpServerWarningTest : IDisposable
{
    private const string Http = "http://192.168.1.20:8080";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-httpwarn-" + Guid.NewGuid().ToString("N"));

    public HttpServerWarningTest() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
        Loc.Instance.SetLanguage("de");
    }

    /// <summary>Merkt sich bei jeder Zeile, wie viele Anfragen der Server schon hatte.</summary>
    private sealed class OrderedWriter(FakeManagementServer server) : StringWriter
    {
        public List<(string Line, int Requests)> Lines { get; } = [];

        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value) => Lines.Add((value ?? "", server.Requests.Count));
    }

    private async Task<(int Code, List<(string Line, int Requests)> Errors)> Join(string url, FakeManagementServer? server = null,
        string companyCode = FakeManagementServer.Code)
    {
        server ??= new FakeManagementServer();
        var errors = new OrderedWriter(server);
        var code = await JoinCommand.RunAsync(_dir, url, companyCode, "PC-3", new MemorySecretStore(), new MemorySecretStore(), server.Client(),
            TextWriter.Null, errors, CancellationToken.None);
        return (code, errors.Lines);
    }

    private async Task<(int Code, string[] Errors)> Provision(JsonObject file, MemorySecretStore? secrets = null)
    {
        var path = Path.Combine(_dir, "deploy.json");
        File.WriteAllText(path, file.ToJsonString());
        var errors = new StringWriter();
        var code = await new SyncCommands(_dir, secrets ?? new MemorySecretStore(), TextWriter.Null, errors).RunAsync("provision", path, false, CancellationToken.None);
        return (code, errors.ToString().Split(errors.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    private static JsonObject Management(string url) =>
        new() { ["management"] = new JsonObject { ["serverUrl"] = url, ["code"] = FakeManagementServer.Code } };

    [AvaloniaTheory]
    [InlineData("de", "warn Unverschlüsselt (http://): Firmencode, ")]
    [InlineData("en", "warn Unencrypted (http://): the company code, ")]
    public async Task Join_warns_before_the_code_is_sent_and_still_connects(string language, string start)
    {
        Loc.Instance.SetLanguage(language);

        var (code, errors) = await Join(Http);

        Assert.Equal(0, code);
        var (line, requests) = Assert.Single(errors);
        Assert.StartsWith(start, line, StringComparison.Ordinal);
        Assert.Equal("warn " + Loc.Instance["Folge_Company_HttpWarning"], line);
        Assert.Equal(0, requests);
        Assert.Equal(("pending", Http), (new SettingsStore(_dir).Load().Management.State, new SettingsStore(_dir).Load().Management.ServerUrl));
    }

    [AvaloniaTheory]
    [InlineData("https://wl.example.test")]
    [InlineData("http://localhost:8080")]
    [InlineData("http://127.0.0.1:8080")]
    [InlineData("http://[::1]:8080")]
    public async Task Join_with_https_or_to_this_computer_does_not_warn(string url)
    {
        var (code, errors) = await Join(url);

        Assert.Equal(0, code);
        Assert.Empty(errors);
    }

    [AvaloniaFact]
    public async Task Join_that_is_refused_only_says_why()
    {
        Loc.Instance.SetLanguage("de");

        // Öffentliche http-Adresse: Ablehnung statt Warnung, es geht nichts übers Netz.
        var (code, errors) = await Join("http://wl.example.com");

        Assert.Equal(1, code);
        Assert.Equal("error " + Loc.Instance["Company_ServerHttps"], Assert.Single(errors).Line);

        // Firmencode ungültig: kein Versand.
        var server = new FakeManagementServer();
        (code, errors) = await Join(Http, server, "zu-kurz");
        Assert.Equal((1, 0), (code, server.Requests.Count));
        Assert.StartsWith("error ", Assert.Single(errors).Line, StringComparison.Ordinal);

        // Gerät schon verbunden: ebenso.
        new SettingsStore(_dir).Save(new WhisperLoomSettings
        {
            Management = new ManagementSettings { ServerUrl = FakeManagementServer.Url, State = "approved", DeviceId = "d_1" },
        });
        (code, errors) = await Join(Http, server);
        Assert.Equal((1, 0), (code, server.Requests.Count));
        Assert.Equal("error " + Loc.Instance["Company_AlreadyJoined"], Assert.Single(errors).Line);
    }

    [AvaloniaFact]
    public async Task Join_after_the_company_revoked_the_device_warns_again()
    {
        new SettingsStore(_dir).Save(new WhisperLoomSettings
        {
            Management = new ManagementSettings { ServerUrl = FakeManagementServer.Url, State = "revoked", DeviceId = "d_1" },
        });

        var (code, errors) = await Join(Http);

        Assert.Equal(0, code);
        Assert.Equal("warn " + Loc.Instance["Folge_Company_HttpWarning"], Assert.Single(errors).Line);
    }

    [AvaloniaTheory]
    [InlineData("de", "warn Unverschlüsselt (http://): Firmencode, ")]
    [InlineData("en", "warn Unencrypted (http://): the company code, ")]
    public async Task Provision_warns_about_an_http_server_and_still_writes(string language, string start)
    {
        Loc.Instance.SetLanguage(language);

        var (code, errors) = await Provision(Management(Http));

        Assert.Equal(0, code);
        Assert.StartsWith(start, Assert.Single(errors), StringComparison.Ordinal);
        Assert.Equal("warn " + Loc.Instance["Folge_Company_HttpWarning"], errors[0]);
        Assert.Equal(Http, new SettingsStore(_dir).Load().Management.ServerUrl);

        // Ein zweiter Lauf ändert nichts mehr, die Adresse bleibt unverschlüsselt: die Warnung auch.
        (code, errors) = await Provision(Management(Http));
        Assert.Equal((0, 1), (code, errors.Length));
    }

    [AvaloniaTheory]
    [InlineData("https://wl.example.test")]
    [InlineData("http://localhost:8080")]
    [InlineData("")]
    public async Task Provision_with_https_or_to_this_computer_does_not_warn(string url)
    {
        var (code, errors) = await Provision(Management(url));

        Assert.Equal(0, code);
        Assert.Empty(errors);
    }

    [AvaloniaFact]
    public async Task Provision_without_a_server_address_does_not_warn_about_the_stored_one()
    {
        new SettingsStore(_dir).Save(new WhisperLoomSettings { Management = new ManagementSettings { ServerUrl = Http } });

        var (code, errors) = await Provision(new JsonObject { ["history"] = new JsonObject { ["size"] = 25 } });

        Assert.Equal(0, code);
        Assert.Empty(errors);
    }

    [AvaloniaFact]
    public async Task Provision_of_only_the_code_warns_about_the_stored_http_address()
    {
        new SettingsStore(_dir).Save(new WhisperLoomSettings { Management = new ManagementSettings { ServerUrl = Http } });

        var (code, errors) = await Provision(new JsonObject { ["management"] = new JsonObject { ["code"] = FakeManagementServer.Code } });

        Assert.Equal(0, code);
        Assert.Equal("warn " + Loc.Instance["Folge_Company_HttpWarning"], Assert.Single(errors));
    }

    [AvaloniaFact]
    public async Task Provision_on_a_managed_device_does_not_warn_because_the_address_is_ignored()
    {
        Loc.Instance.SetLanguage("de");
        new SettingsStore(_dir).Save(new WhisperLoomSettings
        {
            Management = new ManagementSettings { ServerUrl = FakeManagementServer.Url, State = "approved", DeviceId = "d_1" },
        });

        var (code, errors) = await Provision(Management(Http));

        Assert.Equal(0, code);
        Assert.StartsWith("warn Gerät wird vom Firmen-Server verwaltet", Assert.Single(errors), StringComparison.Ordinal);
        Assert.Equal(FakeManagementServer.Url, new SettingsStore(_dir).Load().Management.ServerUrl);
    }
}
