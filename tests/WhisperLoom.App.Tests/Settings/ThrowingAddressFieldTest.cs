using Avalonia.Headless.XUnit;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>Adressen eigener Anbieter und lokaler Server: An <c>//\u202E</c> wirft .NET selbst, das Fenster stürzte ab.</summary>
public sealed class ThrowingAddressFieldTest
{
    private const string Broken = "//\u202E";

    private static SettingsShellViewModel Shell(ControllerFixture f) =>
        new(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()));

    [AvaloniaFact]
    public void An_own_provider_refuses_it_with_a_message()
    {
        using var f = new ControllerFixture();
        var page = (ConnectionsPageViewModel)Shell(f).Page("connections");
        page.AddCommand.Execute(null);
        var row = Assert.Single(page.Rows);

        row.BaseUrl = Broken;

        Assert.NotEqual("", row.Error);
        Assert.Equal("", row.BaseUrl);
    }

    /// <summary>Von Hand kaputt gespeichert: Das Feld nimmt eine richtige Adresse an.</summary>
    [AvaloniaFact]
    public void A_stored_one_can_be_corrected()
    {
        var settings = new WhisperLoomSettings();
        settings.Providers.Custom.Add(new CustomProvider { Id = "labor", Name = "Labor", BaseUrl = Broken });
        using var f = new ControllerFixture(settings);
        var row = Assert.Single(((ConnectionsPageViewModel)Shell(f).Page("connections")).Rows);

        row.BaseUrl = "https://lab.example/v1";

        Assert.Equal(("", "https://lab.example/v1"), (row.Error, row.BaseUrl));
    }

    [AvaloniaFact]
    public void A_local_server_refuses_it_with_a_message()
    {
        var server = new LocalServer { Name = "LM Studio", BaseUrl = "http://127.0.0.1:1234/v1" };
        var row = new LocalServerRow(server, () => [], () => { }, _ => { }, http: null);

        row.BaseUrl = Broken;

        Assert.NotEqual("", row.Error);
        Assert.Equal("http://127.0.0.1:1234/v1", server.BaseUrl);
    }

    [Fact]
    public async Task The_connection_check_reports_it()
    {
        using var http = new HttpClient();

        var result = await new HttpAccessChecker(() => http).CheckAsync("custom", Broken, null, CancellationToken.None);

        Assert.Equal((false, "Access_NoUrl"), (result.Ok, result.MessageKey));
    }
}
