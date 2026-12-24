using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Management;

/// <summary>Abgleich: Zustand, Token-Rotation, Konfiguration mit ETag, Sperre und Widerruf.</summary>
public sealed partial class ManagementService
{
    private async Task<SyncOutcome> SyncCoreAsync(CancellationToken ct)
    {
        var m = target.Settings.Management;
        if (m.ServerUrl.Length == 0)
        {
            return SyncOutcome.NotManaged;
        }
        var token = await user.GetAsync(SecretNames.Device, ct).ConfigureAwait(false);
        if (token is null || IsForeignToken(m))
        {
            return await WithoutTokenAsync(m, ct).ConfigureAwait(false);
        }
        try
        {
            var device = await api.DeviceAsync(m.ServerUrl, token, ct).ConfigureAwait(false);
            PollAfterSec = device.PollAfterSec;
            if (device.RotateToken && device.State != "blocked") // erst die Sperre: Scheiterte das Erneuern, käme sie nicht an
            {
                token = await RotateAsync(m.ServerUrl, token, ct).ConfigureAwait(false);
            }
            switch (device.State)
            {
                case "blocked":
                    return await BlockAsync(ct).ConfigureAwait(false);
                case "approved":
                    return await FetchConfigAsync(m.ServerUrl, token, ct).ConfigureAwait(false);
                default:
                    await SetStateAsync("pending", device.TenantName).ConfigureAwait(false);
                    LastError = null;
                    return SyncOutcome.Pending;
            }
        }
        catch (ManagementException e)
        {
            LastError = e.Error;
            return e.Error switch
            {
                "device_unknown" => await RevokeAsync(ct).ConfigureAwait(false),
                "device_blocked" or "tenant_blocked" => await BlockAsync(ct).ConfigureAwait(false),
                "device_pending" => SyncOutcome.Pending,
                // Das Gerät wartet auf Freigabe: weiter warten, eine unlesbare Antwort bräche sonst den Assistenten ab.
                _ when e.IsUnusableReply && m.State == "pending" => SyncOutcome.Pending,
                _ => SyncOutcome.Failed,
            };
        }
        catch (ManagementOfflineException)
        {
            LastError = "offline";
            return SyncOutcome.Offline;
        }
    }

    /// <summary>
    /// Nicht verbunden oder widerrufen, und das Token hat ein anderer Server ausgestellt: Es stammt von einem Beitritt, dessen
    /// Einstellungen hier noch nicht gelten (<c>join</c> in einem zweiten Prozess vor dem <c>reload</c>, oder das Speichern scheiterte). An
    /// diesen Server darf es nicht gehen, und ein Abgleich löscht es auch nicht. Ein eigenes, das nur zeitweise nicht lesbar war (Secret
    /// Service beim Start), gilt weiter: Sonst bliebe das Gerät widerrufen.
    /// </summary>
    private bool IsForeignToken(ManagementSettings m) => m.State is "none" or "revoked" && _server.IsOther(m.ServerUrl);

    /// <summary>Ohne Token: Provisioning mit Firmencode → jetzt verbinden; sonst gilt das Gerät als widerrufen.</summary>
    private async Task<SyncOutcome> WithoutTokenAsync(ManagementSettings m, CancellationToken ct)
    {
        // W2-FIX (Prüfer-Befund 4): Der Firmencode verbindet nur ein noch nicht verbundenes bzw. widerrufenes Gerät (M-3).
        if (m.Code.Length > 0 && m.State is "none" or "revoked")
        {
            try
            {
                return await JoinCoreAsync(m.ServerUrl, m.Code, EnrollInput.DefaultDeviceName(), ct).ConfigureAwait(false);
            }
            catch (ArgumentException e)
            {
                LastError = e.Message;
                await DropCodeAsync().ConfigureAwait(false);
                return SyncOutcome.Failed;
            }
            catch (ManagementException e)
            {
                LastError = e.Error;
                // 201 ohne brauchbaren Inhalt (§3.1): Das Gerät ist beim Server angelegt, jeder weitere Versuch legte noch eins
                // an. Bei 200 antwortete eine andere Seite (Wartung, Gateway): Der Code bleibt für den nächsten Abgleich.
                if (e.Status == 201 || FinalEnrollErrors.Contains(e.Error))
                {
                    await DropCodeAsync().ConfigureAwait(false);
                }
                return SyncOutcome.Failed;
            }
            catch (ManagementOfflineException)
            {
                LastError = "offline";
                return SyncOutcome.Offline;
            }
        }
        return m.State switch
        {
            "none" => SyncOutcome.NotManaged,
            "revoked" => SyncOutcome.Revoked, // nichts mehr löschen: join im zweiten Prozess kann sein Token gerade speichern
            _ => await RevokeAsync(ct).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// Fehler, bei denen ein erneuter Versuch mit demselben Code nichts ändert (<c>docs/server-api.md</c> §1.2 „nicht
    /// wiederholen“ bzw. Code unbekannt). Offline, Rate-Limit, Wartung und Serverfehler behalten den Code.
    /// </summary>
    private static readonly HashSet<string> FinalEnrollErrors = new(StringComparer.Ordinal)
    {
        "code_invalid", "invalid_request", "not_found", "payload_too_large",
    };

    /// <summary>
    /// Review N-3: Ein endgültig abgelehnter Firmencode aus dem Provisioning bliebe sonst im Klartext in settings.json und
    /// ginge bei jedem Abgleich erneut an den Server.
    /// </summary>
    private async Task DropCodeAsync()
    {
        var settings = Copy(target.Settings);
        settings.Management.Code = "";
        await target.SaveStateAsync(settings).ConfigureAwait(false);
    }

    private async Task<SyncOutcome> FetchConfigAsync(string serverUrl, string token, CancellationToken ct)
    {
        ForgetIfRequested();
        var response = await api.ConfigAsync(serverUrl, token, cache.ETag, ct).ConfigureAwait(false);
        var settings = Copy(target.Settings);
        if (response.NotModified)
        {
            settings.Management.State = "approved";
            settings.Management.LastSync = _now().ToUnixTimeMilliseconds();
            // W2-FIX N-1: nur den Zustand speichern; policy-fixed.json bleibt der Stand des letzten 200.
            await target.SaveStateAsync(settings).ConfigureAwait(false);
            LastError = null;
            return SyncOutcome.NotModified;
        }
        if (response.Body is not { } config)
        {
            // WL-DUPFIELD: 200 ohne lesbare Konfiguration ist kein „unverändert“ (das ist 304). Nichts schreiben, auch nicht
            // LastSync; der alte ETag bleibt, der nächste Abgleich holt die Konfiguration neu.
            LastError = "config_invalid";
            log?.Event("management.config", ("status", "unreadable"));
            return SyncOutcome.Failed;
        }
        // W2-FIX K-1/V-1: welche eigenen Keys wirklich gespeichert sind, steht nur im rohen Nutzer-Store.
        var stored = await StoredAsync(ConfigApply.StoredKeyCandidates(settings, config), ct).ConfigureAwait(false);
        var plan = ConfigApply.Plan(settings, config, _now().ToUnixTimeMilliseconds(), stored);
        if (!plan.CanApply)
        {
            LastError = "config_invalid";
            log?.Event("management.config", ("status", "invalid"), ("errors", plan.Errors.Count));
            foreach (var path in ConfigFields.NamedIn(plan.Errors))
            {
                // Nr. 109: damit die IT weiß, welches Feld im Portal falsch ist. Nur der Pfad, nie der Wert.
                log?.Event("management.invalid_field", ("path", path));
            }
            if (plan.RejectCode is { } reason)
            {
                // Wie beim Import einer Datei: nur die Kennung, kein Name und kein Wert aus der Antwort.
                log?.Event("import.rejected", ("reason", reason), ("verb", "sync"));
            }
            return SyncOutcome.Failed;
        }
        foreach (var path in plan.RetiredFixed)
        {
            // TD-A4: festes Modell der Firma abgeschaltet und auf den Nachfolger umgestellt — nur der Pfad, kein Wert.
            log?.Event("management.retired_model", ("path", path), ("level", "fixed"));
        }
        _own.TryUpgrade(target.Settings, log);
        // Erst die Keys: scheitert die Ablage, bleiben Werte und Richtlinie wie vorher.
        foreach (var name in CompanyKeyNames().Concat(plan.CompanyKeys.Keys).Distinct(StringComparer.Ordinal))
        {
            if (plan.CompanyKeys.TryGetValue(name, out var key))
            {
                await company.SetAsync(name, key, ct).ConfigureAwait(false);
                if (SecretNames.IsProviderKey(name))
                {
                    // Eigener Key gleichen Namens ginge sonst (nach Sperre/Austritt) an die Adresse der Firma.
                    await user.DeleteAsync(name, ct).ConfigureAwait(false);
                }
            }
            else
            {
                await company.DeleteAsync(name, ct).ConfigureAwait(false);
            }
        }
        // W2-LOCAL R-K1-1: eigene Keys, die nach der Konfiguration an ein anderes Ziel gingen, vorher löschen.
        foreach (var drop in plan.DroppedKeys)
        {
            await user.DeleteAsync(drop.Name, ct).ConfigureAwait(false);
        }
        // Key-Ziele und Proxy schon vor dem Anwenden (der Secret-Store liest sie), den ETag erst nach erfolgreichem Schreiben:
        // scheitert es, holt der nächste Abgleich die volle Konfiguration statt 304 (Todo 27).
        cache.Save(null, config, plan.KeyTargets);
        await target.SaveAsync(plan.Settings!, plan.Policy).ConfigureAwait(false);
        cache.Save(response.ETag, config, plan.KeyTargets, incomplete: plan.StrippedFields.Count > 0);
        LastError = null;
        // F3: verworfene Felder nur als Zahl (die Namen stammen vom Server); unlock = der Server hat „Nach Anweisung“ freigeschaltet.
        // Warnungen zeigt der Abgleich nirgends an; die Zahl verrät, dass es welche gab (z. B. eine kaputte Proxy-Vorgabe).
        log?.Event("management.config", ("status", "applied"), ("keyMode", plan.KeyMode), ("keys", plan.CompanyKeys.Count),
            ("warnings", plan.Warnings.Count), ("strippedFields", plan.StrippedFields.Count),
            ("unlock", !settings.Refine.PromptEnabled && plan.Settings!.Refine.PromptEnabled));
        return SyncOutcome.Synced;
    }

    /// <summary>Neues Token holen und speichern, bevor es benutzt wird (§3.4: das alte gilt, bis das neue benutzt wurde).</summary>
    private async Task<string> RotateAsync(string serverUrl, string token, CancellationToken ct)
    {
        var fresh = await api.RotateTokenAsync(serverUrl, token, ct).ConfigureAwait(false);
        await user.SetAsync(SecretNames.Device, fresh, ct).ConfigureAwait(false);
        log?.Event("management.token", ("status", "rotated"));
        return fresh;
    }

    /// <summary>
    /// Gesperrt: Firmen-Zugänge aus (Keys weg, kein Token an den Proxy), Hinweis; die übrigen Werte bleiben. Mit den Keys geht
    /// der ETag (W2-FIX N-4): sonst lieferte der Server nach dem Entsperren 304 und die Keys kämen nie wieder.
    /// </summary>
    private async Task<SyncOutcome> BlockAsync(CancellationToken ct)
    {
        await DeleteCompanyKeysAsync(ct).ConfigureAwait(false);
        cache.Clear();
        await SetStateAsync("blocked", null).ConfigureAwait(false);
        return SyncOutcome.Blocked;
    }

    /// <summary>Token unbekannt (Gerät gelöscht): Token und Firmen-Keys löschen, „Neu verbinden“ anbieten; Werte bleiben.</summary>
    private async Task<SyncOutcome> RevokeAsync(CancellationToken ct)
    {
        await user.DeleteAsync(SecretNames.Device, ct).ConfigureAwait(false);
        await DeleteCompanyKeysAsync(ct).ConfigureAwait(false);
        cache.Clear();
        await SetStateAsync("revoked", null).ConfigureAwait(false);
        return SyncOutcome.Revoked;
    }

    private async Task SetStateAsync(string state, string? tenantName)
    {
        var current = target.Settings.Management;
        if (current.State == state && (tenantName is null || tenantName.Length == 0 || current.TenantName == tenantName))
        {
            return;
        }
        var settings = Copy(target.Settings);
        settings.Management.State = state;
        if (tenantName is { Length: > 0 })
        {
            settings.Management.TenantName = tenantName;
        }
        await target.SaveStateAsync(settings).ConfigureAwait(false); // N-1: festgehaltene Werte nicht aus dem Ist-Stand
    }
}
