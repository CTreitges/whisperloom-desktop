using Avalonia.Headless.XUnit;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Windows;

/// <summary>
/// Markierungs-Wähler unter Windows: Er hat nie den Fokus, alle Tasten kommen über den Hook (<see cref="InputFlow.PickerKey"/>). Die
/// Liste hinter „Eigene“ geht auch so auf, und Enter wählt die Zeile, die in ihr markiert ist, nicht die Zeile darüber.
/// </summary>
public sealed class SelectionOwnListTest : IDisposable
{
    private readonly InsertRig _rig = new();
    private readonly FakeSelectionPresenter _picker = new();
    private readonly RecordingPipeline _pipeline = new();
    private readonly ControllerFixture _f;
    private readonly InputFlow _flow;

    public SelectionOwnListTest()
    {
        Loc.Instance.SetLanguage("de");
        var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste);
        _f = new ControllerFixture(ModesUiKit.Settings(customs: 3), sink, pipeline: _pipeline);
        _flow = new InputFlow(_f.Controller, sink, new FakePresenter(), () => _rig.Windows.Current, _ => { }, _ => new WindowInfo("notepad", "Unbenannt - Editor"))
        {
            Selection = SelectionTesting.Wiring(_rig, ui: _picker),
        };
    }

    public void Dispose() => _f.Dispose();

    private void Press(int vk, HotkeyModifiers mods = HotkeyModifiers.None) => _flow.PickerKey(new Hotkey(mods, vk));

    private async Task<Design.StagePickerViewModel> OpenOnOwnAsync()
    {
        _rig.Keys.Selection = "das ist ein test";
        await _flow.HandleAsync(HotkeyAction.Selection);
        var picker = _picker.Picker!;
        Press(0x26); // ↑ rundum auf die letzte Zeile
        Assert.True(picker.HighlightedOption!.IsOwn);
        return picker;
    }

    private async Task WaitClosedAsync()
    {
        for (var i = 0; i < 200 && (_f.Controller.State != DictationState.Idle || _flow.Picker is not null || _pipeline.LastRefinement is null); i++)
        {
            await Task.Delay(10);
        }
    }

    [AvaloniaTheory]
    [InlineData(0x5D, HotkeyModifiers.None)] // Kontextmenü-Taste
    [InlineData(0x79, HotkeyModifiers.Shift)] // Umschalt+F10
    public async Task Menu_key_opens_the_list_and_enter_picks_its_highlighted_row(int vk, HotkeyModifiers mods)
    {
        var picker = await OpenOnOwnAsync();

        Press(vk, mods);
        Assert.True(picker.IsOwnListOpen);
        Press(0x28); // ↓
        Press(0x09); // Tab
        Press(0x09, HotkeyModifiers.Shift);
        Assert.Equal("custom:m2", Assert.Single(picker.OwnModes, o => o.IsHighlighted).Key);
        Press(Hotkey.VkReturn);
        await WaitClosedAsync();

        Assert.Equal("m2", _pipeline.LastRefinement?.Custom?.Id);
        Assert.Null(_flow.Picker);
    }

    [AvaloniaFact]
    public async Task With_the_list_opened_by_mouse_enter_and_digits_never_reach_the_rows_above()
    {
        var picker = await OpenOnOwnAsync();
        picker.Highlight(0);
        picker.OpenOwnList(); // Rechtsklick

        Press('1'); // vorher: Platz 1 „Glätten“ sofort gewählt
        Assert.NotNull(_flow.Picker);
        Press(Hotkey.VkReturn);
        await WaitClosedAsync();

        Assert.Equal("m1", _pipeline.LastRefinement?.Custom?.Id);
    }

    [AvaloniaFact]
    public async Task Escape_closes_the_list_first_then_the_picker()
    {
        var picker = await OpenOnOwnAsync();
        Press(0x5D);
        Assert.True(picker.IsOwnListOpen);

        Press(Hotkey.VkEscape);
        Assert.False(picker.IsOwnListOpen);
        Assert.NotNull(_flow.Picker);

        Press(Hotkey.VkEscape);
        Assert.Null(_flow.Picker);
    }

    [AvaloniaFact]
    public async Task Menu_key_on_another_row_opens_nothing()
    {
        var picker = await OpenOnOwnAsync();
        picker.Highlight(0);

        Press(0x5D);

        Assert.False(picker.IsOwnListOpen);
        Assert.NotNull(_flow.Picker);
    }
}
