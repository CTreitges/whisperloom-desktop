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

    /// <summary>Anbieter und Adresse, an die der Key <paramref name="name"/> geht; „wie Erkennung“ = Ziel der Erkennung.</summary>
    private static KeyTarget TargetOf(WhisperLoomSettings s, string name)
    {
        var (providerId, baseUrl, _) = ConfigApply.Access(s, ConfigApply.Section(name));
        return name == SecretNames.Llm && (string.IsNullOrWhiteSpace(providerId) || providerId == LlmSettings.Same)
            ? TargetOf(s, SecretNames.Stt)
            : new KeyTarget(ProviderDirectory.For(s).ById(providerId).Id, baseUrl);
    }

    private KeyFieldViewModel AccessKey(string name, Func<(string ProviderId, string BaseUrl)> shown) =>
        new(name, _secrets, Checker, shown, () => TargetOf(_controller.Settings, name), Enqueue) { Editable = KeyEditable(name), Policy = _policy };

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
        set(providerId, Editable[path] ? nextUrl : baseUrl);
        Errors.Set(path, null);
        OnPropertyChanged(section switch
        {
            "stt" => nameof(SttBaseUrl),
            "sttFallback" => nameof(SttFallbackBaseUrl),
            "llm" => nameof(LlmBaseUrl),
            _ => nameof(LlmFallbackBaseUrl),
        });
        // Der Assistent zeigt das Modellfeld nur beim eigenen Server. Im Einstellungsfenster bleibt das Modell sichtbar stehen.
        if (!AutoSave && section == "stt" && Editable["stt.model"])
        {
            SttModel = nextModel;
        }
        foreach (var (field, before) in fields)
        {
            if (TargetOf(_s, field.Name).ProviderId != before)
            {
                field.ProviderSwitched(Providers.Find(before) is { } p ? ProviderLabel(p) : before);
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
                await field.Slot.ReleaseAsync(TargetOf(next, field.Name));
            }
            return true;
        }
        catch (IOException)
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
            catch (IOException)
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
            catch (IOException)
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
