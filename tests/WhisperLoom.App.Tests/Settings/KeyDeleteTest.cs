using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// FIX-KEYSLOT: „Key gelöscht.“ heißt im Einstellungsfenster, dass der Key aus der Ablage weg ist und kein Diktat ihn mehr nutzt,
/// auch wenn das Fenster gerade ein anderes Ziel zeigt als gespeichert ist. Kommt bei offenem Fenster von außen ein Server mit
/// Key, geht dieser Key nie an den alten Server. Geprüft werden die Ablage und das aufgelöste Ziel, nicht nur die Anzeige.
/// </summary>
public sealed class KeyDeleteTest
{
    private const string KeyA = "test-key-not-real-251";
    private const string KeyB = "test-key-not-real-252";
    private const string KeyC = "test-key-not-real-253";
    private const string ServerA = "https://a.example.test/v1";
    private const string ServerB = "https://b.example.test/v1";
    private const string ServerC = "https://c.example.test/v1";
    private const string Proxy = "https://proxy.example.test/v1";
    private const string OpenAi = "https://api.openai.com/v1";
    private const string Groq = "https://api.groq.com/openai/v1";

    private static readonly AccessSlot Stt = new(SecretNames.Stt);
    private static readonly AccessSlot Llm = new(SecretNames.Llm);

    private static async Task<SettingsViewModel> Open(ControllerFixture f, ISecretStore store, bool autoSave = true)
    {
        Loc.Instance.SetLanguage("de");
        var vm = new SettingsViewModel(f.Controller, store, new FakeAccessChecker()) { AutoSave = autoSave };
        await vm.LoadKeysAsync();
        return vm;
    }

    private static Task TypeKey(KeyFieldViewModel field, string key)
    {
        field.ReplaceCommand.Execute(null);
        field.NewValue = key;
        return field.SaveKeyCommand.ExecuteAsync(null);
    }

    private static MemorySecretStore Store(string key) => new() { Values = { [SecretNames.Stt] = key } };

    /// <summary>Die IT gibt nur OpenAI frei, im Fenster steht eine Proxy-Adresse, die deshalb nicht gespeichert ist.</summary>
    private static async Task<(ControllerFixture F, MemorySecretStore Store, SettingsViewModel Vm)> RejectedAddress()
    {
        var f = new ControllerFixture(Stt.Saved("openai", ""));
        f.Controller.Policy = new PolicySettings { AllowedProviders = ["openai", "groq"] };
        var store = Store(KeyA);
        var vm = await Open(f, store);
        vm.SttBaseUrl = Proxy;
        await vm.Pending;
        Assert.NotEqual("", vm.Errors["stt.baseUrl"]);
        Assert.Equal((OpenAi, KeyA), await Stt.TargetAsync(f.Controller.Settings, store));
        return (f, store, vm);
    }

    /// <summary>Befund 1, Ablauf A: Die Richtlinie lehnt die gezeigte Adresse ab, „Löschen“ meint den gespeicherten Key.</summary>
    [AvaloniaFact]
    public async Task Deleting_beside_a_rejected_address_removes_the_stored_key()
    {
        var (f, store, vm) = await RejectedAddress();
        using var _ = f;

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(Loc.Instance["Key_Deleted"], vm.SttKey.Status);
        Assert.Empty(store.Values);
        Assert.Equal((OpenAi, ""), await Stt.TargetAsync(f.Controller.Settings, store));

        vm.SttBaseUrl = ""; // wieder wie gespeichert: keine Änderung, also auch kein Speichern
        await vm.Pending;
        Assert.Empty(store.Values);
        Assert.Equal(Loc.Instance["Key_State_None"], vm.SttKey.StateText);
    }

    /// <summary>Befund 1, Ablauf B: Von außen kam ein anderes Ziel mit Key, das offene Fenster zeigt noch Server A.</summary>
    [AvaloniaTheory]
    [InlineData("custom", ServerC, ServerC)]
    [InlineData("groq", "", Groq)]
    public async Task Deleting_in_an_outdated_window_removes_the_key_that_came_from_outside(string providerId, string url, string resolved)
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f, store);
        await f.Controller.ApplySettingsAsync(Stt.Saved(providerId, url));
        store.Values[SecretNames.Stt] = KeyC;
        Assert.Equal((resolved, KeyC), await Stt.TargetAsync(f.Controller.Settings, store));

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(Loc.Instance["Key_Deleted"], vm.SttKey.Status);
        Assert.Empty(store.Values);
        Assert.Equal((resolved, ""), await Stt.TargetAsync(f.Controller.Settings, store));

        vm.Language = vm.Languages.Single(c => c.Value == "en");
        await vm.Pending;
        Assert.Empty(store.Values);
    }

    /// <summary>„Rückgängig“ legt den Key dorthin zurück, wo er lag, nicht zur gezeigten, nie gespeicherten Adresse.</summary>
    [AvaloniaFact]
    public async Task Undo_beside_a_rejected_address_puts_the_key_back_into_the_store()
    {
        var (f, store, vm) = await RejectedAddress();
        using var _ = f;
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        await vm.SttKey.UndoCommand.ExecuteAsync(null);

        Assert.Equal(Loc.Instance["Key_Restored"], vm.SttKey.Status);
        Assert.Equal((OpenAi, KeyA), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(Loc.Instance["Key_State_Set"], vm.SttKey.StateText);
    }

    /// <summary>„Rückgängig“ im veralteten Fenster: zurück zu Server C, nie an Server A. Gilt außen inzwischen ein drittes Ziel: gar nicht.</summary>
    [AvaloniaTheory]
    [InlineData(null, KeyC)]
    [InlineData("https://d.example.test/v1", null)]
    public async Task Undo_in_an_outdated_window_only_returns_the_key_to_its_server(string? movedTo, string? expected)
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f, store);
        await f.Controller.ApplySettingsAsync(Stt.Saved("custom", ServerC));
        store.Values[SecretNames.Stt] = KeyC;
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        if (movedTo is not null)
        {
            await f.Controller.ApplySettingsAsync(Stt.Saved("custom", movedTo));
        }

        await vm.SttKey.UndoCommand.ExecuteAsync(null);
        vm.Language = vm.Languages.Single(c => c.Value == "en"); // ein wartender Key ginge jetzt mit Server A in die Einstellungen
        await vm.Pending;

        Assert.Equal((movedTo ?? ServerC, expected ?? ""), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(expected is not null, vm.SttKey.IsSet);
    }

    /// <summary>Die Datei der Einstellungen ist nicht beschreibbar: Im Fenster steht Server B, gespeichert ist Server A mit Key A.</summary>
    private static async Task<(ControllerFixture F, DictationController Controller, MemorySecretStore Store, SettingsViewModel Vm)> UnsavedAddress()
    {
        var f = new ControllerFixture();
        var controller = new DictationController(f.Recorder, f.Pipeline, f.Sink, f.History, f.Log, Stt.Saved("custom", ServerA),
            _ => throw new IOException("Test: Datei gesperrt"), () => f.Now);
        Loc.Instance.SetLanguage("de");
        var store = Store(KeyA);
        var vm = new SettingsViewModel(controller, store, new FakeAccessChecker()) { AutoSave = true };
        await vm.LoadKeysAsync();
        vm.SttBaseUrl = ServerB;
        await vm.Pending;
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(controller.Settings, store));
        return (f, controller, store, vm);
    }

    /// <summary>Gegenprobe (Befund 9, Runde 1): Es wartet ein neu getippter Key. „Löschen“ trifft ihn, nicht den gespeicherten.</summary>
    [AvaloniaFact]
    public async Task Deleting_a_waiting_key_keeps_the_stored_one_and_says_so()
    {
        var (f, controller, store, vm) = await UnsavedAddress();
        using var _ = f;
        await TypeKey(vm.SttKey, KeyB);
        Assert.Equal(Loc.Instance["Key_State_Held"], vm.SttKey.StateText);

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(controller.Settings, store));
        Assert.Equal(Loc.Instance["Key_NewDropped"], vm.SttKey.Status); // „Key gelöscht.“ wäre falsch: Key A gilt weiter
        Assert.Equal(Loc.Instance["Key_State_NotHere"], vm.SttKey.StateText);

        vm.SttBaseUrl = ServerA; // wieder die gespeicherte Adresse: Key A ist wieder zu sehen und lässt sich löschen
        await vm.Pending;
        Assert.Equal(("", Loc.Instance["Key_State_Set"], false), (vm.SttKey.Status, vm.SttKey.StateText, vm.SttKey.CanUndo));
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.Empty(store.Values);
    }

    /// <summary>Lag gar kein Key in der Ablage, ist nach dem Verwerfen des neuen auch wirklich keiner mehr da.</summary>
    [AvaloniaFact]
    public async Task Deleting_a_waiting_key_without_a_stored_one_is_a_plain_delete()
    {
        var (f, _, store, vm) = await UnsavedAddress();
        using var fixture = f;
        store.Values.Clear();
        await TypeKey(vm.SttKey, KeyB);

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        Assert.Equal((Loc.Instance["Key_Deleted"], Loc.Instance["Key_State_None"]), (vm.SttKey.Status, vm.SttKey.StateText));
        await vm.SttKey.UndoCommand.ExecuteAsync(null);
        Assert.Equal(Loc.Instance["Key_State_Held"], vm.SttKey.StateText);
        Assert.Empty(store.Values);
    }

    /// <summary>
    /// Befund 2: KI „wie Erkennung“, von außen kommt für die Erkennung Server C mit Key C. Ein KI-Key im offenen Fenster darf die
    /// alte Adresse der Erkennung nicht zurückschreiben, sonst gehen Diktate und Key C an Server A.
    /// </summary>
    [AvaloniaFact]
    public async Task A_waiting_text_key_does_not_bring_back_the_old_recognition_server()
    {
        static WhisperLoomSettings Same(string url)
        {
            var s = Stt.Saved("custom", url);
            s.Llm.ProviderId = LlmSettings.Same;
            return s;
        }
        using var f = new ControllerFixture(Same(ServerA));
        var store = Store(KeyA);
        var vm = await Open(f, store);
        await f.Controller.ApplySettingsAsync(Same(ServerC));
        store.Values[SecretNames.Stt] = KeyC;
        await TypeKey(vm.LlmKey, KeyB);

        vm.Language = vm.Languages.Single(c => c.Value == "en");
        await vm.Pending;

        Assert.Equal("en", f.Controller.Settings.Language);
        Assert.Equal((ServerC, KeyC), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Equal((ServerC, KeyC), await Llm.TargetAsync(f.Controller.Settings, store)); // KI-Key B war für Server A gedacht
        Assert.Equal(Loc.Instance["Key_State_Held"], vm.LlmKey.StateText);
    }

    /// <summary>Befund 3: Wechsel hin und zurück im veralteten Fenster. Key C kam für Server C und geht nicht an Server A.</summary>
    [AvaloniaFact]
    public async Task Switching_there_and_back_does_not_move_a_key_from_outside_to_the_old_server()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f, store);
        await f.Controller.ApplySettingsAsync(Stt.Saved("custom", ServerC));
        store.Values[SecretNames.Stt] = KeyC;

        Stt.Choose(vm, "openai");
        await vm.Pending;
        Stt.Choose(vm, "custom");
        await vm.Pending;

        Assert.Equal((ServerA, ""), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.False(vm.SttKey.IsSet);
    }

    /// <summary>Assistent: Gelöscht wurde der gespeicherte Key selbst. „Fertig“ löscht ihn, auch wenn danach wieder oder weiter Server A gilt.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_stored_key_deleted_in_the_setup_is_gone_after_the_save(bool addressLocked)
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        f.Controller.Policy = addressLocked ? new PolicySettings { Locked = ["stt.baseUrl"] } : PolicySettings.None;
        var store = Store(KeyA);
        var vm = await Open(f, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.Equal((KeyA, Loc.Instance["Key_DeletedLater"]), (store.Values[SecretNames.Stt], vm.SttKey.Status));
        if (!addressLocked)
        {
            vm.SttBaseUrl = ServerA;
            Assert.False(vm.SttKey.IsSet);
        }

        await vm.Save();

        Assert.Empty(store.Values);
        Assert.Equal((ServerA, ""), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Befund 4 (Assistent): Der neue Key war falsch, die Adresse geht zurück auf Server A. Dessen Key war nie gemeint.</summary>
    [AvaloniaFact]
    public async Task Back_at_the_stored_address_its_key_survives_the_delete_of_the_new_one()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await TypeKey(vm.SttKey, KeyB);
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        vm.SttBaseUrl = ServerA;
        Assert.True(vm.SttKey.IsSet);
        await vm.Save();

        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>
    /// Dasselbe in umgekehrter Reihenfolge: erst die Adresse zurück, dann „Löschen“. Weg ist nur Key B, Key A bleibt in der Ablage.
    /// </summary>
    [AvaloniaFact]
    public async Task Deleting_the_new_key_after_going_back_to_the_stored_address_leaves_its_key()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await TypeKey(vm.SttKey, KeyB);
        vm.SttBaseUrl = ServerA;
        Assert.Equal(Loc.Instance["Key_State_Held"], vm.SttKey.StateText);

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(KeyA, store.Values[SecretNames.Stt]);
        Assert.Equal((Loc.Instance["Key_NewDropped"], Loc.Instance["Key_State_Set"]), (vm.SttKey.Status, vm.SttKey.StateText));
        await vm.Save();
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>„Rückgängig“ legte Key B sofort für Server A ab. Er wartet jetzt wieder wie vor dem „Löschen“.</summary>
    [AvaloniaFact]
    public async Task Undo_makes_the_new_key_wait_again_and_does_not_replace_the_stored_one()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await TypeKey(vm.SttKey, KeyB);
        vm.SttBaseUrl = ServerA;
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        await vm.SttKey.UndoCommand.ExecuteAsync(null);

        Assert.Equal(KeyA, store.Values[SecretNames.Stt]);
        Assert.Equal((Loc.Instance["Key_Restored"], Loc.Instance["Key_State_Held"]), (vm.SttKey.Status, vm.SttKey.StateText));
        vm.SttBaseUrl = ServerB;
        await vm.Save();
        Assert.Equal((ServerB, KeyB), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Ein zweites „Löschen“ meint den gespeicherten Key, denn der steht jetzt im Feld.</summary>
    [AvaloniaFact]
    public async Task Deleting_again_removes_the_stored_key_and_undo_brings_that_one_back()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await TypeKey(vm.SttKey, KeyB);
        vm.SttBaseUrl = ServerA;
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.Empty(store.Values);
        Assert.Equal(Loc.Instance["Key_Deleted"], vm.SttKey.Status);

        await vm.SttKey.UndoCommand.ExecuteAsync(null);
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(f.Controller.Settings, store));
    }
}
