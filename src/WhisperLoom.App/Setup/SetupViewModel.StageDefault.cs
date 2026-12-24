using WhisperLoom.App.Localization;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Setup;

/// <summary>
/// R-19 (WD-FIXES): Bei der ersten Einrichtung wählt der Schritt „Modus“ „Glätten“ vor, wenn der gewählte Anbieter ein
/// Textmodell hat; sonst bleibt „Aus“ mit einem Satz Grund. Eine schon gespeicherte Einrichtung (Marker
/// <see cref="SetupState.Done"/>), ein gespeicherter anderer Modus oder ein aktiver eigener Modus bleiben unberührt. Ändert
/// der Nutzer den Modus selbst, bleibt seine Wahl auch nach einem Zurück zum Anbieter.
/// </summary>
public sealed partial class SetupViewModel
{
    private bool _stageDefaultOpen;
    private string? _stageDefaultSet;

    /// <summary>Grund, warum „Aus“ vorgewählt ist; leer = kein Hinweis.</summary>
    public string StageDefaultNote
    {
        get => _stageDefaultNote;
        private set => SetProperty(ref _stageDefaultNote, value);
    }

    private string _stageDefaultNote = "";

    private void InitStageDefault() => _stageDefaultOpen = Settings.Stage.Value == RefineMode.Off.Key();

    private void ApplyStageDefault()
    {
        if (!_stageDefaultOpen || _state.Done || Current != SetupStep.Stage)
        {
            return;
        }
        if (Settings.Stage.Value != (_stageDefaultSet ?? RefineMode.Off.Key()))
        {
            _stageDefaultOpen = false; // der Nutzer hat selbst gewählt
            StageDefaultNote = "";
            return;
        }
        // Eine Stufe zu setzen beendet einen eigenen Modus; das darf nur der Nutzer, nicht die Vorwahl. Auch wenn der Modus erst
        // während der Einrichtung aktiv wurde (Tray, Hotkey, CLI).
        Settings.AdoptLiveCustomActive();
        if (Settings.ModesRefine.CustomActive.Length > 0)
        {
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
