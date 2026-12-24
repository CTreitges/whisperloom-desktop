using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// WL-SCHLUESSELZIEL, Prüferrunde 2: „Eigener Server“ kann bei zwei Zugängen zwei Server heißen. Ein Key bleibt bei dem Server, für
/// den er eingegeben wurde, auch auf dem Umweg über „wie Erkennung“, nach „Löschen“ und wenn sich außen etwas ändert.
/// </summary>
public sealed class ProviderSameServerTest
{
    private const string KeyA = "test-key-not-real-241";
    private const string KeyB = "test-key-not-real-242";
    private const string ServerA = "https://a.example.test/v1";
    private const string ServerB = "https://b.example.test/v1";

    private static readonly AccessSlot Stt = new(SecretNames.Stt);
    private static readonly AccessSlot Llm = new(SecretNames.Llm);

    private static SettingsViewModel Open(ControllerFixture f, ISecretStore store, bool autoSave = true, IAccessChecker? checker = null)
    {
        Loc.Instance.SetLanguage("de");
        return new SettingsViewModel(f.Controller, store, checker ?? new FakeAccessChecker()) { AutoSave = autoSave };
    }

    private static Task TypeKey(KeyFieldViewModel field, string key)
    {
        field.ReplaceCommand.Execute(null);
        field.NewValue = key;
        return field.SaveKeyCommand.ExecuteAsync(null);
    }

    private static WhisperLoomSettings TwoServers(string providerId = "custom")
    {
        var s = new WhisperLoomSettings();
        (s.Stt.ProviderId, s.Stt.BaseUrl) = (providerId, ServerA);
        (s.Llm.ProviderId, s.Llm.BaseUrl) = (providerId, ServerB);
        return s;
    }

    private static MemorySecretStore TwoKeys() => new() { Values = { [SecretNames.Stt] = KeyA, [SecretNames.Llm] = KeyB } };

    /// <summary>N1: KI von Server B auf „wie Erkennung“ und in einem neuen Fenster zurück: Key B ging an Server A.</summary>
    [AvaloniaTheory]
    [InlineData("custom")]
    [InlineData("openai")]
    public async Task The_detour_over_same_as_recognition_does_not_move_the_key(string providerId)
    {
        using var f = new ControllerFixture(TwoServers(providerId));
        var store = TwoKeys();
        var checker = new KeyRecordingChecker();
        var vm = Open(f, store, checker: checker);
        await vm.LoadKeysAsync();

        Llm.Choose(vm, LlmSettings.Same);
        await vm.Pending;
        Assert.False(store.Values.ContainsKey(SecretNames.Llm));
        await vm.LlmKey.CheckCommand.ExecuteAsync(null);
        Assert.Equal((providerId, ServerA, null), checker.Last); // „Verbindung testen“ schickt Key B nicht an A

        Llm.Choose(vm, providerId); // gleiches Fenster: Adresse und Key kommen zusammen zurück
        await vm.Pending;
        Assert.Equal((ServerB, KeyB), await Llm.TargetAsync(f.Controller.Settings, store));

        Llm.Choose(vm, LlmSettings.Same);
        await vm.Pending;
        var later = Open(f, store);
        Llm.Choose(later, providerId);
        await later.Pending;
        Assert.DoesNotContain(KeyB, store.Values.Values);
        Assert.Equal((ServerA, KeyA), await Llm.TargetAsync(f.Controller.Settings, store)); // erbt Adresse und Key der Erkennung
    }

    /// <summary>R50: Ein Key, der unter „wie Erkennung“ eingegeben wurde, geht nicht an den eigenen Server der KI.</summary>
    [AvaloniaFact]
    public async Task A_key_entered_under_same_as_recognition_stays_there()
    {
        using var f = new ControllerFixture(TwoServers());
        var store = TwoKeys();
        var vm = Open(f, store);
        await vm.LoadKeysAsync();
        Llm.Choose(vm, LlmSettings.Same);
        await vm.Pending;
        await TypeKey(vm.LlmKey, "test-key-not-real-243");

        Llm.Choose(vm, "custom");
        await vm.Pending;

        Assert.Equal((ServerB, KeyB), await Llm.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>N2: Adresse B, Key B, „Löschen“, „Fertig“: Danach ging der alte Key A an B.</summary>
    [AvaloniaFact]
    public async Task Deleting_before_the_save_leaves_the_new_address_without_a_key()
    {
        using var f = new ControllerFixture(TwoServers());
        var store = TwoKeys();
        var checker = new KeyRecordingChecker();
        var vm = Open(f, store, autoSave: false, checker);
        await vm.LoadKeysAsync();
        vm.SttBaseUrl = "https://neu.example.test/v1";
        await TypeKey(vm.SttKey, "test-key-not-real-244");

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.False(vm.SttKey.IsSet);
        await vm.SttKey.CheckCommand.ExecuteAsync(null);
        Assert.Equal(("custom", "https://neu.example.test/v1", null), checker.Last);
        Assert.Equal(KeyA, store.Values[SecretNames.Stt]); // verworfen: alles wie vorher

        await vm.Save();
        Assert.Equal(("https://neu.example.test/v1", ""), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>N4: Beim selben Anbieter und Server geht der Key der Erkennung mit (wie Android). Dann muss die Seite es sagen.</summary>
    [AvaloniaFact]
    public async Task An_inherited_key_is_named()
    {
        const string otherPath = "https://a.example.test/llm/v1";
        var s = TwoServers("openai");
        s.Llm.BaseUrl = otherPath;
        using var f = new ControllerFixture(s);
        var store = new MemorySecretStore { Values = { [SecretNames.Stt] = KeyA } };
        var vm = Open(f, store);
        Assert.Equal("", vm.LlmAddressHint);
        var raised = 0;
        vm.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(SettingsViewModel.LlmAddressHint) ? 1 : 0;

        await vm.LoadKeysAsync();
        Assert.Equal((otherPath, KeyA), await Llm.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(Loc.Instance["Key_Inherited"], vm.LlmAddressHint);
        Assert.True(raised > 0);

        await TypeKey(vm.LlmKey, KeyB);
        Assert.Equal("", vm.LlmAddressHint);
    }

    /// <summary>Fremde Adresse bei einem festen Anbieter: Der Key der Erkennung bleibt bei seinem Server, die Seite sagt, dass hier einer fehlt.</summary>
    [AvaloniaTheory]
    [InlineData(ServerB, false, "Für https://b.example.test ist kein Key gespeichert. Braucht dieser Server einen, gib hier seinen Key ein, keinen anderen.")]
    [InlineData("https://api.openai.com@b.example.test/v1", false,
        "Für https://b.example.test ist kein Key gespeichert. Braucht dieser Server einen, gib hier seinen Key ein, keinen anderen.")]
    [InlineData(ServerB, true, "")] // von der IT gesperrt: Hier lässt sich keiner eingeben
    public async Task A_fixed_provider_at_another_address_inherits_no_key(string address, bool locked, string hint)
    {
        var s = TwoServers("openai");
        s.Llm.BaseUrl = address;
        using var f = new ControllerFixture(s);
        f.Controller.Policy = locked ? new PolicySettings { Locked = ["secrets.llm"] } : f.Controller.Policy;
        var store = new MemorySecretStore { Values = { [SecretNames.Stt] = KeyA } };
        var vm = Open(f, store);

        await vm.LoadKeysAsync();

        Assert.Equal((address, ""), await Llm.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(hint, vm.LlmAddressHint);

        if (!locked)
        {
            await TypeKey(vm.LlmKey, KeyB);
            Assert.Equal("", vm.LlmAddressHint);
        }
    }

    /// <summary>N7: Von außen kam eine Adresse, die das offene Fenster nicht zeigt. Der Wechsel speichert Anbieter und Adresse zusammen.</summary>
    [AvaloniaFact]
    public async Task A_switch_in_an_open_window_overwrites_an_address_that_came_from_outside()
    {
        using var f = new ControllerFixture(); // OpenAI ohne eigene Adresse
        var store = new MemorySecretStore();
        var vm = Open(f, store);
        await f.Controller.ApplySettingsAsync(TwoServers());

        Stt.Choose(vm, "groq");
        await vm.Pending;
        await TypeKey(vm.SttKey, KeyB);

        Assert.Equal(("https://api.groq.com/openai/v1", KeyB), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>R39: Die gespeicherte Adresse ändert sich, während der Assistent offen ist. Es gilt, was er zeigt, samt Key.</summary>
    [AvaloniaFact]
    public async Task A_waiting_key_is_saved_with_the_target_it_was_entered_for()
    {
        using var f = new ControllerFixture(TwoServers());
        var store = new MemorySecretStore();
        var vm = Open(f, store, autoSave: false);
        var changed = TwoServers();
        changed.Stt.BaseUrl = "https://aussen.example.test/v1";
        await f.Controller.ApplySettingsAsync(changed);
        await TypeKey(vm.SttKey, KeyB); // das Fenster zeigt noch Server A

        await vm.Save();

        Assert.Equal((ServerA, KeyB), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(Loc.Instance["Settings_Saved"], vm.SaveStatus);
    }

    /// <summary>
    /// Die IT hat die Adresse schon vor dem Öffnen gesperrt: Es gilt ihre. Der Key geht nicht dorthin, und „Fertig“ sagt es. Kommt die
    /// Sperre erst bei offenem Assistenten, prüft „Fertig“ noch mit der alten Richtlinie (Befund 5, hier nicht geprüft).
    /// </summary>
    [AvaloniaFact]
    public async Task A_key_for_an_address_already_locked_by_it_is_reported_instead_of_lost()
    {
        using var f = new ControllerFixture(TwoServers());
        f.Controller.Policy = new PolicySettings { Locked = ["stt.baseUrl"] };
        var store = new MemorySecretStore();
        var vm = Open(f, store, autoSave: false);
        vm.SttBaseUrl = "https://neu.example.test/v1";
        await TypeKey(vm.SttKey, KeyB);

        await vm.Save();

        Assert.Equal((ServerA, ""), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(Loc.Instance["Key_NotSaved"], vm.SaveStatus);
    }
}
