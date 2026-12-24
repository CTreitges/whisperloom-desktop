using System.ComponentModel;
using System.Globalization;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.ViewModels.Settings;

/// <summary>
/// Seite „Text“: KI-Zugang mit Modellwahl (Katalog, Serverliste, „Eigenes Modell …“), lokale Verbesserung (Ollama,
/// mitgeliefertes Modell oder lokaler Server), Ersatzanbieter und Bereinigung. Stufe, Stufen-Optionen und Modell je Stufe
/// stehen seit WD-MENU (R-4) auf der Seite „Modi“.
/// </summary>
public sealed class TextPageViewModel : SettingsPageViewModel
{
    public TextPageViewModel(SettingsViewModel session) : base("text", "TextStage", session)
    {
        LlmModelPicker = new ModelPickerViewModel(LlmOptions, () => session.LlmModel, v => session.LlmModel = v,
            ct => session.LoadServerModelsAsync("llm", ModelKind.Llm, ct), () => LlmModelsChanged?.Invoke());
        LlmFallbackModelPicker = new ModelPickerViewModel(FallbackOptions, () => session.LlmFallbackModel, v => session.LlmFallbackModel = v,
            ct => session.LoadServerModelsAsync("llmFallback", ModelKind.Llm, ct));
        AdvancedOpen = session.LlmProvider.Value != LlmSettings.Same && (NeedsUrl(session.LlmProvider.Value) || session.LlmBaseUrl.Length > 0);
        FallbackAdvancedOpen = NeedsUrl(session.LlmFallbackProvider.Value) || session.LlmFallbackBaseUrl.Length > 0;
        session.PropertyChanged += OnSessionChanged;
        Local.PropertyChanged += OnLocalChanged;
    }

    public LocalViewModel Local => Session.Local;

    /// <summary>Modelle vom Server geladen: die Hülle frischt damit die Modellwahl je Modus auf der Seite „Modi“ auf.</summary>
    internal Action? LlmModelsChanged { get; set; }

    public ModelPickerViewModel LlmModelPicker { get; }

    public ModelPickerViewModel LlmFallbackModelPicker { get; }

    public CustomChoiceViewModel LlmModel => LlmModelPicker.Choice;

    public CustomChoiceViewModel LlmFallbackModel => LlmFallbackModelPicker.Choice;

    public bool AdvancedOpen { get; set; }

    public bool FallbackAdvancedOpen { get; set; }

    /// <summary>„Bei lokaler Erkennung“ gilt nur, wenn die Erkennung lokal läuft; sonst eine Hinweiszeile mit Sprung (B25).</summary>
    public bool IsLocalRecognition => Local.Engine.Value == "offline";

    public bool IsOnlineRecognition => !IsLocalRecognition;

    /// <summary>Ein lokales Textmodell braucht es nur, wenn lokal verbessert werden darf (nicht bei „Online, sonst ohne KI“).</summary>
    public bool UsesLocalTextModel => Local.Rule.Value != "skip";

    // Bereinigung (früher eigene Seite): Regeln ohne KI, laufen nach jedem Diktat.
    private PolishSettings Polish => Session.Working.Polish;

    public bool RemoveFillers
    {
        get => Polish.RemoveFillers;
        set
        {
            Write(() => Polish.RemoveFillers = value);
            OnPropertyChanged();
        }
    }

    public bool AutoCapitalize { get => Polish.AutoCapitalize; set => Write(() => Polish.AutoCapitalize = value); }

    public bool TrailingSpace { get => Polish.TrailingSpace; set => Write(() => Polish.TrailingSpace = value); }

    /// <summary>Eigene Füllwörter, durch Komma getrennt; gespeichert klein geschrieben, ohne Duplikate.</summary>
    public string CustomFillers { get => string.Join(", ", Polish.CustomFillers); set => Write(() => Polish.CustomFillers = Words(value)); }

    /// <summary>Eingebaute Füllwörter, die stehen bleiben.</summary>
    public string DisabledFillers { get => string.Join(", ", Polish.DisabledFillers); set => Write(() => Polish.DisabledFillers = Words(value)); }

    internal static List<string> Words(string text) =>
        [.. text.Split([',', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.ToLowerInvariant()).Distinct()];

    /// <summary>Ollama-Adresse: leer = Standard, sonst http(s)-Adresse.</summary>
    public string OllamaUrl
    {
        get => Local.OllamaUrl;
        set
        {
            var url = value.Trim();
            var error = SettingsValidation.ProxyUrl(url);
            Session.Errors.Set("local.ollamaUrl", error);
            if (error is null)
            {
                Local.OllamaUrl = url;
            }
        }
    }

    /// <summary>Obergrenze für num_ctx an Ollama: 4096–262144 Token (Standard 16384).</summary>
    public string OllamaMaxContext
    {
        get => Local.OllamaMaxContext.ToString(CultureInfo.InvariantCulture);
        set => SetNumber("local.ollamaMaxContext", value, OllamaApi.MinNumCtx, OllamaApi.MaxNumCtxLimit, zeroAllowed: false,
            v => Local.OllamaMaxContext = v);
    }

    public override void Dispose()
    {
        Session.PropertyChanged -= OnSessionChanged;
        Local.PropertyChanged -= OnLocalChanged;
        base.Dispose();
    }

    private void Write(Action write)
    {
        write();
        Session.Touch();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.LlmProvider) or nameof(SettingsViewModel.SttProvider))
        {
            LlmModelPicker.Refresh();
        }
        else if (e.PropertyName == nameof(SettingsViewModel.LlmFallbackProvider))
        {
            LlmFallbackModelPicker.Refresh();
        }
    }

    private void OnLocalChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalViewModel.Engine))
        {
            OnPropertyChanged(nameof(IsLocalRecognition));
            OnPropertyChanged(nameof(IsOnlineRecognition));
        }
        else if (e.PropertyName == nameof(LocalViewModel.Rule))
        {
            OnPropertyChanged(nameof(UsesLocalTextModel));
        }
    }

    /// <summary>„Wie Erkennung“ nutzt die Textmodelle des Erkennungs-Anbieters.</summary>
    private IReadOnlyList<ModelOption> LlmModels =>
        Session.Providers.ById(Session.LlmProvider.Value == LlmSettings.Same ? Session.SttProvider.Value : Session.LlmProvider.Value).LlmModels ?? [];

    private IReadOnlyList<RemoteModel> LlmServerModels => Session.CachedServerModels("llm", ModelKind.Llm);

    private IEnumerable<Choice> LlmOptions() => ModelPickerViewModel.Combine(Recommended(LlmModels), LlmModels, LlmServerModels);

    private IEnumerable<Choice> FallbackOptions()
    {
        var models = Session.Providers.ById(Session.LlmFallbackProvider.Value).LlmModels ?? [];
        return ModelPickerViewModel.Combine(Recommended(models), models, Session.CachedServerModels("llmFallback", ModelKind.Llm));
    }
}
