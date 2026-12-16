using System.Diagnostics;
using WhisperLoom.App.Platform.Windows.TextOutput;

namespace WhisperLoom.App.Features.Rewrite;

/// <summary>Ergebnis der Erfassung: die Markierung oder der Lokalisierungs-Schlüssel des Toasts, warum es keine gibt.</summary>
public sealed record Capture(string? Text, string ToastKey = "Rewrite_NothingSelected")
{
    public static Capture Nothing { get; } = new(Text: null);
}

/// <summary>
/// Holt die Markierung des Zielfensters per simuliertem Strg+C bzw. Strg+Einfg: Zwischenablage sichern → Kopier-Kombi →
/// auf eine Änderung warten → Text lesen → Zwischenablage wiederherstellen. Ändert sich die Zwischenablage nicht (nichts
/// markiert) oder kommt kein Text, gibt es keine Markierung. Die Kopier-Kombi geht nur ans gemerkte Ziel: ist nach dem
/// Warten auf die Modifier ein anderes Fenster vorn oder das Ziel ein Admin-Fenster, unterbleibt sie. Das Kopieren landet wie
/// jedes Kopieren des Nutzers im Zwischenablage-Verlauf des Ziels.
/// </summary>
public sealed class SelectionCapture(IClipboardAdapter clipboard, IKeySender keys, IWindowAdapter windows, TimeSpan? copyWait = null)
{
    /// <summary>So lange bekommt das Ziel, um auf die Kopier-Kombi die Zwischenablage zu setzen.</summary>
    public static readonly TimeSpan DefaultCopyWait = TimeSpan.FromMilliseconds(600);

    /// <summary>Pause vor dem zweiten Versuch, die Zwischenablage wiederherzustellen (ein anderes Programm hält sie kurz).</summary>
    public static readonly TimeSpan RestoreRetryDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>Nachfrist nach der Wartezeit: kopiert das Ziel noch, wird die alte Zwischenablage zurückgeschrieben (N-7).</summary>
    public static readonly TimeSpan DefaultLateCopyGrace = TimeSpan.FromMilliseconds(500);

    // Konsolen (Strg+C = Abbruch) und Editoren mit eingebettetem Terminal, die mit Strg+Einfg kopieren. Verglichen wird der
    // ganze Name des Prozesses, dem das Fenster gehört: Git Bash läuft in mintty; Windsurf heißt seit Juni 2026 „Devin
    // Desktop“ (Devin).
    // Doku: mintty.github.io/mintty.1.html, chiark.greenend.org.uk/~sgtatham/putty/latest.html,
    // docs.devin.ai/desktop/devin-desktop-faq; KiTTY: Inhalt von kitty-bin-0.76.1.13.zip (abgerufen 2026-12-16)
    private static readonly HashSet<string> CtrlInsertPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowsTerminal", "OpenConsole", "conhost", "cmd", "powershell", "pwsh", "wsl", "wslhost",
        "mintty", "putty", "puttytel", "pterm", "kitty", "kitty_portable", "kitty_nocompress", "kitty-beta",
        "Code", "Cursor", "Windsurf", "Devin", "idea64", "pycharm64", "rider64", "webstorm64", "clion64", "goland64", "phpstorm64", "datagrip64",
    };

    // Terminals, die ab Werk nicht mit Strg+Einfg kopieren (ConEmu und Tabby kopieren die Markierung mit Strg+C): sie zählen
    // für den Konsolen-Schutz, die Erfassung bleibt dort bei Strg+C. WezTerm zeigt sein Fenster in wezterm-gui. Eine
    // umbenannte oder versionierte Exe (Alacritty-v<Version>-portable) erkennt der Vergleich nicht.
    // Doku: alacritty.org/config-alacritty-bindings.html, wezterm.org/config/default-keys.html,
    // conemu.github.io/en/KeyboardShortcuts.html, Tabby tabby-terminal/src/config.ts (abgerufen 2026-12-16)
    private static readonly HashSet<string> CtrlCTerminals = new(StringComparer.OrdinalIgnoreCase)
    {
        "alacritty", "wezterm-gui", "ConEmu", "ConEmu64", "Tabby",
    };

    /// <summary>
    /// Konsole oder Terminal (auch im Editor), Prozessname ohne .exe: dort führt Enter die Zeile aus — Grundlage des
    /// Konsolen-Schutzes beim Tippen und Einfügen.
    /// </summary>
    public static bool IsConsole(string process) =>
        CopiesWithCtrlInsert(process) || CtrlCTerminals.Contains(Profiles.AppProfiles.NormalizeProcess(process));

    /// <summary>
    /// Programm, in dem Strg+C ohne Markierung den laufenden Befehl abbricht und das mit Strg+Einfg kopiert, Prozessname
    /// ohne .exe: dort kopiert die Erfassung mit Strg+Einfg.
    /// </summary>
    public static bool CopiesWithCtrlInsert(string process) => CtrlInsertPrograms.Contains(Profiles.AppProfiles.NormalizeProcess(process));

    /// <param name="target">Das Fenster, in dem der Nutzer das Kürzel gedrückt hat.</param>
    /// <param name="console">Strg+Einfg statt Strg+C (<see cref="CopiesWithCtrlInsert"/>).</param>
    /// <exception cref="IOException">Zwischenablage belegt (beim Sichern).</exception>
    public async Task<Capture> CaptureAsync(IntPtr target, bool console, CancellationToken ct)
    {
        // Noch gehaltenes Strg+Alt+Umschalt des Kürzels machte aus Strg+C eine andere Kombi.
        await keys.WaitForModifiersReleasedAsync(TextInserter.ModifierWait, ct).ConfigureAwait(false);
        if (windows.Foreground() != target)
        {
            return new Capture(null, "Rewrite_TargetChanged");
        }
        if (windows.IsProtected(target))
        {
            return new Capture(null, "Rewrite_TargetProtected");
        }
        var snapshot = clipboard.Save();
        var before = clipboard.SequenceNumber;
        if (!keys.SendCopy(ctrlInsert: console))
        {
            return Capture.Nothing;
        }
        var wait = copyWait ?? DefaultCopyWait;
        var watch = Stopwatch.StartNew();
        while (clipboard.SequenceNumber == before)
        {
            if (watch.Elapsed >= wait)
            {
                await UndoLateCopyAsync(snapshot, before, ct).ConfigureAwait(false);
                return Capture.Nothing;
            }
            await Task.Delay(20, ct).ConfigureAwait(false);
        }
        string? text;
        try
        {
            text = clipboard.GetText();
        }
        catch (IOException)
        {
            text = null;
        }
        if (!await RestoreAsync(snapshot, ct).ConfigureAwait(false))
        {
            return new Capture(null, "Rewrite_RestoreFailed");
        }
        return string.IsNullOrWhiteSpace(text) ? Capture.Nothing : new Capture(text);
    }

    /// <summary>
    /// Review N-7: Kopiert das Ziel erst nach der Wartezeit, läge die Markierung statt der alten Zwischenablage dort. Eine
    /// Nachfrist lang beobachten und bei einer Änderung den Snapshot zurückschreiben; die Markierung gilt weiter als nicht da.
    /// </summary>
    private async Task UndoLateCopyAsync(ClipboardSnapshot snapshot, uint before, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < DefaultLateCopyGrace)
        {
            await Task.Delay(20, ct).ConfigureAwait(false);
            if (clipboard.SequenceNumber != before)
            {
                await RestoreAsync(snapshot, ct).ConfigureAwait(false);
                return;
            }
        }
    }

    /// <summary>Zwei Versuche; scheitern beide, liegt die Markierung in der Zwischenablage (Toast statt Umschreiben).</summary>
    private async Task<bool> RestoreAsync(ClipboardSnapshot snapshot, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                clipboard.Restore(snapshot);
                return true;
            }
            catch (IOException) when (attempt == 0)
            {
                await Task.Delay(RestoreRetryDelay, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                return false;
            }
        }
    }
}
