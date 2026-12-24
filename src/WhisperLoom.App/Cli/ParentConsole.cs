using System.Runtime.InteropServices;

namespace WhisperLoom.App.Cli;

/// <summary>
/// Windows: Die Exe gehört zum Fenster-Teilsystem (WinExe) und startet ohne Konsole. Ein Befehl aus einem Konsolenfenster hängt
/// sich an die Konsole des Aufrufers, sonst bliebe seine Ausgabe unsichtbar.
/// </summary>
// Doku: learn.microsoft.com/windows/console/attachconsole, .../freeconsole und .../getstdhandle, Abschnitt „Attach/detach
// behavior“ (abgerufen 2026-12-24): AttachConsole ersetzt die Standard-Handles, auch umgeleitete, außer der Aufrufer hat sie mit
// STARTF_USESTDHANDLES übergeben; ohne Handle liefert GetStdHandle NULL.
internal static class ParentConsole
{
    private const int StdInput = -10;
    private const int StdOutput = -11;
    private const int StdError = -12;
    private const int ParentProcess = -1;
    private const int FileTypeUnknown = 0;

    private static (nint Output, nint Error)? _before;

    /// <summary>
    /// Vor der ersten Ausgabe eines Befehls: hängt sich an, wenn stdout oder stderr kein Ziel hat, und richtet dann
    /// <see cref="SafeConsole"/> ein. Eine Umleitung (<c>&gt; datei</c>, Pipe) behält ihr Ziel. Mehrfach aufrufbar.
    /// </summary>
    public static void Open()
    {
        if (OperatingSystem.IsWindows())
        {
            Attach();
        }
        SafeConsole.Install();
    }

    /// <summary>
    /// Bevor aus dem Aufruf die laufende App wird (z. B. <c>toggle</c> ohne laufende Instanz): Konsole loslassen. Sonst beendeten
    /// Strg+C oder das Schließen des Konsolenfensters die App mit.
    /// </summary>
    public static void Release()
    {
        if (_before is not { } before)
        {
            return;
        }
        _before = null;
        FreeConsole();
        SetStdHandle(StdOutput, before.Output);
        SetStdHandle(StdError, before.Error);
        SafeConsole.Install();
    }

    private static void Attach()
    {
        var (input, output, error) = (GetStdHandle(StdInput), GetStdHandle(StdOutput), GetStdHandle(StdError));
        var (hasOutput, hasError) = (HasTarget(output), HasTarget(error));
        if (hasOutput && hasError)
        {
            return; // beide umgeleitet
        }
        // Ohne Ziel erst auf NULL: Git Bash übergibt teils -1 oder ein veraltetes Handle, das ließe AttachConsole stehen und die
        // Ausgabe bliebe unsichtbar (gemessen 2026-12-24).
        SetStdHandle(StdOutput, hasOutput ? output : 0);
        SetStdHandle(StdError, hasError ? error : 0);
        if (!AttachConsole(ParentProcess))
        {
            return; // der Aufrufer hat keine Konsole (Explorer), oder diese hängt schon
        }
        _before = (output, error);
        if (hasOutput)
        {
            SetStdHandle(StdOutput, output);
        }
        if (hasError)
        {
            SetStdHandle(StdError, error);
        }
        // Eingabe immer wie vorher: Eine Pipe („key set“) bleibt, und von der Konsole liest die App nie. Die Eingabeaufforderung
        // wartet nicht auf eine WinExe, beide läsen sonst gleichzeitig, und ein getippter Key landete zum Teil in der Shell.
        SetStdHandle(StdInput, input);
    }

    /// <summary>Zeigt das Handle auf eine Datei, Pipe oder Konsole? 0, -1 und veraltete Werte nicht.</summary>
    private static bool HasTarget(nint handle) => handle is not (0 or -1) && GetFileType(handle) != FileTypeUnknown;

#pragma warning disable SYSLIB1054 // DllImport reicht hier; LibraryImport bräuchte AllowUnsafeBlocks.
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int kind);

    [DllImport("kernel32.dll")]
    private static extern bool SetStdHandle(int kind, nint handle);

    [DllImport("kernel32.dll")]
    private static extern int GetFileType(nint handle);
#pragma warning restore SYSLIB1054
}
