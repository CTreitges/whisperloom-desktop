using WhisperLoom.App.Management;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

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
        else
        {
            try
            {
                Keys.Settle();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Event("keys", ("status", "error"), ("errorClass", e.GetType().Name)); // vor dem nächsten Speichern noch einmal
            }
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
    /// Erkennung neu ein, hat er ihr Ziel bestätigt: Dann gilt „online“ wie beim ersten Start. Ebenso, wenn das Gerät wieder bei der
    /// Firma angemeldet ist und sie das Ziel festlegt: Einen eigenen Key kann der Nutzer dort nicht eingeben. Erst nach dem ersten
    /// Abgleich, denn bis dahin gilt noch die Richtlinie von früher, womöglich die einer anderen Firma.
    /// </summary>
    private WhisperLoomSettings WithEngine(WhisperLoomSettings settings, PolicySettings policy)
    {
        var company = settings.Management is { ServerUrl.Length: > 0, State: "approved", LastSync: > 0 }
            && CompanySecretStore.TargetFixed(policy, SecretNames.Stt);
        if (settings.Engine is null && (company || !Keys.Holds(SecretNames.Stt)))
        {
            settings.Engine = "online";
        }
        return settings;
    }
}
