using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>Todo 01a2a0b7: leere Listeneinträge und halbe Zeichenpaare lehnt schon das Lesen ab, statt später abzustürzen.</summary>
public class SyncBrokenFileTest
{
    [Theory]
    [InlineData("""{"providers":{"custom":[null]}}""")]
    [InlineData("""{"providers":{"custom":[{"id":"a","name":"A","protocol":"openai","baseUrl":"https://a.example.test","models":["m",null]}]}}""")]
    [InlineData("""{"refine":{"customModes":[null]}}""")]
    [InlineData("""{"refine":{"slots":["polish",null,"prompt","instruct"]}}""")]
    [InlineData("""{"offline":{"customModels":[null]}}""")]
    [InlineData("""{"polish":{"customFillers":[null]}}""")]
    [InlineData("""{"desktop":{"profiles":[{"name":"A"},null]}}""")]
    [InlineData("""{"local":{"servers":[null]}}""")]
    public void An_empty_entry_in_a_known_list_is_rejected(string json)
    {
        var e = Assert.Throws<SyncFormatException>(() => SyncDocument.Parse(json));
        Assert.Equal("list-empty-entry", e.Code);
    }

    [Theory]
    [InlineData("""{"neu":"\ud800"}""")]
    [InlineData("""{"neu":{"\ud800":1}}""")]
    [InlineData("""{"\udc00":1}""")]
    [InlineData("""{"refine":{"customModes":[{"id":"a","name":"x\ud83d"}]}}""")]
    [InlineData("""{"secrets":{"openai":"test-key-not-real-1\ud800"}}""")]
    [InlineData("""{"android":{"liste":["\ud800"]}}""")]
    public void Half_a_character_pair_is_rejected_in_values_and_names(string json)
    {
        var e = Assert.Throws<SyncFormatException>(() => SyncDocument.Parse(json));
        Assert.Equal("text-broken-character", e.Code);
        Assert.DoesNotContain("test-key", e.Message, StringComparison.Ordinal);
    }

    /// <summary>Eine Hochzahl außerhalb von 32 Bit kann .NET nicht vergleichen: Die Vorschau stürzte daran ab.</summary>
    [Theory]
    [InlineData("""{"desktop":{"stageFontSize":1e99999999999}}""")]
    [InlineData("""{"desktop":{"stageFontSize":1E+2147483648}}""")]
    [InlineData("""{"history":{"size":0e-99999999999}}""")]
    [InlineData("""{"neu":[{"wert":1e-2147483649}]}""")]
    [InlineData("""{"android":{"wert":1e99999999999}}""")]
    public void A_number_with_a_huge_exponent_is_rejected(string json)
    {
        var e = Assert.Throws<SyncFormatException>(() => SyncDocument.Parse(json));
        Assert.Equal("number-exponent", e.Code);
        Assert.DoesNotContain("99999", e.Message, StringComparison.Ordinal);
    }

    /// <summary>Nicht strenger als nötig: ganze Zeichenpaare, leere Listen, <c>null</c> als Feldwert, fremde und unbekannte Listen.</summary>
    [Theory]
    [InlineData("""{"refine":{"customModes":[{"id":"a","name":"\ud83d\ude00","instruction":"i"}]}}""")]
    [InlineData("""{"refine":{"customModes":[]},"engine":null}""")]
    [InlineData("""{"desktop":{"profiles":[{"name":"A","pressEnter":null}]}}""")]
    [InlineData("""{"android":{"profiles":[null]}}""")]
    [InlineData("""{"neuerAbschnitt":{"werte":[1,null]}}""")]
    [InlineData("""{"neuerAbschnitt":{"werte":[1e300,1E+2147483647,1e-2147483648,1e0000000000005,"1e99999999999"]}}""")]
    public void Valid_files_still_pass(string json)
    {
        var preview = SyncImport.Preview(new WhisperLoomSettings(), SyncDocument.Parse(json), PolicySettings.None, []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
    }
}
