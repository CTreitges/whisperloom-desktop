using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// Gemeinsame Werkzeuge der WD-MODES-UI-Tests: Einstellungen mit eigenen Modi, Klicks über die Headless-Maus an der echten
/// Position eines Steuerelements (links und rechts), Tippen per Texteingabe und Bilder der Bedienwege. Bilder nur mit
/// <c>WLD_MODES_SHOTS_DIR</c> (Ordner), Dateiname <c>WD-MODES-UI-&lt;weg&gt;.png</c>, längste Kante ≤ 1200 px.
/// </summary>
/// <summary>Pipeline-Fake, der die zuletzt verlangte Verarbeitung merkt (welcher eigene Modus ankam).</summary>
internal sealed class RecordingPipeline : Core.Contracts.IDictationPipeline
{
    private readonly Core.Testing.FakeDictationPipeline _inner = new();

    public Core.Contracts.Refinement? LastRefinement { get; private set; }

    public Task<Core.Contracts.DictationResult> RunAsync(Core.Contracts.DictationRequest request, CancellationToken ct)
    {
        LastRefinement = request.Refinement;
        return _inner.RunAsync(request, ct);
    }

    public Task<Core.Contracts.RefinedText> RefineAsync(string raw, string language, Core.Contracts.Refinement refinement, CancellationToken ct)
    {
        LastRefinement = refinement;
        return _inner.RefineAsync(raw, language, refinement, ct);
    }
}

// Doku: Avalonia.Headless HeadlessWindowExtensions (MouseDown/MouseUp/KeyTextInput/CaptureRenderedFrame), Muster wie
// SelectionScreenshotTest in diesem Repo (abgerufen 2026-12-08).
internal static class ModesUiKit
{
    public static WhisperLoomSettings Settings(int customs = 3, bool unlocked = true)
    {
        var s = new WhisperLoomSettings { Language = "de", Engine = "online" };
        s.Refine.PromptEnabled = unlocked;
        for (var i = 1; i <= customs; i++)
        {
            s.Refine.CustomModes.Add(new CustomMode { Id = $"m{i}", Name = $"Modus {i}", Instruction = $"Anweisung {i}\nZweite Zeile" });
        }
        return s;
    }

    /// <summary>Layout und ein Render-Takt: Treffer der Maus prüft Avalonia am gerenderten Bild, nicht am Layout.</summary>
    public static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Klick in die Mitte von <paramref name="control"/> (vorher ins Bild gerollt).</summary>
    public static void Click(Window window, Control control, MouseButton button = MouseButton.Left)
    {
        control.BringIntoView();
        Settle(window);
        // Verschachtelte Listen (Liste mit eigener Rolle in der rollenden Seite): auch die äußeren Rollbereiche nachziehen.
        foreach (var scroll in control.GetVisualAncestors().OfType<ScrollViewer>().ToList())
        {
            scroll.BringIntoView();
            Settle(window);
        }
        control.BringIntoView();
        Settle(window);
        Assert.True(control.IsEffectivelyVisible, $"{control.Name ?? control.GetType().Name} nicht sichtbar");
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("Steuerelement nicht im Fenster");
        // Der Klick muss das Steuerelement selbst treffen (nicht verdeckt, nicht außerhalb des sichtbaren Bereichs).
        var hit = window.InputHitTest(point) as Visual;
        Assert.True(hit is not null && (hit == control || control.IsVisualAncestorOf(hit)),
            $"Klick auf {control.Name ?? control.GetType().Name} ({control.DataContext}) bei {point} trifft "
            + string.Join(" < ", new[] { hit }.Concat(hit?.GetVisualAncestors() ?? []).Take(5).Select(v => $"{v?.GetType().Name}#{(v as Control)?.Name}")));
        window.MouseDown(point, button);
        window.MouseUp(point, button);
        Settle(window);
    }

    /// <summary>Text ersetzen wie ein Nutzer: Feld fokussieren, alles markieren, tippen.</summary>
    public static void Type(Window window, TextBox box, string text)
    {
        box.Focus();
        box.SelectAll();
        Settle(window);
        window.KeyTextInput(text);
        Settle(window);
    }

    public static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    /// <summary>Zeile im Modus-Wähler (Plätze bzw. Liste hinter „Eigene“) mit diesem Schlüssel.</summary>
    public static Button Option(Control root, string key) =>
        root.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("stageOption") && b.DataContext is StageOption o && o.Key == key);

    public static bool HasOption(Control root, string key) =>
        root.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("stageOption") && b.DataContext is StageOption o && o.Key == key);

    /// <summary>Bild des Fensters nach <c>WLD_MODES_SHOTS_DIR</c>; ohne Schalter nichts.</summary>
    public static void Shot(Window window, string way)
    {
        var dir = Environment.GetEnvironmentVariable("WLD_MODES_SHOTS_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return;
        }
        Settle(window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(30);
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("kein Frame");
        Assert.True(Math.Max(frame.PixelSize.Width, frame.PixelSize.Height) <= 1200, $"Bild {frame.PixelSize}");
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, $"WD-MODES-UI-{way}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    /// <summary>Dauer eines Schritts für den Mengentest (Testausgabe, landet im Log des Laufs).</summary>
    public static TimeSpan Time(Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        return watch.Elapsed;
    }
}
