using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.App.Tests.Setup;
using WhisperLoom.App.ViewModels;

namespace WhisperLoom.App.Tests.FolgePrivacyHints;

/// <summary>FOLGE-PRIVACY-HINTS P1: Warnung bei http-Adresse im Beitreten-Schritt (echter Assistent, Eingabe über die Headless-Tastatur).</summary>
public sealed class FolgePrivacyHintsJoinTest
{
    private static T? Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().SingleOrDefault(c => c.Name == name);

    private static void Type(Window window, TextBox box, string text)
    {
        box.Clear();
        box.Focus();
        HeadlessWindowExtensions.KeyTextInput(window, text);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(text, box.Text);
    }

    [AvaloniaFact]
    public void P1_http_address_shows_a_warning_in_the_join_step_but_not_https_or_loopback()
    {
        Loc.Instance.SetLanguage("de");
        using var rig = new ManagementRig(uiThread: true);
        var settings = new SettingsViewModel(rig.F.Controller, rig.Secrets, new FakeAccessChecker(), ["USB-Mikrofon"]) { Company = rig.Service };
        var vm = new SetupViewModel(settings, new SetupState(rig.F.DataDir), new FakeAutostart(), null, null, true, "whisperloom toggle",
            rig.Service, (_, ct) => Task.Delay(Timeout.Infinite, ct));
        var window = new SetupWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Named<OptionGroup>(window, "UsageBox")!.Buttons.ElementAt(1).IsChecked = true; // „Für eine Firma“
        Dispatcher.UIThread.RunJobs();
        vm.Next();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SetupStep.Company, vm.Current);

        var box = Named<TextBox>(window, "ServerBox")!;
        var warning = Named<HintRow>(window, "ServerHttpWarning");
        Assert.NotNull(warning); // ohne Fix: keine Warnung im Beitreten-Schritt

        Type(window, box, "http://192.168.1.20:8080");
        Assert.True(warning.IsEffectivelyVisible);
        Assert.Equal(HintKind.Warning, warning.Kind);
        Assert.Equal(Loc.Instance["Folge_Company_HttpWarning"], warning.ShownText);
        Assert.Contains("http://", warning.ShownText, StringComparison.Ordinal);
        HelpButtonTest.Snap(window, "FOLGE-PRIVACY-HINTS-P1.png");

        Type(window, box, "https://wl.example.test");
        Assert.False(warning.IsEffectivelyVisible);
        Type(window, box, "http://127.0.0.1:8080");
        Assert.False(warning.IsEffectivelyVisible); // Loopback wie NetworkAvailability: verlässt den PC nicht
        Type(window, box, "http://localhost:8080");
        Assert.False(warning.IsEffectivelyVisible);
        Type(window, box, "HTTP://intranet.lan");
        Assert.True(warning.IsEffectivelyVisible);

        // Nur Hinweis, keine Sperre: der Verbindungsaufbau bleibt unverändert (http ins LAN wird weiter angenommen).
        Assert.Equal("", vm.Join!.ServerError);
        window.Close();
    }
}
