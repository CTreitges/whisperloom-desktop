using WhisperLoom.App.Services;

namespace WhisperLoom.App.Platform.Windows.TextOutput;

/// <summary>
/// Die Logzeile zu einer Einfügung, nur Metadaten: Ergebnis, Programmname und Fokus-Klasse des Fensters, das die Eingabe bekam,
/// dazu die Zahl der entfernten Steuerzeichen. Nie Text, Fenstertitel oder Pfad: Der Datenschutztext der App
/// (<c>Settings_PrivacyNote</c>, <c>Help_privacy_Body</c>) nennt das Programm und verspricht, dass kein Diktattext dabei ist.
/// </summary>
internal static class InsertLog
{
    public static void Write(AppLog log, InsertOutcome outcome, InsertReport? report, int controlChars) => log.Event(
        "insert",
        ("status", outcome.ToString()),
        ("process", report?.Process),
        ("sameTarget", report?.SameTarget),
        ("focusClass", report?.FocusClass),
        ("controlChars", controlChars));
}
