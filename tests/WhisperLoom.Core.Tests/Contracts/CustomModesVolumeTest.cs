using System.Diagnostics;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.Core.Tests.Contracts;

/// <summary>Mengentest (PFLICHT:mengentest): 60 eigene Modi lesen und schreiben, Plätze auflösen, durchschalten mit Umlauf.</summary>
public sealed class CustomModesVolumeTest
{
    private const int Count = 60;

    [Fact]
    public void Sixty_modes_roundtrip_resolve_and_cycle()
    {
        var watch = Stopwatch.StartNew();
        var s = new WhisperLoomSettings();
        s.Refine.PromptEnabled = true;
        for (var i = 0; i < Count; i++)
        {
            s.Refine.CustomModes.Add(new CustomMode { Id = $"mode-{i}", Name = $"Modus {i}", Instruction = $"Anweisung {i}", Model = i % 2 == 0 ? "" : $"m{i}" });
        }
        s.Refine.Slots = ["custom:mode-59", "custom:mode-0", "custom:mode-60", "instruct"];

        var path = Path.Combine(Path.GetTempPath(), $"wl-volume-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, SettingsJson.Serialize(s));
            s = SettingsJson.Deserialize(File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }

        Assert.Equal(Count, s.Refine.CustomModes.Count);
        Assert.Equal(["mode-0", "mode-59"], new[] { s.Refine.CustomModes[0].Id, s.Refine.CustomModes[^1].Id });
        Assert.Equal(["custom:mode-59", "custom:mode-0", "prompt", "instruct"], CustomModeRules.Slots(s.Refine));

        // Durchschalten: ohne aktiven der erste, dann der Reihe nach, nach dem letzten wieder der erste.
        var seen = new List<string>();
        for (var i = 0; i <= Count; i++)
        {
            s.Refine.CustomActive = CustomModeRules.Next(s.Refine);
            seen.Add(s.Refine.CustomActive);
            Assert.Equal(s.Refine.CustomActive, SettingsAccess.DictationRefinement(s.Refine).Custom!.Id);
        }
        Assert.Equal([.. Enumerable.Range(0, Count).Select(i => $"mode-{i}"), "mode-0"], seen);
        Assert.Empty(Core.Settings.SyncValidator.Validate(s));

        watch.Stop();
        TestContext.Current.TestOutputHelper?.WriteLine($"MENGENTEST {Count} Modi: {watch.ElapsedMilliseconds} ms");
        Assert.True(watch.ElapsedMilliseconds < 2000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Without_modes_nothing_to_cycle_and_the_stage_applies()
    {
        var refine = new RefineSettings { PromptEnabled = true, Stage = "beautify", CustomActive = "x" };

        Assert.Equal("", CustomModeRules.Next(refine));
        Assert.Equal(RefineMode.Beautify, SettingsAccess.DictationRefinement(refine).Mode);
    }
}
