using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// Anbieterwechsel eines Zugangs: Adresse und Key gehören zu dem Anbieter, für den sie eingegeben wurden (wie Android). Beim
/// Wechsel gehen beide mit, beim Zurückwechseln kommen sie zusammen wieder, solange diese Arbeitskopie lebt. Eine Adresse, die
/// der Nutzer bei einem festen Anbieter selbst einträgt (z. B. Firmen-Proxy), bleibt gültig.
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>Zuletzt gezeigte Adresse (und im Assistenten das Modell) je Zugang und Anbieter.</summary>
    private readonly Dictionary<(string Section, string ProviderId), (string BaseUrl, string Model)> _left = [];

    private IEnumerable<KeyFieldViewModel> AccessKeyFields => [SttKey, SttFallbackKey, LlmKey, LlmFallbackKey];

    /// <summary>
    /// Anbieter und Adresse, an die der Key <paramref name="name"/> geht; "" = Standard des Anbieters. „wie Erkennung“ und eine leere
    /// Adresse bei gleichem Anbieter ergeben das Ziel der Erkennung, wie beim Diktat (<see cref="AccessResolver"/>).
    /// </summary>
    private static KeyTarget TargetOf(WhisperLoomSettings s, string name)
    {
        var section = AddressSection(s, name);
        var (providerId, baseUrl, _) = ConfigApply.Access(s, section);
        var provider = ProviderDirectory.For(s).ById(providerId);
        if (baseUrl.Length == 0 && Resolved(s, section).BaseUrl is var url && url != provider.BaseUrl)
        {
            baseUrl = url;
        }
        return new KeyTarget(provider.Id, baseUrl);
    }

    /// <summary>Abschnitt, dessen Anbieter und Adresse für den Key gelten: „wie Erkennung“ = die der Erkennung.</summary>
    private static string AddressSection(WhisperLoomSettings s, string name) =>
        name == SecretNames.Llm && (string.IsNullOrWhiteSpace(s.Llm.ProviderId) || s.Llm.ProviderId == LlmSettings.Same)
            ? ConfigApply.Section(SecretNames.Stt)
            : ConfigApply.Section(name);

    private KeyFieldViewModel AccessKey(string name) =>
        new(name, _secrets, Checker, () => (TargetOf(_s, name).ProviderId, TargetOf(_s, name).BaseUrl), () => TargetOf(_controller.Settings, name), Enqueue)
        {
            Editable = KeyEditable(name),
            Policy = _policy,
            AddressInvalid = () => Errors[AddressSection(_s, name) + ".baseUrl"].Length > 0,
        };

    /// <summary>Hinweis unter dem Anbieter: Ohne eigene Adresse geht der Zugang nicht an den Standard, sondern an eine geerbte.</summary>
    public string SttFallbackAddressHint => AddressHint(SecretNames.SttFallback);
    public string LlmAddressHint => AddressHint(SecretNames.Llm);
    public string LlmFallbackAddressHint => AddressHint(SecretNames.LlmFallback);

    private string AddressHint(string name)
    {
        var section = ConfigApply.Section(name);
        return AddressSection(_s, name) == section && ConfigApply.Access(_s, section).BaseUrl.Length == 0 && TargetOf(_s, name).BaseUrl is { Length: > 0 } url
            ? Loc.Instance.Format("Address_Inherited", url)
            : "";
    }

    private void NotifyAddressHints()
    {
        OnPropertyChanged(nameof(SttFallbackAddressHint));
        OnPropertyChanged(nameof(LlmAddressHint));
        OnPropertyChanged(nameof(LlmFallbackAddressHint));
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(SttBaseUrl) or nameof(SttFallbackBaseUrl) or nameof(LlmBaseUrl) or nameof(LlmFallbackBaseUrl))
        {
            NotifyAddressHints();
        }
    }

    private void SwitchProvider(string section, string providerId)
    {
        var (previous, baseUrl, set) = ConfigApply.Access(_s, section);
        if (previous == providerId)
        {
            return;
        }
        var fields = AccessKeyFields.Select(f => (Field: f, Before: TargetOf(_s, f.Name).ProviderId)).ToList();
        _left[(section, previous)] = (baseUrl, section == "stt" ? _s.Stt.Model : "");
        var (nextUrl, nextModel) = _left.GetValueOrDefault((section, providerId), ("", ""));
        var path = section + ".baseUrl";
        var address = section switch
        {
            "stt" => nameof(SttBaseUrl),
            "sttFallback" => nameof(SttFallbackBaseUrl),
            "llm" => nameof(LlmBaseUrl),
            _ => nameof(LlmFallbackBaseUrl),
        };
        if (Errors[path].Length > 0)
        {
            // Ungültiger Text steht nur im Feld. Das Feld übernimmt einen Wert nur, wenn er sich ändert: einmal wechseln.
            set(providerId, " ");
            OnPropertyChanged(address);
        }
        set(providerId, Editable[path] ? nextUrl : baseUrl);
        Errors.Set(path, null);
        OnPropertyChanged(address);
        // Der Assistent zeigt das Modellfeld nur beim eigenen Server. Im Einstellungsfenster bleibt das Modell sichtbar stehen.
        if (!AutoSave && section == "stt" && Editable["stt.model"])
        {
            SttModel = nextModel;
        }
        foreach (var (field, before) in fields)
        {
            if (TargetOf(_s, field.Name).ProviderId != before)
            {
                field.ProviderSwitched(IsEntry(before) ? null : ProviderLabel(Providers.ById(before)));
            }
        }
    }

    /// <summary>Ein zurückgesetzter Anbieter ist auch ein Wechsel: Statt der eigenen Adresse gilt die der Firma, sonst keine.</summary>
    private static WhisperLoomSettings ResetAddresses(WhisperLoomSettings before, WhisperLoomSettings after, Design.IManagedSource source)
    {
        foreach (var section in SecretNames.All.Select(ConfigApply.Section))
        {
            var (providerId, _, set) = ConfigApply.Access(after, section);
            if (providerId != ConfigApply.Access(before, section).ProviderId)
            {
                set(providerId, "");
                after = source.Reset(after, section + ".baseUrl");
            }
        }
        return after;
    }

    /// <summary>Vor dem Speichern: Keys, deren Anbieter wechselt, aus der Ablage nehmen. false = Ablage nicht erreichbar, nicht speichern.</summary>
    private async Task<bool> ReleaseKeysAsync(WhisperLoomSettings next)
    {
        try
        {
            foreach (var field in AccessKeyFields)
            {
                await field.Slot.ReleaseAsync(TargetOf(next, field.Name), (_secrets as CompanySecretStore)?.OwnKeyFits(next, field.Name) == true);
            }
            return true;
        }
        catch (Exception e) when (KeyFieldViewModel.IsStoreError(e))
        {
            await RestoreKeysAsync();
            return false;
        }
    }

    private async Task RestoreKeysAsync()
    {
        foreach (var field in AccessKeyFields)
        {
            try
            {
                await field.Slot.RestoreAsync();
            }
            catch (Exception e) when (KeyFieldViewModel.IsStoreError(e))
            {
                // Ablage weg: Der Key bleibt gemerkt und kommt beim nächsten Speichern zurück.
            }
        }
    }

    /// <summary>Nach dem Speichern: wartende Keys ablegen und die Key-Felder auffrischen. false = Ablage nicht erreichbar.</summary>
    private async Task<bool> StoreHeldKeysAsync()
    {
        var stored = true;
        foreach (var field in AccessKeyFields)
        {
            try
            {
                if (await field.Slot.StoreHeldAsync())
                {
                    await field.LoadAsync();
                }
            }
            catch (Exception e) when (KeyFieldViewModel.IsStoreError(e))
            {
                stored = false;
            }
        }
        return stored;
    }

    /// <summary>Keys für die gerade gezeigte Auswahl: nur die, die zu ihren Anbietern gehören.</summary>
    private async Task<AccessKeys> ShownKeysAsync(WhisperLoomSettings shown, CancellationToken ct)
    {
        Task<string?> Key(KeyFieldViewModel field) => field.Slot.GetAsync(TargetOf(shown, field.Name).ProviderId);
        return await SettingsAccess.KeysAsync(_secrets, ct, shown) with
        {
            Stt = await Key(SttKey) ?? "",
            SttFallback = await Key(SttFallbackKey) ?? "",
            Llm = await Key(LlmKey) ?? "",
            LlmFallback = await Key(LlmFallbackKey) ?? "",
        };
    }
}
