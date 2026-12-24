using Avalonia;
using Avalonia.Headless;

namespace WhisperLoom.App.Tests;

/// <summary>
/// Verdeckt in allen Tests <see cref="Localization.Loc"/>: gleiche Texte, aber <see cref="SetLanguage"/> läuft immer im UI-Thread. Ein Fenster
/// aus einem früheren Test hängt noch am Sprachwechsel, bis es der Speicherbereiniger holt. Schaltete dann ein Test ohne Fenster in einem
/// anderen Thread um, warf Avalonia „The calling thread cannot access this object because a different thread owns it“, je nach Reihenfolge.
/// </summary>
internal sealed class Loc
{
    private Loc()
    {
    }

    public static Loc Instance { get; } = new();

    public static IReadOnlyList<string> Languages => Localization.Loc.Languages;

    public string Language => Localization.Loc.Instance.Language;

    public string this[string key] => Localization.Loc.Instance[key];

    public static string OsLanguage() => Localization.Loc.OsLanguage();

    public static IReadOnlyDictionary<string, string> LoadTable(string lang) => Localization.Loc.LoadTable(lang);

    public string Format(string key, params object?[] args) => Localization.Loc.Instance.Format(key, args);

    public void SetLanguage(string? language)
    {
        if (language == Language)
        {
            return; // kein Wechsel, es wird nichts gemeldet
        }
        var ui = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(Loc).Assembly);
        // Nach einem Test mit Fenster läuft xunit oft in dessen Thread weiter: Dort auf ihn zu warten, bliebe hängen. Läuft gerade einer
        // (nur dann gibt es eine Anwendung), ebenso.
        if (Thread.CurrentThread == TestAppBuilder.UiThread || Application.Current is not null)
        {
            Localization.Loc.Instance.SetLanguage(language);
            return;
        }
        ui.Dispatch(() =>
        {
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null); // was hier weiterläuft, wartete sonst auf den Dispatcher, der gleich endet
            try
            {
                Localization.Loc.Instance.SetLanguage(language);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(context);
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
    }
}
