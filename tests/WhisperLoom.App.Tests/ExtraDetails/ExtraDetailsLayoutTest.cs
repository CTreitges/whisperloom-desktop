using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Ux;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// R-25 (EXTRA-DETAILS) headless über die echten Fenster: Fokusrahmen mit Abstand zum Text, „Einfügen“ fest rechts in Zeile 1
/// des Verlaufs, Pfeile der App-Profile in festen Spalten.
/// </summary>
public sealed class ExtraDetailsLayoutTest
{
    private static Rect InWindow(Window w, Visual v) =>
        new(v.TranslatePoint(default, w) ?? throw new InvalidOperationException(v.GetType().Name), v.Bounds.Size);

    /// <summary>Rechteck des Fokusrahmens, nachdem <paramref name="target"/> per Tab den Fokus bekam.</summary>
    private static Rect FocusRing(Window w, Control target)
    {
        target.BringIntoView();
        ModesUiKit.Settle(w);
        target.Focus(NavigationMethod.Tab);
        ModesUiKit.Settle(w);
        var layer = AdornerLayer.GetAdornerLayer(target) ?? throw new InvalidOperationException("keine Adorner-Ebene");
        var ring = layer.Children.OfType<Visual>().Single(c => AdornerLayer.GetAdornedElement(c) == target);
        return InWindow(w, ring);
    }

    /// <summary>Jeder Text im Element liegt mit mindestens <paramref name="gap"/> px Abstand innerhalb des Fokusrahmens.</summary>
    private static void AssertRingClearsText(Window w, Control target, double gap = 2)
    {
        var ring = FocusRing(w, target);
        var texts = target.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(texts);
        foreach (var text in texts)
        {
            var r = InWindow(w, text);
            Assert.True(r.Left - ring.Left >= gap && ring.Right - r.Right >= gap && r.Top - ring.Top >= gap && ring.Bottom - r.Bottom >= gap,
                $"Fokusrahmen {ring} zu nah an „{ExtraDetailsKit.Shown(text)}“ {r}");
        }
        // Der Rahmen liegt außerhalb des Elements: ohne AdornerLayer.IsClipEnabled="False" hat er Maße, wird aber nicht gezeichnet.
        Assert.True(UxFocus.FocusVisible(w, target), "Fokusrahmen nicht sichtbar gezeichnet");
    }

    [AvaloniaFact]
    public async Task Fokusrahmen_der_Optionsfelder_hat_Abstand_zum_Text()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Stage);
        var group = ModesUiKit.Named<OptionGroup>(scene.Window, "StageBox");
        AssertRingClearsText(scene.Window, group.Buttons.First(b => b.IsChecked == true));
    }

    [AvaloniaFact]
    public async Task Fokusrahmen_des_Textknopfs_Rueckgaengig_hat_Abstand_zum_Text()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("App-Profile (mit „Rückgängig“) gibt es nur unter Windows");
        }
        Loc.Instance.SetLanguage("de");
        using var scene = await UxSettingsScenes.PageAsync("output", ThemeVariant.Light, new UxSettingsScenes.PageSetup(UxSettingsScenes.WithProfiles, Act: w =>
        {
            w.Settings!.Profiles.Rows[1].DeleteCommand.Execute(null);
            return Task.CompletedTask;
        }));
        ModesUiKit.Settle(scene.Window);
        AssertRingClearsText(scene.Window, ModesUiKit.Named<Button>(scene.Window, "UndoButton"));
    }

    [AvaloniaFact]
    public async Task Verlauf_Einfuegen_steht_fest_rechts_in_der_ersten_Zeile()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxWindowScenes.History(ThemeVariant.Light, empty: false);
        var w = scene.Window;
        ModesUiKit.Settle(w);
        var insert = InWindow(w, ModesUiKit.Named<Button>(w, "InsertButton"));
        var toolbar = InWindow(w, ModesUiKit.Named<Control>(w, "Toolbar"));
        var others = new[] { "DeleteButton", "EditButton", "ReprocessButton", "CopyButton" }
            .Select(n => ModesUiKit.Named<Button>(w, n)).Where(b => b.IsEffectivelyVisible).Select(b => InWindow(w, b)).ToList();
        Assert.True(Math.Abs(insert.Top - others.Min(r => r.Top)) <= 1, $"Einfügen {insert} nicht in Zeile 1 ({others.Min(r => r.Top)})");
        Assert.True(Math.Abs(insert.Right - toolbar.Right) <= 1, $"Einfügen {insert} nicht rechts bündig ({toolbar.Right})");
    }

    [AvaloniaFact]
    public async Task App_Profile_Pfeile_stehen_in_festen_Spalten()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("App-Profile gibt es nur unter Windows");
        }
        Loc.Instance.SetLanguage("de");
        using var scene = await UxSettingsScenes.PageAsync("output", ThemeVariant.Light, new UxSettingsScenes.PageSetup(UxSettingsScenes.WithProfiles));
        var w = scene.Window;
        var rows = ModesUiKit.Named<ItemsControl>(w, "ProfileList").GetRealizedContainers().ToList();
        Assert.True(rows.Count >= 2);
        var ups = rows.Select(r => ModesUiKit.Named<Button>(r, "UpButton")).ToList();
        var downs = rows.Select(r => ModesUiKit.Named<Button>(r, "DownButton")).ToList();
        Assert.All(ups.Concat(downs), b => Assert.True(b.IsEffectivelyVisible, "Pfeil ausgeblendet statt gesperrt"));
        Assert.Single(ups.Select(b => InWindow(w, b).Left).Distinct());
        Assert.Single(downs.Select(b => InWindow(w, b).Left).Distinct());
        Assert.False(ups[0].IsEffectivelyEnabled); // erstes Profil: nach oben geht nicht
        Assert.False(downs[^1].IsEffectivelyEnabled); // letztes Profil: nach unten geht nicht
        Assert.True(downs[0].IsEffectivelyEnabled);
    }
}
