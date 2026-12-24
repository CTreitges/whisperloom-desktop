using System.Reflection;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// Kompass 01a27cef: Die IT ändert per Befehl (<c>provision</c>) Einstellungen oder Sperren, während der Einrichtungs-Assistent
/// offen ist. Er baut sich nach dem <c>reload</c> neu auf: „Fertig“ schreibt keinen gesperrten Pfad und keine alte Liste.
/// Was mit ungespeicherten Eingaben passiert, prüft <see cref="SetupReloadInputTest"/>.
/// </summary>
public sealed class SetupReloadTest
{
    /// <summary>Sprache und Modus kommen von der IT und sind Fest.</summary>
    private const string Locked = """
        {"language":"fr","refine":{"stage":"beautify"},"policy":{"lockSettings":true}}
        """;

    public SetupReloadTest() => Loc.Instance.SetLanguage("de");

    /// <summary>Im Assistenten schon gewählt, bevor die IT dieselben Felder festlegt.</summary>
    private static void ChooseLanguageAndStage(SetupViewModel vm)
    {
        vm.Settings.Language = vm.Settings.Languages.Single(l => l.Value == "en");
        vm.Settings.Stage = vm.Settings.Stages.Single(m => m.Value == "summarize");
    }

    [AvaloniaFact]
    public async Task Provision_with_locks_during_setup_the_wizard_knows_the_new_policy()
    {
        using var rig = new SetupReloadRig();
        Assert.False(rig.Vm.Settings.HasPolicy);

        await rig.ProvisionAsync(Locked);

        Assert.Same(rig.Host.Controller.Policy, rig.Vm.Settings.Policy);
        Assert.DoesNotContain(SetupStep.Stage, rig.Vm.Steps); // Fest: Schritt entfällt, der Hinweis nennt ihn
        Assert.Contains(Loc.Instance["Setup_Short_Stage"], rig.Vm.SkippedStepsText, StringComparison.Ordinal);
        Assert.Equal(ManagedState.Fixed, rig.Vm.Managed.Source.StateOf("language"));
    }

    [AvaloniaFact]
    public async Task Provision_with_locks_during_setup_finish_changes_no_locked_value()
    {
        using var rig = new SetupReloadRig();
        ChooseLanguageAndStage(rig.Vm);

        await rig.ProvisionAsync(Locked);
        var saved = await rig.FinishAsync();

        Assert.Equal(("fr", "beautify"), (saved.Language, saved.Refine.Stage));
        Assert.Equal(("fr", "beautify"), (rig.Live.Language, rig.Live.Refine.Stage));
    }

    [AvaloniaFact]
    public async Task Resume_later_after_a_provision_changes_no_locked_value()
    {
        using var rig = new SetupReloadRig();
        ChooseLanguageAndStage(rig.Vm);

        await rig.ProvisionAsync(Locked);
        await rig.Vm.LaterCommand.ExecuteAsync(null);

        Assert.Equal(1, rig.Closed);
        var saved = rig.Store.Load();
        Assert.Equal(("fr", "beautify"), (saved.Language, saved.Refine.Stage));
    }

    [AvaloniaFact]
    public async Task Finish_before_the_queued_rebuild_ran_changes_no_locked_value()
    {
        // Der Neuaufbau wartet noch im Dispatcher: gespeichert wird gegen die Richtlinie der App, nicht gegen die der Arbeitskopie.
        using var rig = new SetupReloadRig();
        ChooseLanguageAndStage(rig.Vm);

        await rig.QueueAsync("provision", Locked);
        var saved = await rig.FinishAsync();

        Assert.Equal(("fr", "beautify"), (saved.Language, saved.Refine.Stage));
    }

    [AvaloniaFact]
    public async Task Removing_an_own_model_after_a_provision_keeps_the_provisioned_list()
    {
        // offline.customModels ist die einzige Liste, die der Assistent schreibt („Entfernen“ in der Modell-Liste, Weg „Lokal“).
        using var rig = new SetupReloadRig(ModelLists.With("alt", "bleibt"));

        await rig.ProvisionAsync(ModelLists.Json("alt", "bleibt", "firma"));
        ModelLists.Remove(rig.Vm, "alt");
        var saved = await rig.FinishAsync();

        Assert.Equal(["bleibt", "firma"], saved.Offline.CustomModels.Select(m => m.Name)); // „firma“ ging verloren
    }

    [AvaloniaFact]
    public async Task A_model_removed_by_a_provision_does_not_come_back()
    {
        using var rig = new SetupReloadRig(ModelLists.With("alt", "bleibt", "weg"));

        await rig.ProvisionAsync(ModelLists.Json("alt", "bleibt"));
        ModelLists.Remove(rig.Vm, "alt");
        var saved = await rig.FinishAsync();

        Assert.Equal(["bleibt"], saved.Offline.CustomModels.Select(m => m.Name)); // „weg“ kam zurück
    }

    [AvaloniaFact]
    public async Task A_step_that_becomes_locked_moves_on_to_the_next_open_step()
    {
        using var rig = new SetupReloadRig();
        var window = SetupUiTest.Show(rig.Vm);
        rig.GoTo(SetupStep.Stage);

        await rig.ProvisionAsync(Locked);

        Assert.Equal(SetupStep.Hotkey, rig.Vm.Current);
        Assert.True(SetupUiTest.Shown(SetupUiTest.Named<Avalonia.Controls.Control>(window, "HotkeyPanel")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_company_policy_that_arrives_after_the_command_is_known_too()
    {
        // provision mit Firmencode bzw. join: Nach dem reload holt die App die Richtlinie erst vom Firmen-Server (AppHost.ReloadAsync
        // → ManagementService.SyncAsync); dieser Weg meldet kein zweites reload.
        using var rig = new ManagementRig(uiThread: true);
        rig.Server.AutoApprove = true;
        rig.Server.Settings["language"] = "fr";
        rig.Server.Levels["language"] = "fixed";
        var settings = new SettingsViewModel(rig.F.Controller, rig.Secrets, new FakeAccessChecker()) { Company = rig.Service };
        var vm = new SetupViewModel(settings, new SetupState(rig.F.DataDir), new FakeAutostart(), null, null, true, "whisperloom toggle", rig.Service);
        vm.Settings.Language = vm.Settings.Languages.Single(l => l.Value == "en");

        await rig.JoinAsync(); // im zweiten Prozess
        await rig.Service.SyncAsync(CancellationToken.None); // nach dem reload in der App
        Dispatcher.UIThread.RunJobs();

        Assert.Same(rig.Policy, vm.Settings.Policy);
        Assert.Equal("fr", vm.Settings.Language.Value);
        var current = vm.Settings;
        await rig.Service.SyncAsync(CancellationToken.None); // ohne neue Richtlinie kein Neuaufbau
        Dispatcher.UIThread.RunJobs();
        Assert.Same(current, vm.Settings);

        vm.Dispose();
        Assert.Null(Subscribers(rig.Service, "Changed"));
        await rig.Service.LeaveAsync(CancellationToken.None);
        Dispatcher.UIThread.RunJobs();
        Assert.NotSame(rig.Policy, vm.Settings.Policy); // die Richtlinie ist weg …
        Assert.Same(current, vm.Settings); // … der geschlossene Assistent bleibt, wie er war
    }

    [AvaloniaFact]
    public async Task A_closed_wizard_is_not_rebuilt_by_a_later_reload()
    {
        // Der Controller lebt länger als das Fenster: nach dem Schließen (SetupWindow.Closed → Dispose) hängt nichts mehr an ihm.
        using var rig = new SetupReloadRig();
        var window = SetupUiTest.Show(rig.Vm);
        var rebuilds = 0;
        rig.Vm.PropertyChanged += (_, e) => rebuilds += e.PropertyName == nameof(SetupViewModel.Settings) ? 1 : 0;
        await rig.ProvisionAsync("""{"history":{"size":250}}""");
        await rig.ProvisionAsync("""{"history":{"size":500}}""");
        Assert.Equal(2, rebuilds); // die ersetzte Kopie hängt nicht mehr am Controller, sonst baute jeder reload öfter neu auf
        var settings = rig.Vm.Settings;
        window.Close();

        Assert.Null(Subscribers(rig.Host.Controller, "SettingsReloaded"));
        await rig.ProvisionAsync(Locked);

        Assert.Same(settings, rig.Vm.Settings);
    }

    [AvaloniaFact]
    public async Task An_approval_that_arrives_after_closing_does_not_reopen_the_working_copy()
    {
        using var rig = new ManagementRig(uiThread: true);
        rig.Server.AutoApprove = true;
        var settings = new SettingsViewModel(rig.F.Controller, rig.Secrets, new FakeAccessChecker()) { Company = rig.Service };
        var vm = new SetupViewModel(settings, new SetupState(rig.F.DataDir), new FakeAutostart(), null, null, true, "whisperloom toggle", rig.Service);
        vm.Dispose();

        (vm.Join!.Server, vm.Join.Code) = (FakeManagementServer.Url, FakeManagementServer.Code);
        await vm.Join.JoinCommand.ExecuteAsync(null);

        Assert.Equal(JoinPhase.Approved, vm.Join.Phase);
        Assert.Same(settings, vm.Settings);
        Assert.Null(Subscribers(rig.F.Controller, "SettingsReloaded"));
    }

    /// <summary>Wie beim Neuaufbau (<c>reload</c>): Die ersetzte Arbeitskopie behält weder eine offene Eingabe noch einen gelöschten Key.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_approval_drops_the_key_of_the_replaced_copy(bool deleted)
    {
        using var rig = new ManagementRig(uiThread: true);
        rig.Server.AutoApprove = true;
        rig.User.Values[WhisperLoom.Core.Contracts.SecretNames.Stt] = "test-key-not-real-1";
        var settings = new SettingsViewModel(rig.F.Controller, rig.Secrets, new FakeAccessChecker()) { Company = rig.Service };
        using var vm = new SetupViewModel(settings, new SetupState(rig.F.DataDir), new FakeAutostart(), null, null, true, "whisperloom toggle", rig.Service);
        var key = settings.SttKey;
        await key.LoadAsync();
        if (deleted)
        {
            await key.DeleteCommand.ExecuteAsync(null);
            Assert.True(key.CanUndo);
        }
        else
        {
            key.ReplaceCommand.Execute(null);
            key.NewValue = "test-key-not-real-2";
        }

        (vm.Join!.Server, vm.Join.Code) = (FakeManagementServer.Url, FakeManagementServer.Code);
        await vm.Join.JoinCommand.ExecuteAsync(null);

        Assert.NotSame(settings, vm.Settings);
        Assert.Equal((false, ""), (key.CanUndo, key.NewValue));
    }

    /// <summary>Abonnenten eines Ereignisses; null = keine. Ein geschlossener Assistent darf an langlebigen Objekten nicht hängen.</summary>
    private static object? Subscribers(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner);

    [AvaloniaFact]
    public async Task A_wizard_closed_while_the_rebuild_is_still_queued_stays_closed()
    {
        using var rig = new SetupReloadRig();
        var window = SetupUiTest.Show(rig.Vm);
        var settings = rig.Vm.Settings;

        await rig.QueueAsync("provision", Locked);
        window.Close();
        Dispatcher.UIThread.RunJobs();
        await rig.ProvisionAsync(Locked); // ein Neuaufbau nach dem Schließen hinge jetzt wieder am Controller

        Assert.Same(settings, rig.Vm.Settings);
    }
}

/// <summary>Eigene Whisper-Dateien (<c>offline.customModels</c>) für die Listen-Tests; die Dateien selbst gibt es nicht.</summary>
internal static class ModelLists
{
    public static WhisperLoomSettings With(params string[] names)
    {
        var s = new WhisperLoomSettings { Engine = "offline" };
        s.Offline.CustomModels = [.. names.Select(n => new CustomWhisperModel { Name = n, Path = $"C:/modelle/{n}.bin" })];
        return s;
    }

    public static string Json(params string[] names) =>
        JsonSerializer.Serialize(new { offline = new { customModels = names.Select(n => new { name = n, path = $"C:/modelle/{n}.bin" }) } });

    /// <summary>Knopf „Entfernen“ in der Zeile der Modell-Liste.</summary>
    public static void Remove(SetupViewModel vm, string name) =>
        vm.Settings.Local.CustomModels.Single(m => m.Name == name).RemoveCommand.Execute(null);
}
