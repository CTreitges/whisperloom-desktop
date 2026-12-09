using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Ux;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// R-28 (EXTRA-DETAILS) auf der echten Seite „Firma“ (verbunden): „Jetzt abgleichen“ ist ein Nebenknopf wie auf „System“ (weiß
/// mit Rahmen), „Firma verlassen …“ ein Textknopf in Fehlerfarbe wie „Löschen“; vorher grau gefüllt ohne Stil-Klasse.
/// </summary>
public sealed class ExtraDetailsCompanyButtonsTest
{
    [AvaloniaFact]
    public async Task Firma_Knoepfe_haben_den_Stil_der_uebrigen_Seiten()
    {
        Loc.Instance.SetLanguage("de");
        var theme = ThemeVariant.Light;
        using var scene = await UxSettingsScenes.PageAsync("company", theme, new UxSettingsScenes.PageSetup(Company: true, Joined: true));
        var sync = ModesUiKit.Named<Button>(scene.Window, "SyncNowButton");
        var leave = ModesUiKit.Named<Button>(scene.Window, "LeaveButton");
        var surface = ((ISolidColorBrush)UxStage.Brush(theme, "Loom.Surface")).Color;
        var error = ((ISolidColorBrush)UxStage.Brush(theme, "Loom.Error")).Color;
        Assert.Equal(surface, Assert.IsAssignableFrom<ISolidColorBrush>(sync.Background).Color);
        Assert.Equal(1, sync.BorderThickness.Left);
        Assert.Equal(error, Assert.IsAssignableFrom<ISolidColorBrush>(leave.Foreground).Color);
        Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(leave.Background).Color);
    }
}
