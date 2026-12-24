using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// Neuaufbau des Assistenten zusammen mit den Keys je Anbieter: Bringt die IT bei offenem Assistenten einen eigenen Key, geht er
/// weder an die Adresse des Nutzers noch verdrängt ihn ein wartender Key oder eine alte Löschung.
/// </summary>
public sealed class SetupReloadForeignKeyTest
{
    private const string ServerA = "https://a.example.test/v1";
    private const string ServerB = "https://b.example.test/v1";
    private const string ServerC = "https://c.example.test/v1";
    private const string OldKey = "test-key-not-real-301";
    private const string TypedKey = "test-key-not-real-302";
    private const string ItKey = "test-key-not-real-303";
    private const string ItServerC = """{"stt":{"providerId":"custom","baseUrl":"https://c.example.test/v1"},"secrets":{"stt":"test-key-not-real-303"}}""";
    private const string ItServerB = """{"stt":{"providerId":"custom","baseUrl":"https://b.example.test/v1"},"secrets":{"stt":"test-key-not-real-303"}}""";
    private const string ItGroqLocked = """{"stt":{"providerId":"groq"},"secrets":{"stt":"test-key-not-real-303"},"policy":{"lockSettings":["secrets.stt"]}}""";
    private const string Unrelated = """{"history":{"size":250}}""";

    public SetupReloadForeignKeyTest() => Loc.Instance.SetLanguage("de");

    /// <param name="ownServer">Vor dem Assistenten ist Server A mit Key gespeichert; sonst der Standard ohne Key.</param>
    private static SetupReloadRig Rig(bool ownServer, IAccessChecker? checker = null)
    {
        var before = new WhisperLoomSettings();
        if (ownServer)
        {
            (before.Stt.ProviderId, before.Stt.BaseUrl) = (ProviderCatalog.CustomId, ServerA);
        }
        var rig = new SetupReloadRig(before, checker: checker);
        if (ownServer)
        {
            rig.Secrets.Values[SecretNames.Stt] = OldKey;
        }
        rig.GoTo(SetupStep.Recognition);
        return rig;
    }

    private static void Choose(SetupReloadRig rig, string provider)
    {
        rig.Vm.Settings.SttProvider = rig.Vm.Settings.SttProviders.Single(p => p.Value == provider);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Wohin ein Diktat mit diesem Stand geht, und mit welchem Key.</summary>
    private static async Task<(string Url, string Key)> DictationAsync(SetupReloadRig rig, WhisperLoomSettings saved)
    {
        var access = SettingsAccess.Stt(saved, await SettingsAccess.KeysAsync(rig.Secrets, CancellationToken.None, saved));
        return (access.BaseUrl, access.ApiKey);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_the_it_brings_for_its_server_does_not_reach_the_address_the_user_typed(bool ownServer)
    {
        var checker = new KeyRecordingChecker();
        using var rig = Rig(ownServer, checker);
        Choose(rig, ProviderCatalog.CustomId);
        rig.Vm.ServerUrl = ServerB;

        await rig.ProvisionAsync(ItServerC);
        await rig.ProvisionAsync(Unrelated); // ein zweiter Neuaufbau vergisst es nicht

        Assert.Equal((ServerB, false), (rig.Vm.ServerUrl, rig.Vm.Settings.SttKey.IsSet));
        await rig.Vm.Settings.SttKey.CheckCommand.ExecuteAsync(null);
        Assert.Equal((ProviderCatalog.CustomId, ServerB, null), checker.Last);
        Assert.Equal((ServerB, ""), await DictationAsync(rig, await rig.FinishAsync()));
    }

    [AvaloniaFact]
    public async Task The_key_of_the_it_counts_once_the_user_enters_its_server()
    {
        using var rig = Rig(ownServer: true);
        rig.Vm.ServerUrl = ServerB;
        await rig.ProvisionAsync(ItServerC);

        rig.Vm.ServerUrl = ServerC;

        Assert.Equal((ServerC, ItKey), await DictationAsync(rig, await rig.FinishAsync()));
    }

    /// <summary>Gleicher Anbieter, aber die IT hat ihren Key gesperrt: Der getippte wartet noch im Speicher und darf ihn nicht ersetzen.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)] // „Fertig“, bevor der Neuaufbau lief
    public async Task A_waiting_key_does_not_replace_the_locked_key_of_the_it(bool rebuilt)
    {
        using var rig = Rig(ownServer: false);
        Choose(rig, "groq");
        rig.Vm.Settings.SttKey.ReplaceCommand.Execute(null);
        rig.Vm.Settings.SttKey.NewValue = TypedKey;
        await rig.Vm.Settings.SttKey.SaveKeyCommand.ExecuteAsync(null);
        Assert.Equal(Loc.Instance["Key_Held"], rig.Vm.Settings.SttKey.Status);

        await rig.QueueAsync("provision", ItGroqLocked);
        if (rebuilt)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(rig.Vm.InputDropped);
            Assert.NotEqual(Loc.Instance["Key_Held"], rig.Vm.Settings.SttKey.Status);
        }

        Assert.Equal((ProviderCatalog.Find("groq")!.BaseUrl, ItKey), await DictationAsync(rig, await rig.FinishAsync()));
    }

    /// <summary>„Löschen“ galt Key A. Bringt die IT danach genau den gezeigten Server mit eigenem Key, bleibt dieser.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_delete_meant_for_the_old_key_spares_the_key_of_the_it(bool rebuilt)
    {
        using var rig = Rig(ownServer: true);
        rig.Vm.ServerUrl = ServerB;
        await rig.Vm.Settings.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(Loc.Instance["Key_DeletedLater"], rig.Vm.Settings.SttKey.Status);

        await rig.QueueAsync("provision", ItServerB);
        if (rebuilt)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((true, ""), (rig.Vm.Settings.SttKey.IsSet, rig.Vm.Settings.SttKey.Status));
        }

        Assert.Equal((ServerB, ItKey), await DictationAsync(rig, await rig.FinishAsync()));
    }
}
