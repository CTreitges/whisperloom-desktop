using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>Geänderte Vorschau mit Tastatur und Screenreader: Fokus, gehaltene Taste, Ansage.</summary>
public sealed partial class ImportPreviewAgainTest
{
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public async Task The_button_keeps_the_keyboard_focus_for_the_second_press(PhysicalKey key)
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, 920, 660);
        var sync = window.Settings!.Sync;
        await sync.Preview(ImportFile);
        await Change(f, s => s.Refine.CustomActive = "mail");
        ModesUiKit.Settle(window);
        var apply = Named<Button>(window, "ApplyImportButton");
        apply.Focus(NavigationMethod.Tab);

        Press(window, key);

        Assert.True(sync.PreviewChanged);
        Assert.Same(apply, window.FocusManager!.GetFocusedElement());

        ReadThePreview();
        Press(window, key);

        Assert.Equal("Antworte mit einem Befehl.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);
        window.Close();
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        ModesUiKit.Settle(window);
    }

    /// <summary>
    /// Avalonias Knopf löst bei jeder Tastenwiederholung von Enter aus (<c>Button.OnKeyDown</c>) und bekommt nach der neuen Vorschau
    /// den Fokus zurück: Wer die Taste nur zu lange hält, hat die neue Vorschau nicht gelesen.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public async Task A_held_key_does_not_write_the_changed_preview(PhysicalKey key)
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, 920, 660);
        var sync = window.Settings!.Sync;
        await sync.Preview(ImportFile);
        await Change(f, s => s.Refine.CustomActive = "mail");
        ModesUiKit.Settle(window);
        Named<Button>(window, "ApplyImportButton").Focus(NavigationMethod.Tab);

        Hold(window, key);

        Assert.Equal("Schreib eine E-Mail.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);

        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        ModesUiKit.Settle(window);

        Assert.True(sync.PreviewChanged); // Enter löst beim Drücken aus, die Leertaste erst beim Loslassen
        Assert.Equal("Schreib eine E-Mail.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);

        ReadThePreview();
        Press(window, key);

        Assert.Equal("Antworte mit einem Befehl.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_second_press_that_came_too_early_does_not_count_later_while_it_is_held()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, 920, 660);
        var sync = window.Settings!.Sync;
        await sync.Preview(ImportFile);
        await Change(f, s => s.Refine.CustomActive = "mail");
        ModesUiKit.Settle(window);
        Named<Button>(window, "ApplyImportButton").Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.Enter);
        Assert.True(sync.PreviewChanged);

        Hold(window, PhysicalKey.Enter);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        Assert.True(sync.PreviewChanged);
        Assert.Equal("Schreib eine E-Mail.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);

        Press(window, PhysicalKey.Enter);

        Assert.Equal("Antworte mit einem Befehl.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);
        window.Close();
    }

    /// <summary>Taste gedrückt halten: Tastenwiederholung ohne Loslassen, doppelt so lang wie die Lesezeit.</summary>
    private void Hold(Window window, PhysicalKey key)
    {
        for (var held = TimeSpan.Zero; held <= 2 * SyncViewModel.ReadTime; held += TimeSpan.FromMilliseconds(100))
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            ModesUiKit.Settle(window);
            _time.Advance(TimeSpan.FromMilliseconds(100));
        }
    }

    /// <summary>
    /// Avalonia meldet eine Live-Region nur, wenn sich der Text eines <c>TextBlock</c> ändert, den der Screenreader schon kennt
    /// (Windows: <c>AutomationNode</c>, <c>TextBlockAutomationPeer</c>). Deshalb wie er: vor dem Klick nur lesen, was im Baum der
    /// Seite steht; geprüft an den Peers, nicht mit einem Screenreader.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)] // nur eine Zeile der Liste ändert sich, der Meldungstext bleibt
    public async Task The_changed_preview_is_announced_to_screen_readers(bool newWarning)
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, 920, 660);
        var sync = window.Settings!.Sync;
        await sync.Preview(newWarning ? ImportFile : """{"history":{"size":25}}""");
        await Change(f, s =>
        {
            s.Refine.CustomActive = newWarning ? "mail" : "";
            s.History.Size = newWarning ? s.History.Size : 100;
        });
        ModesUiKit.Settle(window);
        var announced = new List<string?>();
        Listen(ControlAutomationPeer.CreatePeerForElement(window), announced);

        ModesUiKit.Click(window, Named<Button>(window, "ApplyImportButton"));

        Assert.True(sync.PreviewChanged);
        var hint = Loc.Instance["Sync_PreviewChanged"];
        Assert.Equal(newWarning ? [sync.Status, hint] : [hint], announced);
        window.Close();
    }

    private static void Listen(AutomationPeer peer, List<string?> announced)
    {
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty && peer.GetLiveSetting() != AutomationLiveSetting.Off)
            {
                announced.Add(peer.GetName());
            }
        };
        foreach (var child in peer.GetChildren())
        {
            Listen(child, announced);
        }
    }

    [AvaloniaFact]
    public async Task The_empty_hint_takes_no_room()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, 920, 660);
        await window.Settings!.Sync.Preview(ImportFile);
        ModesUiKit.Settle(window);

        var hint = Named<HintRow>(window, "SyncChanged");

        Assert.Equal((0, 0, 0), (hint.Bounds.Height, hint.Margin.Top, hint.Margin.Bottom));
        window.Close();
    }
}
