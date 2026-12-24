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
    private const string ItServerCLocked = """{"stt":{"providerId":"custom","baseUrl":"https://c.example.test/v1"},"secrets":{"stt":"test-key-not-real-303"},"policy":{"lockSettings":true}}""";
    private const string ItOpenAiFixed = """{"stt":{"providerId":"openai"},"secrets":{"stt":"test-key-not-real-303"},"policy":{"lockSettings":["stt.providerId"]}}""";
    private const string ItServerB = """{"stt":{"providerId":"custom","baseUrl":"https://b.example.test/v1"},"secrets":{"stt":"test-key-not-real-303"}}""";
    private const string ItGroqLocked = """{"stt":{"providerId":"groq"},"secrets":{"stt":"test-key-not-real-303"},"policy":{"lockSettings":["secrets.stt"]}}""";
    private const string ItKeyLocked = """{"secrets":{"stt":"test-key-not-real-303"},"policy":{"lockSettings":["secrets.stt"]}}""";
    private const string OpenAi = "https://api.openai.com/v1";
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

    private static async Task TypeKey(SetupReloadRig rig, string key)
    {
        rig.Vm.Settings.SttKey.ReplaceCommand.Execute(null);
        rig.Vm.Settings.SttKey.NewValue = key;
        await rig.Vm.Settings.SttKey.SaveKeyCommand.ExecuteAsync(null);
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
        await TypeKey(rig, TypedKey);
        Assert.Equal(Loc.Instance["Key_Held"], rig.Vm.Settings.SttKey.Status);

        await rig.QueueAsync("provision", ItGroqLocked);
        if (rebuilt)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(rig.Vm.InputDropped);
            Assert.Equal("", rig.Vm.Settings.SttKey.Status);
        }

        Assert.Equal((ProviderCatalog.Find("groq")!.BaseUrl, ItKey), await DictationAsync(rig, await rig.FinishAsync()));
    }

    /// <summary>Den Key der IT gibt es nur mit ihrem Server: Der Assistent speichert keinen anderen und löscht oder verschickt ihn nicht.</summary>
    [AvaloniaTheory]
    [InlineData("groq", "")]
    [InlineData(ProviderCatalog.CustomId, ServerB)]
    public async Task A_locked_key_keeps_its_server(string provider, string url)
    {
        using var rig = Rig(ownServer: false);
        await rig.ProvisionAsync(ItKeyLocked);
        Choose(rig, provider);
        if (url.Length > 0)
        {
            rig.Vm.ServerUrl = url;
        }

        await rig.Vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal((Loc.Instance["Key_LockedTarget"], 0), (rig.Vm.Status, rig.Closed));
        Assert.Equal((OpenAi, ItKey), await DictationAsync(rig, rig.Store.Load()));

        Choose(rig, "openai");
        Assert.Equal((OpenAi, ItKey), await DictationAsync(rig, await rig.FinishAsync()));
    }

    [AvaloniaFact]
    public async Task A_key_locked_while_the_wizard_is_open_brings_back_the_server_of_the_it()
    {
        using var rig = Rig(ownServer: false);
        Choose(rig, "groq");
        await TypeKey(rig, TypedKey);

        await rig.ProvisionAsync(ItKeyLocked);

        Assert.Equal(("openai", true), (rig.Vm.Settings.SttProvider.Value, rig.Vm.InputDropped));
        Assert.Equal((OpenAi, ItKey), await DictationAsync(rig, await rig.FinishAsync()));
    }

    /// <summary>Der Nutzer hat denselben Key getippt, den die IT verteilt: Am Wert allein ist nicht zu sehen, wessen Key in der Ablage liegt.</summary>
    [AvaloniaTheory]
    [InlineData(ItServerCLocked, ServerC)]
    [InlineData(ItOpenAiFixed, OpenAi)]
    public async Task The_key_of_the_it_stays_when_the_user_typed_the_same_one(string json, string url)
    {
        using var rig = Rig(ownServer: false);
        Choose(rig, ProviderCatalog.CustomId);
        rig.Vm.ServerUrl = ServerB;
        await TypeKey(rig, ItKey);

        await rig.ProvisionAsync(json);

        Assert.Equal((url, ItKey), await DictationAsync(rig, await rig.FinishAsync()));
    }

    /// <summary>
    /// „Fertig“, bevor der Neuaufbau lief: Die IT sperrt nur den Anbieter. Ihr Key ging mit der getippten Adresse an den
    /// Nutzer-Server. Auch das getippte Modell war für diesen gedacht.
    /// </summary>
    [AvaloniaFact]
    public async Task A_locked_provider_is_not_saved_with_the_address_the_user_typed()
    {
        using var rig = Rig(ownServer: false);
        Choose(rig, ProviderCatalog.CustomId);
        rig.Vm.ServerUrl = ServerB;
        rig.Vm.ServerModel = "mein-modell";

        await rig.QueueAsync("provision", ItOpenAiFixed);

        var saved = await rig.FinishAsync();
        Assert.Equal((OpenAi, ItKey), await DictationAsync(rig, saved));
        Assert.NotEqual("mein-modell", saved.Stt.Model);
    }

    /// <summary>
    /// Die Key-Ablage antwortet langsam (Secret Service), inzwischen kommt eine neue Richtlinie: „Fertig“ schrieb den vorher
    /// geprüften Stand darüber, samt nicht freigegebenem Anbieter.
    /// </summary>
    [AvaloniaFact]
    public async Task A_policy_that_arrives_while_the_key_store_answers_counts_for_this_save()
    {
        SlowStore? store = null;
        using var rig = new SetupReloadRig(store: s => store = new SlowStore(s));
        rig.Secrets.Values[SecretNames.Stt] = OldKey;
        rig.GoTo(SetupStep.Recognition);
        Choose(rig, "groq");
        store!.Gate = new TaskCompletionSource();
        var finishing = rig.Vm.FinishCommand.ExecuteAsync(null);
        Assert.False(finishing.IsCompleted);

        await rig.QueueAsync("provision", """{"language":"fr","policy":{"allowedProviders":["openai"],"lockSettings":["language"]}}""");
        store.Gate.SetResult();
        await finishing;

        Assert.NotEqual("", rig.Vm.Status);
        var saved = rig.Store.Load();
        Assert.Equal(("openai", "fr", 0), (saved.Stt.ProviderId, saved.Language, rig.Closed));
        Assert.Equal((OpenAi, OldKey), await DictationAsync(rig, saved));
    }

    /// <summary>Key-Ablage, deren Lesen wartet, bis der Test <see cref="Gate"/> öffnet.</summary>
    private sealed class SlowStore(MemorySecretStore inner) : ISecretStore
    {
        public TaskCompletionSource? Gate { get; set; }

        public string Kind => inner.Kind;

        public async Task<string?> GetAsync(string name, CancellationToken ct)
        {
            await (Gate?.Task ?? Task.CompletedTask);
            return await inner.GetAsync(name, ct);
        }

        public Task SetAsync(string name, string value, CancellationToken ct) => inner.SetAsync(name, value, ct);

        public Task DeleteAsync(string name, CancellationToken ct) => inner.DeleteAsync(name, ct);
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
