using WhisperLoom.App.Management;
using WhisperLoom.App.Services;

namespace WhisperLoom.App;

/// <summary>Proxy-Teil des Hosts (WL-PROXY): Hinweis und Log, wenn statt der eigenen Adresse der System-Proxy gilt.</summary>
public sealed partial class AppHost
{
    private string? _proxyFallback;

    /// <summary>Beim Start, bevor Fenster oder Abgleich die Proxy-Adresse ändern können: <see cref="OwnKeyTargets.Upgrade"/>.</summary>
    private void UpgradeKeyTargets(OwnKeyTargets own)
    {
        try
        {
            own.Upgrade(Controller.Settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nicht schreibbar: Der alte Stand gilt weiter, solange die Adresse gleich bleibt (OwnKeyTargets.Allows).
            Log.Event("own_key_targets", ("status", "upgrade_failed"), ("errorClass", e.GetType().Name));
        }
    }

    /// <summary>
    /// Prüft die Proxy-Einstellung jetzt und nach jeder Änderung (Fenster, Neuladen, Abgleich). Gilt statt der eigenen Adresse
    /// der System-Proxy, steht das im Log; bei einer kaputten Adresse ruft es zusätzlich <paramref name="notify"/>.
    /// </summary>
    /// <param name="notify">Zeigt den Hinweis zum Lokalisierungs-Schlüssel.</param>
    internal void WatchProxy(Action<string> notify)
    {
        Check();
        Controller.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Controller.Settings))
            {
                Check();
            }
        };

        void Check()
        {
            var desktop = SettingsStore.Desktop(Controller.Settings);
            var reason = HttpClients.FallbackReason(desktop);
            if (reason == _proxyFallback)
            {
                return;
            }
            _proxyFallback = reason;
            HttpClients.LogFallback(Log, desktop);
            if (reason == HttpClients.InvalidAddress)
            {
                // Feste Werte blendet das Einstellungsfenster aus: Dann kann nur die IT die Adresse ändern.
                notify(Controller.Policy.IsLocked("desktop.proxyUrl") ? HttpClients.InvalidManagedKey : HttpClients.InvalidAddressKey);
            }
        }
    }
}
