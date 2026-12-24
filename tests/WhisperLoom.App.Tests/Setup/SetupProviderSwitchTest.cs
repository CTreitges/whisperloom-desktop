using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Settings;
using static WhisperLoom.App.Tests.Setup.SetupUiTest;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// WL-SCHLUESSELZIEL, Einrichtungs-Assistent: Er speichert Anbieter und Adresse erst am Ende, der Key landete aber sofort in der
/// Ablage. Nach einem Wechsel, nach „Überspringen“ und nach „Fertig“ gehen Diktate und Key nur an den angezeigten Anbieter.
/// </summary>
public sealed class SetupProviderSwitchTest
{
    private const string ServerKey = "test-key-not-real-211";
    private const string CloudKey = "test-key-not-real-212";
    private const string Server = "https://stt.example.test/v1";
    private const string OpenAi = "https://api.openai.com/v1";

    private static SetupFixture Fixture(WhisperLoomSettings? settings = null, PolicySettings? policy = null, KeyRecordingChecker? checker = null)
    {
        Loc.Instance.SetLanguage("de");
        return new SetupFixture(settings: settings, policy: policy, checker: checker);
    }

    private static WhisperLoomSettings Saved(string providerId, string url)
    {
        var s = new WhisperLoomSettings();
        (s.Stt.ProviderId, s.Stt.BaseUrl) = (providerId, url);
        return s;
    }

    private static void Choose(SetupFixture s, string providerId) =>
        s.Settings.SttProvider = s.Settings.SttProviders.Single(p => p.Value == providerId);

    private static async Task TypeKey(SetupFixture s, string key)
    {
        s.Settings.SttKey.ReplaceCommand.Execute(null);
        s.Settings.SttKey.NewValue = key;
        await s.Settings.SttKey.SaveKeyCommand.ExecuteAsync(null);
    }

    private static void ToEnd(SetupFixture s)
    {
        while (s.Vm.Current != SetupStep.Done)
        {
            var before = s.Vm.Current;
            s.Vm.Next();
            Assert.NotEqual(before, s.Vm.Current);
        }
    }

    /// <summary>Ziel der Erkennung mit dem gespeicherten Stand, aufgelöst wie beim Diktat.</summary>
    private static async Task<(string Url, string Key)> Target(SetupFixture s)
    {
        var saved = s.F.Controller.Settings;
        var access = SettingsAccess.Stt(saved, await SettingsAccess.KeysAsync(s.Secrets, CancellationToken.None, saved));
        return (access.BaseUrl, access.ApiKey);
    }

    [AvaloniaFact]
    public async Task Own_server_then_openai_sends_nothing_to_the_own_server()
    {
        using var s = Fixture();
        Choose(s, ProviderCatalog.CustomId);
        s.Vm.ServerUrl = Server;
        s.Vm.ServerModel = "Systran/faster-whisper-small";
        await TypeKey(s, ServerKey);

        Choose(s, "openai");
        await TypeKey(s, CloudKey);
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal("", s.Vm.Status);
        Assert.Equal(1, s.Closed);
        Assert.Equal((OpenAi, CloudKey), await Target(s));
        Assert.Equal("", s.F.Store.Load().Stt.BaseUrl);
        Assert.Equal("", s.F.Store.Load().Stt.Model); // das Modellfeld ist bei OpenAI nicht zu sehen
    }

    /// <summary>
    /// „Auf Firmenvorgabe zurücksetzen“ im Assistenten: Er zeigte weiter den alten Anbieter, und „Fertig“ schrieb ihn samt Key zurück.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)] // dazu eine getippte, noch nicht gespeicherte Adresse
    public async Task A_provider_reset_to_the_company_default_stays_after_finish(bool typed)
    {
        var policy = new PolicySettings
        {
            Defaults = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["stt.providerId"] = System.Text.Json.JsonSerializer.SerializeToElement("openai"),
            },
        };
        using var s = Fixture(Saved(ProviderCatalog.CustomId, Server), policy);
        s.Secrets.Values[SecretNames.Stt] = ServerKey;
        if (typed)
        {
            s.Vm.ServerUrl = "https://neu.example.test/v1";
        }

        var removed = Loc.Instance["Key_ResetRemoved"]; // vorher: Der Neuaufbau stellt auf die Sprache des Systems
        await s.Vm.Managed.ResetToDefaultAsync("stt.providerId");

        Assert.Equal((removed, false), (s.Vm.Status, s.Vm.InputDropped));
        Assert.Equal("openai", s.Vm.Settings.SttProvider.Value);
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal(("", 1), (s.Vm.Status, s.Closed));
        Assert.Equal((OpenAi, ""), await Target(s));
    }

    /// <summary>
    /// Das Modell des eigenen Servers bliebe sonst gespeichert, ohne dass der Assistent es bei OpenAI zeigt. Ein festes bleibt, eine
    /// Vorgabe der Firma gilt.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false, null, "")]
    [InlineData(false, "gpt-transcribe", "gpt-transcribe")]
    [InlineData(true, null, "Systran/faster-whisper-small")]
    public async Task A_provider_reset_takes_the_model_of_the_own_server_along(bool locked, string? company, string expected)
    {
        var defaults = new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["stt.providerId"] = System.Text.Json.JsonSerializer.SerializeToElement("openai"),
        };
        if (company is not null)
        {
            defaults["stt.model"] = System.Text.Json.JsonSerializer.SerializeToElement(company);
        }
        var settings = Saved(ProviderCatalog.CustomId, Server);
        settings.Stt.Model = "Systran/faster-whisper-small";
        using var s = Fixture(settings, new PolicySettings { Locked = locked ? ["stt.model"] : [], Defaults = defaults });

        await s.Vm.Managed.ResetToDefaultAsync("stt.providerId");
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal(("openai", expected), (s.F.Controller.Settings.Stt.ProviderId, s.F.Controller.Settings.Stt.Model));
    }

    [AvaloniaFact]
    public async Task The_key_of_a_dropped_server_does_not_reach_openai()
    {
        using var s = Fixture();
        Choose(s, ProviderCatalog.CustomId);
        s.Vm.ServerUrl = Server;
        await TypeKey(s, ServerKey);

        Choose(s, "openai");
        Assert.False(s.Settings.SttKey.IsSet);
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal((OpenAi, ""), await Target(s));
        Assert.DoesNotContain(ServerKey, s.Secrets.Values.Values);
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData(CloudKey)]
    public async Task Skipping_leaves_the_stored_key_and_provider_as_they_were(string? before)
    {
        using var s = Fixture();
        if (before is not null)
        {
            s.Secrets.Values[SecretNames.Stt] = before;
        }
        Choose(s, ProviderCatalog.CustomId);
        s.Vm.ServerUrl = Server;
        await TypeKey(s, ServerKey);

        s.Vm.Skip();

        Assert.Equal((OpenAi, before ?? ""), await Target(s));
    }

    /// <summary>Gleicher Anbieter, aber eine andere, verworfene Adresse: der Key war für den neuen Server.</summary>
    [AvaloniaFact]
    public async Task Skipping_a_new_address_does_not_send_its_key_to_the_old_one()
    {
        using var s = Fixture(Saved("custom", Server));
        s.Secrets.Values[SecretNames.Stt] = ServerKey;
        s.Vm.ServerUrl = "https://neu.example.test/v1";
        await TypeKey(s, CloudKey);

        s.Vm.Skip();

        Assert.Equal((Server, ServerKey), await Target(s));
    }

    /// <summary>
    /// FIX-KEYSLOT: Nach einer Adressänderung löscht der Assistent erst beim Speichern. Das steht auch so da; nach „Überspringen“
    /// ist der Key noch da, nach „Fertig“ ist er weg.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("de", true, false)]
    [InlineData("en", true, false)]
    [InlineData("de", false, false)]
    [InlineData("de", true, true)]
    [InlineData("de", false, true)]
    public async Task Deleting_waits_for_finish_and_says_so(string language, bool skip, bool newKeyTyped)
    {
        using var s = Fixture(Saved("custom", Server));
        Loc.Instance.SetLanguage(language);
        s.Secrets.Values[SecretNames.Stt] = ServerKey;
        await s.Settings.LoadKeysAsync();
        s.Vm.ServerUrl = "https://neu.example.test/v1";
        if (newKeyTyped)
        {
            await TypeKey(s, CloudKey);
        }

        await s.Settings.SttKey.DeleteCommand.ExecuteAsync(null);

        Assert.Equal((Server, ServerKey), await Target(s));
        Assert.Equal(Loc.Instance["Key_DeletedLater"], s.Settings.SttKey.Status);
        Assert.Contains(Loc.Instance["Setup_Finish"], s.Settings.SttKey.Status, StringComparison.Ordinal);
        Assert.Equal(Loc.Instance["Key_State_NotHere"], s.Settings.SttKey.StateText);
        if (skip)
        {
            s.Vm.Skip();
            Assert.Equal((Server, ServerKey), await Target(s));
            return;
        }
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal(1, s.Closed);
        Assert.Equal(("https://neu.example.test/v1", ""), await Target(s));
        Assert.Empty(s.Secrets.Values);
    }

    /// <summary>Zugesagt ist: Der Key geht erst mit „Fertig“. Das Zurücksetzen einer anderen Zeile speichert vorher.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Resetting_another_row_does_not_carry_out_a_pending_deletion(bool skip)
    {
        var policy = new PolicySettings
        {
            Defaults = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["language"] = System.Text.Json.JsonSerializer.SerializeToElement("fr"),
            },
        };
        using var s = Fixture(Saved(ProviderCatalog.CustomId, Server), policy);
        s.Secrets.Values[SecretNames.Stt] = ServerKey;
        await s.Settings.LoadKeysAsync();
        s.Vm.ServerUrl = "https://neu.example.test/v1";
        await s.Settings.SttKey.DeleteCommand.ExecuteAsync(null);

        await s.Vm.Managed.ResetToDefaultAsync("language");

        Assert.Equal(("fr", ""), (s.F.Controller.Settings.Language, s.Vm.Status)); // nicht „Key … gelöscht“
        Assert.Equal((Server, ServerKey), await Target(s));
        Assert.True(s.Settings.SttKey.Slot.IsDeletePending);
        if (skip)
        {
            s.Vm.Skip();
            Assert.Equal((Server, ServerKey), await Target(s));
            return;
        }
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal(("https://neu.example.test/v1", ""), await Target(s));
        Assert.Empty(s.Secrets.Values);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Finish_and_later_save_the_new_server_with_its_key(bool later)
    {
        using var s = Fixture();
        s.Secrets.Values[SecretNames.Stt] = CloudKey;
        await s.Settings.LoadKeysAsync();
        Choose(s, ProviderCatalog.CustomId);
        s.Vm.ServerUrl = Server;
        await TypeKey(s, ServerKey);
        Assert.True(s.Settings.SttKey.IsSet);

        ToEnd(s);
        await (later ? s.Vm.LaterCommand : s.Vm.FinishCommand).ExecuteAsync(null);

        Assert.Equal((Server, ServerKey), await Target(s));
    }

    [AvaloniaFact]
    public async Task Checking_the_own_server_never_sends_the_stored_key_of_another_provider()
    {
        var checker = new KeyRecordingChecker();
        using var s = Fixture(checker: checker);
        s.Secrets.Values[SecretNames.Stt] = CloudKey;
        await s.Settings.LoadKeysAsync();
        Choose(s, ProviderCatalog.CustomId);
        s.Vm.ServerUrl = Server;

        await s.Settings.SttKey.CheckCommand.ExecuteAsync(null);
        Assert.Equal(("custom", Server, null), checker.Last);

        await TypeKey(s, ServerKey);
        await s.Settings.SttKey.CheckCommand.ExecuteAsync(null);
        Assert.Equal(("custom", Server, ServerKey), checker.Last);
    }

    [AvaloniaFact]
    public async Task Switching_back_to_the_own_server_brings_address_model_and_key_back_together()
    {
        using var s = Fixture();
        var window = Show(s.Vm);
        while (s.Vm.Current != SetupStep.Recognition)
        {
            s.Vm.Next();
        }
        Choose(s, ProviderCatalog.CustomId);
        s.Vm.ServerUrl = Server;
        s.Vm.ServerModel = "Systran/faster-whisper-small";
        await TypeKey(s, ServerKey);
        Choose(s, "openai");
        await TypeKey(s, CloudKey);

        Choose(s, ProviderCatalog.CustomId);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Server, Named<TextBox>(window, "ServerUrlBox").Text);
        Assert.Equal("Systran/faster-whisper-small", Named<TextBox>(window, "ServerModelBox").Text);
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal((Server, ServerKey), await Target(s));
        window.Close();
    }

    /// <summary>R18b: Mit Freigabeliste scheiterte „Fertig“ an der unsichtbaren alten Adresse.</summary>
    [AvaloniaFact]
    public async Task With_an_allow_list_finish_does_not_fail_on_a_hidden_address()
    {
        using var s = Fixture(policy: new PolicySettings { AllowedProviders = ["openai", "custom"] });
        Choose(s, ProviderCatalog.CustomId);
        s.Vm.ServerUrl = Server;
        Choose(s, "openai");
        ToEnd(s);

        await s.Vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal("", s.Vm.Status);
        Assert.Equal(1, s.Closed);
        Assert.Equal((OpenAi, ""), await Target(s));
    }

    /// <summary>Von IT gesperrte Adresse (Firmen-Proxy): zu sehen, aber nicht zu ändern; der Key des Nutzers wird gespeichert.</summary>
    [AvaloniaFact]
    public async Task An_address_locked_by_it_is_shown_read_only_and_the_key_is_kept()
    {
        using var s = Fixture(Saved("openai", Server), new PolicySettings { Locked = ["stt.baseUrl"] });
        var window = Show(s.Vm);
        while (s.Vm.Current != SetupStep.Recognition)
        {
            s.Vm.Next();
        }
        Dispatcher.UIThread.RunJobs();
        var box = Named<TextBox>(window, "ServerUrlBox");
        Assert.Equal(Server, box.Text);
        Assert.False(box.IsEffectivelyEnabled);

        await TypeKey(s, CloudKey);
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal((Server, CloudKey), await Target(s));
        window.Close();
    }

    /// <summary>Gespeicherte eigene Adresse bei einem festen Anbieter: Absicht oder Altlast? Zeigen, nicht umschreiben.</summary>
    [AvaloniaFact]
    public async Task A_saved_address_of_a_fixed_provider_is_shown_and_kept_until_the_user_clears_it()
    {
        using var s = Fixture(Saved("openai", Server));
        Assert.True(s.Vm.ShowServer);
        Assert.Equal(Server, s.Vm.ServerUrl);
        ToEnd(s);
        await s.Vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal((Server, ""), await Target(s));

        using var cleared = Fixture(Saved("openai", Server));
        cleared.Vm.ServerUrl = "";
        Assert.False(cleared.Vm.ShowServer);
        ToEnd(cleared);
        await cleared.Vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal((OpenAi, ""), await Target(cleared));
    }
}
