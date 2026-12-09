using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Ux;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// R-8 (EXTRA-DETAILS) headless über das echte Einstellungsfenster: Solange rechts die Suchtreffer stehen, ist links keine Seite
/// markiert; „Suche leeren“ stellt die Markierung wieder her. Ein Klick auf eine Seite während der Suche öffnet diese Seite.
/// </summary>
public sealed class ExtraDetailsSearchTest
{
    private static ListBox PageList(SettingsWindow w) => w.FindControl<ListBox>("PageList")!;

    private static bool AnyMarked(ListBox list) => list.GetRealizedContainers().OfType<ListBoxItem>().Any(i => i.IsSelected);

    [AvaloniaFact]
    public async Task Suche_hebt_die_Markierung_links_auf_und_Leeren_stellt_sie_wieder_her()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxSettingsScenes.PageAsync("dictation", ThemeVariant.Light);
        var w = (SettingsWindow)scene.Window;
        var list = PageList(w);
        Assert.Equal("dictation", Assert.IsAssignableFrom<SettingsPageViewModel>(list.SelectedItem).Id);

        ModesUiKit.Type(w, w.FindControl<TextBox>("SearchBox")!, "Taste");
        Assert.True(w.FindControl<ScrollViewer>("SearchPage")!.IsVisible);
        Assert.Null(list.SelectedItem);
        Assert.False(AnyMarked(list));

        ModesUiKit.Click(w, w.FindControl<Button>("ClearSearchButton")!);
        Assert.False(w.FindControl<ScrollViewer>("SearchPage")!.IsVisible);
        Assert.Equal("dictation", Assert.IsAssignableFrom<SettingsPageViewModel>(list.SelectedItem).Id);
        Assert.True(AnyMarked(list));
    }

    [AvaloniaFact]
    public async Task Klick_auf_eine_Seite_waehrend_der_Suche_oeffnet_sie_und_beendet_die_Suche()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxSettingsScenes.PageAsync("dictation", ThemeVariant.Light);
        var w = (SettingsWindow)scene.Window;
        var list = PageList(w);
        ModesUiKit.Type(w, w.FindControl<TextBox>("SearchBox")!, "Taste");

        ModesUiKit.Click(w, (Control)list.ContainerFromItem(w.Shell!.Page("output"))!);

        Assert.Equal("", w.FindControl<TextBox>("SearchBox")!.Text ?? "");
        Assert.False(w.FindControl<ScrollViewer>("SearchPage")!.IsVisible);
        Assert.True(w.FindControl<ContentControl>("PageHost")!.IsVisible);
        Assert.Equal("output", w.Shell.SelectedPage!.Id);
        Assert.Equal("output", Assert.IsAssignableFrom<SettingsPageViewModel>(list.SelectedItem).Id);
    }
}
