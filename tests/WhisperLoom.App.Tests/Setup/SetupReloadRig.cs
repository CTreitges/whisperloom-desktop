using Avalonia.Threading;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// Assistent an der laufenden App (<see cref="AppHost"/>), dazu ein zweiter Prozess wie in der Praxis: <see cref="SyncCommands"/>
/// gegen den Datenordner, dann das Verb <c>reload</c> (wie <c>SettingsReloadTest</c> für das Einstellungsfenster).
/// </summary>
internal sealed class SetupReloadRig : IDisposable
{
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    /// <param name="store">Key-Ablage des Assistenten vor <see cref="Secrets"/> (langsam, nicht erreichbar); null = direkt.</param>
    public SetupReloadRig(WhisperLoomSettings? before = null, Func<MemorySecretStore, ISecretStore>? store = null, IAccessChecker? checker = null)
    {
        Directory.CreateDirectory(Data);
        Store = new SettingsStore(Data);
        Store.Save(before ?? new WhisperLoomSettings());
        Host = new AppHost(new AppOptions(Data), Secrets, _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());
        Vm = new SetupViewModel(new SettingsViewModel(Host.Controller, store?.Invoke(Secrets) ?? Secrets, checker ?? new FakeAccessChecker(), ["USB-Mikrofon"]),
            new SetupState(Data), new FakeAutostart(), null, null, true, "whisperloom toggle");
        Vm.CloseRequested += () => Closed++;
    }

    public string Data { get; } = Path.Combine(Path.GetTempPath(), "wl-setup-reload-" + Guid.NewGuid().ToString("N"));

    public MemorySecretStore Secrets { get; } = new();

    public SettingsStore Store { get; }

    public AppHost Host { get; }

    public SetupViewModel Vm { get; }

    public int Closed { get; private set; }

    /// <summary>Einstellungen der laufenden App.</summary>
    public WhisperLoomSettings Live => Host.Controller.Settings;

    /// <summary>Zweiter Prozess samt <c>reload</c>; der Neuaufbau wartet danach noch im Dispatcher.</summary>
    public async Task QueueAsync(string verb, string json)
    {
        var file = Path.Combine(Data, "input.json");
        File.WriteAllText(file, json);
        var exit = await new SyncCommands(Data, Secrets, _out, _err).RunAsync(verb, file, false, CancellationToken.None);
        Assert.True(exit == 0, _err.ToString());
        Assert.Equal("reloaded", (await Host.ExecuteAsync("reload", [])).Message);
    }

    public async Task ProvisionAsync(string json)
    {
        await QueueAsync("provision", json);
        Dispatcher.UIThread.RunJobs();
    }

    public void GoTo(SetupStep step)
    {
        while (Vm.Current != step)
        {
            var before = Vm.Current;
            Vm.Next();
            Assert.NotEqual(before, Vm.Current);
        }
    }

    /// <summary>„Fertig“; der Assistent muss schließen. Liefert die gespeicherte Datei.</summary>
    /// <param name="left">Feld, das der Klick auf „Fertig“ verlässt.</param>
    public async Task<WhisperLoomSettings> FinishAsync(Avalonia.Controls.TextBox? left = null)
    {
        if (left is not null)
        {
            Avalonia.Controls.TopLevel.GetTopLevel(left)!.FocusManager!.Focus(null);
        }
        await Vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal("", Vm.Status);
        Assert.Equal(1, Closed);
        return Store.Load();
    }

    public void Dispose()
    {
        Vm.Dispose();
        _out.Dispose();
        _err.Dispose();
        Directory.Delete(Data, recursive: true);
    }
}
