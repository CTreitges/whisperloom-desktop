using System.Diagnostics;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Features.Reinsert;
using WhisperLoom.App.Features.Rewrite;
using WhisperLoom.App.Output;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Output;

namespace WhisperLoom.App.Services;

/// <summary>
/// Windows-Extras des Controllers (WLD-P5b): Stufe des App-Profils, Verlauf (letzte Einträge, neu verarbeiten) und
/// Markierung umschreiben (Aufnahme = Anweisung).
/// </summary>
public sealed partial class DictationController
{
    /// <summary>Profil des Zielfensters für das laufende Diktat per Tastenkürzel; null = Standard. Endet mit dem Diktat.</summary>
    public ProfileMatch? ActiveProfile { get; set; }

    /// <summary>Umschreiben der Markierung; null = nicht verfügbar.</summary>
    public ISelectionRewriter? Rewriter { get; set; }

    /// <summary>Ein Eintrag kam in den Verlauf (Tray-Menü neu aufbauen).</summary>
    public event Action? HistoryChanged;

    /// <summary>IT hat die Stufe auf „Aus“ festgelegt: kein Text darf ans Sprachmodell, also auch kein Umschreiben.</summary>
    public bool RewriteBlocked => StageLocked && Stage == RefineMode.Off;

    /// <summary>Verlauf geändert (gelöscht, geleert, ausgeschaltet): Tray-Liste neu aufbauen.</summary>
    /// <param name="cleared">Ganz geleert: auch das letzte Ergebnis der Sitzung vergessen (kein „erneut einfügen“ mehr).</param>
    public void NotifyHistoryChanged(bool cleared = false)
    {
        if (cleared)
        {
            LastRaw = "";
            LastResult = "";
        }
        HistoryChanged?.Invoke();
    }

    /// <summary>Stufe des laufenden Diktats: die des aktiven Profils, sonst die Standard-Stufe.</summary>
    public RefineMode EffectiveStage => ActiveProfile is { } m ? ProfileStage(m.Profile) : Stage;

    /// <summary>Stufe des Profils; "" oder eine von IT gesperrte Stufe → Standard-Stufe.</summary>
    public RefineMode ProfileStage(AppProfile profile) =>
        StageLocked || profile.Stage.Length == 0 ? Stage : StageOf(WithStage(Settings.Refine, profile.Stage));

    /// <summary>Stufen-Hotkey bei aktivem Profil: nächste Stufe des Profils (gespeichert in <c>desktop.profiles</c>).</summary>
    public RefineMode NextProfileStage(int index)
    {
        var desktop = SettingsStore.Desktop(Settings);
        if (index < 0 || index >= desktop.Profiles.Count)
        {
            return Stage;
        }
        var choices = ProfileCycle();
        var next = choices[(choices.ToList().IndexOf(ProfileStage(desktop.Profiles[index])) + 1) % choices.Count];
        return SetProfileStage(index, next.Key());
    }

    /// <summary>Stufen-Wähler im Overlay bei aktivem Profil (W2-OUT): Stufe des Profils setzen (gespeichert).</summary>
    /// <returns>Die danach wirksame Stufe des Profils.</returns>
    public RefineMode SetProfileStage(int index, string stage)
    {
        var desktop = SettingsStore.Desktop(Settings);
        if (index < 0 || index >= desktop.Profiles.Count)
        {
            return Stage;
        }
        var profile = desktop.Profiles[index];
        var target = RefineModes.FromKey(stage);
        if (StageLocked || target.Key() != stage || !ModeSlots.Stages(Settings.Refine).Contains(target))
        {
            if (StageLocked)
            {
                _log.Event("stage.locked", ("profile", true));
            }
            return ProfileStage(profile);
        }
        profile.Stage = target.Key();
        SettingsStore.SetDesktop(Settings, desktop);
        SaveMode();
        if (ActiveProfile?.Index == index)
        {
            ActiveProfile = new ProfileMatch(index, profile);
        }
        _log.Event("stage.set", ("stage", target.Key()), ("profile", true));
        return target;
    }

    /// <summary>Die letzten Einträge fürs Tray (<see cref="RecentHistory"/>).</summary>
    /// <exception cref="IOException">Verlauf nicht lesbar.</exception>
    public async Task<IReadOnlyList<HistoryEntry>> RecentAsync() => RecentHistory.Take(await HistoryIfEnabledAsync());

    /// <summary>
    /// Verlauf nur, wenn er an ist: alte Dateien (z. B. vor einer Richtlinie „Verlauf aus“) sind dann weder im Tray noch
    /// zum erneuten Einfügen oder Neu verarbeiten zu sehen.
    /// </summary>
    /// <exception cref="IOException">Verlauf nicht lesbar.</exception>
    public async Task<IReadOnlyList<HistoryEntry>> HistoryIfEnabledAsync() =>
        Settings.History.Enabled ? await _history.ListAsync(CancellationToken.None) : [];

    /// <summary>
    /// Ergebnis, das gerade ausgegeben wird; sonst null. Der Hinweis „Kopiert“ entsteht mitten in der Ausgabe und sagt so gleich
    /// dazu, wenn die KI ausgefallen ist oder nichts geändert hat.
    /// </summary>
    internal RefinedText? Delivering { get; private set; }

    /// <summary>
    /// Ergebnis ausgeben. Eigener Modus: Die Senke gibt in Konsolen ohne Enter und einzeilig aus (Vertrag Nachtrag V2, F9).
    /// </summary>
    private async Task DeliverAsync(IOutputSink sink, RefinedText refined)
    {
        Delivering = refined;
        try
        {
            await (sink is ICustomModeAwareOutput aware
                ? aware.WriteAsync(refined.Text, refined.Refinement.Custom is not null, CancellationToken.None)
                : sink.WriteAsync(refined.Text, CancellationToken.None));
        }
        finally
        {
            Delivering = null;
        }
    }

    /// <summary>Ob <see cref="LastResult"/> aus einem eigenen Modus stammt (X-5, WD-FIXES).</summary>
    public bool LastResultCustom { get; private set; }

    /// <summary>
    /// X-5 (WD-FIXES, Vertrag V2): Stammt <paramref name="text"/> aus einem eigenen Modus — letztes Ergebnis dieser Sitzung
    /// oder ein Verlaufseintrag mit gleichem Text? Dann gibt die Senke in Konsolen ohne Enter und einzeilig aus. Im Zweifel
    /// (gleicher Text aus beiden Arten) gilt die Regel für eigene Modi, die sichere Seite.
    /// </summary>
    public async Task<bool> IsCustomModeTextAsync(string text)
    {
        if (LastResultCustom && text == LastResult)
        {
            return true;
        }
        try
        {
            return (await HistoryIfEnabledAsync()).Any(e => e.Refinement.Custom is not null && e.Text == text);
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Text fürs erneute Einfügen: letztes Ergebnis dieser Sitzung, sonst der neueste Verlaufseintrag.</summary>
    public async Task<string?> LatestTextAsync()
    {
        if (LastResult.Length > 0)
        {
            return LastResult;
        }
        try
        {
            var history = await HistoryIfEnabledAsync();
            return history.Count > 0 ? history[0].Text : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Neu verarbeiten aus dem Rohtext eines Verlaufseintrags (neuester oder <paramref name="id"/>) mit <paramref name="stage"/>
    /// (Stufe, <c>custom:&lt;id&gt;</c> oder <see cref="ModeSlots.OwnKey"/>), ohne Audio. Ergebnis wie ein Diktat: Ausgabe, neuer
    /// Verlaufseintrag.
    /// </summary>
    /// <returns>"done", "skipped" (ohne KI), "no-entry", "busy", "stage-locked" (IT-Sperre, andere Stufe), "cancelled" oder "error".</returns>
    /// <exception cref="ArgumentException">Unbekannter oder nicht wählbarer Modus.</exception>
    public async Task<string> ReprocessAsync(string stage, string? id = null)
    {
        if (ReprocessRefinement(stage) is not { } refinement)
        {
            _log.Event("stage.locked", ("reprocess", true));
            return "stage-locked";
        }
        if (State != DictationState.Idle)
        {
            return "busy";
        }
        HistoryEntry? entry;
        try
        {
            entry = !Settings.History.Enabled ? null
                : id is null ? (await _history.ListAsync(CancellationToken.None)).FirstOrDefault()
                : await _history.GetAsync(id, CancellationToken.None);
        }
        catch (IOException)
        {
            entry = null;
        }
        if (entry is null)
        {
            return "no-entry";
        }
        LastErrorKey = null;
        LastErrorClass = null;
        State = DictationState.Processing;
        _processing = new CancellationTokenSource();
        var ct = _processing.Token;
        var watch = Stopwatch.StartNew();
        try
        {
            // Alter Eintrag: der Rohtext geht bereinigt auf die Bühne und in den neuen Eintrag (F7). Wie an der Ausgabe werden
            // Zeilentrenner zum Leerzeichen: Ein neuer Umbruch führte beim Einfügen des Ursprungs in eine Konsole die erste Zeile aus.
            var raw = OutputText.CleanForOutput(entry.Raw);
            var refined = await _pipeline.RefineAsync(entry.Raw, entry.Language, refinement, ct);
            LastRaw = raw;
            LastResult = refined.Text;
            LastResultCustom = refinement.Custom is not null;
            LastRefined = refined;
            try
            {
                await DeliverAsync(_output, refined);
            }
            catch (IOException)
            {
                Fail("Error_Output", "OutputFailed");
            }
            await AddHistoryAsync(new DictationResult(raw, entry.Language, entry.DurationMs, refined, entry.SttLabel));
            _log.Event("reprocess", ("status", "ok"), ("stage", LogStage(stage)), ("model", AppLog.ModelName(refined.Model)), ("refineSkipped", refined.Skipped is not null),
                // Wie die dictation-Zeile: warum ohne KI, nur als Fehlerklasse (FOLGE-REPROCESS-LOG).
                ("refineErrorClass", refined.SkippedClass), ("refineUnchanged", refined.Unchanged), ("processingMs", watch.ElapsedMilliseconds), ("output", _output.Kind));
            return LastErrorClass is not null ? "error" : refined.Skipped is null ? "done" : "skipped";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _log.Event("reprocess", ("status", "cancelled"));
            return "cancelled";
        }
        // IOException: Key-Ablage nicht erreichbar (Ausgabe und Verlauf fangen ihre eigenen ab).
        catch (Exception e) when (e is ApiHttpException or ApiNetworkException or ApiNotConfiguredException or LocalNotAvailableException
                                      or IOException)
        {
            Fail(ErrorKey(e), ErrorClass(e));
            _log.Event("reprocess", ("status", "error"), ("errorClass", e.GetType().Name));
            return "error";
        }
        finally
        {
            _processing?.Dispose();
            _processing = null;
            State = DictationState.Idle;
        }
    }

    /// <summary>Verarbeitung für <see cref="ReprocessAsync"/>; null = die IT hat eine andere Stufe festgelegt.</summary>
    /// <exception cref="ArgumentException">Unbekannt, nicht freigeschaltet oder kein solcher eigener Modus.</exception>
    private Refinement? ReprocessRefinement(string stage)
    {
        if (ModeSlots.IsCustom(stage))
        {
            return StageLocked ? null : SelectionRefinement(stage); // dieselbe Auflösung wie bei der Markierung
        }
        var target = RefineModes.FromKey(stage);
        if (target.Key() != stage || !ModeSlots.Stages(Settings.Refine).Contains(target))
        {
            throw new ArgumentException($"Modus nicht wählbar: {stage}", nameof(stage));
        }
        return StageLocked && target != Stage ? null : RefinementOf(WithStage(Settings.Refine, stage));
    }

    /// <summary>
    /// Beendet die Aufnahme der Anweisung, schreibt <paramref name="selection"/> danach um und gibt das Ergebnis aus (ins
    /// gemerkte Ziel, wo es die Markierung ersetzt). Kein Verlaufseintrag und kein <see cref="LastResult"/>: die Markierung
    /// stammt aus fremden Dokumenten. Bei einer IT-Sperre auf „Aus“ geht nichts ans Sprachmodell, ebenso wenig ohne Freischaltung
    /// (Vertrag Nachtrag V7): Die Abläufe fragen vorher, hier gilt es für jeden Aufrufer.
    /// </summary>
    /// <returns>"done" oder "error" (<see cref="LastErrorKey"/>; dann wurde nichts ausgegeben).</returns>
    public async Task<string> StopAndRewriteAsync(string selection)
    {
        if (!IsRecording)
        {
            return State == DictationState.Processing ? "busy" : "not-recording";
        }
        if (State == DictationState.Recording)
        {
            _recorded += _now() - _segmentStart;
        }
        var audio = _recorder.Stop();
        State = DictationState.Processing;
        _processing = new CancellationTokenSource();
        var ct = _processing.Token;
        var watch = Stopwatch.StartNew();
        try
        {
            if (RewriteBlocked)
            {
                Fail("Rewrite_Locked", "StageLocked");
                _log.Event("rewrite", ("status", "error"), ("errorClass", "StageLocked"));
                return "error";
            }
            if (ModeSlots.IsLocked(Settings.Refine, ModeSlots.RewriteKey))
            {
                Fail("Nav_ModesLockedHint", "ModeLocked");
                _log.Event("rewrite", ("status", "error"), ("errorClass", "ModeLocked"));
                return "error";
            }
            // Die Anweisung: nur Erkennung und Regeln, keine Stufe.
            var spoken = await _pipeline.RunAsync(new DictationRequest(audio, Settings.Language, Refinement.Off), ct);
            var instruction = spoken.Text.Trim();
            if (instruction.Length == 0)
            {
                Fail("Rewrite_NoInstruction", "EmptyInstruction");
                _log.Event("rewrite", ("status", "error"), ("errorClass", "EmptyInstruction"));
                return "error";
            }
            var rewriter = Rewriter ?? throw new ApiNotConfiguredException();
            var refined = await rewriter.RewriteAsync(selection, instruction, spoken.Language, ct);
            if (refined.Model is null)
            {
                // Ohne KI kein Ersetzen: die Markierung bliebe sonst stehen, als wäre sie umgeschrieben.
                Fail(refined.Notice == RefineNotice.RawNoKey ? "Selection_NoKey" : "Rewrite_Failed", "RewriteSkipped");
                _log.Event("rewrite", ("status", "error"), ("errorClass", "RewriteSkipped"), ("processingMs", watch.ElapsedMilliseconds));
                return "error";
            }
            // LastRaw/LastResult bleiben beim Diktat: der umgeschriebene Fremdtext gehört weder in Status noch Bühne noch „erneut einfügen“.
            try
            {
                await _output.WriteAsync(refined.Text, CancellationToken.None);
            }
            catch (IOException)
            {
                Fail("Error_Output", "OutputFailed");
            }
            _log.Event("rewrite", ("status", "ok"), ("durationMs", spoken.DurationMs), ("processingMs", watch.ElapsedMilliseconds),
                ("stt", spoken.SttId), ("model", AppLog.ModelName(refined.Model)), ("selectionChars", selection.Length), ("output", _output.Kind));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _log.Event("rewrite", ("status", "cancelled"));
            return "cancelled";
        }
        catch (Exception e) when (e is ApiHttpException or ApiNetworkException or ApiNotConfiguredException or LocalNotAvailableException
                                      or IOException)
        {
            Fail(ErrorKey(e), ErrorClass(e));
            _log.Event("rewrite", ("status", "error"), ("errorClass", e.GetType().Name), ("httpStatus", (e as ApiHttpException)?.StatusCode));
        }
        finally
        {
            _processing?.Dispose();
            _processing = null;
            _recorded = TimeSpan.Zero;
            ActiveProfile = null;
            State = DictationState.Idle;
        }
        return LastErrorClass is null ? "done" : "error";
    }

    /// <summary>
    /// Stufen-Einstellungen mit der Stufe des Profils (sonst unverändert). Eine von der IT gesperrte Stufe schaltet einen
    /// aktiven eigenen Modus ab (Konzept custom-modes.md §4) — <see cref="WithStage"/> übernimmt keine eigenen Modi.
    /// </summary>
    private RefineSettings EffectiveRefine() =>
        StageLocked ? WithStage(Settings.Refine, Settings.Refine.Stage)
        : ActiveProfile is { Profile.Stage.Length: > 0 } m ? WithStage(Settings.Refine, m.Profile.Stage) : Settings.Refine;

    private static RefineSettings WithStage(RefineSettings refine, string stage) => new()
    {
        Stage = stage,
        PromptEnabled = refine.PromptEnabled,
        PolishCleanup = refine.PolishCleanup,
        SummarizeForm = refine.SummarizeForm,
        ParagraphsPolish = refine.ParagraphsPolish,
        ParagraphsBeautify = refine.ParagraphsBeautify,
    };

    /// <summary>Lokalisierungs-Schlüssel eines Fehlers der Pipeline (wie im Diktat).</summary>
    /// <summary>Fehlerklasse für <c>status --json</c>: <c>budget</c> (Monatslimit der Firma, W2-ENR), sonst der Typname.</summary>
    private static string ErrorClass(Exception e) => Core.Api.CompanyProvider.IsBudgetError(e) ? "budget" : e.GetType().Name;

    private static string ErrorKey(Exception e) => e switch
    {
        ApiNotConfiguredException => "Error_NotConfigured",
        _ when Core.Api.CompanyProvider.IsBudgetError(e) => "Error_Budget",
        ApiHttpException => "Error_Http",
        ApiNetworkException => "Error_Network",
        IOException => "Key_StoreError",
        _ => "Error_Local",
    };
}
