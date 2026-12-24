using System.Text.Json.Nodes;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Management;

/// <summary>WL-PROXY: Abgleich mit dem Firmen-Server und eine ungültige Proxy-Adresse (<c>desktop.proxyUrl</c>).</summary>
public sealed class InvalidProxySyncTest
{
    private const string Before = "http://proxy.example:3128";

    private static WhisperLoomSettings WithProxy()
    {
        var settings = new WhisperLoomSettings();
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = "manual", ProxyUrl = Before });
        return settings;
    }

    [Theory]
    [InlineData("C:\\x")]
    [InlineData("\\\\host\\share")]
    [InlineData("javascript:alert(1)")]
    public async Task Abgleich_uebernimmt_eine_ungueltige_Adresse_nicht(string url)
    {
        using var r = new ManagementRig(WithProxy());
        r.Server.AutoApprove = true;
        r.Server.Settings["desktop"] = new JsonObject { ["proxyMode"] = "manual", ["proxyUrl"] = url };

        Assert.Equal(SyncOutcome.Failed, await r.JoinAsync());

        Assert.Equal("config_invalid", r.Service.LastError);
        Assert.Equal(("manual", Before), (SettingsStore.Desktop(r.Settings).ProxyMode, SettingsStore.Desktop(r.Settings).ProxyUrl));
        Assert.False(r.Policy.IsActive);
    }

    /// <summary>
    /// Der Nutzer hat eine eigene Adresse, die Firma setzt eine kaputte Vorgabe: Der Abgleich gelingt. Das Log zählt die Warnung,
    /// sonst fiele die Vorgabe erst beim Zurücksetzen auf (FIX-PROXY P4).
    /// </summary>
    [Theory]
    [InlineData("C:\\x", "warnings=1")]
    [InlineData("http://neu.example:8080", "warnings=0")]
    public async Task Warnungen_des_Abgleichs_stehen_als_Zahl_im_Log(string url, string expected)
    {
        var settings = WithProxy();
        settings.Management.Overrides = ["desktop.proxyUrl"];
        using var r = new ManagementRig(settings);
        r.Server.AutoApprove = true;
        r.Server.KeyMode = "distribute";
        r.Server.Secrets = [];
        r.Server.Settings["desktop"] = new JsonObject { ["proxyUrl"] = url };
        r.Server.Levels["desktop.proxyUrl"] = "default";

        Assert.Equal(SyncOutcome.Synced, await r.JoinAsync());

        Assert.Equal(Before, SettingsStore.Desktop(r.Settings).ProxyUrl);
        Assert.Contains("management.config status=applied", r.F.LogText, StringComparison.Ordinal);
        Assert.Contains(expected, r.F.LogText, StringComparison.Ordinal);
    }

    /// <summary>Nr. 109: Lehnt das Gerät die Konfiguration ab, nennt das Log das Feld, aber nie den Wert (hier samt Passwort).</summary>
    [Theory]
    [InlineData("fixed")]
    [InlineData("default")]
    public async Task Das_Log_nennt_das_abgelehnte_Feld_ohne_den_Wert(string level)
    {
        using var r = new ManagementRig(WithProxy());
        r.Server.AutoApprove = true;
        r.Server.Settings["desktop"] = new JsonObject { ["proxyUrl"] = "http://nutzer:1234/geheim@proxy.example:3128" };
        r.Server.Settings["history"] = new JsonObject { ["size"] = 7 };
        r.Server.Levels["desktop.proxyUrl"] = level;
        // Ein Pfad, den der Server frei wählt, kommt nicht ins Log.
        r.Server.Levels["erfunden.geheim"] = "fixed";

        Assert.Equal(SyncOutcome.Failed, await r.JoinAsync());

        var lines = r.F.LogText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["history.size", "desktop.proxyUrl"],
            lines.Where(l => l.Contains(" management.invalid_field ", StringComparison.Ordinal)).Select(l => l.Split("path=")[1]));
        Assert.Contains(lines, l => l.Contains(" management.config status=invalid ", StringComparison.Ordinal));
        Assert.DoesNotContain("geheim", r.F.LogText, StringComparison.Ordinal);
        Assert.DoesNotContain("proxy.example", r.F.LogText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nach_der_Korrektur_auf_dem_Server_gilt_die_neue_Adresse()
    {
        using var r = new ManagementRig(WithProxy());
        r.Server.AutoApprove = true;
        r.Server.Settings["desktop"] = new JsonObject { ["proxyUrl"] = "C:\\x" };
        await r.JoinAsync();

        r.Server.Settings["desktop"] = new JsonObject { ["proxyUrl"] = "http://neu.example:8080" };

        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("http://neu.example:8080", SettingsStore.Desktop(r.Settings).ProxyUrl);
    }
}
