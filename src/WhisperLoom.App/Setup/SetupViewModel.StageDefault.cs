using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Setup;

/// <summary>
/// R-19 (WD-FIXES): Bei der ersten Einrichtung wählt der Schritt „Modus“ „Glätten“ vor, wenn der gewählte Anbieter ein
/// Textmodell hat; sonst bleibt „Aus“ mit einem Satz Grund. Eine schon gespeicherte Einrichtung (Marker
/// <see cref="SetupState.Done"/>), ein gespeicherter anderer Modus oder ein aktiver eigener Modus bleiben unberührt. Ändert
/// der Nutzer den Modus selbst, bleibt seine Wahl auch nach einem Zurück zum Anbieter. Gilt ein eigener Modus, ist keine Stufe
/// gewählt, und ein Satz sagt es: Jede Wahl hier beendet ihn, auch „Aus“.
/// </summary>
public sealed partial class SetupViewModel
{
    private bool _stageDefaultOpen;
    private string? _stageDefaultSet;

    /// <summary>
    /// Eigener Modus, der beim Diktieren gilt; null = es gilt die Stufe. Freischaltung und Liste der Modi ändert der Assistent
    /// nicht, sie zählen darum auch aus dem Stand der App: Der Modus kann erst seit dem Öffnen angelegt worden sein (Einstellungen).
    /// </summary>
    private CustomMode? OwnMode
    {
        get
        {
            var (copy, live) = (Settings.ModesRefine, Settings.Current.Refine);
            return CustomModeRules.Active(copy) ?? (copy.CustomActive == live.CustomActive ? CustomModeRules.Active(live) : null);
        }
    }

    /// <summary>Auswahl im Schritt „Modus“. Setzen heißt: Der Nutzer hat gewählt.</summary>
    public Choice? StageChoice
    {
        get => OwnMode is null ? Settings.Stage : null;
        set
        {
            if (value is null)
            {
                return;
            }
            _stageDefaultOpen = false;
            StageDefaultNote = "";
            if (value == Settings.Stage)
            {
                Settings.EndCustomMode();
            }
            else
            {
                Settings.Stage = value;
            }
            OnPropertyChanged();
        }
    }

    /// <summary>Grund, warum „Aus“ vorgewählt ist, bzw. welcher eigene Modus gilt; leer = kein Hinweis.</summary>
    public string StageDefaultNote
    {
        get => _stageDefaultNote;
        private set => SetProperty(ref _stageDefaultNote, value);
    }

    private string _stageDefaultNote = "";

    private void InitStageDefault() => _stageDefaultOpen = Settings.Stage.Value == RefineMode.Off.Key();

    private void ApplyStageDefault()
    {
        if (Current != SetupStep.Stage)
        {
            return;
        }
        Settings.AdoptLiveCustomActive(); // erst während der Einrichtung gewählt (Tray, Hotkey, CLI)
        OnPropertyChanged(nameof(StageChoice));
        if (OwnMode is { } own)
        {
            // Eine Stufe zu setzen beendet ihn; das darf nur der Nutzer, nicht die Vorwahl.
            StageDefaultNote = Loc.Instance.Format("Setup_StageOwnMode", ModeSlots.NameOf(own));
            return;
        }
        if (!_stageDefaultOpen || _state.Done)
        {
            StageDefaultNote = "";
            return;
        }
        if (Settings.Stage.Value != (_stageDefaultSet ?? RefineMode.Off.Key()))
        {
            _stageDefaultOpen = false; // der Nutzer hat selbst gewählt
            StageDefaultNote = "";
            return;
        }
        var key = HasTextModel() ? RefineMode.Polish.Key() : RefineMode.Off.Key();
        Settings.Stage = Settings.Stages.First(c => c.Value == key);
        _stageDefaultSet = key;
        StageDefaultNote = key == RefineMode.Off.Key() ? Loc.Instance["Fix_SetupStageNoTextModel"] : "";
    }

    /// <summary>Der Zugang für Text (Anbieter „wie Erkennung“ oder eigener) kann Text verbessern, soweit bekannt.</summary>
    private bool HasTextModel()
    {
        var s = Settings;
        var same = s.LlmProvider.Value == LlmSettings.Same;
        if (same && s.Local.Engine.Value == "offline")
        {
            return false;
        }
        var provider = s.Providers.ById(same ? s.SttProvider.Value : s.LlmProvider.Value);
        return provider.HasLlm && provider.Api != ApiStyle.ElevenLabs;
    }
}
