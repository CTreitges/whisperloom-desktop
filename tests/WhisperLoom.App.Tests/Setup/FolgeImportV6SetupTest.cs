using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// FOLGE-IMPORT-V6 M3 (Gesamt-Review Worker14): Der Einrichtungs-Assistent bietet „Nach Anweisung“ an, schaltete es aber
/// nicht frei (nur „Prompt“) — beim Erststart diktierte man still mit „Glätten“. Jede freischaltpflichtige Stufe aus der
/// zentralen Liste (<see cref="ModeSlots"/>) setzt beim Abschluss die Freischaltung mit. Weg: echter Assistent
/// (Schritt „Stufe“ → „Fertig“), gespeicherter Stand neu gelesen, wirksame Stufe wie beim Diktat.
/// </summary>
public sealed class FolgeImportV6SetupTest
{
    private static async Task<WhisperLoomSettings> FinishWithStage(string stage)
    {
        Loc.Instance.SetLanguage("de");
        using var s = new SetupFixture();
        var window = SetupUiTest.Show(s.Vm);
        s.Settings.Stage = s.Settings.Stages.Single(m => m.Value == stage);
        while (s.Vm.Current != SetupStep.Done)
        {
            s.Vm.Next();
        }

        await s.Vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal("", s.Vm.Status);
        window.Close();
        return s.F.Store.Load();
    }

    [AvaloniaFact]
    public async Task Finishing_with_instruct_unlocks_it_so_dictation_really_uses_it()
    {
        var saved = await FinishWithStage("instruct");

        Assert.True(saved.Refine.PromptEnabled); // sonst fiele „Nach Anweisung“ still auf „Glätten“ zurück
        Assert.Equal("instruct", saved.Refine.Stage);
        Assert.Equal("instruct", DictationController.StageOf(saved.Refine).Key());
    }

    [AvaloniaFact]
    public async Task Finishing_with_prompt_still_unlocks_it()
    {
        var saved = await FinishWithStage("prompt");

        Assert.True(saved.Refine.PromptEnabled);
        Assert.Equal("prompt", DictationController.StageOf(saved.Refine).Key());
    }

    [AvaloniaFact]
    public async Task Finishing_with_a_free_stage_does_not_unlock()
    {
        var saved = await FinishWithStage("polish");

        Assert.False(saved.Refine.PromptEnabled);
        Assert.Equal("polish", DictationController.StageOf(saved.Refine).Key());
    }
}
