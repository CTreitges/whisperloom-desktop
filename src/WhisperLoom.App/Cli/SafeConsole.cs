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

    /// <summary>
    /// In <c>Main</c> vor der ersten Ausgabe und vor <c>AttachConsole</c> aufrufen: das ersetzt auch umgeleitete Handles
    /// (<c>2&gt; datei</c>), ein schon geöffneter Strom behält seinen. Ohne Handle (die Exe direkt an einer Konsole) führt
    /// der Strom für die ganze Laufzeit ins Leere; ein späteres <c>AttachConsole</c> ändert daran nichts.
    /// </summary>
    public static void Install()
    {
        Console.SetOut(Writer(Console.OpenStandardOutput(), Console.IsOutputRedirected ? Utf8 : Console.OutputEncoding));
        Console.SetError(Writer(Console.OpenStandardError(), Console.IsErrorRedirected ? Utf8 : Console.OutputEncoding));
    }

    /// <summary>Gefilterter Schreiber auf einen Strom in seiner Kodierung; UTF-8 immer ohne BOM.</summary>
    internal static SafeConsoleWriter Writer(Stream stream, Encoding encoding) =>
        new(new StreamWriter(stream, encoding.CodePage == Utf8.CodePage ? Utf8 : encoding) { AutoFlush = true });
}
