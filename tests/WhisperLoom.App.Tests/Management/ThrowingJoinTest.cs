using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Setup;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// „Verbinden“ mit einem Server, dessen Name keine DNS-Form hat (getippt oder aus einem fremden Einladungslink): eine Meldung am Feld.
/// Vorher warf erst der Aufruf, niemand fing das, und die App stürzte ab. Mit dem echten HttpClient; hinaus geht nichts.
/// </summary>
public sealed class ThrowingJoinTest
{
    [AvaloniaTheory]
    [InlineData("https://server\uFF1A8000", false)]
    [InlineData("https://b\u00FCro-.example", false)]
    [InlineData("https://fremd\uFF0Fserver.example", true)]
    public async Task Joining_shows_a_message(string server, bool byLink)
    {
        using var http = new HttpClient();
        using var r = new ManagementRig(uiThread: true);
        var service = new ManagementService(r.Target, r.User, r.Company, ManagementFactory.Api(http), r.Cache, r.F.Log);
        var join = new CompanyJoinViewModel(service);
        if (byLink)
        {
            join.Server = $"whisperloom://join?server={Uri.EscapeDataString(server)}&code={FakeManagementServer.Code}";
            Assert.Equal((server, FakeManagementServer.Code), (join.Server, join.Code));
        }
        else
        {
            (join.Server, join.Code) = (server, FakeManagementServer.Code);
        }

        await join.JoinCommand.ExecuteAsync(null);

        Assert.Equal((JoinPhase.Input, Loc.Instance["Company_ServerInvalid"]), (join.Phase, join.ServerError));
        Assert.Equal("none", r.Settings.Management.State);
        Assert.Empty(r.User.Values);
    }
}
