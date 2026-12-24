using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>Merkt sich, welcher Key bei „Verbindung testen“ an welches Ziel ging.</summary>
internal sealed class KeyRecordingChecker : IAccessChecker
{
    public (string ProviderId, string BaseUrl, string? Key)? Last { get; private set; }

    public Task<AccessResult> CheckAsync(string providerId, string baseUrl, string? key, CancellationToken ct)
    {
        Last = (providerId, baseUrl, key);
        return Task.FromResult(new AccessResult(true, "Access_Ok", 200));
    }
}

/// <summary>Ein Zugang mit seinen Feldern: Name des Keys, Auswahl, Adresse, Key-Feld und Auflösung wie beim Diktat.</summary>
internal sealed class AccessSlot(string key)
{
    public string Key { get; } = key;

    public void Choose(SettingsViewModel vm, string providerId)
    {
        switch (Key)
        {
            case SecretNames.Stt: vm.SttProvider = vm.SttProviders.Single(c => c.Value == providerId); break;
            case SecretNames.SttFallback: vm.SttFallbackProvider = vm.SttProviders.Single(c => c.Value == providerId); break;
            case SecretNames.Llm: vm.LlmProvider = vm.LlmProviders.Single(c => c.Value == providerId); break;
            default: vm.LlmFallbackProvider = vm.LlmFallbackProviders.Single(c => c.Value == providerId); break;
        }
    }

    public void TypeAddress(SettingsViewModel vm, string url)
    {
        switch (Key)
        {
            case SecretNames.Stt: vm.SttBaseUrl = url; break;
            case SecretNames.SttFallback: vm.SttFallbackBaseUrl = url; break;
            case SecretNames.Llm: vm.LlmBaseUrl = url; break;
            default: vm.LlmFallbackBaseUrl = url; break;
        }
    }

    public string Address(SettingsViewModel vm) => Key switch
    {
        SecretNames.Stt => vm.SttBaseUrl,
        SecretNames.SttFallback => vm.SttFallbackBaseUrl,
        SecretNames.Llm => vm.LlmBaseUrl,
        _ => vm.LlmFallbackBaseUrl,
    };

    public KeyFieldViewModel Field(SettingsViewModel vm) => Key switch
    {
        SecretNames.Stt => vm.SttKey,
        SecretNames.SttFallback => vm.SttFallbackKey,
        SecretNames.Llm => vm.LlmKey,
        _ => vm.LlmFallbackKey,
    };

    /// <summary>Anderer Anbieter bei den übrigen Zugängen, damit nichts geerbt wird.</summary>
    public WhisperLoomSettings Saved(string providerId, string url)
    {
        var s = new WhisperLoomSettings();
        s.Stt.ProviderId = "groq";
        s.SttFallback = new() { Enabled = true, ProviderId = "groq" };
        s.Llm.ProviderId = "groq";
        s.LlmFallback = new() { Enabled = true, ProviderId = "groq" };
        switch (Key)
        {
            case SecretNames.Stt: (s.Stt.ProviderId, s.Stt.BaseUrl) = (providerId, url); break;
            case SecretNames.SttFallback: (s.SttFallback.ProviderId, s.SttFallback.BaseUrl) = (providerId, url); break;
            case SecretNames.Llm: (s.Llm.ProviderId, s.Llm.BaseUrl) = (providerId, url); break;
            default: (s.LlmFallback.ProviderId, s.LlmFallback.BaseUrl) = (providerId, url); break;
        }
        return s;
    }

    /// <summary>Wohin geht der Zugang mit dem gespeicherten Stand, und mit welchem Key?</summary>
    public async Task<(string Url, string Key)> TargetAsync(WhisperLoomSettings saved, ISecretStore secrets)
    {
        var keys = await SettingsAccess.KeysAsync(secrets, CancellationToken.None, saved);
        var access = Key switch
        {
            SecretNames.Stt => SettingsAccess.Stt(saved, keys),
            SecretNames.SttFallback => SettingsAccess.SttFallback(saved, keys)!,
            SecretNames.Llm => SettingsAccess.Llm(saved, keys),
            _ => SettingsAccess.LlmFallback(saved, keys)!,
        };
        return (access.BaseUrl, access.ApiKey);
    }
}
