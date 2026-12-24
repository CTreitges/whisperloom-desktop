using System.Diagnostics;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.History;
using WhisperLoom.App.Output;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.App.Services;

/// <summary>
/// „Markierung verarbeiten“ (W2-SEL): eine markierte Textstelle mit einer gewählten Stufe neu verarbeiten (wie „Neu verarbeiten“
/// im Verlauf, nur ohne Audio) und das Ergebnis ausgeben – unter Windows ins gemerkte Ziel, wo es die Markierung ersetzt, sonst in
/// die Zwischenablage. Der Eintrag kommt mit Quelle „Markierung“ in den Verlauf.
/// </summary>
public sealed partial class DictationController
{
    /// <summary>Stufen im Stufen-Wähler der Markierung: alle wählbaren außer „Aus“; mit IT-Sperre nur die gesperrte (bei „Aus“ keine).</summary>
    public IReadOnlyList<RefineMode> SelectionStages()
    {
        if (StageLocked)
        {
            return Stage == RefineMode.Off ? [] : [Stage];
        }
        return [.. RefineModes.SettingsFor(Settings.Refine.PromptEnabled).Where(m => m != RefineMode.Off)];
    }

    /// <summary>
    /// Einträge im Markierungs-Wähler (WD-MODES-UI, R-15): dieselben 4 Plätze wie beim Diktat plus „Eigene“; mit IT-Sperre nur
    /// die gesperrte Stufe. „Nach Anweisung“ auf einer Markierung ist das Umschreiben nach gesprochener Anweisung (Aufrufer).
    /// </summary>
    public IReadOnlyList<ModeEntry> SelectionModes() =>
        StageLocked ? [.. SelectionStages().Select(m => new ModeEntry(m.Key(), ModeSlots.Label(Settings.Refine, m.Key())))]
        : ModeSlots.Selection(Settings.Refine);

    /// <summary>
    /// Einträge des Markierungs-Wählers unter Windows und Linux (EXTRA-UI-SMALL, U2: gleiche Ziffern): <see cref="SelectionModes"/>,
    /// mit IT-Sperre zusätzlich „Nach Anweisung umschreiben …“ (<see cref="ModeSlots.RewriteKey"/>), aber nur freigeschaltet
    /// (Vertrag Nachtrag V7, Prüfung über die eine Liste <see cref="ModeSlots.IsLocked"/>).
    /// </summary>
    public IReadOnlyList<ModeEntry> SelectionPickerModes() =>
        StageLocked && !ModeSlots.IsLocked(Settings.Refine, ModeSlots.RewriteKey)
            ? [.. SelectionModes(), new ModeEntry(ModeSlots.RewriteKey, Localization.Loc.Instance["Selection_Instruction"])]
            : SelectionModes();

    /// <summary>
    /// Wählt <paramref name="key"/> das Umschreiben nach gesprochener Anweisung (Platz „Nach Anweisung“ bzw. Eintrag mit IT-Sperre)?
    /// Groß/klein egal wie in <see cref="ModeSlots.IsLocked"/>, damit Erkennung und Freischaltprüfung dieselben Schreibweisen meinen.
    /// </summary>
    public static bool IsInstruction(string key) =>
        string.Equals(key, ModeSlots.RewriteKey, StringComparison.OrdinalIgnoreCase) || string.Equals(key, "instruct", StringComparison.OrdinalIgnoreCase);

    /// <summary>Verarbeitung einer Markierung: eigener Modus (<c>custom:&lt;id&gt;</c>, „Eigene“ = aktiver bzw. erster) oder Stufe.</summary>
    /// <exception cref="ArgumentException">Nicht wählbar (unbekannt, gesperrt, IT-Sperre).</exception>
    private Refinement SelectionRefinement(string stage)
    {
        if (ModeSlots.IsCustom(stage))
        {
            var refine = Settings.Refine;
            var mode = StageLocked || !CustomModeRules.Unlocked(refine) ? null
                : stage == ModeSlots.OwnKey ? CustomModeRules.Active(refine) ?? refine.CustomModes.FirstOrDefault()
                : CustomModeRules.Find(refine, CustomModeRules.CustomIdOf(stage));
            return mode is null ? throw new ArgumentException($"Modus nicht wählbar: {stage}", nameof(stage)) : Refinement.ForCustom(mode);
        }
        var target = RefineModes.FromKey(stage);
        if (target.Key() != stage || !SelectionStages().Contains(target))
        {
            throw new ArgumentException($"Modus nicht wählbar: {stage}", nameof(stage));
        }
        return RefinementOf(WithStage(Settings.Refine, stage));
    }

    /// <summary>
    /// Verarbeitet <paramref name="selection"/> mit <paramref name="stage"/> und gibt das Ergebnis aus. Ohne KI-Ergebnis wird
    /// nichts ausgegeben (die Markierung bliebe sonst stehen, als wäre sie verarbeitet). Leerraum am Rand der Markierung bleibt
    /// (dreifach geklickte Zeilen enden auf einem Zeilenumbruch).
    /// </summary>
    /// <returns>"done", "error" (<see cref="LastErrorKey"/>), "cancelled" oder "busy".</returns>
    /// <exception cref="ArgumentException">Stufe nicht in <see cref="SelectionStages"/> bzw. kein wählbarer eigener Modus.</exception>
    public async Task<string> ProcessSelectionAsync(string selection, string stage)
    {
        var refinement = SelectionRefinement(stage);
        if (State != DictationState.Idle)
        {
            return "busy";
        }
        LastErrorKey = null;
        LastErrorClass = null;
        State = DictationState.Processing;
        _processing = new CancellationTokenSource();
        var ct = _processing.Token;
        var watch = Stopwatch.StartNew();
        try
        {
            var language = DictationPipeline.EffectiveLanguage(Settings.Language, null);
            // Ohne Randleerraum ans Modell; er kommt danach wieder dazu (KeepEdges).
            var refined = await _pipeline.RefineAsync(selection.Trim(), language, refinement, ct);
            if (!refined.Refined)
            {
                Fail(refined.Notice == RefineNotice.RawNoKey ? "Selection_NoKey" : "Selection_Failed", "RefineSkipped");
                _log.Event("selection", ("status", "error"), ("errorClass", "RefineSkipped"), ("stage", LogStage(stage)));
                return "error";
            }
            var text = KeepEdges(selection, refined.Text);
            try
            {
                // Eigener Modus: in Konsolen ohne Enter und einzeilig, wie beim Diktat (Vertrag Nachtrag V2, F9).
                await (_output is ICustomModeAwareOutput aware
                    ? aware.WriteAsync(text, refinement.Custom is not null, CancellationToken.None)
                    : _output.WriteAsync(text, CancellationToken.None));
            }
            catch (IOException)
            {
                Fail("Error_Output", "OutputFailed");
            }
            // Passwortfeld (UI Automation): nichts merken.
            if (_output is not IPrivateAwareOutput { LastWasPrivate: true })
            {
                await AddSelectionHistoryAsync(selection, text, language, refined);
            }
            _log.Event("selection", ("status", LastErrorClass is null ? "ok" : "error"), ("stage", LogStage(stage)), ("model", AppLog.ModelName(refined.Model)),
                ("selectionChars", selection.Length), ("processingMs", watch.ElapsedMilliseconds), ("output", _output.Kind));
            return LastErrorClass is null ? "done" : "error";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _log.Event("selection", ("status", "cancelled"));
            return "cancelled";
        }
        catch (Exception e) when (e is ApiHttpException or ApiNetworkException or ApiNotConfiguredException or LocalNotAvailableException
                                      or IOException)
        {
            Fail(ErrorKey(e), ErrorClass(e));
            _log.Event("selection", ("status", "error"), ("errorClass", e.GetType().Name), ("httpStatus", (e as ApiHttpException)?.StatusCode));
            return "error";
        }
        finally
        {
            _processing?.Dispose();
            _processing = null;
            State = DictationState.Idle;
        }
    }

    /// <summary>Im Log nur „custom“, nie die ID eines eigenen Modus (vom Namen abgeleitet, Nutzertext).</summary>
    private static string LogStage(string stage) => ModeSlots.IsCustom(stage) ? ModeSlots.OwnKey : stage;

    /// <summary>Leerraum am Anfang und Ende der Markierung um das Ergebnis legen.</summary>
    public static string KeepEdges(string selection, string result)
    {
        var lead = selection[..(selection.Length - selection.TrimStart().Length)];
        var trail = selection[selection.TrimEnd().Length..];
        return selection.Trim().Length == 0 ? result : lead + result.Trim() + trail;
    }

    private async Task AddSelectionHistoryAsync(string selection, string text, string language, RefinedText refined)
    {
        var now = _now();
        var entry = new HistoryEntry(FileHistoryStore.NewId(now), now, language, 0, selection, text, refined.Refinement, "",
            refined.Model, refined.Skipped, Source: HistoryEntry.SourceSelection);
        try
        {
            await _history.AddAsync(entry, CancellationToken.None);
            HistoryChanged?.Invoke();
        }
        catch (IOException)
        {
            _log.Event("history", ("status", "error"));
        }
    }
}
