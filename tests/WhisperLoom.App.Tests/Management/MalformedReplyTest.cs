using System.Text;
using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;
using static WhisperLoom.App.Tests.Management.MalformedKit;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// WL-DUPFIELD: fehlerhafte Antworten auf die übrigen Anfragen (Gerätezustand, Verbinden, Token-Rotation, Fehlerformat) und
/// ein falscher Zeichensatz im Header. Die Konfiguration selbst prüft <see cref="MalformedConfigTest"/>.
/// </summary>
public sealed class MalformedReplyTest
{
    [Theory]
    [InlineData("""{"state":"approved","state":"approved"}""")]
    [InlineData("""{"state":"approved","zusatz":"\ud800"}""")]
    [InlineData("""{"deviceId":"d_1","tenantName":"Muster GmbH"}""")]
    [InlineData("""{"state":5}""")]
    [InlineData("<html>")]
    [InlineData("")]
    public async Task Fehlerhafter_Geraetezustand_aendert_nichts(string body)
    {
        using var r = await JoinedAsync();
        var before = State(r);
        r.Server.Tamper["/api/v1/device"] = _ => Json(body);

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("internal_error", r.Service.LastError);
        Assert.Equal(before, State(r)); // vorher: Zustand „pending“, Firmen-Zugänge aus

        r.Server.Tamper.Clear();
        Assert.Equal(SyncOutcome.NotModified, await r.Service.SyncAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"deviceToken":"wld_a","deviceToken":"wld_b","state":"approved"}""")]
    [InlineData("""{"deviceToken":"","state":"approved"}""")]
    [InlineData("""{"deviceToken":"wld_a\nb","state":"approved"}""")]
    [InlineData("""{"deviceToken":"wld_ä","state":"approved"}""")]
    [InlineData("""{"deviceToken":"wld_a"}""")]
    [InlineData("zu lang")]
    [InlineData("<html>")]
    public async Task Fehlerhafte_Antwort_beim_Verbinden_speichert_kein_Token(string body)
    {
        using var r = new ManagementRig();
        r.Server.AutoApprove = true;
        r.Server.Tamper["/api/v1/enroll"] = _ => Json(body == "zu lang" ? $$"""{"deviceToken":"wld_{{new string('a', 1280)}}","state":"approved"}""" : body);

        var e = await Assert.ThrowsAsync<ManagementException>(r.JoinAsync);
        Assert.Equal("internal_error", e.Error);
        Assert.DoesNotContain("wld_", e.Message, StringComparison.Ordinal);
        Assert.Empty(r.User.Values);
        Assert.Equal("none", r.Settings.Management.State);

        r.Server.Tamper.Clear();
        r.Server.Devices.Clear();
        Assert.Equal(SyncOutcome.Synced, await r.JoinAsync());
    }

    [Theory]
    [InlineData("""{"deviceToken":"wld_a","deviceToken":"wld_b"}""")]
    [InlineData("""{"deviceToken":"wld_a\nb"}""")]
    [InlineData("")]
    public async Task Fehlerhafte_Token_Rotation_behaelt_das_alte_Token(string body)
    {
        using var r = await JoinedAsync();
        var token = r.User.Values[SecretNames.Device];
        r.Server.Only.Rotate = true;
        r.Server.Tamper["/api/v1/device/token"] = _ => Json(body);

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("internal_error", r.Service.LastError);
        Assert.Equal(token, r.User.Values[SecretNames.Device]);

        // Das alte Token gilt, bis das neue benutzt wurde (server-api.md §3.4): der nächste Abgleich läuft.
        r.Server.Tamper.Clear();
        Assert.Equal(SyncOutcome.NotModified, await r.Service.SyncAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"error":"device_unknown","error":"device_unknown"}""")]
    [InlineData("""{"error":"device_blocked","message":"\ud800"}""")]
    public async Task Fehlerhafte_Fehlerantwort_sperrt_und_widerruft_nichts(string body)
    {
        using var r = await JoinedAsync();
        r.Server.TenantBlocked = true; // /config antwortet 403
        var before = State(r);
        r.Server.Tamper[ConfigPath] = _ => Json(body);

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("http_403", r.Service.LastError);
        Assert.Equal(before, State(r));
    }

    /// <summary>Der Vertrag legt UTF-8 fest (server-api.md §1): der Zeichensatz im Header zählt nicht, auch kein unbekannter.</summary>
    [Theory]
    [InlineData("utf8")]
    [InlineData("utf-7")]
    [InlineData("gibt-es-nicht")]
    public async Task Zeichensatz_im_Header_stoert_den_Abgleich_nicht(string charset)
    {
        using var r = await JoinedAsync();
        r.Server.TenantName = "Müller & Söhne";
        foreach (var path in new[] { "/api/v1/device", ConfigPath })
        {
            r.Server.Tamper[path] = body =>
            {
                var content = new ByteArrayContent([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(body)]);
                content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=" + charset);
                return content;
            };
        }

        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("Müller & Söhne", r.Settings.Management.TenantName);
    }

    /// <summary>Kaputte Bytes (Latin-1 statt UTF-8) würden sonst als Ersatzzeichen in Firmenname und Keys gespeichert.</summary>
    [Theory]
    [InlineData("utf-8")]
    [InlineData("iso-8859-1")]
    public async Task Body_in_Latin1_wird_abgelehnt(string charset)
    {
        using var r = await JoinedAsync();
        r.Server.TenantName = "Müller";
        var before = State(r);
        r.Server.Tamper[ConfigPath] = body =>
        {
            var content = new ByteArrayContent(Encoding.Latin1.GetBytes(body.Replace("\\u00FC", "ü", StringComparison.OrdinalIgnoreCase)));
            content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=" + charset);
            return content;
        };

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("config_invalid", r.Service.LastError);
        Assert.Equal(before, State(r));
    }

    /// <summary>Wartet das Gerät auf Freigabe, wartet es nach einer unlesbaren Antwort weiter (der Assistent bräche sonst ab).</summary>
    [Fact]
    public async Task Unlesbare_Antwort_beendet_das_Warten_auf_Freigabe_nicht()
    {
        using var r = new ManagementRig();
        Assert.Equal(SyncOutcome.Pending, await r.JoinAsync());
        var before = State(r);
        r.Server.Tamper["/api/v1/device"] = _ => Json("<html>");

        Assert.Equal(SyncOutcome.Pending, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal(before, State(r));

        r.Server.Tamper.Clear();
        r.Server.Set("approved");
        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
    }

    /// <summary>Firmencode aus dem Provisioning: Der Server hat das Gerät schon angelegt, jeder weitere Versuch legte noch eins an.</summary>
    [Fact]
    public async Task Unlesbare_Antwort_auf_den_Firmencode_legt_kein_zweites_Geraet_an()
    {
        using var r = new ManagementRig();
        r.Settings.Management.ServerUrl = FakeManagementServer.Url;
        r.Settings.Management.Code = FakeManagementServer.Code;
        r.Server.Tamper["/api/v1/enroll"] = _ => Json("<html>");

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("internal_error", r.Service.LastError);
        Assert.Equal(SyncOutcome.NotManaged, await r.Service.SyncAsync(CancellationToken.None));

        Assert.Single(r.Server.Devices);
        Assert.Equal("", r.Settings.Management.Code);
        Assert.Empty(r.User.Values);
    }

    /// <summary>Eine Wartungsseite (200 statt 201) hat kein Gerät angelegt: Der Firmencode bleibt für den nächsten Abgleich.</summary>
    [Fact]
    public async Task Wartungsseite_verwirft_den_Firmencode_nicht()
    {
        using var r = new ManagementRig();
        r.Settings.Management.ServerUrl = FakeManagementServer.Url;
        r.Settings.Management.Code = FakeManagementServer.Code;
        r.Server.Maintenance = "<!doctype html><title>Wartung</title>";

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal(FakeManagementServer.Code, r.Settings.Management.Code);

        r.Server.Maintenance = null;
        r.Server.AutoApprove = true;
        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Single(r.Server.Devices);
    }
}
