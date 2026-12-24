using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using static WhisperLoom.App.Tests.Management.MalformedKit;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// Todo 01a2a093: Ist gleich die erste Konfiguration unlesbar, ist das Gerät trotzdem angemeldet. „Verbinden“ versucht dann den
/// Abgleich noch einmal, statt „schon verbunden“ zu melden.
/// </summary>
public sealed class JoinRetryTest
{
    [AvaloniaFact]
    public async Task Verbinden_nach_unlesbarer_erster_Konfiguration_gleicht_neu_ab()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        r.Server.Tamper[ConfigPath] = _ => Json("{}");
        var approved = 0;
        var join = Filled(r);
        join.Approved += () => approved++;

        await join.JoinCommand.ExecuteAsync(null);
        AssertConfigError(join);

        await join.JoinCommand.ExecuteAsync(null); // Antwort weiter kaputt: derselbe Fehler, nicht „schon verbunden“
        AssertConfigError(join);
        Assert.Equal(0, approved);

        r.Server.Tamper.Clear();
        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal((JoinPhase.Approved, "", 1), (join.Phase, join.Status, approved));
        Assert.Single(r.Server.Devices); // kein zweites Gerät beim Server
    }

    [AvaloniaFact]
    public async Task Verbinden_nach_unlesbarer_Konfiguration_bei_der_Freigabe_gleicht_neu_ab()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        using var poll = new SemaphoreSlim(0);
        var join = Filled(r, async (_, ct) => await poll.WaitAsync(ct));
        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal(JoinPhase.Pending, join.Phase);

        r.Server.Set("approved");
        r.Server.Tamper[ConfigPath] = _ => Json("{}");
        poll.Release();
        await join.Polling;
        AssertConfigError(join);
        Assert.Equal("pending", r.Settings.Management.State);

        r.Server.Tamper.Clear();
        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal((JoinPhase.Approved, ""), (join.Phase, join.Status));
        Assert.Single(r.Server.Devices);
    }

    /// <summary>Assistent neu geöffnet: Die Adresse steht da, der Code nicht. Für den neuen Abgleich braucht es ihn auch nicht.</summary>
    [AvaloniaFact]
    public async Task Neu_geoeffnet_geht_es_ohne_Code_weiter()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        r.Server.Tamper[ConfigPath] = _ => Json("{}");
        await Filled(r).JoinCommand.ExecuteAsync(null);
        r.Server.Tamper.Clear();

        var join = new CompanyJoinViewModel(r.Service);
        Assert.Equal((FakeManagementServer.Url, ""), (join.Server, join.Code));
        join.Server = FakeManagementServer.Url.Replace("wl.", "WL.", StringComparison.Ordinal); // andere Schreibweise, derselbe Server
        await join.JoinCommand.ExecuteAsync(null);

        Assert.Equal((JoinPhase.Approved, "", ""), (join.Phase, join.Status, join.CodeError));
        Assert.Single(r.Server.Devices);
    }

    [AvaloniaFact]
    public async Task Gesperrtes_Geraet_meldet_die_Sperre_und_kommt_nach_dem_Entsperren_weiter()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        await r.JoinAsync();
        r.Server.Set("blocked");
        await r.Service.SyncAsync(CancellationToken.None);
        Assert.Equal("blocked", r.Settings.Management.State);
        var join = new CompanyJoinViewModel(r.Service);

        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal((JoinPhase.Input, true, Loc.Instance["Company_Err_device_blocked"]), (join.Phase, join.StatusIsError, join.Status));

        r.Server.Set("approved");
        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal((JoinPhase.Approved, ""), (join.Phase, join.Status));
        Assert.Single(r.Server.Devices);
    }

    /// <summary>Ein Server kann mehrere Firmen führen: Ein anderer Code darf nicht still als „freigegeben“ für die erste enden.</summary>
    [AvaloniaFact]
    public async Task Ein_anderer_Code_beim_selben_Server_meldet_schon_verbunden()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        r.Server.Tamper[ConfigPath] = _ => Json("{}");
        var join = Filled(r);
        await join.JoinCommand.ExecuteAsync(null);
        AssertConfigError(join);
        r.Server.Tamper.Clear();

        join.Code = "WXYZ-WXYZ-WXYZ-WXYZ";
        for (var i = 0; i < 2; i++) // auch der zweite Klick nicht
        {
            await join.JoinCommand.ExecuteAsync(null);
            Assert.Equal((JoinPhase.Input, true, Loc.Instance["Company_AlreadyJoined"]), (join.Phase, join.StatusIsError, join.Status));
        }

        join.Code = FakeManagementServer.Code;
        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal((JoinPhase.Approved, ""), (join.Phase, join.Status));
        Assert.Single(r.Server.Devices);
    }

    [AvaloniaFact]
    public async Task Verbundenes_Geraet_wechselt_so_nicht_den_Server()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        await r.JoinAsync();
        var requests = r.Server.Requests.Count;
        var join = Filled(r);
        join.Server = "https://wl.other.test";

        await join.JoinCommand.ExecuteAsync(null);

        Assert.Equal((JoinPhase.Input, true, Loc.Instance["Company_AlreadyJoined"]), (join.Phase, join.StatusIsError, join.Status));
        Assert.Equal(requests, r.Server.Requests.Count);
        Assert.Equal(FakeManagementServer.Url, r.Settings.Management.ServerUrl);
    }

    private static CompanyJoinViewModel Filled(ManagementRig r, Func<TimeSpan, CancellationToken, Task>? delay = null) =>
        new(r.Service, delay) { Server = FakeManagementServer.Url, Code = FakeManagementServer.Code };

    private static void AssertConfigError(CompanyJoinViewModel join) =>
        Assert.Equal((JoinPhase.Input, true, Loc.Instance["Company_Err_config_invalid"]), (join.Phase, join.StatusIsError, join.Status));
}
