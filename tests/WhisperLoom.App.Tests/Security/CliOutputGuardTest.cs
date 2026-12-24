using System.Text.RegularExpressions;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// WL-CLISAFE, Wächter: Jeder Weg des eigenen Prozesses auf stdout und stderr geht durch <c>SafeConsoleWriter</c>. <c>Program.Main</c> setzt ihn vor
/// der ersten Ausgabe, danach schreibt jedes <c>Console.Out</c>, <c>Console.Error</c> und <c>Console.WriteLine</c> über ihn.
/// Daran vorbei führt nur ein eigener Stream oder ein anderer Schreiber — den darf allein <c>SafeConsole</c> anlegen.
/// <c>ParentConsole</c> darf die Handles nur setzen (Konsole des Aufrufers) und richtet danach denselben Filter ein.
/// Nicht erfasst sind Begleitprozesse, die stdout oder stderr erben (Linux: <c>secret-tool</c>, Wächter-Skript).
/// </summary>
public sealed partial class CliOutputGuardTest
{
    [GeneratedRegex(@"OpenStandardOutput|OpenStandardError|\bSetOut\b|\bSetError\b|OutputEncoding\s*=[^=]|WriteConsole|/dev/(tty|stdout|stderr)|STD_(OUTPUT|ERROR)_HANDLE|GetStdHandle")]
    private static partial Regex Bypass();

    [GeneratedRegex(@"(?<!\w)Console\.")]
    private static partial Regex ConsoleUse();

    /// <summary>Richtet den Filter ein: direkt oder über <c>ParentConsole.Open</c>.</summary>
    [GeneratedRegex(@"(SafeConsole\.Install|ParentConsole\.Open)\(\);")]
    private static partial Regex Setup();

    /// <summary>Aufruf ohne Fehler: Beide Zweige richten den Filter ein, ein Start ohne Verb ohne die Konsole des Aufrufers.</summary>
    [GeneratedRegex(@"if \(request\.Verb is not null\)\s*\{\s*ParentConsole\.Open\(\);\s*\}\s*else\s*\{\s*SafeConsole\.Install\(\);")]
    private static partial Regex SetupPerVerb();

    [Fact]
    public void Only_SafeConsole_opens_stdout_and_stderr()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var hits = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Path: Path.GetRelativePath(src, f).Replace('\\', '/'), File: f))
            .Where(f => !f.Path.Contains("/obj/", StringComparison.Ordinal) && !f.Path.Contains("/bin/", StringComparison.Ordinal))
            .SelectMany(f => File.ReadAllLines(f.File).Select((line, i) => (f.Path, Line: line, Number: i + 1)))
            .Where(x => !x.Line.TrimStart().StartsWith("//", StringComparison.Ordinal) && Bypass().IsMatch(x.Line))
            .ToList();

        Assert.NotEmpty(hits); // sonst sucht der Wächter am falschen Ort
        Assert.All(hits, h => Assert.True(
            h.Path == "WhisperLoom.App/Cli/SafeConsole.cs"
                || (h.Path == "WhisperLoom.App/Cli/ParentConsole.cs" && Bypass().Matches(h.Line).All(m => m.Value == "GetStdHandle")),
            $"{h.Path}:{h.Number}: {h.Line.Trim()}"));
    }

    [Fact]
    public void Main_installs_the_filter_before_the_first_output()
    {
        var program = File.ReadAllText(Path.Combine(RepoRoot(), "src", "WhisperLoom.App", "Program.cs"));
        var main = program.IndexOf("public static int Main(", StringComparison.Ordinal);
        Assert.True(main >= 0, "Main nicht gefunden");
        var setup = Setup().Match(program, main);

        Assert.True(setup.Success, "SafeConsole.Install() bzw. ParentConsole.Open() fehlt in Main");
        Assert.True(ConsoleUse().Match(program, main).Index > setup.Index, "Console wird benutzt, bevor der Filter steht");
        // Ohne diesen Aufruf wäre Open keine Einrichtung.
        var parent = File.ReadAllText(Path.Combine(RepoRoot(), "src", "WhisperLoom.App", "Cli", "ParentConsole.cs"));
        var open = parent.IndexOf("public static void Open()", StringComparison.Ordinal);
        var release = parent.IndexOf("public static void Release()", StringComparison.Ordinal);
        Assert.True(open >= 0 && release > open, "ParentConsole.Open() bzw. Release() nicht gefunden");
        Assert.Contains("SafeConsole.Install();", parent[open..release], StringComparison.Ordinal);
    }

    /// <summary>Der Test darüber sieht nur den ersten Zweig (Aufruf falsch). Danach kommen Befehle und der Start der App.</summary>
    [Fact]
    public void Main_installs_the_filter_with_and_without_a_verb()
    {
        var program = File.ReadAllText(Path.Combine(RepoRoot(), "src", "WhisperLoom.App", "Program.cs"));
        const string usage = "RunUsage(Console.Error);";
        var parsed = program.IndexOf(usage, program.IndexOf("public static int Main(", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(parsed >= 0, "Fehlerzweig von Main nicht gefunden");
        parsed += usage.Length;

        var setup = SetupPerVerb().Match(program, parsed);

        Assert.True(setup.Success, "Nach dem Lesen der Argumente fehlt der Filter in einem der beiden Zweige");
        Assert.True(ConsoleUse().Match(program, parsed).Index > setup.Index, "Console wird benutzt, bevor der Filter steht");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WhisperLoom.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("WhisperLoom.slnx nicht gefunden");
    }
}
