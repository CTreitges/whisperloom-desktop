using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App;

/// <summary>Start mit einer kaputten settings.json (<see cref="SettingsRecovery"/>).</summary>
public sealed partial class AppHost
{
    /// <summary>Hinweis, den die App nach dem Start zeigt (Lokalisierungs-Schlüssel): settings.json war zum Teil unlesbar; sonst null.</summary>
    internal string? StartNotice { get; private set; }

    private WhisperLoomSettings LoadSettings()
    {
        var (settings, broken, notice) = SettingsRecovery.Load(Store, Log);
        StartNotice = notice;
        if (broken && settings.Management.ServerUrl.Length > 0)
        {
            // Mit den unlesbaren Feldern fehlen auch Vorgaben der Firma: Der nächste Abgleich holt alles neu statt 304.
            new ManagementCache(Options.DataDir).Load().ForgetETag();
        }
        return settings;
    }
}
