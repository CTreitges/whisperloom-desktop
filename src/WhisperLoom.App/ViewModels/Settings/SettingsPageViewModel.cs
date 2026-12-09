using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.ViewModels.Settings;

/// <summary>
/// Basis einer Einstellungsseite: Id (= Seite im <see cref="SettingsCatalog"/>), Titel, Symbol, Einleitungssatz und die
/// gemeinsame Arbeitskopie <see cref="Session"/>. Jede Seite hat genau eine View <c>Views/Settings/&lt;Seite&gt;Page.axaml</c>.
/// </summary>
public abstract class SettingsPageViewModel : ObservableObject, IDisposable
{
    protected SettingsPageViewModel(string id, string icon, SettingsViewModel session)
    {
        Id = id;
        Icon = "Loom.Icon." + icon;
        Session = session;
        GoToCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<string>(page =>
        {
            if (page is not null)
            {
                Navigate?.Invoke(page);
            }
        });
        Loc.Instance.PropertyChanged += OnLanguageChanged;
    }

    /// <summary>Sprung zu einer anderen Seite („Zur Erkennung“, „Zur Firma“); setzt die Hülle.</summary>
    internal Action<string>? Navigate { get; set; }

    public CommunityToolkit.Mvvm.Input.IRelayCommand<string> GoToCommand { get; }

    public string Id { get; }

    public virtual string TitleKey => "Page_" + Id;

    public string Title => Loc.Instance[TitleKey];

    /// <summary>Lokalisierungs-Schlüssel des Einleitungssatzes unter dem Titel (<c>PageIntro_&lt;Seite&gt;</c>).</summary>
    public virtual string IntroKey => "PageIntro_" + Id;

    /// <summary>Konto-Eintrag am Ende der Seitenleiste (Firma), abgesetzt von den Aufgaben-Seiten.</summary>
    public bool IsAccount => Id == SettingsCatalog.AccountPage;

    /// <summary>Überschrift der Gruppe in der Seitenleiste über dieser Seite (WD-MENU, R-5); leer = keine (nicht erste der Gruppe).</summary>
    public string GroupTitle => SettingsCatalog.GroupStartingAt(Id) is { } key ? Loc.Instance[key] : "";

    public bool StartsGroup => SettingsCatalog.GroupStartingAt(Id) is not null;

    /// <summary>Ressourcen-Schlüssel des Symbols.</summary>
    public string Icon { get; }

    public SettingsViewModel Session { get; }

    public virtual void Dispose()
    {
        Loc.Instance.PropertyChanged -= OnLanguageChanged;
        GC.SuppressFinalize(this);
    }

    protected virtual void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(GroupTitle));
    }

    /// <summary>Zahl in einem Textfeld: gültig → schreiben und speichern, sonst nur Fehler am Pfad.</summary>
    protected void SetNumber(string path, string text, int min, int max, bool zeroAllowed, Action<int> write)
    {
        var error = SettingsValidation.Integer(text, min, max, zeroAllowed, out var value);
        Session.Errors.Set(path, error);
        if (error is null)
        {
            write(value);
            Session.Touch();
        }
    }

    /// <summary>Optionen der Modellwahl: Standard-Eintrag, dann die Modelle aus providers.json.</summary>
    protected static IEnumerable<Choice> ModelChoices(IReadOnlyList<ModelOption> models, string defaultLabel) =>
        [new Choice("", defaultLabel), .. models.Select(m => new Choice(m.Id, m.Label))];

    /// <summary>„Empfehlung: X“ bzw. „Standard des Anbieters“ ohne Katalog-Modelle.</summary>
    protected static string Recommended(IReadOnlyList<ModelOption> models) =>
        models.Count > 0 ? Loc.Instance.Format("Model_Recommended", WithoutRecommendedMark(models[0].Label)) : Loc.Instance["Model_ProviderDefault"];

    /// <summary>
    /// R-26 (EXTRA-DETAILS): „Empfehlung: GPT Transcribe (empfohlen)“ sagt es doppelt. Der Katalog-Name behält den Zusatz für die
    /// Modellliste; hinter „Empfehlung:“ fällt er weg.
    /// </summary>
    internal static string WithoutRecommendedMark(string label) =>
        label.EndsWith(" (empfohlen)", StringComparison.Ordinal) ? label[..^" (empfohlen)".Length]
        : label.EndsWith(" (recommended)", StringComparison.Ordinal) ? label[..^" (recommended)".Length]
        : label;

    protected static CustomChoiceViewModel Picker(IEnumerable<Choice> options, Func<string> read, Action<string> write) =>
        new(options, read, v =>
        {
            write(v);
            return null;
        }, "Model_Custom");

    protected static bool NeedsUrl(string providerId) => ProviderCatalog.Find(providerId)?.NeedsUrl == true;
}
