using System.Text.Json.Nodes;
using WhisperLoom.App.Audio;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Instance;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Output;
using WhisperLoom.App.Platform.Sidecar;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.History;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App;

/// <summary>
/// Setzt die App zusammen und führt CLI-Befehle aus: echte <see cref="AppPipeline"/>, Verlauf als Dateien im Datenordner.
/// </summary>
public sealed partial class AppHost
{
    internal AppHost(
        AppOptions options,
        ISecretStore secrets,
        Func<Func<WhisperLoomSettings>, IDictationPipeline> pipeline,
        IAudioRecorder recorder,
        IOutputSink output,
        KeyLock? keys = null)
    {
        Options = options;
        Keys = keys ?? new KeyLock(options.DataDir);
        Secrets = secrets;
        Output = output;
        Store = new SettingsStore(options.DataDir, Keys);
        Log = new AppLog(options.DataDir);
        var settings = LoadSettings();
        Policies = new PolicyStore(options.DataDir);
        var policy = LoadPolicy();
        settings = EnforceFixed(settings, policy).Settings; // wo ein fester Wert fehlt, gilt hier die Datei: Es gibt keinen vorigen Stand
        policy = RetireDefaults(policy, settings);
        policy.Enforce(settings);
        History = new FileHistoryStore(Path.Combine(options.DataDir, "history"), () => Controller!.Settings.History);
        // Beim Aufbau der Pipeline gibt es den Controller noch nicht: Dann gilt der eben geladene Stand mit den festen Werten.
        var dictation = pipeline(() => WithEngine(Controller?.Settings ?? settings, Controller?.Policy ?? policy));
        Controller = new DictationController(recorder, dictation, output, History, Log, settings, Store.Save)
        {
            Policy = policy,
            Rewriter = dictation as Features.Rewrite.ISelectionRewriter,
        };
        Loc.Instance.SetLanguage(SettingsStore.Desktop(settings).UiLanguage);
        ClearHistoryIfDisabled(settings);
    }

    /// <summary>
    /// Verlauf aus (Einstellung oder Richtlinie, auch bei geschlossener App gesetzt): alte Diktate löschen, wie beim Ausschalten
    /// im laufenden Betrieb (<see cref="DictationController.ApplySettingsAsync"/>). Ein Fehler verhindert den Start nicht; das nächste
    /// Übernehmen von Einstellungen holt es nach.
    /// </summary>
    private void ClearHistoryIfDisabled(WhisperLoomSettings settings)
    {
        if (settings.History.Enabled)
        {
            return;
        }
        try
        {
            History.ClearAsync(CancellationToken.None).GetAwaiter().GetResult();
            Log.Event("history.cleared", ("reason", "disabled-at-start"));
        }
        catch (IOException e)
        {
            Controller.HistoryClearPending = true;
            Log.Event("history.cleared", ("status", "error"), ("errorClass", e.GetType().Name));
        }
    }

    public PolicyStore Policies { get; }

    /// <summary>Firmen-Anbindung (W2-ENR); null in Tests ohne Server.</summary>
    public ManagementService? Manager { get; internal set; }

    /// <summary>Einladungslink, mit dem der Assistent als Nächstes öffnet (Server, Code); die App liest und leert ihn.</summary>
    public JoinLink? PendingJoin { get; set; }

    /// <summary>Werte fester Pfade aus policy-fixed.json wieder einsetzen (lokal geänderte settings.json, auch offline).</summary>
    /// <returns>
    /// Lost = Es gibt feste Pfade, aber ihre Datei fehlt oder ist nicht lesbar, auch wegen eines Werts mit falschem Typ. Ein fehlender Wert
    /// oder ein unlesbarer in „desktop“ zählt nicht: Ohne Firmen-Server scheiterte sonst jedes weitere Neuladen daran.
    /// </returns>
    private (WhisperLoomSettings Settings, bool Lost) EnforceFixed(WhisperLoomSettings settings, PolicySettings policy)
    {
        var (enforced, changed, retired) = Policies.EnforceFixed(settings, policy);
        foreach (var path in retired)
        {
            // TD-A4: festes Modell der Firma abgeschaltet und auf den Nachfolger umgestellt — nur der Pfad, kein Wert.
            Log.Event("management.retired_model", ("path", path), ("level", "fixed"));
        }
        if (changed != 0)
        {
            Log.Event("policy.fixed", ("restored", Math.Max(changed, -1)));
        }
        if (changed < 0)
        {
            // W2-FIX N-1: ohne Fest-Werte keine 304 auf dem lokalen Stand; der nächste Abgleich holt alles neu.
            if (Manager is { } management)
            {
                management.ForgetConfigVersion();
            }
            else
            {
                new ManagementCache(Options.DataDir).Load().ForgetETag();
            }
        }
        return (enforced, changed == PolicyStore.FileUnreadable && policy.Locked.Count > 0);
    }

    /// <summary>
    /// TD-A4: Vorgaben der Firma mit abgeschaltetem OpenAI-Modell gehen auf den Nachfolger und werden gespeichert, sonst
    /// setzte „Auf Firmenvorgabe zurücksetzen“ das alte Modell zurück. Log nur mit Pfad.
    /// </summary>
    private PolicySettings RetireDefaults(PolicySettings policy, WhisperLoomSettings settings)
    {
        var (migrated, changed) = RetiredModels.ApplyDefaults(policy, settings);
        if (changed.Count == 0)
        {
            return policy;
        }
        Policies.Save(migrated);
        foreach (var path in changed)
        {
            Log.Event("management.retired_model", ("path", path), ("level", "default"));
        }
        return migrated;
    }

    /// <summary>Nur beim Start: Eine kaputte policy.json gilt als keine Richtlinie (geloggt), statt ihn zu verhindern.</summary>
    private PolicySettings LoadPolicy()
    {
        try
        {
            return Policies.Load();
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException)
        {
            Log.Event("policy", ("status", "unreadable"), ("errorClass", e.GetType().Name));
            return PolicySettings.None;
        }
    }

    /// <summary>
    /// Nach <c>provision</c>/<c>import</c> aus einem zweiten Prozess: Einstellungen und Richtlinie neu lesen. Scheitert das, gelten
    /// beide weiter wie vorher; eine unlesbare Richtlinie heißt hier nicht „keine“, sonst fielen die Sperren der IT weg. Ebenso ohne
    /// die Werte der festen Pfade: Sonst gälte, was jemand von Hand in settings.json geschrieben hat.
    /// </summary>
    private async Task<string> ReloadAsync()
    {
        // Vor dem Laden: Was der Nutzer während des Wartens speichert, steht dann schon in der Datei.
        await Policies.WaitForFixedAsync();
        var (oldSettings, oldPolicy) = (Controller.Settings, Controller.Policy);
        try
        {
            var settings = Store.Load();
            var policy = Policies.Load();
            (settings, var lost) = EnforceFixed(settings, policy);
            if (lost)
            {
                Log.Event("settings.reload", ("status", "failed"), ("reason", "policy-fixed"));
                // Der Abgleich schreibt die Datei neu. Entscheidend ist der Stand, der gilt: Nach „join“ aus einem zweiten Prozess
                // steht die Verbindung erst in der Datei, und der alte Stand soll sie nicht überschreiben.
                if (Manager is { } service && oldSettings.Management.State == "approved")
                {
                    _ = service.SyncAsync(CancellationToken.None);
                }
                return "error";
            }
            policy = RetireDefaults(policy, settings);
            policy.Enforce(settings);
            Controller.Policy = policy;
            // Meldet das Neuladen: ein offenes Einstellungsfenster baut sich mit dem neuen Stand neu auf.
            await Controller.ReloadSettingsAsync(settings);
            Loc.Instance.SetLanguage(SettingsStore.Desktop(settings).UiLanguage);
            Log.Event("settings.reload", ("policy", policy.IsActive));
            // Nach join bzw. provision mit Firmencode aus einem zweiten Prozess: gleich abgleichen bzw. verbinden.
            SyncNow();
            return "reloaded";
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            // Gelten noch die alten Einstellungen, scheiterte schon das Lesen oder Speichern; bis dahin wartet nichts, niemand anderes
            // konnte etwas ändern. Scheitert erst das Leeren des Verlaufs, gilt der neue Stand oder einer, der danach gespeichert wurde.
            if (ReferenceEquals(Controller.Settings, oldSettings))
            {
                Controller.Policy = oldPolicy;
            }
            else
            {
                SyncNow(); // sonst bliebe ein join aus einem zweiten Prozess bis zum Neustart ohne Abgleich, also auch ohne Sperre
            }
            Log.Event("settings.reload", ("status", "failed"), ("errorClass", e.GetType().Name));
            return "error";
        }
    }

    /// <summary>Unter Firmen-Anbindung gleich abgleichen, ohne darauf zu warten.</summary>
    private void SyncNow()
    {
        if (Manager is { } management && Controller.Settings.Management.ServerUrl.Length > 0)
        {
            _ = management.SyncAsync(CancellationToken.None);
        }
    }

    internal AppOptions Options { get; }

    public ISecretStore Secrets { get; }

    public SettingsStore Store { get; }

    public AppLog Log { get; }

    public IHistoryStore History { get; }

    public DictationController Controller { get; }

    /// <summary>Die Ausgabe-Senke (unter Windows mit Einfügen per Tastenkürzel, Phase 3).</summary>
    public IOutputSink Output { get; }

    /// <summary>Stand der Windows-Bedienung für <c>status --json</c> (Overlay, Pille, Hinweis); null = keine Hotkeys.</summary>
    public Func<JsonObject>? InputStatus { get; set; }

    /// <summary>Lokale Erkennung und Textverbesserung (WLD-P4b); null in Tests ohne lokale Teile.</summary>
    public LocalParts? Local { get; private set; }

    /// <summary>Fenster-Aktionen (Bühnenansicht, Verlauf, Einstellungen, Einrichtung, Beenden); setzt die App.</summary>
    public Action<string>? ShowWindow { get; set; }

    /// <summary>Windows mit Hotkeys: Text ins Ziel des letzten Diktats einfügen (Tray-Verlauf); null = kopieren.</summary>
    public Func<string, Task<string>>? InsertRecent { get; set; }

    /// <summary>
    /// „Markierung verarbeiten“ (W2-SEL): Windows mit Hotkeys über den Eingabe-Ablauf, Linux über die Primärauswahl. Argument:
    /// Stufe (CLI <c>--stage</c>) oder null (Stufen-Wähler); zweites Argument true = Tray (Ziel = Fenster vor dem Tray-Klick).
    /// null = nicht verfügbar.
    /// </summary>
    public Func<string?, bool, Task<string>>? ProcessSelection { get; set; }

    /// <summary>
    /// Linux (EXTRA-UI-SMALL, U2): <c>toggle</c> beendet zuerst eine laufende Anweisung für „Nach Anweisung“ auf einer Markierung;
    /// null-Ergebnis bzw. null = normal umschalten.
    /// </summary>
    public Func<Task<string?>>? FinishInstruction { get; set; }

    /// <summary>Windows mit Hotkeys: wie der Hotkey „erneut einfügen“ (Vordergrundfenster); null = kopieren.</summary>
    public Func<Task<string>>? Reinsert { get; set; }

    /// <summary>
    /// Klick im Tray-Verlauf bzw. <c>recent-insert</c>: einfügen (Windows mit Hotkeys; der Text bleibt dabei auch in der
    /// Zwischenablage, W2-OUT) bzw. in die Zwischenablage mit Hinweis „Kopiert“.
    /// </summary>
    public Task<string> InsertRecentTextAsync(string text) => InsertRecent is { } insert ? insert(text) : CopyAsync(text);

    private async Task<string> RecentInsertAsync(string index)
    {
        IReadOnlyList<HistoryEntry> recent;
        try
        {
            recent = await Controller.RecentAsync();
        }
        catch (IOException)
        {
            return "no-entry";
        }
        return int.TryParse(index, out var n) && n >= 0 && n < recent.Count ? await InsertRecentTextAsync(recent[n].Text) : "no-entry";
    }

    private async Task<string> CopyAsync(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "no-entry";
        }
        try
        {
            await Output.WriteAsync(text, CancellationToken.None);
            return "copied";
        }
        catch (IOException)
        {
            return "error";
        }
    }

    /// <summary>Die echte Zusammensetzung für einen App-Start.</summary>
    /// <param name="onUiThread">Führt Änderungen der Firmen-Anbindung auf dem UI-Thread aus (Controller, Fenster).</param>
    internal static async Task<AppHost> CreateAsync(AppOptions options, Func<Func<Task>, Task> onUiThread, CancellationToken ct)
    {
        AppHost? host = null;
        var keys = new KeyLock(options.DataDir);
        ISecretStore userSecrets = new LockedSecretStore(
            await SecretStoreFactory.CreateAsync(options.DataDir, options.SecretPrefix, ct).ConfigureAwait(false), keys,
            () => host is not null && CompanySecretStore.IsManaged(host.Controller.Settings.Management));
        var companySecrets = await ManagementFactory.CompanyStoreAsync(options.DataDir, options.SecretPrefix, ct).ConfigureAwait(false);
        ManagementService? management = null;
        var ownTargets = new OwnKeyTargets(options.DataDir);
        // Firmen-Zugänge (W2-ENR): Geräte-Token für den Proxy bzw. verteilte Keys statt eigener Keys, wo die Firma das Ziel festlegt.
        ISecretStore secrets = new CompanySecretStore(userSecrets, companySecrets,
            () => host?.Controller.Settings ?? new WhisperLoomSettings(), () => host?.Controller.Policy ?? PolicySettings.None,
            () => management?.KeyTargets ?? new Dictionary<string, KeyTarget>(), ownTargets);
        IAudioRecorder recorder = options.TestAudio is null ? new PortAudioRecorder() : new WavFileRecorder(options.TestAudio);
        IOutputSink clipboard = options.OutputFile is null ? new ClipboardOutputSink(ProcessRunner.Instance) : new FileOutputSink(options.OutputFile);
        // Ohne Einfügen (Linux, Tray/CLI): Zwischenablage + Hinweis „Kopiert – Strg+V“ (W2-OUT, OutputDecision).
        IOutputSink output = new HintingOutputSink(clipboard, () => host?.Controller.Settings.Output ?? new OutputSettings(), hint => host?.OnHint(hint));
        if (OperatingSystem.IsWindows() && options.OutputFile is null)
        {
            // Einfügen per Tastenkürzel; Modus, Enter danach und „immer kopieren“ folgen den Einstellungen des fertigen Hosts.
            output = Platform.Windows.Input.WindowsInput.CreateSink(output, () =>
                Platform.Windows.TextOutput.InsertModes.FromKey(host is null ? null : SettingsStore.Desktop(host.Controller.Settings).InsertMode),
                () => host?.Controller.Settings.Output ?? new OutputSettings());
        }
        var cache = new ModelCache(Path.Combine(options.DataDir, "model-cache.json"));
        LocalParts? local = null;
        AppPipeline? pipeline = null;
        host = new AppHost(options, secrets, settings =>
        {
            local = new LocalParts(options, settings, SettingsStore.Desktop(settings()));
            return pipeline = new AppPipeline(settings, secrets, cache, local.Stt, local.Text);
        }, recorder, output, keys);
        ownTargets.TryUpgrade(host.Controller.Settings, host.Log); // bevor Fenster oder Abgleich die Proxy-Adresse ändern können
        host.Clipboard = clipboard;
        host.Local = local;
        if (local is not null)
        {
            // Vorladen gescheitert: nur Metadaten ins Log (Fehlerklasse), der Nutzer sieht die Meldung erst beim Verbessern.
            var log = host.Log;
            local.Bundled.WarmUpFailed = e => log.Event("warmup.failed", ("engine", "bundled"), ("errorClass", e.GetType().Name));
            // Startet ein Begleitprogramm nicht: nur sein Name und der Zahlencode, nie der Text der Ausnahme.
            local.Stt.StartFailed = e => log.Event("sidecar.failed", ("program", "whisper-server"), ("code", e.Code));
            local.Bundled.StartFailed = e => log.Event("sidecar.failed", ("program", "llama-server"), ("code", e.Code));
        }
        if (local is not null && pipeline is not null)
        {
            LocalWarmUp.Attach(host.Controller, pipeline.ShouldWarmUpLocalAsync, local.Text);
        }
        management = new ManagementService(
            new HostManagedTarget(host.Controller, host.Policies, onUiThread), userSecrets, companySecrets,
            ManagementFactory.Api(HttpClients.Create(SettingsStore.Desktop(host.Controller.Settings))), new ManagementCache(options.DataDir).Load(), host.Log);
        host.Manager = management;
        return host;
    }
}
