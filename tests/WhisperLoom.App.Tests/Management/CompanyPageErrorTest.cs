using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Setup;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using static WhisperLoom.App.Tests.Management.MalformedKit;

namespace WhisperLoom.App.Tests.Management;

/// <summary>Nr. 104 und Nr. 106: Fehler auf der Seite „Firma“ und im Formular „Mit Firma verbinden“.</summary>
public sealed class CompanyPageErrorTest
{
    private static string ConfigError => Loc.Instance["Company_Err_config_invalid"];

    private static CompanyPageViewModel Page(ManagementRig r) =>
        new(new SettingsViewModel(r.F.Controller, r.Secrets, new FakeAccessChecker()) { Company = r.Service });

    /// <summary>Der Abgleich im Hintergrund bekommt Unsinn: Bisher stand das nur im Log.</summary>
    [AvaloniaFact]
    public async Task Seite_zeigt_eine_unlesbare_Konfiguration_aus_dem_Hintergrund_bis_ein_Abgleich_gelingt()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        await r.JoinAsync();
        using var page = Page(r);
        var shown = page.Notice;
        Assert.Equal("", shown);
        page.PropertyChanged += (_, e) => shown = e.PropertyName == nameof(page.Notice) ? page.Notice : shown;

        r.Cache.ForgetETag();
        r.Server.Tamper[ConfigPath] = _ => Json("{}");
        await r.Service.SyncAsync(CancellationToken.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ConfigError, shown);

        // „Jetzt abgleichen“ zeigt denselben Satz als Ergebnis, dann nicht noch einmal als Hinweis.
        await page.SyncNowCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((ConfigError, ""), (page.Status, shown));

        r.Server.Tamper.Clear();
        await page.SyncNowCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Loc.Instance["Company_SyncOk"], ""), (page.Status, shown));
    }

    /// <summary>Auch nach dem zweiten „Verbinden“ mit weiter unlesbarer Antwort bleiben Formular und Meldung stehen.</summary>
    [AvaloniaFact]
    public async Task Formular_bleibt_nach_einem_Fehler_offen_und_schliesst_nach_dem_Erfolg()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        r.Server.Tamper[ConfigPath] = _ => Json("{}");
        using var page = Page(r);
        page.OpenJoinCommand.Execute(null);
        page.Join!.Server = FakeManagementServer.Url;
        page.Join.Code = FakeManagementServer.Code;

        for (var i = 0; i < 2; i++)
        {
            await page.Join.JoinCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(page.IsConnected);
            Assert.Equal((true, true, ConfigError), (page.ShowJoin, page.Join.StatusIsError, page.Join.Status));
            Assert.Equal("", page.Notice); // die Meldung steht schon im Formular
        }

        // Tippfehler im Code: Die Meldung steht am Feld, das Formular bleibt offen.
        page.Join.Code = "ABCD";
        await page.Join.JoinCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((true, Loc.Instance["Company_CodeInvalid"]), (page.ShowJoin, page.Join.CodeError));
        page.Join.Code = FakeManagementServer.Code;

        r.Server.Tamper.Clear();
        await page.Join.JoinCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((false, JoinPhase.Approved, ""), (page.ShowJoin, page.Join.Phase, page.Notice));
    }

    [AvaloniaFact]
    public async Task Formular_schliesst_wenn_der_Abgleich_im_Hintergrund_gelingt()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        r.Server.Tamper[ConfigPath] = _ => Json("{}");
        using var page = Page(r);
        page.OpenJoinCommand.Execute(null);
        page.Join!.Server = FakeManagementServer.Url;
        page.Join.Code = FakeManagementServer.Code;
        await page.Join.JoinCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(page.ShowJoin);

        r.Server.Tamper.Clear();
        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal((false, ""), (page.ShowJoin, page.Notice));
    }

    /// <summary>
    /// Der Abgleich im Hintergrund meldet das Gerät mit Code A (Provisioning) an, während der Nutzer Code B versucht. B hat nichts
    /// angemeldet: Auch der zweite Klick sagt „schon verbunden“, nicht „freigegeben“.
    /// </summary>
    [AvaloniaFact]
    public async Task Ein_Code_der_nichts_angemeldet_hat_gilt_nicht_als_Code_der_Anmeldung()
    {
        Loc.Instance.SetLanguage("de");
        var provisioned = new WhisperLoomSettings();
        provisioned.Management.ServerUrl = FakeManagementServer.Url;
        provisioned.Management.Code = FakeManagementServer.Code;
        using var r = new ManagementRig(provisioned, uiThread: true);
        r.Server.AutoApprove = true;
        var target = new HeldTarget(r.Target);
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        var join = new CompanyJoinViewModel(service) { Server = FakeManagementServer.Url, Code = "WXYZ-WXYZ-WXYZ-WXYZ" };

        var background = service.SyncAsync(CancellationToken.None);
        await target.Saving.Task; // Code A ist beim Server angemeldet, der neue Zustand noch nicht gespeichert
        var first = join.JoinCommand.ExecuteAsync(null);
        target.Release.SetResult();
        Assert.Equal(SyncOutcome.Synced, await background);
        await first;

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal((JoinPhase.Input, true, Loc.Instance["Company_AlreadyJoined"]), (join.Phase, join.StatusIsError, join.Status));
            await join.JoinCommand.ExecuteAsync(null);
        }
        Assert.Single(r.Server.Devices);
    }

    /// <summary>Kein Schreibrecht auf dem Datenordner: Das Formular meldet es und lässt sich noch einmal abschicken.</summary>
    [AvaloniaFact]
    public async Task Fehlendes_Schreibrecht_beim_Verbinden_wird_gemeldet()
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        var target = new HeldTarget(r.Target) { Error = new UnauthorizedAccessException("C:\\geheim\\settings.json") };
        target.Release.SetResult();
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        var join = new CompanyJoinViewModel(service) { Server = FakeManagementServer.Url, Code = FakeManagementServer.Code };

        await join.JoinCommand.ExecuteAsync(null);

        Assert.Equal((JoinPhase.Input, true, Loc.Instance["Company_Err_apply_failed"]), (join.Phase, join.StatusIsError, join.Status));
        Assert.True(join.JoinCommand.CanExecute(null));

        target.Error = null;
        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal(JoinPhase.Approved, join.Phase);
    }

    /// <summary>Das Schreibrecht fehlt erst, wenn die Firma das wartende Gerät freigibt.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Schreibfehler_bei_der_Freigabe_beendet_das_Warten_mit_Meldung(bool access)
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        var target = new HeldTarget(r.Target);
        target.Release.SetResult();
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        using var poll = new SemaphoreSlim(0);
        var join = new CompanyJoinViewModel(service, async (_, ct) => await poll.WaitAsync(ct))
        {
            Server = FakeManagementServer.Url, Code = FakeManagementServer.Code,
        };
        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal(JoinPhase.Pending, join.Phase);

        r.Server.Set("approved");
        target.Error = access ? new UnauthorizedAccessException("geheim") : new IOException("geheim");
        poll.Release();
        await join.Polling;
        Assert.Equal((JoinPhase.Input, true, Loc.Instance["Company_Err_apply_failed"]), (join.Phase, join.StatusIsError, join.Status));

        target.Error = null;
        await join.JoinCommand.ExecuteAsync(null);
        Assert.Equal((JoinPhase.Approved, ""), (join.Phase, join.Status));
        Assert.Single(r.Server.Devices);
    }

    /// <summary>„Jetzt abgleichen“, während sich nichts speichern lässt: Bisher entkam die Ausnahme aus dem Knopf.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Schreibfehler_bei_Jetzt_abgleichen_wird_gemeldet(bool access)
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        var target = new HeldTarget(r.Target);
        target.Release.SetResult();
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        await service.JoinAsync(FakeManagementServer.Url, FakeManagementServer.Code, "PC-Test", CancellationToken.None);
        using var page = new CompanyPageViewModel(new SettingsViewModel(r.F.Controller, r.Secrets, new FakeAccessChecker()) { Company = service });

        r.Cache.ForgetETag();
        target.Error = access ? new UnauthorizedAccessException("geheim") : new IOException("geheim");
        await page.SyncNowCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Loc.Instance["Company_Err_apply_failed"], "", false), (page.Status, page.Notice, page.Busy));
        Assert.True(page.SyncNowCommand.CanExecute(null));

        target.Error = null;
        await page.SyncNowCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Loc.Instance["Company_SyncOk"], ""), (page.Status, page.Notice));
    }

    /// <summary>
    /// „Firma verlassen“, während sich nichts speichern lässt: Meldung statt Ausnahme, auch auf einer neu gebauten Seite. Der zweite
    /// Klick räumt fertig auf und lässt den eigenen Key stehen wie ein ungestörtes Verlassen.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Schreibfehler_beim_Verlassen_wird_gemeldet(bool access)
    {
        Loc.Instance.SetLanguage("de");
        using var r = new ManagementRig(uiThread: true);
        r.Server.AutoApprove = true;
        r.Server.KeyMode = "distribute";
        r.Server.Secrets = [];
        r.User.Values[SecretNames.Stt] = "test-key-not-real-OWN";
        var target = new HeldTarget(r.Target);
        target.Release.SetResult();
        var service = new ManagementService(target, r.User, r.Company, r.Server.Api(), r.Cache, r.F.Log, () => r.F.Now);
        await service.JoinAsync(FakeManagementServer.Url, FakeManagementServer.Code, "PC-Test", CancellationToken.None);
        using var page = new CompanyPageViewModel(new SettingsViewModel(r.F.Controller, r.Secrets, new FakeAccessChecker()) { Company = service });

        target.Error = access ? new UnauthorizedAccessException("geheim") : new IOException("geheim");
        await page.ConfirmLeaveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Loc.Instance["Company_Err_apply_failed"], "", false), (page.Status, page.Notice, page.Busy));
        Assert.True(page.IsConnected);
        Assert.True(page.LeaveCommand.CanExecute(null));
        using (var rebuilt = new CompanyPageViewModel(page.Session))
        {
            Assert.Equal(page.Status, rebuilt.Notice);
        }

        target.Error = null;
        await page.ConfirmLeaveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Loc.Instance["Company_LeftOk"], "", false), (page.Status, page.Notice, page.IsConnected));
        Assert.Equal("test-key-not-real-OWN", r.User.Values[SecretNames.Stt]);
        Assert.False(File.Exists(new OwnKeyTargets(r.F.DataDir).FilePath));
    }

    /// <summary>Speichern erst nach <see cref="Release"/>, auf Wunsch mit Fehler.</summary>
    private sealed class HeldTarget(IManagedTarget inner) : IManagedTarget
    {
        public TaskCompletionSource Saving { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Exception? Error { get; set; }

        public WhisperLoomSettings Settings => inner.Settings;

        public PolicySettings Policy => inner.Policy;

        public async Task SaveAsync(WhisperLoomSettings settings, PolicySettings policy)
        {
            Saving.TrySetResult();
            await Release.Task;
            if (Error is not null)
            {
                throw Error;
            }
            await inner.SaveAsync(settings, policy);
        }

        public Task SaveStateAsync(WhisperLoomSettings settings) => inner.SaveStateAsync(settings);
    }
}
