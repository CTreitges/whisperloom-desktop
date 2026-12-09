namespace WhisperLoom.Core.Settings;

/// <summary>
/// Art einer Import-Warnung, die nicht zu eigenen Modi gehört (EXTRA-IMPORT-WARN). Die Warnungen zu eigenen Modi stehen
/// in <see cref="CustomModeWarningKind"/>.
/// </summary>
public enum ImportWarningKind
{
    /// <summary>Die Datei enthält Keys (<c>secrets</c>); die übernimmt nur „WhisperLoom provision“.</summary>
    SecretsIgnored,

    /// <summary>Die Datei enthält eine Richtlinie (<c>policy</c>); die übernimmt nur „WhisperLoom provision“.</summary>
    PolicyIgnored,

    /// <summary>Die Datei enthält <c>management</c> (Firmen-Anbindung, Gerätezustand); das übernimmt kein Import.</summary>
    ManagementIgnored,
}

/// <summary>
/// Eine Import-Warnung als Daten, damit die Oberfläche sie übersetzt anzeigt (Vorbild <see cref="CustomModeWarning"/>).
/// <paramref name="Text"/> ist der deutsche Klartext aus <see cref="ImportPreview.Warnings"/> (CLI); Keys und Richtlinie
/// teilen sich dort eine Zeile, hier hat jede Art ihren Eintrag.
/// </summary>
public sealed record ImportWarning(ImportWarningKind Kind, string Text);
