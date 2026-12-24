using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using WhisperLoom.App.Audio;
using WhisperLoom.App.Output;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.History;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Services;

public enum DictationState
{
    Idle,
    Recording,
    Paused,
    Processing,
}

/// <summary>
/// Der Ablauf eines Diktats in der App: Aufnahme (mit Pause) → <see cref="IDictationPipeline"/> → Ausgabe →
/// Verlauf → Log (nur Metadaten). Stufe und Sprache kommen aus den Einstellungen. Aufrufe vom UI-Thread
/// (Fenster, Tray, IPC über den Dispatcher); ein Diktat zur Zeit.
/// </summary>
public sealed partial class DictationController : ObservableObject
{
    private readonly IAudioRecorder _recorder;
    private readonly IDictationPipeline _pipeline;
    private readonly IOutputSink _output;
    private readonly IHistoryStore _history;
    private readonly AppLog _log;
    private readonly Action<WhisperLoomSettings> _saveSettings;
    private readonly Func<DateTimeOffset> _now;
    private CancellationTokenSource? _processing;
    private DateTimeOffset _segmentStart;
    private TimeSpan _recorded;

    public DictationController(
        IAudioRecorder recorder,
        IDictationPipeline pipeline,
        IOutputSink output,
        IHistoryStore history,
        AppLog log,
        WhisperLoomSettings settings,
        Action<WhisperLoomSettings> saveSettings,
        Func<DateTimeOffset>? now = null)
    {
        _recorder = recorder;
        _pipeline = pipeline;
        _output = output;
        _history = history;
        _log = log;
        Settings = settings;
        _saveSettings = saveSettings;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Stage), nameof(Language))]
    private WhisperLoomSettings _settings = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRecording), nameof(IsBusy))]
    private DictationState _state;

    [ObservableProperty]
    private string _lastRaw = "";

    [ObservableProperty]
    private string _lastResult = "";

    [ObservableProperty]
    private RefinedText? _lastRefined;

    /// <summary>Lokalisierungs-Schlüssel des letzten Fehlers (<c>Error_*</c>); null = keiner.</summary>
    [ObservableProperty]
    private string? _lastErrorKey;

    /// <summary>Klasse des letzten Fehlers für Status und Log.</summary>
    public string? LastErrorClass { get; private set; }

    public bool IsRecording => State is DictationState.Recording or DictationState.Paused;

    public bool IsBusy => State == DictationState.Processing;

    public RefineMode Stage => StageOf(Settings.Refine);

    public string Language => Settings.Language;

    public double Level => State == DictationState.Recording ? _recorder.Level : 0;

    /// <summary>Metadaten-Log der App (FIX-CASE-KEYS: abgewiesener Import aus der Vorschau).</summary>
    internal AppLog Log => _log;

    /// <summary>Aufnahmedauer ohne Pausen.</summary>
    public TimeSpan Elapsed => State == DictationState.Recording ? _recorded + (_now() - _segmentStart) : _recorded;

    /// <summary>Gespeicherte Stufe wie <c>Prefs.refineMode</c>; einzige Auflösung im Core (TS-WSTUFEN).</summary>
    public static RefineMode StageOf(RefineSettings refine) => SettingsAccess.DictationStage(refine);

    /// <summary>Wirksame Verarbeitung der Stufe (Weg Diktat); einzige Auflösung im Core (TS-WSTUFEN).</summary>
    public static Refinement RefinementOf(RefineSettings refine) => SettingsAccess.DictationRefinement(refine);

    /// <summary>Umschalten (Tray, IPC <c>toggle</c>): während der Verarbeitung startet die nächste Aufnahme (W3-NEXT).</summary>
    /// <returns>Kurzer Status für die CLI.</returns>
    public async Task<string> ToggleAsync()
    {
        return State switch
        {
            DictationState.Idle or DictationState.Processing => Start(),
            _ when TryDoublePress() => "skipped",
            _ => await StopAsync(),
        };
    }

    /// <returns>"recording", "already-recording", "busy", "skipped" (Doppeldruck, W3-NEXT) oder "audio-unavailable".</returns>
    public string Start()
    {
        var next = State == DictationState.Processing;
        if (next && StartDuringProcessing() is { } refused)
        {
            return refused;
        }
        if (State is DictationState.Recording or DictationState.Paused)
        {
            return "already-recording";
        }
        LastErrorKey = null;
        LastErrorClass = null;
        try
        {
            _recorder.Start(StringOrNull(SettingsStore.Desktop(Settings).Microphone));
        }
        catch (AudioUnavailableException)
        {
            Fail("Error_Audio", "AudioUnavailable");
            return "audio-unavailable";
        }
        _recorded = TimeSpan.Zero;
        ResetComfort();
        _segmentStart = _now();
        _nextPressAt = next ? _segmentStart : null;
        State = DictationState.Recording;
        _log.Event("recording.start", ("next", next));
        return "recording";
    }

    public string Pause()
    {
        if (State != DictationState.Recording)
        {
            return "not-recording";
        }
        _recorded += _now() - _segmentStart;
        _recorder.Pause();
        State = DictationState.Paused;
        return "paused";
    }

    public string Resume()
    {
        if (State != DictationState.Paused || Capped)
        {
            return Capped ? "capped" : "not-paused";
        }
        _segmentStart = _now();
        _recorder.Resume();
        State = DictationState.Recording;
        return "recording";
    }

    /// <summary>Beendet die Aufnahme und wartet, bis das Ergebnis ausgegeben ist.</summary>
    public async Task<string> StopAsync() => (await StopDictationAsync()).Code;

    /// <summary>
    /// Wie <see cref="StopAsync"/>, mit Fehler und Ergebnis genau dieses Diktats (W3-NEXT: <see cref="LastErrorKey"/> und
    /// <see cref="LastRefined"/> können inzwischen zum nächsten Diktat gehören).
    /// </summary>
    public async Task<StopOutcome> StopDictationAsync()
    {
        if (!IsRecording)
        {
            return new StopOutcome(State == DictationState.Processing ? "busy" : "not-recording");
        }
        if (DiscardIfTap())
        {
            return new StopOutcome("tap");
        }
        _nextPressAt = null;
        if (State == DictationState.Recording)
        {
            _recorded += _now() - _segmentStart;
        }
        var audio = _recorder.Stop();
        if (DiscardIfTooShort(audio))
        {
            return new StopOutcome("too-short");
        }
        var job = StartJob(audio);
        await job.Done;
        return new StopOutcome(job.ErrorClass is null ? "done" : "error", job.ErrorKey, job.Refined);
    }

    /// <summary>Verwirft die Aufnahme (Diktate im Hintergrund laufen weiter) bzw. bricht die Verarbeitung ab.</summary>
    public string Cancel()
    {
        switch (State)
        {
            case DictationState.Recording or DictationState.Paused:
                _recorder.Cancel();
                _recorded = TimeSpan.Zero;
                _nextPressAt = null;
                ActiveProfile = null;
                State = Settled;
                _log.Event("recording.cancel");
                return "cancelled";
            case DictationState.Processing:
                _processing?.Cancel();
                foreach (var job in _jobs)
                {
                    job.Cts.Cancel();
                }
                return "cancelled";
            default:
                return "idle";
        }
    }

    /// <summary>Richtlinie der IT (policy.json); <see cref="PolicySettings.None"/> ohne Provisioning.</summary>
    public PolicySettings Policy { get; set; } = PolicySettings.None;

    /// <summary>Die Stufe ist von IT festgelegt (<c>refine.stage</c> gesperrt).</summary>
    public bool StageLocked => Policy.IsLocked("refine.stage");

    /// <summary>
    /// <c>next</c> (= <see cref="NextMode"/> über die Plätze) oder ein Stufen-Schlüssel; „prompt“ und „instruct“ nur, wenn
    /// freigeschaltet. Eine eingebaute Stufe beendet einen aktiven eigenen Modus (<c>customActive</c> = "", N-UI-4). Gesperrt:
    /// bleibt, wie sie ist.
    /// </summary>
    /// <exception cref="ArgumentException">Unbekannte oder nicht wählbare Stufe.</exception>
    public RefineMode SetStage(string name)
    {
        if (StageLocked)
        {
            // Hotkey, Tray und CLI ändern eine von IT festgelegte Stufe nicht.
            _log.Event("stage.locked");
            return Stage;
        }
        if (name == "next")
        {
            NextMode();
            return Stage;
        }
        var target = RefineModes.FromKey(name);
        if (target.Key() != name || !ModeSlots.Stages(Settings.Refine).Contains(target))
        {
            throw new ArgumentException($"Modus nicht wählbar: {name}", nameof(name));
        }
        Settings.Refine.CustomActive = "";
        Settings.Refine.Stage = target.Key();
        SaveMode();
        OnPropertyChanged(nameof(Stage));
        _log.Event("stage.set", ("stage", target.Key()));
        return target;
    }

    /// <summary>Der Verlauf ist aus, ließ sich aber noch nicht leeren.</summary>
    internal bool HistoryClearPending { get; set; }

    /// <summary>
    /// Speichert einen Moduswechsel über Kürzel, Tray, Overlay oder Befehl. Lässt sich die Datei nicht ersetzen (auch: ohne Kopie einer
    /// kaputten, <see cref="SettingsStore.Save"/>), gilt der Modus für diesen Lauf: Eine Ausnahme aus dem Kürzel beendete die App.
    /// </summary>
    private void SaveMode()
    {
        try
        {
            _saveSettings(Settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Event("settings.save", ("status", "error"), ("errorClass", e.GetType().Name));
        }
    }

    /// <summary>
    /// Übernimmt geänderte Einstellungen (Einstellungsfenster) und speichert sie. Schaltet die Änderung den Verlauf
    /// aus, wird er geleert (wie Android <c>History.setEnabled(false)</c>): danach liegt kein Diktattext mehr ab. Scheitert das, holt
    /// es das nächste Übernehmen nach, z. B. der nächste Abgleich; scheitert es auch dort, steht das nur im Log.
    /// </summary>
    /// <exception cref="IOException">Verlauf ließ sich nicht leeren (die Einstellung ist trotzdem übernommen).</exception>
    public async Task ApplySettingsAsync(WhisperLoomSettings settings)
    {
        var historyTurnedOff = Settings.History.Enabled && !settings.History.Enabled;
        _saveSettings(settings);
        Settings = settings;
        HistoryClearPending &= !settings.History.Enabled;
        if (historyTurnedOff)
        {
            // Auch „erneut einfügen“ zeigt danach keinen alten Text mehr. Nicht beim Nachholen: Dann stammt er von einem späteren Diktat.
            LastRaw = "";
            LastResult = "";
        }
        if (historyTurnedOff || HistoryClearPending)
        {
            try
            {
                await _history.ClearAsync(CancellationToken.None);
            }
            catch (IOException e)
            {
                // Erst jetzt vormerken: Während des Leerens wartet sonst jedes weitere Übernehmen mit. Inzwischen wieder an: nichts nachholen.
                HistoryClearPending = !Settings.History.Enabled;
                if (historyTurnedOff)
                {
                    throw;
                }
                // Dieser Aufruf hat mit dem Verlauf nichts zu tun, und gespeichert ist er: kein Fehler für Abgleich, Beitritt oder reload.
                _log.Event("history.cleared", ("status", "error"), ("errorClass", e.GetType().Name));
                return;
            }
            HistoryClearPending = false;
            _log.Event("history.cleared", ("reason", "disabled"));
            HistoryChanged?.Invoke(); // auch die Tray-Liste zeigt danach keinen alten Text mehr
        }
    }

    /// <param name="previous">Ausgabe des vorigen Diktats: erst danach wird ausgegeben (Diktat-Reihenfolge, W3-NEXT).</param>
    /// <param name="turn">Wird gesetzt, wenn dieses Diktat fertig ist und das nächste ausgeben darf.</param>
    private async Task ProcessAsync(AudioBuffer audio, Job job, Task previous, TaskCompletionSource turn)
    {
        var ct = job.Cts.Token;
        var watch = Stopwatch.StartNew();
        try
        {
            // Im try: auch ein Fehler hier gibt die Ausgabe-Reihenfolge frei (finally), sonst warteten alle späteren Diktate.
            var refinement = RefinementOf(EffectiveRefine());
            var result = await RunPipelineAsync(new DictationRequest(audio, Settings.Language, refinement), job);
            await previous;
            // Abgebrochen, während es fertig auf das vorige Diktat wartete: nichts mehr ausgeben.
            ct.ThrowIfCancellationRequested();
            LastRaw = result.Raw;
            LastResult = result.Text;
            LastResultCustom = refinement.Custom is not null;
            LastRefined = job.Refined = result.Result;
            try
            {
                // Eigener Modus: die Senke gibt in Konsolen ohne Enter und einzeilig aus (Vertrag Nachtrag V2).
                await (job.Output is ICustomModeAwareOutput aware
                    ? aware.WriteAsync(result.Text, refinement.Custom is not null, CancellationToken.None)
                    : job.Output.WriteAsync(result.Text, CancellationToken.None));
            }
            catch (IOException)
            {
                Fail("Error_Output", "OutputFailed", job);
            }
            if (ForgetIfPrivate(job.Output))
            {
                _log.Event("dictation", ("status", "private-field"), ("processingMs", watch.ElapsedMilliseconds));
                return;
            }
            await AddHistoryAsync(result);
            _log.Event(
                "dictation",
                ("status", "ok"),
                ("durationMs", result.DurationMs),
                ("processingMs", watch.ElapsedMilliseconds),
                // Anbieter-ID statt Label: das Label hat Leerraum und würde verworfen (WLD-INT-15).
                ("stt", result.SttId),
                ("sttFallback", result.UsedSttFallback),
                ("stage", refinement.Mode.Key()),
                ("model", result.Result.Model),
                ("refineSkipped", result.Result.Skipped is not null),
                // TS-WSTUFEN: warum ohne KI, als Fehlerklasse (z. B. RefineTruncatedException), nie die Meldung selbst.
                ("refineErrorClass", result.Result.SkippedClass),
                // Audit F7: so viele Steuerzeichen brachten Erkennung und KI-Antworten mit; nur die Zahl.
                ("controlChars", result.Result.ControlChars),
                ("output", _output.Kind));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _log.Event("dictation", ("status", "cancelled"), ("processingMs", watch.ElapsedMilliseconds));
        }
        // IOException: die Key-Ablage ist nicht erreichbar (Ausgabe und Verlauf fangen ihre eigenen oben ab).
        catch (Exception e) when (e is ApiHttpException or ApiNetworkException or ApiNotConfiguredException or LocalNotAvailableException
                                      or IOException)
        {
            Fail(ErrorKey(e), ErrorClass(e), job);
            KeepForRetry(e, audio, job);
            _log.Event(
                "dictation",
                ("status", "error"),
                ("errorClass", e.GetType().Name),
                ("httpStatus", (e as ApiHttpException)?.StatusCode),
                ("processingMs", watch.ElapsedMilliseconds));
        }
        finally
        {
            // Auch ohne Ausgabe (Fehler, Abbruch) darf das nächste Diktat erst nach dem vorigen ausgeben.
            await previous;
            turn.TrySetResult();
            FinishJob(job);
        }
    }

    /// <param name="job">Diktat, dem der Fehler gehört (sein Ergebnis für <see cref="StopAsync"/>); null = keins.</param>
    private void Fail(string key, string errorClass, Job? job = null)
    {
        LastErrorKey = key;
        LastErrorClass = errorClass;
        if (job is not null)
        {
            job.ErrorClass = errorClass;
            job.ErrorKey = key;
        }
    }

    private static string? StringOrNull(string value) => value.Length == 0 ? null : value;
}
