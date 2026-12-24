using WhisperLoom.App.Management;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App;

/// <summary>Start mit einer kaputten settings.json (<see cref="SettingsRecovery"/>).</summary>
public sealed partial class AppHost
{
    /// <summary>Hinweis, den die App nach dem Start zeigt (Lokalisierungs-Schlüssel): settings.json war zum Teil unlesbar; sonst null.</summary>
    internal string? StartNotice { get; private set; }

    /// <summary>Gespeicherte Keys nach einem Verlust aller Einstellungen (<see cref="KeyLock"/>).</summary>
    private KeyLock Keys { get; }

    private WhisperLoomSettings LoadSettings()
    {
        var (settings, broken, reset, notice) = SettingsRecovery.Load(Store, Log);
        StartNotice = notice;
        if (reset)
        {
            Keys.Engage(Store.FilePath); // bevor etwas speichert: Danach sähe die Datei gesund aus
            Log.Event("keys", ("status", "locked"));
        }
        if (broken && settings.Management.ServerUrl.Length > 0)
        {
            // Mit den unlesbaren Feldern fehlen auch Vorgaben der Firma: Der nächste Abgleich holt alles neu statt 304.
            new ManagementCache(Options.DataDir).Load().ForgetETag();
        }
        return settings;
    }

    /// <summary>
    /// Nach dem Verlust aller Einstellungen ist keine Erkennung gewählt, und kein Diktat verlässt das Gerät. Gibt der Nutzer den Key der
    /// Erkennung neu ein, hat er ihr Ziel bestätigt: Dann gilt „online“ wie beim ersten Start.
    /// </summary>
    private WhisperLoomSettings WithEngine(WhisperLoomSettings settings)
    {
        if (settings.Engine is null && !Keys.Holds(SecretNames.Stt))
        {
            settings.Engine = "online";
        }
        return settings;
    }
}
