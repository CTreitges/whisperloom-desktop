using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Features;

/// <summary><see cref="PolicyStore.EnforceFixed"/>: Was meldet es, wenn zu einem festen Pfad der Wert fehlt?</summary>
public sealed class FixedValuesReportTest : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-fixedreport-" + Guid.NewGuid().ToString("N"));
    private readonly PolicyStore _policies;

    public FixedValuesReportTest()
    {
        Directory.CreateDirectory(_dir);
        _policies = new PolicyStore(_dir);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static WhisperLoomSettings With(string vocabulary) => new() { Stt = { Vocabulary = vocabulary } };

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"stt.model":""}""")]
    public void A_locked_path_without_a_value_is_reported(string fixedValues)
    {
        var policy = new PolicySettings { Locked = ["stt.vocabulary"] };
        _policies.Save(policy, With("von der IT"));
        File.WriteAllText(_policies.FixedPath, fixedValues);

        var (settings, changed, _) = _policies.EnforceFixed(With("von Hand"), policy);

        Assert.Equal(PolicyStore.ValueUnreadable, changed);
        Assert.Equal("von Hand", settings.Stt.Vocabulary); // den richtigen Wert kennt hier niemand
    }

    /// <summary>Ein Pfad mit zu vielen Teilen (von Hand geschrieben) lässt sich nicht einsetzen; der andere Wert gilt trotzdem.</summary>
    [Fact]
    public void A_path_that_is_too_deep_does_not_stop_the_start()
    {
        var policy = new PolicySettings { Locked = ["stt.vocabulary", "desktop"] };
        _policies.Save(policy, With("von der IT"));
        File.WriteAllText(_policies.FixedPath, $$"""{"desktop{{string.Concat(Enumerable.Repeat(".a", 1200))}}":1,"stt.vocabulary":"von der IT"}""");

        var (settings, changed, _) = _policies.EnforceFixed(With("von Hand"), policy);

        Assert.Equal((PolicyStore.FileUnreadable, "von der IT"), (changed, settings.Stt.Vocabulary));
    }

    /// <summary>Nach einem Update kennt die alte Datei ein neues Feld eines festen Abschnitts nicht; die übrigen Werte gelten weiter.</summary>
    [Fact]
    public void A_new_field_in_a_locked_section_does_not_drop_the_others()
    {
        var policy = new PolicySettings { Locked = ["stt"] };
        _policies.Save(policy, With("von der IT"));
        File.WriteAllText(_policies.FixedPath, """{"stt.vocabulary":"von der IT"}""");

        var (settings, changed, _) = _policies.EnforceFixed(With("von Hand"), policy);

        Assert.Equal((PolicyStore.ValueUnreadable, "von der IT"), (changed, settings.Stt.Vocabulary));
    }

    /// <summary>Was die App selbst schreibt, ist vollständig: kein Fehlalarm und kein unnötiger voller Abgleich bei jedem Start.</summary>
    [Fact]
    public void What_the_app_wrote_itself_is_complete()
    {
        var policy = new PolicySettings { Locked = ["stt", "llm", "refine", "history", "desktop", "providers", "secrets.stt", "gibt.es.nicht"] };
        var settings = With("von der IT");
        settings.Llm.StageModels["polish"] = "m";
        SettingsStore.SetDesktop(settings, new DesktopSettings { ProxyMode = "off" });
        _policies.Save(policy, settings);

        Assert.Equal(0, _policies.EnforceFixed(settings, policy).Changed);
    }

    /// <summary>Den Verlauf hält die Richtlinie selbst fest (<c>historyEnabled</c>), auch wenn er in der Datei fehlt.</summary>
    [Fact]
    public void The_history_switch_needs_no_value()
    {
        var policy = new PolicySettings { HistoryEnabled = false };
        _policies.Save(policy, new WhisperLoomSettings());
        File.WriteAllText(_policies.FixedPath, "{}");

        Assert.Equal(0, _policies.EnforceFixed(new WhisperLoomSettings(), policy).Changed);
    }

    /// <summary>Ein unlesbarer Wert in <c>desktop</c> wird beim Speichern bewusst nicht festgehalten. Dass er fehlt, ist dann kein Fehler.</summary>
    [Fact]
    public void A_broken_desktop_value_that_was_left_out_is_not_reported()
    {
        var policy = new PolicySettings { Locked = ["desktop"] };
        var broken = SettingsJson.Deserialize("""{"desktop":{"proxyMode":"off","stageFontSize":"x"}}""");
        _policies.Save(policy, broken);

        Assert.Equal(0, _policies.EnforceFixed(broken, policy).Changed);
    }
}
