using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// Kompass 01a2a815, Punkt 3: Die Firma hat das Gerät entfernt, <c>join</c> in einem zweiten Prozess verbindet es mit einem anderen Server,
/// und die laufende App kennt den neuen Stand noch nicht. Das neue Token darf nicht an den alten Server gehen.
/// </summary>
public sealed class ForeignTokenTest
{
    private const string OtherUrl = "https://andere.example.test";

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

    /// <summary><c>join</c> im zweiten Prozess bei einem anderen Server; die App von <paramref name="r"/> erfährt noch nichts davon.</summary>
    /// <returns>Das neue Token.</returns>
    private static async Task<string> JoinElsewhereAsync(ManagementRig r)
    {
        var other = new FakeManagementServer { AutoApprove = true };
        var join = new ManagementService(new FileManagedTarget(new SettingsStore(r.F.DataDir), new PolicyStore(r.F.DataDir)), r.User, r.Company,
            other.Api(), new ManagementCache(r.F.DataDir).Load());
        Assert.Equal(SyncOutcome.Synced, await join.JoinAsync(OtherUrl, FakeManagementServer.Code, "PC-Test", CancellationToken.None));
        r.User.Values[SecretNames.Device] = other.Only.Token = "wld_test-token-not-real-other"; // beide Fake-Server zählen ihre Token gleich
        return other.Only.Token;
    }

    [Fact]
    public async Task The_new_token_does_not_go_to_the_old_server()
    {
        using var r = await RevokedAsync();
        var token = await JoinElsewhereAsync(r);
        var requests = r.Server.Requests.Count;

        Assert.Equal(SyncOutcome.Revoked, await r.Service.SyncAsync(CancellationToken.None));

        Assert.Equal(requests, r.Server.Requests.Count);
        Assert.Equal(token, r.User.Values[SecretNames.Device]); // gelöscht wäre der Beitritt beim neuen Server verloren
        Assert.Equal("revoked", r.Settings.Management.State);
    }

    [Fact]
    public async Task Leaving_the_old_company_does_not_send_it_either()
    {
        using var r = await RevokedAsync();
        await JoinElsewhereAsync(r);
        var requests = r.Server.Requests.Count;

        Assert.Equal(LeaveOutcome.Left, await r.Service.LeaveAsync(CancellationToken.None));

        Assert.Equal(requests, r.Server.Requests.Count);
        Assert.False(r.User.Values.ContainsKey(SecretNames.Device)); // „Firma verlassen“ heißt: nirgends mehr verbunden
        Assert.False(File.Exists(new DeviceServer(r.F.DataDir).FilePath));
    }

    /// <summary>Wartet noch ein Firmencode für den alten Server, meldet sich das Gerät dort damit an, nicht mit dem fremden Token.</summary>
    [Fact]
    public async Task A_waiting_company_code_does_not_send_it_either()
    {
        using var r = await RevokedAsync();
        var token = await JoinElsewhereAsync(r);
        await SetCodeAsync(r);

        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));

        Assert.DoesNotContain(r.Server.Requests, q => q.Auth == token);
        Assert.Equal("approved", r.Settings.Management.State);
    }

    /// <summary>
    /// Das eigene Token war nur einmal nicht lesbar (Linux: Der Secret Service antwortete beim Start zu spät). Danach geht es weiter, sonst
    /// bekäme das Gerät weder neue Vorgaben noch eine Sperre.
    /// </summary>
    [Fact]
    public async Task The_own_token_counts_again_once_it_can_be_read()
    {
        using var r = new ManagementRig();
        r.Server.AutoApprove = true;
        await r.JoinAsync();
        r.User.Values.Remove(SecretNames.Device, out var token);
        Assert.Equal(SyncOutcome.Revoked, await r.Service.SyncAsync(CancellationToken.None));
        r.User.Values[SecretNames.Device] = token!;

        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));

        Assert.Equal("approved", r.Settings.Management.State);
    }

    /// <summary>Der Abgleich fand noch kein Token, da speichert <c>join</c> im zweiten Prozess seines: Es bleibt.</summary>
    [Fact]
    public async Task A_token_saved_during_the_sync_stays()
    {
        using var r = await RevokedAsync();
        var store = new JoiningStore(r.User);
        var service = new ManagementService(r.Target, store, r.Company, r.Server.Api(), r.Cache);

        Assert.Equal(SyncOutcome.Revoked, await service.SyncAsync(CancellationToken.None));

        Assert.Equal(JoiningStore.Token, r.User.Values[SecretNames.Device]);
    }

    /// <summary>Firmencode aus dem Provisioning: Token und Einstellungen gehören zum selben Server, der Abgleich holt den Rest nach.</summary>
    [Fact]
    public async Task With_a_company_code_the_token_is_used()
    {
        using var r = await RevokedAsync();
        const string token = "wld_test-token-not-real-new";
        r.Server.Devices.Add(new FakeManagementServer.Device { Id = "d_neu", Token = token, State = "approved" });
        r.User.Values[SecretNames.Device] = token;
        await SetCodeAsync(r);

        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));

        Assert.Equal("approved", r.Settings.Management.State);
        Assert.Single(r.Server.Devices); // kein zweites Gerät
    }

    /// <summary>„Neu verbinden“ nach dem Widerruf geht weiter wie bisher.</summary>
    [Fact]
    public async Task Joining_again_still_works()
    {
        using var r = await RevokedAsync();

        Assert.Equal(SyncOutcome.Synced, await r.JoinAsync());

        Assert.Equal("approved", r.Settings.Management.State);
    }

    /// <summary>Beitritt mit einer älteren Version: Die Datei fehlt, das Token gilt als eigenes. Schreibweisen derselben Adresse zählen gleich.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("https://WL.example.test/", false)]
    [InlineData("https://wl.example.test/api/v1", false)]
    [InlineData(OtherUrl, true)]
    public void Only_a_different_server_counts_as_foreign(string? issuer, bool foreign)
    {
        using var r = new ManagementRig();
        var server = new DeviceServer(r.F.DataDir);
        if (issuer is not null)
        {
            server.Save(issuer);
        }

        Assert.Equal(foreign, server.IsOther(FakeManagementServer.Url));
    }

    private static async Task SetCodeAsync(ManagementRig r)
    {
        var settings = SettingsJson.Deserialize(SettingsJson.Serialize(r.Settings));
        settings.Management.Code = FakeManagementServer.Code;
        await r.F.Controller.ApplySettingsAsync(settings);
    }

    /// <summary>Key-Ablage, in die der zweite Prozess sein Token gleich nach dem Lesen schreibt.</summary>
    private sealed class JoiningStore(MemorySecretStore inner) : ISecretStore
    {
        public const string Token = "wld_test-token-not-real-late";

        public string Kind => inner.Kind;

        public async Task<string?> GetAsync(string name, CancellationToken ct)
        {
            var value = await inner.GetAsync(name, ct);
            inner.Values[SecretNames.Device] = Token;
            return value;
        }

        public Task SetAsync(string name, string value, CancellationToken ct) => inner.SetAsync(name, value, ct);

        public Task DeleteAsync(string name, CancellationToken ct) => inner.DeleteAsync(name, ct);
    }
}
