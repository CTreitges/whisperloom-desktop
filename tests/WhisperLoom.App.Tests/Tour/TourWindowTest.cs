using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Views.Help;
using WhisperLoom.App.Views.Tour;

namespace WhisperLoom.App.Tests.Tour;

/// <summary>
/// WD-TOUR, das Tour-Fenster selbst: Beim Durchblättern (Klick auf „Weiter“) zeigt jeder Schritt sein Bild aus der Hilfe-Pipeline
/// in Sprache und Variante des Fensters, Titel, Text und je Markierung eine Legendenzeile – deutsch und englisch. Vor, Zurück
/// und Schließen gehen per Tastatur.
/// </summary>
public sealed class TourWindowTest : IDisposable
{
    private readonly string _language = Loc.Instance.Language;

    public void Dispose() => Loc.Instance.SetLanguage(_language);

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        ModesUiKit.Settle(window);
    }

    /// <summary>Blättert die ganze Tour durch und liefert je Schritt Titel + Text + Legende.</summary>
    private static List<string> PageThrough(string lang, ThemeVariant theme, string themeName, bool snap)
    {
        Loc.Instance.SetLanguage(lang);
        var vm = new TourViewModel(windows: true);
        var window = new TourWindow(vm) { RequestedThemeVariant = theme };
        window.Show();
        ModesUiKit.Settle(window);
        var texts = new List<string>();
        var shots = HelpShots.LoadTour().ToDictionary(s => s.Name);
        Assert.Equal(TourCatalog.Steps.Count, vm.StepItems.Count);
        for (var i = 0; i < vm.StepItems.Count; i++)
        {
            var step = vm.StepItems[i].Step;
            Assert.Same(step, vm.Current);

            // Bild: die Datei dieses Schritts in Sprache und Variante, geladen und sichtbar.
            var image = TourKit.Named<HelpScreenshot>(window, "StepImage");
            Assert.Equal(HelpShot.AssetPath(step.Shot, lang, themeName), image.CurrentPath);
            var bitmap = Assert.IsType<Bitmap>(image.Source);
            Assert.True(bitmap.PixelSize.Width >= 300 && bitmap.PixelSize.Height >= 100, $"{step.Shot}: {bitmap.PixelSize}");
            Assert.True(image.IsEffectivelyVisible && image.Bounds.Width > 200, $"{step.Shot}: Bild nicht sichtbar");

            // Text: Titel, ein bis zwei Sätze mit eingesetzten Tasten, je Markierung des Bilds eine Zeile.
            var title = TourKit.Named<TextBlock>(window, "StepTitle").Text!;
            var text = TourKit.Named<TextBlock>(window, "StepText").Text!;
            var legend = TourKit.Named<ItemsControl>(window, "LegendList").Items.Cast<HelpLegend>().ToList();
            Assert.Equal(shots[step.Shot].Markers.Count, legend.Count);
            Assert.NotEmpty(legend);
            Assert.Equal(Enumerable.Range(1, legend.Count), legend.Select(l => l.Number));
            foreach (var line in legend.Select(l => l.Text).Append(title).Append(text))
            {
                // „!Schlüssel!“ = Text fehlt, „{0}“ = Taste nicht eingesetzt.
                Assert.False(string.IsNullOrWhiteSpace(line) || line.StartsWith('!') || line.Contains('{'), $"{lang} {step.Id}: „{line}“");
            }
            Assert.Equal(Loc.Instance.Format("Tour_Progress", i + 1, vm.StepItems.Count), TourKit.Named<TextBlock>(window, "ProgressText").Text);
            texts.Add(string.Join(" | ", legend.Select(l => l.Text).Prepend(text).Prepend(title)));
            if (snap && step.Id is "prompt" or "help")
            {
                TourKit.Snap(window, "schritt-" + step.Id);
            }

            if (!vm.IsLast)
            {
                ModesUiKit.Click(window, TourKit.Named<Button>(window, "NextButton"));
                Assert.Equal(i + 1, vm.Index);
            }
        }
        // Letzter Schritt: „Fertig“ statt „Weiter“, „Zurück“ bleibt.
        Assert.True(TourKit.Named<Button>(window, "FinishButton").IsEffectivelyVisible);
        Assert.False(TourKit.Named<Button>(window, "NextButton").IsEffectivelyVisible);
        Assert.True(TourKit.Named<Button>(window, "BackButton").IsEffectivelyVisible);
        window.Close();
        return texts;
    }

    [AvaloniaFact]
    public void Tour_every_step_shows_its_image_text_and_legend_in_german_and_english()
    {
        // Tastennamen folgen der Oberflächensprache (#76, KeyNames): Erwartung aus derselben Quelle, nicht fest „Ctrl+Win“.
        // PageThrough lässt seine Sprache stehen, die Namen entstehen deshalb direkt nach dem jeweiligen Durchlauf.
        var keys = HelpShortcuts.Defaults;
        var de = PageThrough("de", ThemeVariant.Light, "light", snap: true);
        var (deHold, deSelection) = (KeyNames.Display(keys.Hold), KeyNames.Display(keys.Selection));
        var en = PageThrough("en", ThemeVariant.Dark, "dark", snap: false);
        var (enHold, enSelection) = (KeyNames.Display(keys.Hold), KeyNames.Display(keys.Selection));
        Assert.Equal(de.Count, en.Count);
        for (var i = 0; i < de.Count; i++)
        {
            Assert.NotEqual(de[i], en[i]);
        }
        // Die Pflichtinhalte stehen in der Tour: Tasten, Hilfe-Knopf, „Prompt“ einschalten, Plätze, eigene Modi.
        Assert.Equal(("Strg+Win", "Strg+Alt+Umschalt+S"), (deHold, deSelection));
        Assert.Equal(("Ctrl+Win", "Ctrl+Alt+Shift+S"), (enHold, enSelection));
        Assert.Contains(de, t => t.Contains(deHold));
        Assert.Contains(de, t => t.Contains(deSelection));
        Assert.DoesNotContain(de, t => t.Contains("Ctrl+")); // auch Umschalten und Nächster Modus
        Assert.Contains(en, t => t.Contains(enHold));
        Assert.Contains(en, t => t.Contains(enSelection));
        Assert.Contains(de, t => t.Contains("„Prompt“ einschalten"));
        Assert.Contains(de, t => t.Contains("Sichtbare Plätze"));
        Assert.Contains(de, t => t.Contains("Eigene Modi"));
        Assert.Contains(de, t => t.Contains("Hilfe findest du oben rechts"));
    }

    [AvaloniaFact]
    public void Tour_images_exist_for_every_step_language_and_theme()
    {
        foreach (var step in TourCatalog.Steps)
        {
            foreach (var lang in Loc.Languages)
            {
                foreach (var theme in new[] { "light", "dark" })
                {
                    Assert.True(AssetLoader.Exists(new Uri(HelpShot.AssetPath(step.Shot, lang, theme))), $"{step.Shot} {lang}-{theme}");
                }
            }
        }
        // Jedes Tour-Bild gehört zu genau einem Schritt, und die Hilfe zeigt keins davon in ihren Abschnitten.
        Assert.Equal(TourCatalog.Steps.Select(s => s.Shot).Order(), HelpShots.LoadTour().Select(s => s.Name).Order());
        Assert.DoesNotContain(HelpShots.Load(), s => s.IsTour);
    }

    [AvaloniaFact]
    public void Tour_keyboard_pages_forward_and_back_and_escape_closes()
    {
        Loc.Instance.SetLanguage("de");
        var vm = new TourViewModel(windows: true);
        var window = new TourWindow(vm);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Show();
        ModesUiKit.Settle(window);

        Press(window, Key.Right, PhysicalKey.ArrowRight);
        Press(window, Key.Right, PhysicalKey.ArrowRight);
        Assert.Equal(2, vm.Index);
        Assert.Equal(Loc.Instance["Tour_toggle_Title"], TourKit.Named<TextBlock>(window, "StepTitle").Text);

        Press(window, Key.Left, PhysicalKey.ArrowLeft);
        Assert.Equal(1, vm.Index);
        Assert.Equal(Loc.Instance["Tour_hold_Title"], TourKit.Named<TextBlock>(window, "StepTitle").Text);

        // Enter löst die fokussierte Hauptaktion „Weiter“ aus.
        Assert.True(TourKit.Named<Button>(window, "NextButton").IsFocused, "Fokus nicht auf „Weiter“");
        Press(window, Key.Enter, PhysicalKey.Enter);
        Assert.Equal(2, vm.Index);

        // ← am Anfang und → am Ende bleiben stehen bzw. schließen nicht versehentlich.
        vm.Index = 0;
        Press(window, Key.Left, PhysicalKey.ArrowLeft);
        Assert.Equal(0, vm.Index);
        Assert.False(closed);

        Press(window, Key.Escape, PhysicalKey.Escape);
        Assert.True(closed, "Esc schließt die Tour nicht");
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void Tour_without_global_hotkeys_leaves_out_the_hotkey_steps()
    {
        Loc.Instance.SetLanguage("de");
        var vm = new TourViewModel(windows: false);
        Assert.Equal(["tray", "modes", "prompt", "instruct", "slots", "custom", "help"], vm.StepItems.Select(i => i.Step.Id));
        vm.Index = 1;
        Assert.Equal(Loc.Instance["Tour_modes_Text_NoKeys"], vm.Text);
        // Tastenkürzel abgeschaltet (Windows): der Satz nennt das statt einer leeren Stelle.
        var off = new TourViewModel(shortcuts: new HelpShortcuts("", "", "", ""), windows: true) { Index = 1 };
        Assert.StartsWith(Loc.Instance["Tour_KeyOff"], off.Text);
    }
}
