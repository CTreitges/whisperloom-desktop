using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// Kompass 01a2a815, Punkt 3: Die Firma hat das Gerät entfernt, <c>join</c> in einem zweiten Prozess verbindet es mit einem anderen Server,
/// und die laufende App kennt den neuen Stand noch nicht. Das neue Token darf nicht an den alten Server gehen.
/// </summary>
public sealed class ForeignTokenTest
{
    private const string OtherToken = "wld_test-token-not-real-other";

    private static async Task<ManagementRig> RevokedAsync()
    {
        var r = new ManagementRig();
        r.Server.AutoApprove = true;
        await r.JoinAsync();
        r.Server.Devices.Clear();
        Assert.Equal(SyncOutcome.Revoked, await r.Service.SyncAsync(CancellationToken.None));
        Assert.False(r.User.Values.ContainsKey(SecretNames.Device));
        return r;
    }

    [Fact]
    public async Task The_new_token_does_not_go_to_the_old_server()
    {
        using var r = await RevokedAsync();
        r.User.Values[SecretNames.Device] = OtherToken;
        var requests = r.Server.Requests.Count;

        Assert.Equal(SyncOutcome.Revoked, await r.Service.SyncAsync(CancellationToken.None));

        Assert.Equal(requests, r.Server.Requests.Count);
        Assert.Equal(OtherToken, r.User.Values[SecretNames.Device]); // gelöscht wäre der Beitritt beim neuen Server verloren
        Assert.Equal("revoked", r.Settings.Management.State);
    }

    [Fact]
    public async Task Leaving_the_old_company_does_not_send_it_either()
    {
        using var r = await RevokedAsync();
        r.User.Values[SecretNames.Device] = OtherToken;
        var requests = r.Server.Requests.Count;

        Assert.Equal(LeaveOutcome.Left, await r.Service.LeaveAsync(CancellationToken.None));

        Assert.Equal(requests, r.Server.Requests.Count);
    }

    /// <summary>Firmencode aus dem Provisioning: Token und Einstellungen gehören zum selben Server, der Abgleich holt den Rest nach.</summary>
    [Fact]
    public async Task With_a_company_code_the_token_is_used()
    {
        using var r = await RevokedAsync();
        r.Server.Devices.Add(new FakeManagementServer.Device { Id = "d_neu", Token = OtherToken, State = "approved" });
        r.User.Values[SecretNames.Device] = OtherToken;
        var settings = SettingsJson.Deserialize(SettingsJson.Serialize(r.Settings));
        settings.Management.Code = FakeManagementServer.Code;
        await r.F.Controller.ApplySettingsAsync(settings);

        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));

        Assert.Equal("approved", r.Settings.Management.State);
    }

    /// <summary>„Neu verbinden“ nach dem Widerruf geht weiter wie bisher.</summary>
    [Fact]
    public async Task Joining_again_still_works()
    {
        using var r = await RevokedAsync();

        Assert.Equal(SyncOutcome.Synced, await r.JoinAsync());

        Assert.Equal("approved", r.Settings.Management.State);
    }
}
