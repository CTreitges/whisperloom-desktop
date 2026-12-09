using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Views.Help;

namespace WhisperLoom.App.Tests.Tour;

/// <summary>
/// WD-TOUR, Bilder: Jede Tour-Szene baut sich mit der Hilfe-Pipeline auf (<see cref="HelpShotScenes"/>, <see cref="HelpShotRenderer"/>),
/// jede Markierung kommt aus dem echten Layout, liegt im Bild und ist dort als Rahmen in Akzentfarbe eingezeichnet. Die
/// abgelegten Bilder erzeugt <c>tools/gen_help_screens.py</c> über denselben Weg.
/// </summary>
public sealed class TourScreensTest
{
    /// <summary>Farbe des Pixels (x, y) einer PNG-Datei.</summary>
    private static Color PixelAt(string file, int x, int y)
    {
        using var stream = File.OpenRead(file);
        using var bitmap = WriteableBitmap.Decode(stream);
        using var buffer = bitmap.Lock();
        var value = Marshal.ReadInt32(buffer.Address, y * buffer.RowBytes + x * 4);
        var (b0, b1, b2) = ((byte)value, (byte)(value >> 8), (byte)(value >> 16));
        return buffer.Format == PixelFormat.Rgba8888 ? Color.FromRgb(b0, b1, b2) : Color.FromRgb(b2, b1, b0);
    }

    private static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= 60;

    [AvaloniaFact]
    public async Task Tour_scenes_build_and_every_marker_frames_its_control_in_the_image()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Szenen zeigen die Windows-Bedienung (Overlay, Tastenkürzel); die Bilder entstehen unter Windows");
            return;
        }
        var before = Loc.Instance.Language;
        var dir = Path.Combine(Path.GetTempPath(), "wl-tour-" + Guid.NewGuid().ToString("N"));
        try
        {
            Loc.Instance.SetLanguage("de");
            var shots = HelpShots.LoadTour();
            Assert.Equal(10, shots.Count);
            foreach (var shot in shots)
            {
                var scene = await HelpShotScenes.BuildAsync(shot, "de", ThemeVariant.Light);
                try
                {
                    var file = Path.Combine(dir, shot.Name + ".png");
                    var rects = HelpShotRenderer.Save(scene, shot.Markers, file);
                    var accent = ((ISolidColorBrush)Application.Current!.FindResource(scene.Window.ActualThemeVariant, "Loom.Accent")!).Color;
                    using var image = new Bitmap(file);
                    var size = image.PixelSize;
                    // Breite wie die Hilfe-Bilder; die Tour zeigt sie höchstens 400 px hoch, also nicht beliebig lang.
                    Assert.InRange(size.Width, 300, 1000);
                    Assert.InRange(size.Height, 100, 520);
                    Assert.Equal(shot.Markers.Count, rects.Count);
                    for (var i = 0; i < rects.Count; i++)
                    {
                        var rect = rects[i];
                        Assert.True(rect.Width >= 16 && rect.Height >= 12, $"{shot.Name} {shot.Markers[i]}: {rect}");
                        Assert.True(rect.X >= 0 && rect.Y >= 0 && rect.Right <= size.Width + 1 && rect.Bottom <= size.Height + 1,
                            $"{shot.Name} {shot.Markers[i]}: {rect} außerhalb von {size}");
                        // Der Rahmen (2,5 px breit, knapp innen bzw. mit „@pad“ außen) läuft über die Mitte seiner unteren Kante;
                        // die Ziffer sitzt links bzw. oben und verdeckt diese Stelle nie.
                        var frame = HelpShotRenderer.Frame(rect, shot.Markers[i], new Size(size.Width, size.Height));
                        var pixel = PixelAt(file, (int)(frame.X + frame.Width / 2), (int)Math.Ceiling(frame.Bottom - 1.25));
                        Assert.True(Near(pixel, accent), $"{shot.Name} {shot.Markers[i]}: kein Rahmen bei {frame} (Pixel {pixel}, Akzent {accent})");
                    }
                }
                finally
                {
                    scene.Window.Close();
                    scene.Cleanup?.Dispose();
                }
            }
        }
        finally
        {
            Loc.Instance.SetLanguage(before);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
