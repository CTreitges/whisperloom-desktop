namespace WhisperLoom.Core.Contracts;

/// <summary>Rohtext einer Erkennung plus — wenn der Erkenner sie meldet — die erkannte Sprache.</summary>
public sealed record TranscriptResult(string Text, string? DetectedLanguage = null)
{
    public override string ToString() => $"TranscriptResult(text={Text.Length} Zeichen, detectedLanguage={DetectedLanguage})";
}

/// <summary>Was der Nutzer über die Textverbesserung wissen soll.</summary>
public enum RefineNotice
{
    None,

    /// <summary>Ein Modus war gewählt, die KI ist aber ausgefallen: Es kam der Rohtext.</summary>
    RawOnly,

    /// <summary>Wie <see cref="RawOnly"/>, weil an der Adresse des KI-Anbieters der Key fehlt.</summary>
    RawNoKey,

    /// <summary>Die KI hat geantwortet und nichts geändert.</summary>
    Unchanged,
}

/// <summary>
/// Ergebnis von KI und Regeln (Port von <c>Refined</c>, <c>Dictation.kt</c>) — für ein Diktat wie für das
/// Neu-Verarbeiten aus dem Rohtext.
/// </summary>
/// <param name="Text">Fertiger Text nach den Regeln — mit KI-Fassung oder, ohne KI, aus dem Rohtext.</param>
/// <param name="Model">Womit verbessert wurde, als Anzeige; null = ohne KI.</param>
/// <param name="Skipped">Warum ohne KI, obwohl eine Stufe gewählt war; null = nicht gescheitert.</param>
/// <param name="Note">Hinweis, der den Text nicht betrifft (z. B. online gescheitert, lokal verbessert).</param>
/// <param name="SkippedClass">
/// TS-WSTUFEN (additiv): Fehlerklasse zu <paramref name="Skipped"/>, fürs Log (z. B. <see cref="RefineTruncatedException"/>);
/// null = nicht an einem Fehler gescheitert.
/// </param>
/// <param name="ControlChars">
/// Audit F7 (additiv): wie viele Steuerzeichen aus den KI-Antworten entfernt oder ersetzt wurden, bei einem Diktat dazu die
/// aus der Erkennung. Gezählt wird nach <c>TextCleanup</c>; was dort abgelehnt wird (zu lang, abgeschnitten), fehlt. Nur fürs Log.
/// </param>
/// <param name="Unchanged">Die KI hat den Rohtext so zurückgegeben, wie er war (Leerzeichen zählen nicht, Zeilenumbrüche schon).</param>
/// <param name="KeyMissing">Ohne KI, weil der Zugang keinen Key hat (<see cref="Api.ApiAccess.KeyElsewhere"/>); nur mit <paramref name="Skipped"/>.</param>
public sealed record RefinedText(
    Refinement Refinement,
    string Text,
    string? Model = null,
    string? Skipped = null,
    string? Note = null,
    string? SkippedClass = null,
    int ControlChars = 0,
    bool Unchanged = false,
    bool KeyMissing = false)
{
    /// <summary>Mit KI bearbeitet.</summary>
    public bool Refined => Model is not null;

    /// <summary>Hinweis für den Nutzer; <see cref="RefineNotice.None"/> auch, wenn er die KI selbst übersprungen hat.</summary>
    public RefineNotice Notice => Skipped is not null ? KeyMissing ? RefineNotice.RawNoKey : RefineNotice.RawOnly : Unchanged ? RefineNotice.Unchanged : RefineNotice.None;

    /// <summary>Ohne Text: ein Log darf nie ein Diktat zeigen.</summary>
    public override string ToString() =>
        $"RefinedText(refinement={Refinement}, text={Text.Length} Zeichen, model={Model}, skipped={Skipped}, note={Note}, skippedClass={SkippedClass}, controlChars={ControlChars}, unchanged={Unchanged}, keyMissing={KeyMissing})";
}

/// <summary>Ein fertiges Diktat (Port von <c>Dictation</c>): Rohtext der Erkennung und was daraus wurde.</summary>
/// <param name="Raw">Rohtext der Erkennung, vor KI und Regeln; leer = nichts erkannt.</param>
/// <param name="Language">Wirksame Sprache (bei "auto" die erkannte).</param>
/// <param name="SttLabel">Womit erkannt wurde, als Anzeige (nach einem Ausfall der Fallback-Anbieter).</param>
/// <param name="UsedSttFallback">Der erste Erkenner ist gescheitert, der Fallback hat geliefert.</param>
/// <param name="SttId">
/// WLD-INT-15 (additiv): Anbieter-ID dazu (<see cref="ITranscriptionBackend.Id"/>), fürs Log; null = unbekannt.
/// </param>
public sealed record DictationResult(
    string Raw,
    string Language,
    long DurationMs,
    RefinedText Result,
    string SttLabel,
    bool UsedSttFallback = false,
    string? SttId = null)
{
    /// <summary>Was ausgegeben wird.</summary>
    public string Text => Result.Text;

    /// <summary>Ohne Text, wie <see cref="RefinedText.ToString"/>.</summary>
    public override string ToString() =>
        $"DictationResult(raw={Raw.Length} Zeichen, language={Language}, durationMs={DurationMs}, " +
        $"result={Result}, sttLabel={SttLabel}, usedSttFallback={UsedSttFallback})";
}
