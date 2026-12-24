using System.Runtime.InteropServices;

namespace WhisperLoom.App.Platform.Sidecar;

/// <summary>
/// Ist die Exe eines Begleitprozesses kaputt oder fehlt ihm eine Bibliothek, zeigt Windows von sich aus ein Fehlerfenster
/// und hält den Start auf: bei kaputter Exe, bis jemand klickt, bei fehlender Bibliothek bis zur Zeitgrenze. Mit
/// <c>SEM_FAILCRITICALERRORS</c> kommt stattdessen der Fehlercode, ohne Fenster.
/// </summary>
/// <remarks>
/// Bewusst der Modus des ganzen Prozesses und nicht <c>SetThreadErrorMode</c>: Nur er geht auf den Begleitprozess über, und
/// das Fenster zu einer fehlenden Bibliothek kommt erst aus diesem (gemessen unter Windows 11, 2026-12-24). Er bleibt
/// gesetzt; ein Zurücksetzen träfe gleichzeitige Starts. Abstürze meldet Windows weiter: <c>SEM_NOGPFAULTERRORBOX</c> fehlt.
/// </remarks>
// Doku: https://learn.microsoft.com/windows/win32/api/errhandlingapi/nf-errhandlingapi-seterrormode
internal static class WindowsErrorMode
{
    internal const uint FailCriticalErrors = 0x0001;

    /// <summary>Vor jedem Start eines Begleitprozesses aufrufen; außerhalb von Windows ohne Wirkung.</summary>
    public static void ReportInsteadOfWindow()
    {
        if (OperatingSystem.IsWindows()) SetErrorMode(GetErrorMode() | FailCriticalErrors);
    }

#pragma warning disable SYSLIB1054 // DllImport wie in ProcessGuard; LibraryImport bräuchte AllowUnsafeBlocks.
    [DllImport("kernel32.dll")]
    internal static extern uint GetErrorMode();

    [DllImport("kernel32.dll")]
    internal static extern uint SetErrorMode(uint mode);
#pragma warning restore SYSLIB1054
}
