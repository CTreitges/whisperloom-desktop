using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>WL-PROXY (Prüfer-Befund B1): „Auf Firmenvorgabe zurücksetzen“ mit einer Proxy-Adresse, die vor dem Update verteilt wurde.</summary>
public sealed class InvalidProxyResetTest
{
    private const string Own = "http://eigener.example:3128";

    private static async Task<(string Url, bool KeyKept)> Reset(string companyDefault)
    {
        var settings = new WhisperLoomSettings();
        settings.Stt.ProviderId = "openai";
        settings.Management.Overrides = ["desktop.proxyUrl"];
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = "manual", ProxyUrl = Own });
        using var f = new ControllerFixture(settings);
        f.Controller.Policy = new PolicySettings
        {
            Defaults = new Dictionary<string, JsonElement> { ["desktop.proxyUrl"] = JsonSerializer.SerializeToElement(companyDefault) },
        };
        var secrets = new MemorySecretStore();
        secrets.Values[SecretNames.Stt] = "test-key-not-real-1";
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, secrets, new FakeAccessChecker()));
        window.Show();
        Dispatcher.UIThread.RunJobs();

        await window.Shell!.ResetToDefaultAsync("desktop.proxyUrl");
        Dispatcher.UIThread.RunJobs();

        window.Close();
        return (SettingsStore.Desktop(f.Controller.Settings).ProxyUrl, secrets.Values.ContainsKey(SecretNames.Stt));
    }

    /// <summary>Die Adresse funktioniert: Zurücksetzen klappt wie vor dem Fix; der Key fällt weg, weil er ein neues Ziel bekäme.</summary>
    [AvaloniaTheory]
    [InlineData("proxy.firma.example:3128")]
    [InlineData("socks5://proxy.firma.example:1080")]
    [InlineData("http://proxy.firma.example:3128")]
    public async Task Nutzbare_Vorgabe_wird_gesetzt(string url) => Assert.Equal((url, false), await Reset(url));

    /// <summary>Kaputte Vorgabe: Es gilt der System-Proxy, der Key hat kein neues Ziel und bleibt.</summary>
    [AvaloniaFact]
    public async Task Kaputte_Vorgabe_kostet_keinen_Key() => Assert.True((await Reset("C:\\x")).KeyKept);
}
