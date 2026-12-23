using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts.Settings;
using static WhisperLoom.App.Tests.Setup.SetupUiTest;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// Kompass 01a27cef, Prüferrunde 1: Anbieter, Adresse, Modell und Key der Erkennung gehören zu einem Server. Nach dem Neuaufbau
/// gilt entweder der Server des Nutzers oder der der IT, nie eine Mischung; was wegfällt, sagt der Assistent.
/// </summary>
public sealed class SetupReloadServerTest
{
    private const string Mine = "https://stt.example.test/v1";
    private const string Firm = "https://stt.firma.test/v1";
    private const string Unrelated = """{"history":{"size":250}}""";

    public SetupReloadServerTest() => Loc.Instance.SetLanguage("de");

    private static WhisperLoomSettings Stored(string url)
    {
        var s = new WhisperLoomSettings();
        (s.Stt.ProviderId, s.Stt.BaseUrl) = (ProviderCatalog.CustomId, url);
        return s;
    }

    private static void Choose(SetupReloadRig rig, string provider)
    {
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.Settings.SttProvider = rig.Vm.Settings.SttProviders.Single(p => p.Value == provider);
        Dispatcher.UIThread.RunJobs();
    }

    private static void TypeKey(SetupReloadRig rig, string key)
    {
        rig.Vm.Settings.SttKey.ReplaceCommand.Execute(null);
        rig.Vm.Settings.SttKey.NewValue = key;
    }

    private static bool NoteShown(Window window) => Shown(Named<Design.HintRow>(window, "ReloadHint"));

    [AvaloniaFact]
    public async Task An_address_the_user_never_touched_gives_way_to_the_new_one_of_the_it()
    {
        using var rig = new SetupReloadRig(Stored(Mine));
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.ServerModel = "mein-modell";

        await rig.ProvisionAsync("""{"stt":{"baseUrl":"https://stt.firma.test/v1"}}""");
        var saved = await rig.FinishAsync();

        Assert.Equal((ProviderCatalog.CustomId, Firm, "mein-modell"), (saved.Stt.ProviderId, saved.Stt.BaseUrl, saved.Stt.Model));
    }

    [AvaloniaFact]
    public async Task A_model_typed_for_the_old_provider_goes_with_it_and_the_wizard_says_so()
    {
        using var rig = new SetupReloadRig(Stored(Mine));
        var window = Show(rig.Vm);
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.ServerModel = "mein-modell";

        await rig.ProvisionAsync("""{"stt":{"providerId":"groq","baseUrl":""}}""");

        Assert.True(NoteShown(window));
        var saved = await rig.FinishAsync();
        Assert.Equal(("groq", "", ""), (saved.Stt.ProviderId, saved.Stt.BaseUrl, saved.Stt.Model));
    }

    [AvaloniaFact]
    public async Task Own_server_chosen_without_an_address_takes_the_one_of_the_it()
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId);

        await rig.ProvisionAsync("""{"stt":{"providerId":"custom","baseUrl":"https://stt.firma.test/v1","model":"firma"}}""");

        Assert.Equal((Firm, "firma"), (rig.Vm.ServerUrl, rig.Vm.ServerModel));
    }

    [AvaloniaTheory]
    [InlineData("""{"stt":{"providerId":"custom","baseUrl":"https://stt.firma.test/v1"},"policy":{"lockSettings":true}}""", "")]
    [InlineData("""{"stt":{"baseUrl":"https://stt.firma.test/v1"}}""", Mine)]
    public async Task A_key_typed_for_one_server_does_not_stay_for_another_and_the_wizard_says_so(string json, string stored)
    {
        using var rig = new SetupReloadRig(stored.Length > 0 ? Stored(stored) : null);
        var window = Show(rig.Vm);
        Choose(rig, ProviderCatalog.CustomId);
        if (stored.Length == 0)
        {
            rig.Vm.ServerUrl = Mine;
        }
        TypeKey(rig, "test-key-not-real-2");

        await rig.ProvisionAsync(json);

        Assert.Equal(Firm, rig.Vm.Settings.SttBaseUrl);
        Assert.Equal("", rig.Vm.Settings.SttKey.NewValue);
        Assert.True(NoteShown(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Dropped_input_is_reported_until_the_next_step_and_only_then()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        Choose(rig, "groq");
        TypeKey(rig, "test-key-not-real-3");
        await rig.ProvisionAsync(Unrelated);
        Assert.False(NoteShown(window)); // nichts weggefallen

        await rig.ProvisionAsync("""{"stt":{"providerId":"openai"},"policy":{"lockSettings":["stt.providerId"]}}""");

        Assert.True(NoteShown(window));
        rig.Vm.Next();
        Dispatcher.UIThread.RunJobs();
        Assert.False(NoteShown(window));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_provider_no_longer_allowed_does_not_block_finish_when_its_step_is_gone(bool later)
    {
        using var rig = new SetupReloadRig();
        rig.Vm.Settings.Microphone = rig.Vm.Settings.Microphones.Single(m => m.Value == "USB-Mikrofon");
        Choose(rig, "groq");

        await rig.ProvisionAsync("""
            {"engine":"offline","offline":{"model":"small"},"policy":{"lockSettings":true,"allowedProviders":["openai"]}}
            """);
        Assert.DoesNotContain(SetupStep.Recognition, rig.Vm.Steps);
        await (later ? rig.Vm.LaterCommand : rig.Vm.FinishCommand).ExecuteAsync(null);

        Assert.Equal(("", 1), (rig.Vm.Status, rig.Closed));
        var saved = rig.Store.Load();
        Assert.Equal(("openai", "USB-Mikrofon"), (saved.Stt.ProviderId, Services.SettingsStore.Desktop(saved).Microphone));
    }

    [AvaloniaTheory]
    [InlineData("stt.baseUrl")]
    [InlineData("stt.model")]
    public async Task A_locked_address_or_model_is_not_mixed_with_the_chosen_provider(string locked)
    {
        using var rig = new SetupReloadRig();
        Choose(rig, "groq");
        TypeKey(rig, "test-key-not-real-4");

        await rig.ProvisionAsync("{\"stt\":{\"providerId\":\"custom\",\"baseUrl\":\"" + Firm + "\",\"model\":\"firma\"},\"policy\":{\"lockSettings\":[\"" + locked + "\"]}}");

        Assert.Equal("", rig.Vm.Settings.SttKey.NewValue);
        var saved = await rig.FinishAsync();
        Assert.Equal((ProviderCatalog.CustomId, Firm, "firma"), (saved.Stt.ProviderId, saved.Stt.BaseUrl, saved.Stt.Model));
    }

    [AvaloniaFact]
    public async Task A_typed_address_stays_when_the_it_locks_the_same_provider()
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId);
        rig.Vm.ServerUrl = Mine;
        TypeKey(rig, "test-key-not-real-5");

        await rig.ProvisionAsync("""{"stt":{"providerId":"custom"},"policy":{"lockSettings":true}}""");

        Assert.Equal((Mine, "test-key-not-real-5"), (rig.Vm.ServerUrl, rig.Vm.Settings.SttKey.NewValue));
        Assert.Equal(Mine, (await rig.FinishAsync()).Stt.BaseUrl);
    }

    [AvaloniaFact]
    public async Task Typing_a_key_goes_on_after_the_rebuild()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.Settings.SttKey.ReplaceCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        ModesUiKit.Type(window, ModesUiKit.Named<TextBox>(window, "NewKeyBox"), "test-key-");

        await rig.ProvisionAsync(Unrelated);
        ModesUiKit.Settle(window);
        Avalonia.Headless.HeadlessWindowExtensions.KeyTextInput(window, "not-real-6");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("test-key-not-real-6", rig.Vm.Settings.SttKey.NewValue); // das Feld ist maskiert: ein fehlender Anfang fiele nicht auf
        window.Close();
    }

    [AvaloniaFact]
    public async Task Replacing_a_valid_address_goes_on_after_the_rebuild()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        Choose(rig, ProviderCatalog.CustomId);
        rig.Vm.ServerUrl = "https://alt.example.test/v1";
        Dispatcher.UIThread.RunJobs();
        var box = Named<TextBox>(window, "ServerUrlBox");
        ModesUiKit.Type(window, box, "https:");

        await rig.ProvisionAsync(Unrelated);
        ModesUiKit.Settle(window);
        Avalonia.Headless.HeadlessWindowExtensions.KeyTextInput(window, "//stt.example.test/v1");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Mine, box.Text); // sonst: „https://stt.example.test/v1//alt.example.test/v1“, und das gilt als gültig
        Assert.Equal(Mine, (await rig.FinishAsync(box)).Stt.BaseUrl);
    }

    [AvaloniaFact]
    public async Task The_error_of_an_invalid_address_stays_after_the_field_was_left()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        Choose(rig, ProviderCatalog.CustomId);
        rig.Vm.ServerUrl = Mine;
        ModesUiKit.Type(window, Named<TextBox>(window, "ServerUrlBox"), "mein server:8000");
        Named<TextBox>(window, "ServerModelBox").Focus(); // verlassen: Fehler „… Nicht gespeichert.“, das Feld zeigt wieder die geltende Adresse

        await rig.ProvisionAsync(Unrelated);

        Assert.Equal(Loc.Instance["Validation_Url"], rig.Vm.ServerError);
        rig.Vm.Next();
        Assert.Equal(SetupStep.Recognition, rig.Vm.Current);
        window.Close();
    }
}
