using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// Kompass 01a2a75e: „Key speichern“ oder „Löschen“ wartet im Assistenten noch auf die Key-Ablage (Secret Service), da baut ein
/// <c>reload</c> ihn neu auf. Es gilt, was der Nutzer zuletzt gewählt hat, und kein Key geht an einen anderen Server.
/// </summary>
public sealed class SetupLateKeyTest
{
    private const string ServerA = "https://a.example.test/v1";
    private const string ServerB = "https://b.example.test/v1";
    private const string ServerC = "https://c.example.test/v1";
    private const string OpenAi = "https://api.openai.com/v1";
    private const string OldKey = "test-key-not-real-401";
    private const string FirstKey = "test-key-not-real-402";
    private const string SecondKey = "test-key-not-real-403";
    private const string ItKey = "test-key-not-real-404";
    private const string Unrelated = """{"history":{"size":250}}""";
    private const string OpenAiFixed = """{"stt":{"providerId":"openai"},"policy":{"lockSettings":["stt.providerId"]}}""";
    private const string ItServerFixed = """{"stt":{"providerId":"custom","baseUrl":"https://c.example.test/v1"},"secrets":{"stt":"test-key-not-real-404"},"policy":{"lockSettings":["stt.baseUrl"]}}""";

    public SetupLateKeyTest() => Loc.Instance.SetLanguage("de");

    private static string Groq => ProviderCatalog.Find("groq")!.BaseUrl;

    private static (SetupReloadRig Rig, SlowStore Store) Open(string provider, string url = "")
    {
        var before = new WhisperLoomSettings();
        (before.Stt.ProviderId, before.Stt.BaseUrl) = (provider, url);
        SlowStore? store = null;
        var rig = new SetupReloadRig(before, s => store = new SlowStore(s));
        rig.GoTo(SetupStep.Recognition);
        return (rig, store!);
    }

    /// <summary>Gespeichert ist Server A mit seinem Key, im Feld steht schon Server B.</summary>
    private static (SetupReloadRig Rig, SlowStore Store) OpenWithTypedAddress()
    {
        var (rig, store) = Open(ProviderCatalog.CustomId, ServerA);
        rig.Secrets.Values[SecretNames.Stt] = OldKey;
        rig.Vm.ServerUrl = ServerB;
        return (rig, store);
    }

    private static void Choose(SetupReloadRig rig, string provider)
    {
        rig.Vm.Settings.SttProvider = rig.Vm.Settings.SttProviders.Single(p => p.Value == provider);
        Dispatcher.UIThread.RunJobs();
    }

    private static Task SaveKeyAsync(SetupReloadRig rig, string key)
    {
        rig.Vm.Settings.SttKey.ReplaceCommand.Execute(null);
        rig.Vm.Settings.SttKey.NewValue = key;
        return rig.Vm.Settings.SttKey.SaveKeyCommand.ExecuteAsync(null);
    }

    /// <summary>Die Ablage antwortet; danach laufen alle Fortsetzungen zu Ende.</summary>
    private static async Task AnswerAsync(TaskCompletionSource gate, params Task[] running)
    {
        gate.SetResult();
        await Task.WhenAll(running);
        for (var i = 0; i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
        }
    }

    /// <summary>„Fertig“, dann: Wohin geht ein Diktat, und mit welchem Key?</summary>
    private static async Task<(string Url, string Key)> DictationAsync(SetupReloadRig rig)
    {
        var saved = await rig.FinishAsync();
        var access = SettingsAccess.Stt(saved, await SettingsAccess.KeysAsync(rig.Secrets, CancellationToken.None, saved));
        return (access.BaseUrl, access.ApiKey);
    }

    [AvaloniaTheory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)] // „Fertig“, bevor die Ablage antwortet
    public async Task A_deletion_still_running_during_the_rebuild_is_carried_out(int reloads, bool finishFirst)
    {
        var (rig, store) = OpenWithTypedAddress();
        using var _ = rig;
        var gate = store.HoldGet();
        var deleting = rig.Vm.Settings.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.False(deleting.IsCompleted);

        for (var i = 0; i < reloads; i++)
        {
            await rig.ProvisionAsync(Unrelated);
        }
        if (finishFirst)
        {
            var finishing = DictationAsync(rig);
            await AnswerAsync(gate, deleting, finishing);
            Assert.Equal((ServerB, ""), await finishing);
            return;
        }
        await AnswerAsync(gate, deleting);

        Assert.Equal(OldKey, rig.Secrets.Values[SecretNames.Stt]); // zugesagt ist: erst mit „Fertig“
        Assert.Equal((Loc.Instance["Key_DeletedLater"], false), (rig.Vm.Settings.SttKey.Status, rig.Vm.Settings.SttKey.IsSet));
        Assert.Equal((ServerB, ""), await DictationAsync(rig));
        Assert.Empty(rig.Secrets.Values);
    }

    /// <summary>
    /// Nach zwei Neuaufbauten liest auch die mittlere, schon ersetzte Arbeitskopie ihren Key noch ein, hier als letzte. Von der
    /// Löschung und dem wartenden Key weiß sie nichts; die sichtbare Seite zeigt trotzdem, was gilt.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_replaced_copy_that_reads_last_does_not_change_what_is_shown(bool delete)
    {
        var (rig, store) = delete ? OpenWithTypedAddress() : Open("openai");
        using var _ = rig;
        if (!delete)
        {
            Choose(rig, "groq");
        }
        var gate = store.HoldGet();
        var acting = delete ? rig.Vm.Settings.SttKey.DeleteCommand.ExecuteAsync(null) : SaveKeyAsync(rig, FirstKey);
        Assert.False(acting.IsCompleted);
        await rig.ProvisionAsync(Unrelated);
        await rig.ProvisionAsync(Unrelated);

        var reading = store.HoldGet(); // das Einlesen danach wartet noch einmal
        await AnswerAsync(gate, acting);
        await AnswerAsync(reading);

        Assert.Equal((!delete, !delete), (rig.Vm.Settings.SttKey.IsSet, rig.Vm.Settings.SttKey.Slot.IsHeld));
        Assert.Equal(delete ? (ServerB, "") : (Groq, FirstKey), await DictationAsync(rig));
    }

    [AvaloniaFact]
    public async Task A_waiting_key_deleted_during_the_rebuild_does_not_come_back()
    {
        var (rig, store) = OpenWithTypedAddress();
        using var _ = rig;
        await SaveKeyAsync(rig, FirstKey); // wartet, die Adresse ist noch nicht gespeichert
        var gate = store.HoldGet();
        var deleting = rig.Vm.Settings.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.False(deleting.IsCompleted);

        await rig.ProvisionAsync(Unrelated);
        await AnswerAsync(gate, deleting);

        Assert.False(rig.Vm.Settings.SttKey.IsSet);
        Assert.Equal((ServerB, ""), await DictationAsync(rig));
    }

    /// <summary>
    /// Gegenstück: Gelöscht hat der Nutzer den Key von Server A. Der Key, den die IT währenddessen mit ihrem Server bringt, bleibt.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)] // davor wartet noch „Verbindung testen“ auf die Ablage, „Löschen“ steht dahinter an
    public async Task A_late_deletion_does_not_hit_the_key_the_it_brought(bool checkBefore)
    {
        var (rig, store) = OpenWithTypedAddress();
        using var _ = rig;
        var gate = store.HoldGet();
        var checking = checkBefore ? rig.Vm.Settings.SttKey.CheckCommand.ExecuteAsync(null) : Task.CompletedTask;
        var deleting = rig.Vm.Settings.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.Equal((!checkBefore, false), (checking.IsCompleted, deleting.IsCompleted));

        await rig.ProvisionAsync(ItServerFixed);
        await AnswerAsync(gate, checking, deleting);

        Assert.True(rig.Vm.Settings.SttKey.IsSet);
        Assert.Equal((ServerC, ItKey), await DictationAsync(rig));
    }

    [AvaloniaTheory]
    [InlineData(true)] // der erste Key wartet schon auf „Fertig“
    [InlineData(false)] // beide warten noch auf die Ablage
    public async Task The_key_entered_last_counts_when_several_arrive_late(bool firstArrived)
    {
        var (rig, store) = Open("openai");
        using var _ = rig;
        Choose(rig, "groq");
        var gate = firstArrived ? null : store.HoldGet();
        var first = SaveKeyAsync(rig, FirstKey);
        if (firstArrived)
        {
            await first;
        }
        else
        {
            Assert.False(first.IsCompleted);
            await rig.ProvisionAsync(Unrelated);
        }
        gate ??= store.HoldGet();
        var second = SaveKeyAsync(rig, SecondKey);
        Assert.False(second.IsCompleted);

        await rig.ProvisionAsync(Unrelated);
        await AnswerAsync(gate, first, second);

        Assert.Equal((true, false), (rig.Vm.Settings.SttKey.Slot.IsHeld, rig.Vm.InputDropped));
        Assert.Equal((Groq, SecondKey), await DictationAsync(rig));
    }

    [AvaloniaFact]
    public async Task A_late_key_does_not_undo_a_later_deletion()
    {
        var (rig, store) = Open("openai");
        using var _ = rig;
        Choose(rig, "groq");
        await SaveKeyAsync(rig, FirstKey);
        var gate = store.HoldGet();
        var saving = SaveKeyAsync(rig, SecondKey);
        await rig.ProvisionAsync(Unrelated);

        await rig.Vm.Settings.SttKey.DeleteCommand.ExecuteAsync(null); // in der neuen Kopie
        await AnswerAsync(gate, saving);

        Assert.Equal((Loc.Instance["Key_Deleted"], false), (rig.Vm.Settings.SttKey.Status, rig.Vm.Settings.SttKey.IsSet));
        Assert.Equal((Groq, ""), await DictationAsync(rig));
    }

    /// <summary>Der Key wird schon geschrieben, da wechselt ein <c>reload</c> den Anbieter: Er verlässt die Ablage sofort wieder.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)] // davor noch ein Neuaufbau, der mit dem Server nichts zu tun hat
    public async Task A_key_still_being_written_does_not_stay_for_the_new_provider(bool reloadBefore)
    {
        var (rig, store) = Open("groq");
        using var _ = rig;
        var gate = store.HoldSet();
        var saving = SaveKeyAsync(rig, FirstKey);
        Assert.False(saving.IsCompleted);

        if (reloadBefore)
        {
            await rig.ProvisionAsync(Unrelated);
        }
        await rig.ProvisionAsync(OpenAiFixed);
        await AnswerAsync(gate, saving);

        Assert.Empty(rig.Secrets.Values); // schon jetzt: „Überspringen“ nähme ihn nicht mehr heraus
        Assert.Equal((OpenAi, ""), await DictationAsync(rig));
    }

    /// <summary>Gegenstück: Den Anbieter hat der Nutzer selbst gewechselt. Der Key gehört weiter zum gespeicherten.</summary>
    [AvaloniaFact]
    public async Task A_key_still_being_written_stays_when_the_user_only_looks_at_another_provider()
    {
        var (rig, store) = Open("groq");
        using var _ = rig;
        var gate = store.HoldSet();
        var saving = SaveKeyAsync(rig, FirstKey);

        await rig.ProvisionAsync(Unrelated);
        Choose(rig, "openai");
        await rig.ProvisionAsync(Unrelated);
        await AnswerAsync(gate, saving);

        Assert.Equal(FirstKey, rig.Secrets.Values[SecretNames.Stt]);
    }

    /// <summary>Gegenstück: Den Server hat der Nutzer selbst verlassen, der Key kommt nicht mit.</summary>
    [AvaloniaFact]
    public async Task A_late_key_for_a_server_the_user_left_meanwhile_is_dropped_with_a_note()
    {
        var (rig, store) = Open("openai");
        using var _ = rig;
        Choose(rig, "groq");
        var gate = store.HoldGet();
        var saving = SaveKeyAsync(rig, FirstKey);
        await rig.ProvisionAsync(Unrelated);
        Choose(rig, "openai");
        Assert.False(rig.Vm.InputDropped);

        await AnswerAsync(gate, saving);

        Assert.True(rig.Vm.InputDropped);
        Assert.NotEqual(Loc.Instance["Key_Held"], rig.Vm.Settings.SttKey.Status);
        Assert.Equal((OpenAi, ""), await DictationAsync(rig));
    }

    /// <summary>
    /// Ohne Neuaufbau: Der Nutzer speichert einen Key für Groq und geht zurück zum gespeicherten OpenAI, bevor die Ablage antwortet.
    /// </summary>
    [AvaloniaFact]
    public async Task A_key_belongs_to_the_provider_shown_when_it_was_saved()
    {
        var (rig, store) = Open("openai");
        using var _ = rig;
        Choose(rig, "groq");
        var gate = store.HoldGet();
        var saving = SaveKeyAsync(rig, FirstKey);
        Assert.False(saving.IsCompleted);
        Choose(rig, "openai");

        await AnswerAsync(gate, saving);

        Assert.Empty(rig.Secrets.Values);
        Assert.Equal((OpenAi, ""), await DictationAsync(rig));
    }

    /// <summary>Key-Ablage, die auf Wunsch erst später antwortet.</summary>
    private sealed class SlowStore(MemorySecretStore inner) : ISecretStore
    {
        private Task _get = Task.CompletedTask;
        private Task _set = Task.CompletedTask;

        public string Kind => inner.Kind;

        public TaskCompletionSource HoldGet()
        {
            var gate = new TaskCompletionSource();
            _get = gate.Task;
            return gate;
        }

        public TaskCompletionSource HoldSet()
        {
            var gate = new TaskCompletionSource();
            _set = gate.Task;
            return gate;
        }

        public async Task<string?> GetAsync(string name, CancellationToken ct)
        {
            await _get;
            return await inner.GetAsync(name, ct);
        }

        public async Task SetAsync(string name, string value, CancellationToken ct)
        {
            await _set;
            await inner.SetAsync(name, value, ct);
        }

        public Task DeleteAsync(string name, CancellationToken ct) => inner.DeleteAsync(name, ct);
    }
}
