using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Instance;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// WL-CLISAFE: Text aus einer fremden Import-Datei schreibt keine Steuerzeichen ins Terminal. Die OEM-Codepages 437, 850
/// und 858 bilden „←“ auf ESC und „•“ auf BEL ab, deshalb zählen hier die Bytes und nicht nur die Zeichen.
/// </summary>
public sealed class CliSafeOutputTest : IDisposable
{
    private const string Evil = "←[8m•";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-clisafe-" + Guid.NewGuid().ToString("N"));
    private readonly MemoryStream _out = new();
    private readonly MemoryStream _err = new();

    public CliSafeOutputTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    internal static Encoding CodePage(int codepage) => CodePagesEncodingProvider.Instance.GetEncoding(codepage)!;

    /// <summary>Führt das Verb wie <c>Program</c> aus: derselbe Schreiber, nur auf einen Puffer statt auf die Konsole.</summary>
    private async Task<(int Code, string[] Out, string[] Err)> Run(string verb, string json, Encoding encoding)
    {
        var file = Path.Combine(_dir, "import.json");
        await File.WriteAllTextAsync(file, json, TestContext.Current.CancellationToken);
        var code = await new SyncCommands(_dir, new MemorySecretStore(), SafeConsole.Writer(_out, encoding), SafeConsole.Writer(_err, encoding))
            .RunAsync(verb, file, dryRun: verb == "import", TestContext.Current.CancellationToken);
        return (code, Lines(_out, encoding), Lines(_err, encoding));
    }

    /// <summary>Zeilen der Ausgabe; außer den Zeilenenden der CLI darf kein Steuer-Byte darin stehen.</summary>
    private static string[] Lines(MemoryStream stream, Encoding encoding)
    {
        var bytes = stream.ToArray();
        var newLine = encoding.GetBytes(Environment.NewLine);
        var lines = new List<string>();
        for (var start = 0; start < bytes.Length;)
        {
            var length = bytes.AsSpan(start).IndexOf(newLine);
            Assert.True(length >= 0, "Zeile ohne Ende");
            var line = bytes[start..(start + length)];
            Assert.True(!line.Any(b => b is < 0x20 or 0x7F), $"Steuer-Byte in der Zeile {Convert.ToHexString(line)}");
            lines.Add(encoding.GetString(line));
            start += length + newLine.Length;
        }
        return [.. lines];
    }

    [Theory]
    [InlineData(437)]
    [InlineData(850)]
    [InlineData(858)]
    public async Task Import_of_a_foreign_profile_name_writes_no_control_bytes(int codepage)
    {
        var (code, output, errors) = await Run("import",
            $$$"""{"desktop":{"profiles":[{"name":"Büro {{{Evil}}} groß\nok import 0 changes","process":"winword.exe","pressEnter":true}]}}""", CodePage(codepage));

        Assert.Equal(0, code);
        Assert.Contains("warn Profil Büro ?[8m? groß ok import 0 changes: Enter danach ausgeschaltet (fremde Datei); bei Bedarf im Profil selbst einschalten", errors);
        Assert.Contains("ok import dry-run", output);
        Assert.DoesNotContain(output.Concat(errors), l => l.StartsWith("ok import 0", StringComparison.Ordinal)); // keine gefälschte Zeile
    }

    [Theory]
    [InlineData(437)]
    [InlineData(850)]
    [InlineData(858)]
    public async Task Import_of_a_foreign_field_name_writes_no_control_bytes(int codepage)
    {
        var (_, output, errors) = await Run("import", $$$"""{"desktop":{"Größe {{{Evil}}}":1},"stt":{"Größe {{{Evil}}}":1}}""", CodePage(codepage));

        Assert.Contains(output.Concat(errors), l => l.Contains("Größe ?[8m?", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"secrets":{"NAME":5}}""", "error secrets.NAME muss ein nicht leerer Text sein.")]
    [InlineData("""{"secrets":{"NAME":"a b"}}""", "error secrets.NAME enthält Leerraum.")]
    [InlineData("""{"secrets":{"NAME":"test-key-not-real-1"}}""", "error secrets.NAME: weder Anbieter-ID")]
    [InlineData("""{"llm":{"stageModels":{"NAME":"m"}}}""", "error llm.stageModels.NAME: Modus unbekannt")]
    [InlineData("""{"policy":{"lockSettings":["NAME"]}}""", "error policy.lockSettings: Pfad unbekannt: NAME")]
    [InlineData("""{"policy":{"levels":{"NAME":"x"}}}""", "error policy.levels.NAME: ")]
    [InlineData("""{"policy":{"allowedProviders":["NAME"]}}""", "error policy.allowedProviders: Anbieter unbekannt: NAME")]
    public async Task Provision_errors_with_foreign_names_write_no_control_bytes(string json, string expected)
    {
        var (code, _, errors) = await Run("provision", json.Replace("NAME", "ü" + Evil, StringComparison.Ordinal), CodePage(850));

        Assert.Equal(1, code);
        Assert.Contains(errors, l => l.StartsWith(expected.Replace("NAME", "ü?[8m?", StringComparison.Ordinal), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Utf8_output_keeps_arrows_and_drops_line_separators_bidi_and_format_characters()
    {
        var (_, _, errors) = await Run("import",
            """{"desktop":{"profiles":[{"name":"Büro ← a\u2028b\u2029c\u0085d\u202e\u2066\u200b\ufeff\u001b[31m\u009be","process":"winword.exe","pressEnter":true}]}}""",
            new UTF8Encoding(false));

        Assert.Contains(errors, l => l.StartsWith("warn Profil Büro ← a b c d[31me: Enter danach", StringComparison.Ordinal));
        Assert.All(errors, AssertNoHiddenCharacters);
    }

    [Theory]
    [InlineData("ÄÖÜ äöü ß „Text“ ‚x‘ – — … § € é ñ 5 % (a/b) \"q\" 'r' #1 & <b> \\ | ~")]
    [InlineData("Emoji 👍🏽 und 日本語")]
    public void Normal_text_stays_as_it_is(string text)
    {
        Assert.Equal(text, SafeConsoleWriter.Clean(text, new UTF8Encoding(false)));
        // In einer Codepage bleibt die Umsetzung von .NET („…“ wird dort z. B. zu „.“), nur ohne Steuer-Bytes.
        var cp850 = CodePage(850);
        Assert.Equal(cp850.GetBytes(text), cp850.GetBytes(SafeConsoleWriter.Clean(text, cp850)));
    }

    [Theory]
    [InlineData(437)]
    [InlineData(850)]
    [InlineData(852)]
    [InlineData(858)]
    [InlineData(866)]
    [InlineData(932)]
    [InlineData(936)]
    [InlineData(1252)]
    [InlineData(28591)]
    [InlineData(50220)] // ISO-2022-JP: schaltet Zeichensätze mit ESC um
    [InlineData(65001)]
    public void No_character_becomes_a_control_byte_in_any_code_page(int codepage)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(codepage) ?? Encoding.GetEncoding(codepage);
        for (var start = 0; start < 0x20000; start += 0x100)
        {
            var text = new StringBuilder();
            for (var cp = start; cp < start + 0x100; cp++)
            {
                text.Append(Rune.IsValid(cp) ? char.ConvertFromUtf32(cp) : ((char)cp).ToString());
            }

            var clean = SafeConsoleWriter.Clean(text.ToString(), encoding);

            AssertNoHiddenCharacters(clean);
            var bytes = encoding.GetBytes(clean);
            Assert.True(!bytes.Any(b => b is < 0x20 or 0x7F), $"U+{start:X4}: {Convert.ToHexString(bytes)}");
        }
    }

    [Fact]
    public void Every_write_method_is_filtered()
    {
        using var writer = SafeConsole.Writer(_out, CodePage(850));
        const string evil = "a←•\u001b\u202e\u2028";
        writer.Write(evil);
        writer.Write(evil.ToCharArray());
        writer.Write(evil.ToCharArray(), 1, 3);
        writer.Write(evil.AsSpan());
        writer.Write("{0}", evil);
        writer.Write((object)evil);
        writer.Write(new StringBuilder(evil));
        foreach (var c in evil)
        {
            writer.Write(c);
        }
        writer.WriteLine();
        writer.WriteLine(evil);
        writer.WriteLine(evil.ToCharArray());
        writer.WriteLine(evil.AsSpan());
        writer.WriteLine("{0}", evil);
        writer.WriteLine((object)evil);
        writer.WriteLine(new StringBuilder(evil));
        writer.WriteLine('←');
        writer.WriteLine(5);

        Assert.Equal(["a?? a?? ??a?? a?? a?? a?? a?? ", "a?? ", "a?? ", "a?? ", "a?? ", "a?? ", "a?? ", "?", "5"], Lines(_out, CodePage(850)));
    }

    [Fact]
    public async Task Async_write_methods_are_filtered_and_end_the_line()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var writer = SafeConsole.Writer(_out, CodePage(850));
        await writer.WriteAsync("a←");
        await writer.WriteLineAsync();
        await writer.WriteLineAsync("b•");
        await writer.WriteLineAsync("c←".AsMemory(), ct);
        await writer.WriteAsync("d•".ToCharArray());
        await writer.WriteLineAsync('←');

        Assert.Equal(["a?", "b?", "c?", "d??"], Lines(_out, CodePage(850)));
    }

    /// <summary>
    /// Die ganze Befehlszeile an einer echten Konsole mit Codepage 850 (Pseudokonsole, kein Fenster): Ohne Filter wertet die
    /// Konsole „←[8m“ als Escape-Folge aus und verbirgt den Text danach. Gestartet wird die DLL über <c>dotnet</c>, damit der
    /// Prozess die Konsole von Anfang an hat.
    /// </summary>
    [Fact]
    public async Task Program_writes_no_escape_sequence_to_a_real_console_with_code_page_850()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Codepages und Pseudokonsole gibt es nur unter Windows");
        var dll = Path.Combine(AppContext.BaseDirectory, "WhisperLoom.dll");

        await using var server = new IpcServer(new InstanceEndpoint(_dir), (_, _) => Task.FromResult(new IpcResponse(true, "Größe" + Evil + "ENDE")));
        server.Start();

        var screen = await PseudoConsole.RunAsync(
            $"cmd.exe /d /s /c \"chcp 850 & dotnet \"{dll}\" pause --data-dir \"{_dir}\" & dotnet \"{dll}\" --Büß{Evil}ENDE\"",
            TestContext.Current.CancellationToken);

        Assert.Contains("850", screen, StringComparison.Ordinal);
        Assert.Contains("Größe?[8m?ENDE", screen, StringComparison.Ordinal); // stdout
        Assert.Contains("Unbekannter Schalter: --Büß?[8m?ENDE", screen, StringComparison.Ordinal); // stderr
        Assert.DoesNotContain("\u001b[8m", screen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Program_filters_foreign_text_and_stays_utf8_when_redirected()
    {
        var (code, stdout, stderr) = await CliEncodingTest.RunAsync("--Büß←•\u001b[31m\u202e\u2028x\nok");

        Assert.Equal(2, code);
        Assert.Equal("", stdout);
        Assert.StartsWith("Unbekannter Schalter: --Büß←•[31m x ok" + Environment.NewLine, stderr, StringComparison.Ordinal);
        Assert.All(stderr.Split(Environment.NewLine), AssertNoHiddenCharacters);
    }

    /// <summary>Text und <c>--json</c> einer laufenden Instanz durch die echte Exe: JSON kommt Zeichen für Zeichen gleich an.</summary>
    [Fact]
    public async Task Program_filters_the_message_of_the_instance_and_leaves_json_unchanged()
    {
        var evil = "ü" + Evil + "\u001b[31m\u202e\u2028\n\t\"";
        var status = new JsonObject { ["state"] = "idle", ["stage"] = evil, ["language"] = "de", [evil] = 1 };
        await using var server = new IpcServer(new InstanceEndpoint(_dir), (_, _) =>
            Task.FromResult(new IpcResponse(true, evil, status.DeepClone().AsObject())));
        server.Start();

        var json = await CliEncodingTest.RunAsync("status", "--json", "--data-dir", _dir);
        var text = await CliEncodingTest.RunAsync("status", "--data-dir", _dir);
        var message = await CliEncodingTest.RunAsync("pause", "--data-dir", _dir);

        Assert.Equal(status.ToJsonString() + Environment.NewLine, json.Stdout);
        Assert.True(JsonNode.DeepEquals(status, JsonNode.Parse(json.Stdout)));
        Assert.Equal("state=idle stage=ü" + Evil + "[31m   \" language=de" + Environment.NewLine, text.Stdout);
        Assert.Equal("ü" + Evil + "[31m   \"" + Environment.NewLine, message.Stdout);
    }

    [Theory]
    [InlineData(850)]
    [InlineData(65001)]
    public void Json_keeps_its_bytes(int codepage)
    {
        var encoding = codepage == 65001 ? new UTF8Encoding(false) : CodePage(codepage);
        var json = new JsonObject { ["ü" + Evil] = "\u001b[31m\u202e\u2028\n\t\\\"👍" }.ToJsonString(new JsonSerializerOptions { WriteIndented = false });

        SafeConsole.Writer(_out, encoding).WriteLine(json);

        Assert.Equal(Encoding.ASCII.GetBytes(json + Environment.NewLine), _out.ToArray());
    }

    private static void AssertNoHiddenCharacters(string text) =>
        Assert.DoesNotContain(text.EnumerateRunes(), r => Rune.GetUnicodeCategory(r)
            is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
}
