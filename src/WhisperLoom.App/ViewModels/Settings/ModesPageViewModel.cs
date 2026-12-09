using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.ViewModels.Settings;

/// <summary>Eine Auswahl „Platz n“ der Sichtbaren Plätze.</summary>
public sealed partial class SlotViewModel(int index, string label, IReadOnlyList<Choice> choices, Choice selected, Action<int, Choice> changed)
    : ObservableObject
{
    public int Index { get; } = index;

    public string Label { get; } = label;

    public IReadOnlyList<Choice> Choices { get; } = choices;

    [ObservableProperty]
    private Choice _selected = selected;

    partial void OnSelectedChanged(Choice value)
    {
        // Beim Neuaufbau der Liste setzt die ComboBox kurz null: nicht speichern.
        if (value is not null)
        {
            changed(Index, value);
        }
    }
}

/// <summary>
/// Seite „Modi“ (WD-MODES-UI, Vertrag „Bedienung“ und Nachtrag V1 F1; Aufbau nach WD-REVIEW „Seite Modi“): oben „Sichtbare
/// Plätze“ (vier Auswahlen aus eingebauten und eigenen Modi, Vorschau der Leiste, „Standard wiederherstellen“), darunter der
/// aktive eigene Modus und die Liste der eigenen Modi (ModesPageViewModel.Custom.cs). Jede Änderung speichert sofort und
/// schreibt nur ihren Pfad (<see cref="SettingsViewModel.ChangeModes"/>).
/// </summary>
public sealed partial class ModesPageViewModel : SettingsPageViewModel
{
    public ModesPageViewModel(SettingsViewModel session) : base("modes", "TextStage", session)
    {
        BuildBuiltin();
        Rebuild();
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.PromptEnabled))
            {
                Rebuild();
            }
        };
        session.PropertyChanged += OnBuiltinSessionChanged;
        session.WatchLiveMode(OnLiveModeChanged);
    }

    public override void Dispose()
    {
        Session.PropertyChanged -= OnBuiltinSessionChanged;
        Session.UnwatchLiveMode(OnLiveModeChanged);
        base.Dispose();
    }

    /// <summary>
    /// R2 (WD-FIXES Runde 2): Modus über Tray, Overlay, Hotkey oder Bühne gewechselt, während das Fenster offen ist — Auswahl
    /// „Aktiv“ und Markierung der Liste folgen dem Live-Stand (wie G1/G3), „Keiner“ ist danach wählbar.
    /// </summary>
    private void OnLiveModeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DictationController.Stage))
        {
            return;
        }
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnLiveModeChanged(sender, e));
            return;
        }
        if (Session.AdoptLiveCustomActive())
        {
            RebuildCustom();
        }
    }

    public override string TitleKey => "Modes_PageTitle";

    public override string IntroKey => "Modes_PageIntro";

    private RefineSettings Refine => Session.ModesRefine;

    public ObservableCollection<SlotViewModel> Slots { get; } = [];

    /// <summary>Vorschau „Leiste: Aus · … · Eigene“ in der Reihenfolge der Wähler.</summary>
    public string Preview => Loc.Instance.Format("Modes_Preview", string.Join(" · ", ModeSlots.Dictation(Refine).Select(e => e.Label)));

    /// <summary>„Prompt“, „Nach Anweisung“ und eigene Modi sind aus (wie „Prompt“, R-14): Hinweis auf den Schalter darunter.</summary>
    public bool IsLocked => !CustomModeRules.Unlocked(Refine);

    /// <summary>Platz-Auswahlen und Liste neu (nach jeder Änderung der eigenen Modi bzw. der Freischaltung).</summary>
    private void Rebuild()
    {
        var refine = Refine;
        var choices = SlotChoices(refine);
        var effective = CustomModeRules.Slots(refine);
        Slots.Clear();
        for (var i = 0; i < CustomModeRules.SlotCount; i++)
        {
            var selected = choices.FirstOrDefault(c => c.Value == effective[i]) ?? choices[0];
            Slots.Add(new SlotViewModel(i, Loc.Instance.Format("Modes_Slot", i + 1), choices, selected, OnSlotChanged));
        }
        RebuildCustom();
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(IsLocked));
    }

    /// <summary>Eingebaute Modi, dann alle eigenen (keine Obergrenze); gesperrte mit „– gesperrt“.</summary>
    private static List<Choice> SlotChoices(RefineSettings refine)
    {
        var loc = Loc.Instance;
        var choices = CustomModeRules.BuiltinSlotKeys.Select(key => new Choice(key, Locked(refine, key, loc["Stage_" + key]))).ToList();
        choices.AddRange(refine.CustomModes.Select(m =>
            new Choice(CustomModeRules.CustomPrefix + m.Id, Locked(refine, ModeSlots.OwnKey, loc.Format("Modes_CustomChoice", ModeSlots.NameOf(m))))));
        return choices;
    }

    private static string Locked(RefineSettings refine, string key, string label) =>
        ModeSlots.IsLocked(refine, key) ? Loc.Instance.Format("Modes_LockedEntry", label) : label;

    private void OnSlotChanged(int index, Choice choice)
    {
        var current = CustomModeRules.Slots(Refine);
        if (current[index] == choice.Value)
        {
            return;
        }
        Session.ChangeModes(r =>
        {
            // Roh gespeichert wird die wirksame Liste: ungültige Einträge fielen ohnehin auf den Standard zurück.
            var slots = current.ToList();
            slots[index] = choice.Value;
            r.Slots = slots;
        });
        OnPropertyChanged(nameof(Preview));
    }

    /// <summary>„Standard wiederherstellen“: Glätten, Verschönern, Prompt, Nach Anweisung.</summary>
    [RelayCommand]
    private void ResetSlots()
    {
        Session.ChangeModes(r => r.Slots = [.. CustomModeRules.DefaultSlots]);
        Rebuild();
    }
}
