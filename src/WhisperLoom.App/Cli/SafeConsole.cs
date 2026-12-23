using System.Text;

namespace WhisperLoom.App.Cli;

/// <summary>
/// Der einzige Weg der Befehlszeile auf stdout und stderr: <see cref="Install"/> setzt beide auf einen
/// <see cref="SafeConsoleWriter"/>. Umgeleitete Ausgabe (Skripte, Smokes) ist UTF-8 ohne BOM; ohne das schreibt .NET unter
/// Windows in der Konsolen-Codepage, und Umlaute kommen als Ersatzzeichen an. Eine echte Konsole behält ihre Codepage:
/// <c>Console.OutputEncoding</c> setzen würde sie für den Aufrufer ändern.
/// </summary>
// Doku: learn.microsoft.com/dotnet/api/system.console.setout und .../system.console.outputencoding (abgerufen 2026-11-02).
internal static class SafeConsole
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>In <c>Main</c> vor der ersten Ausgabe und vor <c>AttachConsole</c> aufrufen.</summary>
    public static void Install()
    {
        Console.SetOut(Writer(Console.OpenStandardOutput, () => Console.IsOutputRedirected));
        Console.SetError(Writer(Console.OpenStandardError, () => Console.IsErrorRedirected));
    }

    /// <summary>
    /// Einen vorhandenen Strom sofort öffnen: <c>AttachConsole</c> ersetzt auch umgeleitete Handles (<c>2&gt; datei</c>).
    /// Ohne Handle (WinExe an einer Konsole, bis sie sich anhängt) erst beim ersten Schreiben.
    /// </summary>
    private static SafeConsoleWriter Writer(Func<Stream> open, Func<bool> redirected)
    {
        var stream = open();
        if (stream == Stream.Null)
        {
            return new(() => Open(open(), redirected()));
        }
        var writer = Open(stream, redirected());
        return new(() => writer);
    }

    private static StreamWriter Open(Stream stream, bool redirected)
    {
        var console = redirected ? Utf8 : Console.OutputEncoding;
        return Open(stream, console.CodePage == Utf8.CodePage ? Utf8 : console); // nie eine BOM an die Konsole
    }

    private static StreamWriter Open(Stream stream, Encoding encoding) => new(stream, encoding) { AutoFlush = true };

    /// <summary>Schreiber wie an der Konsole, für einen gegebenen Stream und seine Kodierung.</summary>
    internal static SafeConsoleWriter Writer(Stream stream, Encoding encoding) => new(() => Open(stream, encoding));
}
