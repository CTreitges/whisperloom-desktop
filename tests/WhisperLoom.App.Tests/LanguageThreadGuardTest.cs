using System.Runtime.CompilerServices;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;

namespace WhisperLoom.App.Tests;

/// <summary>
/// Die Sprache stellen nur Tests im UI-Thread um ([AvaloniaFact]/[AvaloniaTheory]). An <see cref="Loc"/> hängen über
/// schwache Bindungen noch Fenster früherer Tests: Ein [Fact] in einem anderen Thread scheiterte daran je nach Reihenfolge
/// („a different thread owns it“). Die Wache macht daraus einen festen Fehler im Test, der ihn verursacht. Der Thread
/// allein genügt nicht: xunit führt einen [Fact] nach einem [AvaloniaFact] oft im UI-Thread weiter. Darum zählt zuerst die
/// Art des Tests; in einem Avalonia-Test gilt dann der Thread (<c>Task.Run</c>, <c>ConfigureAwait(false)</c>).
/// </summary>
public sealed class LanguageThreadGuardTest
{
    [ModuleInitializer]
    internal static void Install() => Loc.SetLanguageGuard = () =>
    {
        if (TestContext.Current.TestCase is not { } test)
        {
            return;
        }
        if (test.GetType().Assembly != typeof(AvaloniaFactAttribute).Assembly)
        {
            throw new InvalidOperationException("Sprache in einem Test ohne UI-Thread umgestellt (auch durch AppHost): [AvaloniaFact] oder [AvaloniaTheory] nehmen.");
        }
        if (!Dispatcher.UIThread.CheckAccess())
        {
            throw new InvalidOperationException("Sprache außerhalb des UI-Threads umgestellt (Task.Run, ConfigureAwait(false)).");
        }
    };

    [Fact]
    public void Test_ohne_UI_Thread_darf_die_Sprache_nicht_umstellen() =>
        Assert.Throws<InvalidOperationException>(() => Loc.Instance.SetLanguage(Loc.Instance.Language));

    [AvaloniaFact]
    public void Test_im_UI_Thread_darf_es() => Loc.Instance.SetLanguage(Loc.Instance.Language);

    [AvaloniaFact]
    public async Task Test_im_UI_Thread_darf_es_nicht_aus_einem_anderen_Thread() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(() => Loc.Instance.SetLanguage(Loc.Instance.Language)));

    [AvaloniaTheory]
    [InlineData("de")]
    public void Auch_mit_Daten(string language) => Loc.Instance.SetLanguage(language);
}
