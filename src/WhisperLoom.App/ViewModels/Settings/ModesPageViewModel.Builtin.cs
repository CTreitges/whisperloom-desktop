using System.ComponentModel;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.ViewModels.Settings;

/// <summary>
/// Seite „Modi“, Teil „Standard-Modus“ und „Eingebaute Modi“ (WD-MENU, R-4): Stufe, Optionen und Modell je Modus, vorher auf
/// „Text“ (Stufe, Stufen-Optionen, KI-Anbieter › Erweitert). Nur verschoben – Werte, Pfade und Speichern wie vorher.
/// </summary>
public sealed partial class ModesPageViewModel
{
    private static readonly string[] Cleanups = ["plain", "clean", "readable"];
    private static readonly string[] Forms = ["auto", "prose"];

    public IReadOnlyList<Choice> CleanupChoices { get; private set; } = [];

    public IReadOnlyList<Choice> FormChoices { get; private set; } = [];

    public CustomChoiceViewModel StagePolish { get; private set; } = null!;

    public CustomChoiceViewModel StageBeautify { get; private set; } = null!;

    public CustomChoiceViewModel StageSummarize { get; private set; } = null!;

    public CustomChoiceViewModel StagePrompt { get; private set; } = null!;

    private RefineSettings WorkingRefine => Session.Working.Refine;

    public Choice PolishCleanup
    {
        get => SettingsViewModel.Pick(CleanupChoices, WorkingRefine.PolishCleanup);
        set => Write(() => WorkingRefine.PolishCleanup = value.Value);
    }

    public Choice SummarizeForm
    {
        get => SettingsViewModel.Pick(FormChoices, WorkingRefine.SummarizeForm);
        set => Write(() => WorkingRefine.SummarizeForm = value.Value);
    }

    public bool ParagraphsPolish { get => WorkingRefine.ParagraphsPolish; set => Write(() => WorkingRefine.ParagraphsPolish = value); }

    public bool ParagraphsBeautify { get => WorkingRefine.ParagraphsBeautify; set => Write(() => WorkingRefine.ParagraphsBeautify = value); }

    /// <summary>Optionen und Modellwahl je Modus; im Konstruktor einmal aufgebaut.</summary>
    private void BuildBuiltin()
    {
        var loc = Loc.Instance;
        var s = Session;
        CleanupChoices = [.. Cleanups.Select(c => new Choice(c, loc["Cleanup_" + c], loc["Cleanup_" + c + "_Desc"]))];
        FormChoices = [.. Forms.Select(f => new Choice(f, loc["Form_" + f], loc["Form_" + f + "_Desc"]))];
        StagePolish = Picker(StageOptions(), () => s.ModelPolish, v => s.ModelPolish = v);
        StageBeautify = Picker(StageOptions(), () => s.ModelBeautify, v => s.ModelBeautify = v);
        StageSummarize = Picker(StageOptions(), () => s.ModelSummarize, v => s.ModelSummarize = v);
        StagePrompt = Picker(StageOptions(), () => s.ModelPrompt, v => s.ModelPrompt = v);
    }

    private void Write(Action write)
    {
        write();
        Session.Touch();
    }

    /// <summary>Anbieter gewechselt bzw. Modelle vom Server geladen (Seite „Text“): Listen der Modellwahl neu.</summary>
    private void OnBuiltinSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.LlmProvider) or nameof(SettingsViewModel.SttProvider))
        {
            RefreshStagePickers();
        }
    }

    internal void RefreshStagePickers()
    {
        foreach (var picker in new[] { StagePolish, StageBeautify, StageSummarize, StagePrompt })
        {
            picker.SetOptions(StageOptions());
        }
    }

    /// <summary>„Wie Erkennung“ nutzt die Textmodelle des Erkennungs-Anbieters.</summary>
    private IReadOnlyList<ModelOption> LlmModels =>
        Session.Providers.ById(Session.LlmProvider.Value == LlmSettings.Same ? Session.SttProvider.Value : Session.LlmProvider.Value).LlmModels ?? [];

    private IEnumerable<Choice> StageOptions() =>
        ModelPickerViewModel.Combine(Loc.Instance["Model_SameAsAccess"], LlmModels, Session.CachedServerModels("llm", ModelKind.Llm));
}
