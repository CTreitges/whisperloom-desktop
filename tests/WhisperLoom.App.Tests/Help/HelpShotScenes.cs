using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Platform.Windows.Overlay;
using WhisperLoom.App.Features.History;
using WhisperLoom.App.Features.Selection;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Sidecar;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.App.Tests.Setup;
using WhisperLoom.App.Tray;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.App.Views.Help;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.History;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Help;

/// <summary>Eine aufgebaute Szene: Fenster, aufzunehmender Bereich, Aufräumen.</summary>
internal sealed record HelpScene(Window Window, Control Target, IDisposable? Cleanup, bool CropToContent = false);

/// <summary>
/// Szenen der Hilfe-Screenshots (<c>Assets/Help/screens.json</c>, Feld <c>scene</c>) mit Fake-Daten: keine echten Diktate,
/// nur Test-Keys (<c>test-key-not-real-n</c>), Beispiel-Firma. Einstellungen = nur der Seitenbereich (ohne Seitenleiste).
/// </summary>
internal static class HelpShotScenes
{
    public const double Width = 900;

    public static async Task<HelpScene> BuildAsync(HelpShot shot, string lang, ThemeVariant theme)
    {
        var parts = shot.Scene.Split(':');
        return parts[0] switch
        {
            "settings" => await SettingsAsync(parts[1], parts.Length > 2 ? parts[2] : null, lang, theme, shot.Height > 0 ? shot.Height : 640, shot.ScrollTo),
            "setup" => Setup(theme),
            "tray" => Tray(theme, lang),
            "overlay" => Overlay(theme, picker: parts.Length > 1 && parts[1] == "stages"),
            "stage" => await StageAsync(lang, theme, parts.Length > 1 && parts[1] == "error", app: parts.Length > 1 && parts[1] == "app"),
            "picker" => Picker(theme),
            "history" => await HistoryAsync(lang, theme),
            _ => throw new InvalidOperationException($"Unbekannte Szene: {shot.Scene}"),
        };
    }

    private static async Task<HelpScene> SettingsAsync(string page, string? variant, string lang, ThemeVariant theme, int height, string? scrollTo)
    {
        ManagementRig? rig = page == "company" ? new ManagementRig(new WhisperLoomSettings { Language = lang }, uiThread: true) : null;
        var f = rig?.F ?? new ControllerFixture(page is "connections" ? LocalDemo(lang) : new WhisperLoomSettings { Language = lang, Engine = "online" });
        if (variant is "unlocked" or "custom")
        {
            // WD-TOUR: „Prompt“ eingeschaltet (Plätze ohne „gesperrt“), für „custom“ dazu zwei Beispiel-Modi.
            TourModes(f.Controller.Settings.Refine, lang, custom: variant == "custom");
        }
        if (variant == "managed")
        {
            Managed(f);
        }
        else if (variant == "local")
        {
            // Lokale Erkennung: nur dann steht die Modell-Liste da (UX-2, nur zeigen, was gilt).
            f.Controller.Settings.Engine = "offline";
        }
        else if (variant == "proxy")
        {
            // Eigener Proxy: nur dann steht die Adresse da.
            var desktop = SettingsStore.Desktop(f.Controller.Settings);
            desktop.ProxyMode = "manual";
            desktop.ProxyUrl = "http://proxy.example:3128";
            SettingsStore.SetDesktop(f.Controller.Settings, desktop);
        }
        f.Controller.Settings.Selection.FloatingButton = true;
        var store = new MemorySecretStore();
        store.Values[SecretNames.Stt] = "test-key-not-real-9";
        store.Values["custom:labor"] = "test-key-not-real-8";
        var vm = new SettingsViewModel(f.Controller, store, new FakeAccessChecker(), ["USB-Mikrofon"]) { Company = rig?.Service };
        await vm.LoadKeysAsync();
        SettingsShellViewModel.LastPage = page;
        var window = new SettingsWindow(new SettingsShellViewModel(vm)) { Width = Width, Height = height, RequestedThemeVariant = theme };
        window.Show();
        Settings.SettingsUi.Show(window, page);
        if (window.Shell!.SelectedPage is ConnectionsPageViewModel providers)
        {
            await providers.LoadKeysAsync();
        }
        if (window.Shell.SelectedPage is CompanyPageViewModel company)
        {
            company.OpenJoinCommand.Execute(null);
            company.Join!.Server = "https://wl.example.com";
            company.Join.Code = "ABCD-EFGH-JKMN-PQRS";
        }
        Dispatcher.UIThread.RunJobs();
        SettingsShellViewModel.LastPage = "dictation";
        var host = window.FindControl<ContentControl>("PageHost")!;
        if (scrollTo is not null)
        {
            ScrollTo(window, host, scrollTo);
        }
        return new HelpScene(window, host, (IDisposable?)rig ?? f, CropToContent: true);
    }

    /// <summary>WD-TOUR: rollt die Seite, bis das Ziel (Schreibweise wie eine Markierung) knapp unter dem oberen Rand steht.</summary>
    private static void ScrollTo(Window window, Control root, string marker)
    {
        HelpShotRenderer.Settle(window);
        var target = HelpShotRenderer.Find(root, marker);
        var scroll = target.FindAncestorOfType<ScrollViewer>() ?? throw new InvalidOperationException($"{marker}: nicht in einem rollenden Bereich");
        var y = target.TranslatePoint(default, (Visual)scroll.Content!)!.Value.Y;
        scroll.Offset = new Vector(0, Math.Max(0, y - 12));
        HelpShotRenderer.Settle(window);
    }

    /// <summary>Freigeschaltete Modi und (für „Eigene Modi“) zwei Beispiele; keine echten Anweisungen von Nutzern.</summary>
    private static void TourModes(RefineSettings refine, string lang, bool custom)
    {
        refine.PromptEnabled = true;
        if (!custom)
        {
            return;
        }
        var de = lang == "de";
        refine.CustomModes.Add(new CustomMode
        {
            Id = "ticket",
            Name = de ? "Als Stichpunkte fürs Ticket" : "As bullet points for the ticket",
            Instruction = de ? "Fasse den Text als kurze Stichpunkte für ein Ticket zusammen." : "Summarize the text as short bullet points for a ticket.",
        });
        refine.CustomModes.Add(new CustomMode
        {
            Id = "mail",
            Name = de ? "Freundliche E-Mail" : "Friendly email",
            Instruction = de ? "Schreibe daraus eine freundliche, kurze E-Mail." : "Turn this into a friendly, short email.",
        });
        refine.CustomActive = "ticket";
    }

    /// <summary>
    /// WD-TOUR T-1: das Symbol im Tray und sein Menü. Der Schritt läuft unter Windows und Linux, deshalb zeigt das Bild nichts, was
    /// nur ein System hat (Taskleiste mit Pfeil und Uhr, Tastenkürzel). Die Einträge stammen aus dem echten Menü.
    /// </summary>
    private static HelpScene Tray(ThemeVariant theme, string lang)
    {
        var app = Application.Current!;
        IBrush Brush(string key) => (IBrush)app.FindResource(theme, key)!;
        Border Neighbour() => new()
        {
            Width = 18,
            Height = 18,
            BorderBrush = Brush("Loom.TextSecondary"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var f = new ControllerFixture(new WhisperLoomSettings { Language = lang });
        using var logo = AssetLoader.Open(new Uri("avares://WhisperLoom/Assets/whisperloom.png"));
        var icon = new Border { Name = "TrayIcon", Padding = new Thickness(6), Child = new Image { Width = 26, Height = 26, Source = new Bitmap(logo) } };
        var bar = new Border
        {
            Background = Brush("Loom.SurfaceHigh"),
            BorderBrush = Brush("Loom.Outline"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { Neighbour(), Neighbour(), icon, Neighbour() } },
        };
        var entries = new StackPanel();
        foreach (var item in new TrayMenu(f.Controller, _ => { }, onSelection: () => Task.CompletedTask).Menu.Items)
        {
            entries.Children.Add(item is NativeMenuItemSeparator
                ? new Border { Height = 1, Margin = new Thickness(0, 4), Background = Brush("Loom.Separator") }
                : new TextBlock { Text = ((NativeMenuItem)item).Header, FontSize = 13, Margin = new Thickness(14, 3), Foreground = Brush("Loom.Text") });
        }
        var menu = new Border
        {
            Name = "TrayMenu",
            Background = Brush("Loom.Surface"),
            BorderBrush = Brush("Loom.Outline"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(0, 6),
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = entries,
        };
        // Oben Platz für die Ziffer über dem Symbol, links für die neben dem Menü.
        var scene = new Border
        {
            Width = 420,
            Padding = new Thickness(60, 36, 24, 20),
            Background = Brush("Loom.Background"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel { Spacing = 10, Children = { bar, menu } },
        };
        var window = new Window { Width = 420, Height = 520, Content = scene, RequestedThemeVariant = theme };
        window.Show();
        return new HelpScene(window, scene, f);
    }

    /// <summary>WD-TOUR T-3, T-4 und T-6: Overlay während der Aufnahme, auf Wunsch mit offenem Modus-Wähler (Plätze wie zur Laufzeit).</summary>
    private static HelpScene Overlay(ThemeVariant theme, bool picker)
    {
        var refine = new RefineSettings { Stage = "polish", PromptEnabled = true };
        var vm = new OverlayViewModel(() => { }, () => { }, () => { })
        {
            Stage = Loc.Instance["Stage_polish"],
            Elapsed = TimeSpan.FromSeconds(14),
            Level = 0.55,
            State = OverlayState.Recording,
            StagePicker = new StagePickerViewModel(ModeSlots.Dictation(refine), "polish", ModeSlots.Customs(refine)),
            IsStagePickerOpen = picker,
        };
        // Das Overlay ist durchsichtig; für das Bild liegt der Hintergrund der Variante darunter (wie UxStage.OnBackdrop).
        var window = new OverlayWindow(vm) { Background = (IBrush)Application.Current!.FindResource(theme, "Loom.Background")!, RequestedThemeVariant = theme };
        window.Show();
        return new HelpScene(window, (Control)window.Content!, null);
    }

    /// <summary>Firma mit festen Erkennungs-Zeilen und einer Vorgabe (wie SettingsScreenshotTest).</summary>
    private static void Managed(ControllerFixture f)
    {
        f.Controller.Settings.Management.TenantName = "Beispiel GmbH";
        f.Controller.Settings.Stt.Model = "gpt-transcribe";
        f.Controller.Policy = new Core.Settings.PolicySettings
        {
            Locked = ["stt.providerId", "secrets.stt", "stt.baseUrl", "stt.readTimeoutSec"],
            Defaults = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["stt.model"] = System.Text.Json.JsonSerializer.SerializeToElement("gpt-transcribe"),
            },
        };
    }

    private static WhisperLoomSettings LocalDemo(string lang)
    {
        var s = new WhisperLoomSettings { Language = lang, Engine = "offline" };
        s.Providers.Custom.Add(new CustomProvider { Id = "labor", Name = "Labor-Server", Protocol = "openai", BaseUrl = "https://llm.labor.example/v1", Models = ["whisper-large-v3"] });
        s.Offline.CustomModels.Add(new CustomWhisperModel { Name = "whisper-de-finetune", Path = "D:/Modelle/ggml-de-finetune.bin" });
        LocalSettings.Set(s, new LocalSettings
        {
            TextEngine = "bundled",
            Servers = [new LocalServer { Name = "LM Studio", Kind = "text", BaseUrl = "http://127.0.0.1:1234/v1", Model = "qwen2.5-7b-instruct" }],
        });
        return s;
    }

    private static HelpScene Setup(ThemeVariant theme)
    {
        var rig = new ManagementRig(uiThread: true);
        var settings = new SettingsViewModel(rig.F.Controller, rig.Secrets, new FakeAccessChecker(), ["USB-Mikrofon"]) { Company = rig.Service };
        var vm = new SetupViewModel(settings, new SetupState(rig.F.DataDir), new FakeAutostart(), null, null, true, "whisperloom toggle", rig.Service);
        var window = new SetupWindow(vm) { Width = 760, Height = 560, RequestedThemeVariant = theme };
        window.Show();
        return new HelpScene(window, (Control)window.Content!, rig);
    }

    /// <param name="app">WD-TOUR T-10: Bühne wie in der App, mit dem Knopf „Einstellungen“ neben „Hilfe“.</param>
    private static async Task<HelpScene> StageAsync(string lang, ThemeVariant theme, bool error, bool app = false)
    {
        var f = new ControllerFixture(new WhisperLoomSettings { Language = lang, Refine = new RefineSettings { Stage = "polish" } });
        f.Pipeline.RawText = lang == "de"
            ? "ähm also das meeting ist am donnerstag um zehn und bitte bringt die zahlen mit"
            : "um so the meeting is on thursday at ten and please bring the numbers";
        var vm = app ? new StageViewModel(f.Controller, () => { }, () => { }) : new StageViewModel(f.Controller);
        // Die Bühne ist immer dunkel (Beamer); hell würde nur Steuerelemente der Vorlage umfärben.
        // Mit „Einstellungen“ braucht der Kopf mehr Breite, sonst ragt der Modus-Knopf rechts über den Aufnahmebereich.
        var window = new StageWindow(vm) { Width = app ? 1040 : 900, Height = 440, RequestedThemeVariant = ThemeVariant.Dark };
        window.Show();
        if (error)
        {
            f.Pipeline.Failure = FakeFailure.SttNetwork;
        }
        f.Controller.Start();
        f.Now += TimeSpan.FromSeconds(6);
        await f.Controller.StopAsync();
        if (!error)
        {
            f.Controller.LastResult = lang == "de"
                ? "Das Meeting ist am Donnerstag um 10 Uhr. Bitte bringt die Zahlen mit."
                : "The meeting is on Thursday at 10. Please bring the numbers.";
        }
        vm.Tick();
        return new HelpScene(window, (Control)window.Content!, f);
    }

    /// <summary>Dokument mit markiertem Satz, darunter der Stufen-Wähler an der Schreibmarke (wie SelectionScreenshotTest).</summary>
    private static HelpScene Picker(ThemeVariant theme)
    {
        var app = Application.Current!;
        IBrush Brush(string key) => (IBrush)app.FindResource(theme, key)!;
        var stages = new[] { RefineMode.Polish, RefineMode.Beautify, RefineMode.Summarize }
            .Select(m => (m.Key(), Loc.Instance["Stage_" + m.Key()])).ToList();
        stages.Add(("instruction", Loc.Instance["Selection_Instruction"]));
        var picker = new StagePickerViewModel(stages, "polish");
        picker.Move(1);
        var pickerWindow = new SelectionPickerWindow(noActivate: false) { DataContext = picker, RequestedThemeVariant = theme };
        var pickerContent = (Control)pickerWindow.Content!;
        pickerWindow.Content = null;
        pickerContent.Width = 290;
        pickerContent.DataContext = picker;
        pickerContent.Name = "Picker";
        var de = Loc.Instance.Language == "de";
        var selected = new Border
        {
            Name = "Selected",
            Background = Brush("Loom.Selection"),
            Child = new TextBlock { Text = de ? "der bericht ist fertig ich schick ihn dir morgen" : "the report is done ill send it to you tomorrow", FontSize = 16, Foreground = Brush("Loom.OnSelection") },
        };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 34 };
        line.Children.Add(new TextBlock { Text = de ? "Hallo Anna," : "Hi Anna,", FontSize = 16, Foreground = Brush("Loom.Text") });
        line.Children.Add(selected);
        var doc = new Border
        {
            Background = Brush("Loom.Surface"),
            BorderBrush = Brush("Loom.Separator"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(24, 20),
            Width = 620,
            Child = new StackPanel { Spacing = 10, Children = { line, new TextBlock { Text = de ? "Viele Grüße" : "Best regards", FontSize = 16, Foreground = Brush("Loom.Text") } } },
        };
        var canvas = new Canvas { Width = 680, Height = 330, Background = Brush("Loom.Background") };
        Canvas.SetLeft(doc, 20);
        Canvas.SetTop(doc, 20);
        canvas.Children.Add(doc);
        Canvas.SetLeft(pickerContent, 150);
        Canvas.SetTop(pickerContent, 96);
        canvas.Children.Add(pickerContent);
        var window = new Window { Width = 680, Height = 330, Content = canvas, RequestedThemeVariant = theme };
        window.Show();
        return new HelpScene(window, canvas, null);
    }

    private static async Task<HelpScene> HistoryAsync(string lang, ThemeVariant theme)
    {
        var now = new DateTimeOffset(2026, 11, 1, 15, 0, 0, TimeSpan.FromHours(1));
        var f = new ControllerFixture(new WhisperLoomSettings { Language = lang, Refine = new RefineSettings { Stage = "polish" } }) { Now = now };
        var de = lang == "de";
        (string Raw, string Text, string Stage, double Hours)[] items = de
            ?
            [
                ("ähm also ich komme morgen etwas später weil der zug ausfällt", "Ich komme morgen etwas später, weil der Zug ausfällt.", "polish", 0.2),
                ("schreib bitte an das team dass das review auf donnerstag verschoben wird", "Hallo zusammen,\n\ndas Review wird auf Donnerstag verschoben.\n\nViele Grüße", "beautify", 1.5),
                ("einkaufsliste milch eier brot und kaffee", "Einkaufsliste: Milch, Eier, Brot und Kaffee.", "polish", 5),
                ("kurze zusammenfassung vom call kunde will angebot bis freitag", "Kunde wünscht Angebot bis Freitag.", "summarize", 26),
            ]
            :
            [
                ("um so i'll be a bit late tomorrow because the train is cancelled", "I'll be a bit late tomorrow because the train is cancelled.", "polish", 0.2),
                ("please tell the team the review moves to thursday", "Hi all,\n\nthe review moves to Thursday.\n\nBest regards", "beautify", 1.5),
                ("shopping list milk eggs bread and coffee", "Shopping list: milk, eggs, bread and coffee.", "polish", 5),
                ("quick summary of the call customer wants an offer by friday", "Customer wants an offer by Friday.", "summarize", 26),
            ];
        foreach (var (raw, text, stage, hours) in items)
        {
            var at = now.AddHours(-hours);
            await f.History.AddAsync(new HistoryEntry(FileHistoryStore.NewId(at), at, lang, 6200, raw, text,
                new Refinement(RefineModes.FromKey(stage)), "OpenAI · gpt-transcribe", stage == "off" ? null : "gpt-6-luna"), CancellationToken.None);
        }
        var actions = new HistoryActions(_ => Task.FromResult(true), _ => Task.FromResult("Pasted"),
            (id, stage) => f.Controller.ReprocessVersionAsync(id, stage), f.Controller.EditHistoryAsync,
            [.. RefineModes.SettingsFor(true).Select(m => (m.Key(), Loc.Instance["Stage_" + m.Key()]))], StartKeys: ["Ctrl+Win", "Ctrl+Space"]);
        var vm = new HistoryViewModel(f.History, actions, () => now);
        await vm.LoadAsync();
        var window = new HistoryWindow(vm) { Width = 900, Height = 560, RequestedThemeVariant = theme };
        window.Show();
        vm.Selected = vm.Rows[1];
        Dispatcher.UIThread.RunJobs();
        return new HelpScene(window, (Control)window.Content!, f);
    }
}
