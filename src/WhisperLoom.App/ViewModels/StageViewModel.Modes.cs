using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Design;
using WhisperLoom.App.Services;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// Modus-Wähler der Bühne (WD-MODES-UI, R-27): der Chip „Stufe: …“ öffnet denselben Wähler wie im Overlay — „Aus“ (0) +
/// 4 Plätze + „Eigene“; Tipp auf „Eigene“ lässt ihn offen (erneuter Tipp schaltet weiter), Rechtsklick listet alle eigenen Modi.
/// </summary>
public sealed partial class StageViewModel
{
    private readonly Action? _openModes;
    private StagePickerViewModel? _stagePicker;

    [ObservableProperty]
    private bool _isStagePickerOpen;

    public StagePickerViewModel StagePicker => _stagePicker ??= CreatePicker();

    [RelayCommand]
    private void ToggleStagePicker()
    {
        if (!IsStagePickerOpen)
        {
            RefreshPicker();
        }
        IsStagePickerOpen = !IsStagePickerOpen;
    }

    private StagePickerViewModel CreatePicker()
    {
        var refine = Controller.Settings.Refine;
        var picker = new StagePickerViewModel(ModeSlots.Dictation(refine), Controller.ActiveModeKey, ModeSlots.Customs(refine), zeroForOff: true);
        picker.Chosen += Choose;
        picker.Cancelled += () => IsStagePickerOpen = false;
        picker.EditRequested += () =>
        {
            IsStagePickerOpen = false;
            _openModes?.Invoke();
        };
        return picker;
    }

    private void Choose(string key)
    {
        try
        {
            Controller.SelectMode(key);
        }
        catch (ArgumentException)
        {
            return;
        }
        RefreshPicker();
        IsStagePickerOpen = key == ModeSlots.OwnKey;
    }

    private void RefreshPicker()
    {
        var refine = Controller.Settings.Refine;
        _stagePicker?.Update(ModeSlots.Dictation(refine), Controller.ActiveModeKey, ModeSlots.Customs(refine));
    }
}
