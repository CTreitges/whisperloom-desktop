using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>Adressfelder des Einstellungsfensters: Meldung statt Absturz, und ein Text, der zum Fehler passt.</summary>
public sealed class AddressFieldTest
{
    /// <summary>An <c>//\u202E</c> wirft .NET selbst (<see cref="IndexOutOfRangeException"/>), beim Verlassen des Feldes.</summary>
    [AvaloniaFact]
    public void An_address_dotnet_cannot_parse_is_refused_with_a_message()
    {
        var settings = new WhisperLoomSettings { Stt = { ProviderId = "custom", BaseUrl = "https://stt.example/v1" } };
        using var f = new ControllerFixture(settings);
        var vm = new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker());

        vm.SttBaseUrl = "//\u202E";

        Assert.Equal(Loc.Instance["Validation_Url"], vm.Errors["stt.baseUrl"]);
        Assert.Equal("https://stt.example/v1", vm.SttBaseUrl);
    }

    [AvaloniaTheory]
    [InlineData("http://nutzer:ge@heim@proxy.example:3128", "Validation_AtInPassword")]
    [InlineData("http://nutzer:1234/geheim@proxy.example:3128", "Validation_AtInPassword")]
    [InlineData("http://proxy.example:3128/@fremd.example", "Validation_AtInPassword")]
    [InlineData("http://nutzer:geheim%40proxy.example:3128", "Validation_EncodedAt")]
    [InlineData("proxy.example:3128", "Validation_Url")]
    [InlineData("//\u202E", "Validation_Url")]
    [InlineData("http://nutzer:ge%40heim@proxy.example:3128", "")]
    [InlineData("", "")]
    public void The_message_for_a_proxy_address_fits_the_mistake(string address, string key)
    {
        using var f = new ControllerFixture(new WhisperLoomSettings());
        var vm = new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker());

        vm.ProxyUrl = address;

        Assert.Equal(key.Length == 0 ? "" : Loc.Instance[key], vm.Errors["desktop.proxyUrl"]);
    }
}
