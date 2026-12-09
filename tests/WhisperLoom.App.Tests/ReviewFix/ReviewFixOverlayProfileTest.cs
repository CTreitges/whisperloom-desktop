using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// X-2 (WD-FIXES): Bei aktivem App-Profil mit eigener Stufe bot der Overlay-Wähler eigene Modi an, der Tipp wirkte sichtbar
/// nicht (das Profil gewinnt in <c>EffectiveRefine</c>). Jetzt: Hinweis statt Wahl, Modus und Anzeige bleiben. Weg: echter
/// <see cref="InputFlow"/> mit Diktat-Hotkey, Overlay-Wähler, gerendertes <see cref="Design.StagePicker"/>.
/// Nachbarweg: ohne Profil wirkt der eigene Modus wie bisher.
/// </summary>
public sealed class ReviewFixOverlayProfileTest : IDisposable
{
    private readonly InsertRig _rig = new();
    private readonly FakePresenter _ui = new();
    private readonly ControllerFixture _f;
    private readonly InputFlow _flow;

    public ReviewFixOverlayProfileTest()
    {
        var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste, () => _f!.Controller.Settings.Output);
        var settings = new WhisperLoomSettings
        {
            Refine = new RefineSettings
            {
                Stage = "beautify",
                PromptEnabled = true,
                CustomModes = [new CustomMode { Id = "brief", Name = "Brief", Instruction = "Schreib einen Brief." }],
            },
        };
        _f = new ControllerFixture(settings, sink);
        _f.Pipeline.RawText = "Hallo Welt";
        _flow = new InputFlow(_f.Controller, sink, _ui, () => _rig.Windows.Current, _ => { },
            _ => new WindowInfo("notepad", "Unbenannt - Editor"));
    }

    public void Dispose() => _f.Dispose();

    private void AddProfile(string stage)
    {
        var desktop = SettingsStore.Desktop(_f.Controller.Settings);
        desktop.Profiles.Add(new AppProfile { Process = "notepad", Stage = stage });
        SettingsStore.SetDesktop(_f.Controller.Settings, desktop);
    }

    private static Window Render(Design.StagePickerViewModel picker)
    {
        var window = new Window { Width = 420, Height = 520, Content = new Design.StagePicker { DataContext = picker } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static TextBlock HintText(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "HintText");

    [AvaloniaFact]
    public async Task X2_profile_with_own_stage_blocks_custom_modes_with_a_hint()
    {
        Loc.Instance.SetLanguage("de");
        AddProfile("polish");
        await _flow.HandleAsync(HotkeyAction.Toggle);
        var picker = _flow.Overlay.StagePicker!;
        _flow.Overlay.ToggleStagesCommand.Execute(null);
        var window = Render(picker);
        var stageBefore = _flow.Overlay.Stage;
        var own = picker.Options.Single(o => o.IsOwn);

        picker.Pick(own);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Loc.Instance["Fix_PickerCustomInProfile"], picker.Hint);
        Assert.True(HintText(window).IsEffectivelyVisible);
        Assert.Null(CustomModeRules.CustomIdOf(_f.Controller.ActiveModeKey));
        Assert.Equal(stageBefore, _flow.Overlay.Stage);
        Assert.True(_flow.Overlay.IsStagePickerOpen);
        HelpButtonTest.Snap(window, "WD-FIXES-X-2.png");

        picker.OpenOwnList();
        picker.PickOwn(picker.OwnModes.Single());
        Assert.Equal(Loc.Instance["Fix_PickerCustomInProfile"], picker.Hint);
        Assert.Null(CustomModeRules.CustomIdOf(_f.Controller.ActiveModeKey));

        picker.Pick(picker.Options.Single(o => o.Key == "beautify"));
        Assert.Null(picker.Hint);
        Assert.Equal("beautify", SettingsStore.Desktop(_f.Controller.Settings).Profiles[0].Stage);
    }

    [AvaloniaFact]
    public async Task X2_without_profile_the_custom_mode_still_applies()
    {
        Loc.Instance.SetLanguage("de");
        await _flow.HandleAsync(HotkeyAction.Toggle);
        var picker = _flow.Overlay.StagePicker!;

        picker.OpenOwnList();
        picker.PickOwn(picker.OwnModes.Single());

        Assert.Null(picker.Hint);
        Assert.Equal("brief", CustomModeRules.CustomIdOf(_f.Controller.ActiveModeKey));
    }

    [AvaloniaFact]
    public async Task X2_profile_without_own_stage_does_not_block()
    {
        AddProfile("");
        await _flow.HandleAsync(HotkeyAction.Toggle);

        Assert.Null(_flow.Overlay.StagePicker!.CustomBlockedHint);
    }
}
