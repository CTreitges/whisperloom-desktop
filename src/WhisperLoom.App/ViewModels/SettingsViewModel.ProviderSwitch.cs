using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Settings;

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

    /// <summary>
    /// Ziel je Key, das der Nutzer zuletzt gespeichert gesehen hat, wenn seine Eingaben gegen ein neues Ziel der IT stehen
    /// blieben (<see cref="ReopenWithEdits"/>). Der Key der IT gehört dann nicht zur gezeigten Adresse.
    /// </summary>
    private readonly Dictionary<string, AccessTarget> _seen = new(StringComparer.Ordinal);

    private AccessTarget KnownTarget(string name) => _seen.GetValueOrDefault(name) ?? TargetOf(_baseline, name);

    /// <summary>Neue Arbeitskopie mit den Eingaben der alten: Kam von außen ein anderes Ziel, als sie zeigt, bleibt dessen Key fremd.</summary>
    private void KeepKnownTargets(SettingsViewModel old)
    {
        foreach (var name in SecretNames.All)
        {
            var (known, stored) = (old.KnownTarget(name), TargetOf(_baseline, name));
            if (!stored.Matches(known) && !stored.Matches(TargetOf(_s, name)))
            {
                _seen[name] = known;
            }
        }
    }

    private IEnumerable<KeyFieldViewModel> AccessKeyFields => [SttKey, SttFallbackKey, LlmKey, LlmFallbackKey];

    /// <summary>
    /// Anbieter und Adresse, an die der Key <paramref name="name"/> geht; "" = Standard des Anbieters. „wie Erkennung“ und eine leere
    /// Adresse bei gleichem Anbieter ergeben das Ziel der Erkennung, wie beim Diktat (<see cref="AccessResolver"/>).
    /// </summary>
    private static AccessTarget TargetOf(WhisperLoomSettings s, string name)
    {
        var section = AddressSection(s, name);
        var (providerId, baseUrl, _) = ConfigApply.Access(s, section);
        var provider = ProviderDirectory.For(s).ById(providerId);
        if (baseUrl.Length == 0 && Resolved(s, section, new AccessKeys()).BaseUrl is var url && url != provider.BaseUrl)
        {
            baseUrl = url;
        }
        var choice = section == ConfigApply.Section(name) ? provider.Id : LlmSettings.Same + "/" + provider.Id;
        return new AccessTarget(choice, provider.Id, baseUrl);
    }

    /// <summary>Abschnitt, dessen Anbieter und Adresse für den Key gelten: „wie Erkennung“ = die der Erkennung.</summary>
    private static string AddressSection(WhisperLoomSettings s, string name) =>
        name == SecretNames.Llm && (string.IsNullOrWhiteSpace(s.Llm.ProviderId) || s.Llm.ProviderId == LlmSettings.Same)
            ? ConfigApply.Section(SecretNames.Stt)
            : ConfigApply.Section(name);

    private KeyFieldViewModel AccessKey(string name)
    {
        var field = new KeyFieldViewModel(name, _secrets, Checker, () => TargetOf(_s, name), () => TargetOf(_controller.Settings, name), Enqueue,
            () => AutoSave, () => KnownTarget(name), () => LivePolicy.IsLocked("secrets." + name))
        {
            Editable = KeyEditable(name),
            Policy = _policy,
            AddressInvalid = () => Errors[AddressSection(_s, name) + ".baseUrl"].Length > 0,
        };
        field.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(KeyFieldViewModel.IsSet))
            {
                NotifyAddressHints();
            }
        };
        return field;
    }

    /// <summary>
    /// Anbieter und Adresse werden zusammen gespeichert, sobald der Anbieter wechselt oder ein Key auf sie wartet. Sonst bliebe eine
    /// Adresse stehen, die inzwischen von außen kam (Abgleich, CLI) und im Fenster nicht zu sehen ist. Ein Key schreibt nur seinen
    /// eigenen Abschnitt mit: Unter „wie Erkennung“ zöge er sonst deren alte Adresse zurück, und ihr neuer Key ginge dorthin.
    /// </summary>
    private HashSet<string> WithTargets(IReadOnlyList<string> changed)
    {
        var paths = changed.ToHashSet(StringComparer.Ordinal);
        var held = AccessKeyFields.Where(f => f.Slot.IsHeld).Select(f => ConfigApply.Section(f.Name)).ToList();
        foreach (var section in SecretNames.All.Select(ConfigApply.Section).Where(s => held.Contains(s) || paths.Contains(s + ".providerId")))
        {
            paths.UnionWith([section + ".providerId", section + ".baseUrl"]);
        }
        return paths;
    }

    /// <summary>
    /// Hinweis unter dem Anbieter, was der Zugang von einem anderen mit demselben Anbieter übernimmt: ohne eigene Adresse dessen
    /// Adresse, ohne eigenen Key dessen Key. Beides ist sonst nirgends zu sehen. Steht hier ein anderer Server, geht der Key nicht
    /// mit: Dann nennt der Hinweis den Server, damit niemand den Key des Anbieters einer fremden Adresse aus einer Datei gibt.
    /// </summary>
    public string SttFallbackAddressHint => AddressHint(SecretNames.SttFallback);
    public string LlmAddressHint => AddressHint(SecretNames.Llm);
    public string LlmFallbackAddressHint => AddressHint(SecretNames.LlmFallback);

    private string AddressHint(string name)
    {
        var section = ConfigApply.Section(name);
        if (AddressSection(_s, name) != section)
        {
            return ""; // „wie Erkennung“ sagt es schon
        }
        // Namen statt Keys (wie KeyRoutes): Der aufgelöste Zugang verrät, wessen Key mitgeht.
        string Mark(KeyFieldViewModel field) => field.IsSet ? field.Name : "";
        var access = Resolved(_s, section, new AccessKeys(Mark(SttKey), Mark(SttFallbackKey), Mark(LlmKey), Mark(LlmFallbackKey)));
        var key = access.ApiKey;
        var url = ConfigApply.Access(_s, section).BaseUrl.Length == 0 ? TargetOf(_s, name).BaseUrl : "";
        return string.Join(" ", new[]
        {
            url.Length > 0 ? Loc.Instance.Format("Address_Inherited", url) : "",
            key.Length > 0 && key != name ? Loc.Instance["Key_Inherited"] : "",
            access.KeyElsewhere && KeyEditable(name) && ServerUrlCheck.ShownServer(access.BaseUrl) is { Length: > 0 } server
                ? Loc.Instance.Format("Key_MissingHere", server)
                : "",
        }.Where(text => text.Length > 0));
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
            foreach (var field in _ready ? AccessKeyFields : [])
            {
                field.Forget(); // „Rückgängig“ gehörte zur vorigen Adresse
                if (field.Slot.EndDelete())
                {
                    _ = field.EndDeleteAsync();
                }
            }
        }
    }

    private void SwitchProvider(string section, string providerId)
    {
        var (previous, baseUrl, set) = ConfigApply.Access(_s, section);
        if (previous == providerId)
        {
            return;
        }
        var fields = AccessKeyFields.Select(f => (Field: f, Before: TargetOf(_s, f.Name))).ToList();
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
            if (TargetOf(_s, field.Name).Choice != before.Choice)
            {
                field.ProviderSwitched(IsEntry(before.ProviderId) ? null
                    : before.Choice != before.ProviderId ? Loc.Instance["Settings_LlmSame"]
                    : ProviderLabel(Providers.ById(before.ProviderId)));
            }
        }
    }

    /// <summary>Vor dem Speichern: Keys, deren Anbieter wechselt, aus der Ablage nehmen.</summary>
    /// <param name="reset">Beim Zurücksetzen gehen zuerst alle Keys, die sonst ein neues Ziel bekämen.</param>
    /// <returns>null = in Ordnung, sonst die Meldung, warum nicht gespeichert wird (Ablage nicht erreichbar, Key gesperrt).</returns>
    private async Task<string?> ReleaseKeysAsync(WhisperLoomSettings next, ResetKeys? reset)
    {
        try
        {
            if (reset is not null && !await reset.TakeAsync(_controller.Settings, next, KeyPinned))
            {
                return "Key_LockedTarget";
            }
            foreach (var field in AccessKeyFields)
            {
                var fits = (_secrets as CompanySecretStore)?.OwnKeyFits(next, field.Name) == true;
                if (!await field.Slot.ReleaseAsync(TargetOf(next, field.Name), fits, KeyPinned(field.Name)))
                {
                    await RestoreKeysAsync(reset);
                    return "Key_LockedTarget";
                }
            }
            return null;
        }
        catch (Exception e) when (KeyFieldViewModel.IsStoreError(e))
        {
            await RestoreKeysAsync(reset);
            return "Key_StoreError"; // sonst ginge der alte Key an den neuen Anbieter
        }
    }

    /// <summary>
    /// Verwirft eine Sperre den Anbieter oder die Adresse des Nutzers, gilt für diesen Zugang der Server der IT ganz (wie
    /// <see cref="KeepOneServer"/> beim Neuaufbau). Sonst stünde ihr Anbieter neben seiner Adresse, und ihr Key ginge dorthin. Das
    /// Modell geht nur mit, wenn die Sperre neu ist: Galt sie schon beim Öffnen, hat er es für den Server der IT gewählt.
    /// </summary>
    private WhisperLoomSettings KeepLockedServers(WhisperLoomSettings live, WhisperLoomSettings edited, PolicySettings policy)
    {
        var paths = new List<string>();
        foreach (var section in SecretNames.All.Select(ConfigApply.Section))
        {
            var (provider, url, _) = ConfigApply.Access(edited, section);
            var (liveProvider, liveUrl, _) = ConfigApply.Access(live, section);
            var refused = new List<string>();
            if (provider != liveProvider && policy.IsLocked(section + ".providerId"))
            {
                refused.Add(section + ".providerId");
            }
            if (url != liveUrl && policy.IsLocked(section + ".baseUrl"))
            {
                refused.Add(section + ".baseUrl");
            }
            if (refused.Count > 0)
            {
                paths.AddRange([section + ".providerId", section + ".baseUrl"]);
                if (refused.Any(p => !_policy.IsLocked(p)))
                {
                    paths.Add(section + ".model");
                }
            }
        }
        return paths.Count == 0 ? edited : SettingsMerge.Apply(edited, live, paths);
    }

    /// <summary>
    /// Key per Provisioning gesetzt und gesperrt. Unter Firmen-Verwaltung liegen die Keys der Firma getrennt
    /// (<see cref="CompanySecretStore"/>); die Sperre betrifft dort nicht den Key in der eigenen Ablage. Geprüft wird nur der eigene
    /// Zugang des Keys: Ein anderer ohne eigenen Key erbt ihn beim selben Anbieter wie bisher (<see cref="AccessResolver"/>).
    /// </summary>
    private bool KeyPinned(string name) =>
        LivePolicy.IsLocked("secrets." + name) && !CompanySecretStore.IsManaged(_controller.Settings.Management);

    private async Task RestoreKeysAsync(ResetKeys? reset)
    {
        await (reset?.RestoreAsync(_controller.Settings) ?? Task.CompletedTask);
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
    /// <param name="deletions">Auch vorgemerkte Löschungen ausführen (<see cref="AccessKeySlot.StoreHeldAsync"/>).</param>
    private async Task<bool> StoreHeldKeysAsync(bool deletions)
    {
        var stored = true;
        foreach (var field in AccessKeyFields)
        {
            try
            {
                var deleting = field.Slot.IsDeletePending;
                if (await field.Slot.StoreHeldAsync(deletions))
                {
                    await (deleting && !field.Slot.IsDeletePending ? field.EndDeleteAsync() : field.LoadAsync());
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
        Task<string?> Key(KeyFieldViewModel field) => field.Slot.GetAsync(TargetOf(shown, field.Name));
        return await SettingsAccess.KeysAsync(_secrets, ct, shown) with
        {
            Stt = await Key(SttKey) ?? "",
            SttFallback = await Key(SttFallbackKey) ?? "",
            Llm = await Key(LlmKey) ?? "",
            LlmFallback = await Key(LlmFallbackKey) ?? "",
        };
    }
}
