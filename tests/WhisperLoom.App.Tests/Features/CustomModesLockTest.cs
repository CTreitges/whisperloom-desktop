using Avalonia.Headless.XUnit;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// WD-MODES-CORE: eine von der IT gesperrte Stufe schaltet einen aktiven eigenen Modus ab (Konzept custom-modes.md §4),
/// sonst ginge der Diktattext trotz gesperrtem „Aus“ mit der eigenen Anweisung an das Textmodell.
/// </summary>
public sealed class CustomModesLockTest : IDisposable
{
    private readonly ControllerFixture _f;

    public CustomModesLockTest()
    {
        var settings = new WhisperLoomSettings { Refine = new RefineSettings { Stage = "off", PromptEnabled = true, CustomActive = "mail" } };
        settings.Refine.CustomModes.Add(new CustomMode { Id = "mail", Name = "Mail", Instruction = "Schreib das als E-Mail." });
        _f = new ControllerFixture(settings);
    }

    public void Dispose() => _f.Dispose();

    private async Task<Refinement> DictateAsync()
    {
        _f.Controller.Start();
        await _f.Controller.StopAsync();
        return (await _f.History.ListAsync(CancellationToken.None))[0].Refinement;
    }

    [AvaloniaFact]
    public async Task Active_custom_mode_applies_without_it_lock()
    {
        Assert.Equal(RefineMode.Instruct, (await DictateAsync()).Mode);
    }

    [AvaloniaFact]
    public async Task It_locked_stage_switches_the_custom_mode_off()
    {
        _f.Controller.Policy = new PolicySettings { Locked = ["refine.stage"] };

        Assert.Equal(RefineMode.Off, (await DictateAsync()).Mode);
    }
}
