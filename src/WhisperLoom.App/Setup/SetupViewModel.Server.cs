using WhisperLoom.App.Localization;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.Core.Api;

namespace WhisperLoom.App.Setup;

/// <summary>
/// TP-WSETUP: Erkennung über einen eigenen Server (Anbieter ohne feste Adresse, z. B. „Eigener Server (OpenAI-kompatibel)“).
/// Der Schritt Erkennung fragt dann Server-Adresse und optional das Modell ab; „Weiter“ und „Fertig“ gehen erst mit einer
/// gültigen Adresse weiter. Eine ungültige Adresse übernimmt die Arbeitskopie nicht (Prüfung wie unter Erkennung,
/// <see cref="ViewModels.SettingsViewModel.SttBaseUrl"/>), gespeichert wird erst mit „Fertig“ bzw. „Später fortsetzen“.
/// </summary>
public sealed partial class SetupViewModel
{
    private const string UrlPath = "stt.baseUrl";

    private bool _serverTried;

    /// <summary>Zuletzt eingegebene ungültige Adresse (nicht in der Arbeitskopie); null = keine.</summary>
    private string? _invalidServerUrl;

    /// <summary>Im Adressfeld steht beim Neuaufbau eine halb getippte Adresse, die noch nicht übernommen ist.</summary>
    private bool _unfinishedServerUrl;

    /// <summary>Online mit einem Anbieter, der eine eigene Adresse braucht: Felder für Server-Adresse und Modell zeigen.</summary>
    public bool ShowServer => ShowOnline && Settings.SttProvider is { } p && ProviderCatalog.Find(p.Value) is { } provider
        // Auch bei einem festen Anbieter mit eigener Adresse: Diktate und Key gehen dorthin, das darf nicht verborgen sein.
        && (provider.NeedsUrl || Settings.SttBaseUrl.Length > 0);

    /// <summary>Server-Adresse; ungültig → Fehler an der Zeile, die Arbeitskopie behält die alte Adresse.</summary>
    public string ServerUrl
    {
        get => Settings.SttBaseUrl;
        set
        {
            Settings.SttBaseUrl = value;
            _invalidServerUrl = Settings.Errors[UrlPath].Length > 0 ? value : null;
            RaiseServer();
        }
    }

    /// <summary>false = von IT gesperrte Adresse: zeigen, wohin es geht, aber nicht ändern lassen.</summary>
    public bool ServerUrlEditable => Settings.Editable[UrlPath];

    /// <summary>Modell-ID des Servers; leer = Standard des Servers.</summary>
    public string ServerModel
    {
        get => Settings.SttModel;
        set => Settings.SttModel = value;
    }

    /// <summary>Weg vollständig: kein eigener Server gewählt, oder Adresse gesetzt und ohne Fehler.</summary>
    public bool ServerReady => !ShowServer || (Settings.SttBaseUrl.Length > 0 && Settings.Errors[UrlPath].Length == 0);

    /// <summary>Fehler an der Adresszeile: ungültige Eingabe, sonst – nach einem Weiter-Versuch – die fehlende Adresse.</summary>
    public string ServerError
    {
        get
        {
            if (!ShowServer)
            {
                return "";
            }
            var invalid = Settings.Errors[UrlPath];
            if (invalid.Length > 0)
            {
                return invalid;
            }
            return _serverTried && Settings.SttBaseUrl.Length == 0 ? Loc.Instance["Setup_ServerUrlMissing"] : "";
        }
    }

    /// <summary>„Weiter“ im Schritt Erkennung ohne gültige Adresse: Fehler zeigen und bleiben.</summary>
    private bool BlockedByServer()
    {
        if (ServerReady)
        {
            return false;
        }
        _serverTried = true;
        RaiseServer();
        return true;
    }

    /// <summary>
    /// Neue Arbeitskopie: Ein getippter Key und der Fehler einer ungültigen Adresse bleiben stehen, solange es derselbe Server
    /// ist (Anbieter und Adresse). Sonst ginge der Key an einen, für den er nicht gedacht war.
    /// </summary>
    /// <returns>false, wenn ein getippter Key wegfällt.</returns>
    private bool KeepServerInput(SettingsViewModel old, SettingsViewModel fresh)
    {
        var sameServer = fresh.SttProvider.Value == old.SttProvider.Value && fresh.SttBaseUrl == old.SttBaseUrl;
        if (sameServer)
        {
            fresh.SttKey.TakeInput(old.SttKey);
        }
        if (sameServer && fresh.Editable[UrlPath] && _invalidServerUrl is { } typed)
        {
            fresh.SttBaseUrl = typed;
        }
        else
        {
            _invalidServerUrl = null;
        }
        return fresh.SttKey.NewValue == old.SttKey.NewValue;
    }

    /// <summary>
    /// Soll das Fenster den Text im Adressfeld vor einem Neuaufbau übernehmen? Ja, wenn er neu und gültig ist. Halb getippte
    /// Adressen bleiben im Feld, damit der Nutzer weitertippen kann; geprüft werden sie beim Verlassen.
    /// </summary>
    internal bool TakesServerUrl(string? text)
    {
        var isNew = text is not null && text != ServerUrl;
        var valid = isNew && SettingsValidation.BaseUrl(text!.Trim(), Settings.SttProvider.Value) is null;
        _unfinishedServerUrl = isNew && !valid;
        return valid;
    }

    private void RaiseServer()
    {
        OnPropertyChanged(nameof(ShowServer));
        OnPropertyChanged(nameof(ServerReady));
        OnPropertyChanged(nameof(ServerError));
    }

    /// <summary>Anbieter oder Arbeitskopie gewechselt: Adresse, Modell und Sperre sind andere.</summary>
    private void RaiseServerFields()
    {
        RaiseServer();
        OnPropertyChanged(nameof(ServerUrl));
        OnPropertyChanged(nameof(ServerModel));
        OnPropertyChanged(nameof(ServerUrlEditable));
    }

    private void OnErrorsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => RaiseServer();
}
