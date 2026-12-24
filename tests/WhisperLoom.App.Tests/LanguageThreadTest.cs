using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using WhisperLoom.App.Localization;

namespace WhisperLoom.App.Tests;

/// <summary>Ein Test ohne Fenster schaltet die Sprache um, während ein Fenster aus einem früheren Test noch lebt.</summary>
public sealed class LanguageThreadTest
{
    private static HeadlessUnitTestSession Ui => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LanguageThreadTest).Assembly);

    /// <param name="inUiThread">Nach einem Test mit Fenster läuft der nächste oft in dessen Thread weiter.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_language_change_reaches_a_window_left_open_by_another_test(bool inUiThread)
    {
        var button = await Ui.Dispatch(LeaveWindow, CancellationToken.None);
        if (inUiThread)
        {
            Loc.Instance.SetLanguage("de");
        }
        else
        {
            await Task.Run(() => Loc.Instance.SetLanguage("de"));
        }

        Assert.Equal(("Löschen", "Löschen"), (await Ui.Dispatch(() => button.Content, CancellationToken.None), Loc.Instance["Key_Delete"]));
    }

    /// <summary>Im Test selbst, auch nach einem <c>await</c>.</summary>
    [Fact]
    public async Task A_running_window_test_can_switch_too()
    {
        await Ui.Dispatch(async () =>
        {
            var button = LeaveWindow();
            await Task.Yield();
            Loc.Instance.SetLanguage("de");
            Assert.Equal("Löschen", button.Content);
            return true;
        }, CancellationToken.None);
    }

    /// <summary>Offenes Fenster mit englischem Knopf.</summary>
    private static Button LeaveWindow()
    {
        Loc.Instance.SetLanguage("en");
        var button = new Button();
        button.Bind(ContentControl.ContentProperty, new Binding("[Key_Delete]") { Source = Localization.Loc.Instance });
        new Window { Content = button }.Show();
        Assert.Equal("Delete", button.Content);
        return button;
    }
}
