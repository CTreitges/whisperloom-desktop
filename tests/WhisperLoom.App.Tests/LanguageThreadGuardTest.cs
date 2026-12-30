using System.Runtime.CompilerServices;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;

namespace WhisperLoom.App.Tests;

/// <summary>
/// Die Sprache stellen nur Tests im UI-Thread um ([AvaloniaFact]/[AvaloniaTheory]). An <see cref="Loc"/> hängen über
/// schwache Bindungen noch Fenster früherer Tests: Ein [Fact] in einem anderen Thread scheiterte daran je nach Reihenfolge
/// („a different thread owns it“). Die Wache macht daraus einen festen Fehler im Test, der ihn verursacht. Entscheidend
/// ist die Art des Tests, nicht der Thread: xunit führt einen [Fact] nach einem [AvaloniaFact] oft im UI-Thread weiter.
/// </summary>
public sealed class LanguageThreadGuardTest
{
    [ModuleInitializer]
    internal static void Install() => Loc.SetLanguageGuard = () =>
    {
        if (TestContext.Current.TestCase is { } test && test.GetType().Assembly != typeof(AvaloniaFactAttribute).Assembly)
        {
            throw new InvalidOperationException("Sprache in einem Test ohne UI-Thread umgestellt (auch durch AppHost): [AvaloniaFact] oder [AvaloniaTheory] nehmen.");
        }
    };

    [Fact]
    public void Test_ohne_UI_Thread_darf_die_Sprache_nicht_umstellen() =>
        Assert.Throws<InvalidOperationException>(() => Loc.Instance.SetLanguage(Loc.Instance.Language));

    [AvaloniaFact]
    public void Test_im_UI_Thread_darf_es() => Loc.Instance.SetLanguage(Loc.Instance.Language);

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public void Auch_mit_Daten(string language) => Loc.Instance.SetLanguage(language);
}
