using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace WhisperLoom.App.Instance;

/// <summary>
/// Wo eine Instanz erreichbar ist — je Datenordner eine: Windows Named Pipe (nur aktueller Benutzer),
/// Linux Unix-Socket in einem Ordner mit Rechten 700 ($XDG_RUNTIME_DIR, wenn er privat ist, sonst /tmp/whisperloom-&lt;user&gt;).
/// Der Lock <c>instance.lock</c> im Datenordner entscheidet, wer die erste Instanz ist; er fällt beim
/// Prozessende (auch nach Absturz) von selbst.
/// </summary>
internal sealed class InstanceEndpoint
{
    public InstanceEndpoint(string dataDir)
    {
        DataDir = dataDir;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataDir.ToLowerInvariant())))[..12].ToLowerInvariant();
        PipeName = $"WhisperLoom-{hash}";
        SocketPath = OperatingSystem.IsWindows() ? "" : Path.Combine(RuntimeDir(), $"whisperloom-{hash}.sock");
    }

    public string DataDir { get; }

    public string PipeName { get; }

    public string SocketPath { get; }

    public string LockPath => Path.Combine(DataDir, "instance.lock");

    /// <summary>Hält den Lock der ersten Instanz; null = eine andere Instanz läuft schon.</summary>
    // Doku: learn.microsoft.com/dotnet/api/system.io.fileshare — FileShare.None sperrt unter Unix per flock (abgerufen 2026-10-30).
    public FileStream? TryAcquireLock()
    {
        Directory.CreateDirectory(DataDir);
        try
        {
            return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Der letzte Verbindungsversuch traf auf eine laufende Instanz, die den Zugriff verweigert: andere Rechtestufe („als
    /// Administrator“) oder anderes Konto. Nur Windows.
    /// </summary>
    public bool AccessDenied { get; private set; }

    /// <summary>Verbindung als Client; null = niemand hört zu.</summary>
    public async Task<Stream?> TryConnectAsync(TimeSpan timeout, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            // Doku: learn.microsoft.com/dotnet/api/system.io.pipes.pipeoptions — CurrentUserOnly prüft den Besitzer (abgerufen 2026-10-30).
            var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.ConnectAsync(timeout, ct).ConfigureAwait(false);
                AccessDenied = false;
                return pipe;
            }
            catch (Exception e) when (e is TimeoutException or UnauthorizedAccessException)
            {
                // UnauthorizedAccessException: die Pipe verweigert den Zugriff oder gehört nicht dem eigenen Konto.
                // CurrentUserOnly vergleicht den Besitzer; das trifft auch eine eigene Instanz mit anderer Rechtestufe
                // („als Administrator“). Für den Aufrufer heißt beides: hier ist keine Instanz erreichbar.
                AccessDenied = e is UnauthorizedAccessException;
                await pipe.DisposeAsync().ConfigureAwait(false);
                return null;
            }
        }

        if (!File.Exists(SocketPath))
        {
            return null;
        }
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), cts.Token).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            socket.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Ordner für den Socket, nur für den aktuellen Benutzer: $XDG_RUNTIME_DIR, wenn er schon privat ist (systemd legt ihn mit
    /// 700 an), sonst /tmp/whisperloom-&lt;user&gt; mit 700, gehört der jemand anderem: ~/.cache/whisperloom-run mit 700.
    /// </summary>
    private static string RuntimeDir()
    {
        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrEmpty(cache))
        {
            cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        }
        return RuntimeDir(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
            Path.Combine(Path.GetTempPath(), $"whisperloom-{Environment.UserName}"), Path.Combine(cache, "whisperloom-run"),
            !OperatingSystem.IsWindows() && geteuid() == 0);
    }

    /// <summary>
    /// TS-WLINUX: <paramref name="candidate"/> (<c>/tmp/whisperloom-&lt;user&gt;</c>) nur, wenn er dem Prozess gehört;
    /// sonst <paramref name="fallback"/> im eigenen Home. Root beweist mit chmod keinen Besitz und nimmt nie <c>/tmp</c>.
    /// </summary>
    /// <exception cref="IOException">Auch der Ausweichordner ist nicht privat; die Meldung nennt Ordner und Ausweg.</exception>
    internal static string RuntimeDir(string? xdgRuntime, string candidate, string fallback, bool isRoot)
    {
        if (OperatingSystem.IsWindows())
        {
            return candidate;
        }
        if (!string.IsNullOrEmpty(xdgRuntime))
        {
            // Ohne Schrägstrich am Ende: Mit ihm folgte open trotz O_NOFOLLOW einem Symlink.
            var runtime = Path.TrimEndingDirectorySeparator(Path.GetFullPath(xdgRuntime));
            if (IsAlreadyPrivate(runtime))
            {
                return runtime;
            }
        }
        if (!isRoot && IsPrivateDir(candidate))
        {
            return candidate;
        }
        if (IsPrivateDir(fallback))
        {
            return fallback;
        }
        throw new IOException($"Socket-Ordner {candidate} und {fallback} gehören nicht dem aktuellen Benutzer oder sind nicht "
            + "auf 700 setzbar. XDG_RUNTIME_DIR auf einen eigenen Ordner mit Rechten 700 setzen oder die Ordner entfernen.");
    }

    /// <summary>
    /// Legt <paramref name="dir"/> mit 700 an bzw. setzt ihn auf 700. Prüfung und chmod laufen an EINEM Datei-Deskriptor
    /// (open mit O_DIRECTORY|O_NOFOLLOW, dann fchmod): ein Symlink scheitert schon beim open, fchmod gelingt nur dem
    /// Besitzer genau dieser Inode — ein Tausch des Eintrags zwischen Prüfen und chmod (TOCTOU) ändert nie ein Link-Ziel.
    /// Der Elternordner darf für andere nur mit Sticky-Bit schreibbar sein (wie /tmp), sonst könnte ein anderer Benutzer
    /// den geprüften Eintrag später umbenennen und ersetzen.
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static bool IsPrivateDir(string dir)
    {
        if (OpenDirNoFollowFlags() is not { } flags)
        {
            return false;
        }
        try
        {
            Directory.CreateDirectory(dir, OwnerOnly);
            var parent = Path.GetDirectoryName(Path.GetFullPath(dir));
            if (parent is null || !ParentKeepsEntries(File.GetUnixFileMode(parent)))
            {
                return false;
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return false;
        }
        var fd = open(dir, flags);
        if (fd < 0)
        {
            return false;
        }
        try
        {
            return fchmod(fd, (uint)OwnerOnly) == 0;
        }
        finally
        {
            _ = close(fd);
        }
    }

    /// <summary>
    /// $XDG_RUNTIME_DIR gehört der Sitzung, nicht der App: nur prüfen, nie anlegen und nie die Rechte ändern. Privat heißt eigener
    /// Besitzer und genau 700, wie es die XDG-Vorgabe verlangt. Beides liest statx am geöffneten Deskriptor. Dass open gelingt,
    /// beweist den Besitz nicht: Ein fremder Besitzer könnte die Rechte zwischen open und Prüfung auf 700 setzen. Vom Elternordner zählt
    /// nur das Schreibrecht für andere; wer XDG_RUNTIME_DIR selbst setzt, wählt auch die Ordner darüber.
    /// </summary>
    // Doku: specifications.freedesktop.org/basedir-spec/latest („MUST be owned by the user … access mode MUST be 0700“) und
    // man7.org/linux/man-pages/man2/statx.2.html (abgerufen 2026-12-24).
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static bool IsAlreadyPrivate(string dir)
    {
        const int EmptyPath = 0x1000; // AT_EMPTY_PATH: der Deskriptor selbst
        const uint TypeModeUid = 0x1 | 0x2 | 0x8; // STATX_TYPE | STATX_MODE | STATX_UID
        if (OpenDirNoFollowFlags() is not { } flags)
        {
            return false;
        }
        var fd = -1;
        try
        {
            if (Path.GetDirectoryName(dir) is not { } parent || !ParentKeepsEntries(File.GetUnixFileMode(parent)))
            {
                return false;
            }
            fd = open(dir, flags);
            // struct statx ist auf allen Architekturen gleich: stx_uid bei 20, stx_mode bei 28, zusammen 256 Byte.
            var info = new byte[256];
            return fd >= 0 && statx(fd, "", EmptyPath, TypeModeUid, info) == 0
                && BitConverter.ToUInt32(info, 20) == geteuid()
                && (UnixFileMode)(BitConverter.ToUInt16(info, 28) & 0x1FF) == OwnerOnly;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or EntryPointNotFoundException)
        {
            return false; // auch: glibc vor 2.28 ohne statx
        }
        finally
        {
            if (fd >= 0)
            {
                _ = close(fd);
            }
        }
    }

    /// <summary>
    /// Für andere schreibbar nur mit Sticky-Bit: dann darf nur der Besitzer einen Eintrag umbenennen oder löschen.
    /// Gruppen-Schreibrecht zählt bewusst nicht: übliche umask 002 mit eigener Gruppe je Benutzer; TMPDIR und
    /// XDG_CACHE_HOME setzt der Benutzer selbst.
    /// </summary>
    internal static bool ParentKeepsEntries(UnixFileMode mode) =>
        (mode & UnixFileMode.OtherWrite) == 0 || (mode & UnixFileMode.StickyBit) != 0;

    /// <summary>
    /// O_RDONLY|O_DIRECTORY|O_NOFOLLOW|O_CLOEXEC je Architektur (Linux): arm/arm64 eigene Werte, sonst asm-generic.
    /// Unbekannte Architektur → null: dann gilt kein Ordner als privat (lieber klare Meldung als ungeprüfter Ordner).
    /// </summary>
    // Doku: man7.org/linux/man-pages/man2/open.2.html; Werte aus include/uapi/asm-generic/fcntl.h und
    // arch/arm64/include/uapi/asm/fcntl.h (abgerufen 2026-12-02; arm64 auf dem VPS mit Pythons os.O_DIRECTORY gegengeprüft).
    internal static int? OpenDirNoFollowFlags(Architecture? arch = null, bool? isLinux = null)
    {
        if (!(isLinux ?? OperatingSystem.IsLinux()))
        {
            return null; // macOS/BSD haben andere Werte (O_NOFOLLOW 0x100); kein Ziel der App
        }
        const int CloExec = 0x80000; // 02000000, auf allen genannten Architekturen gleich
        return (arch ?? RuntimeInformation.ProcessArchitecture) switch
        {
            Architecture.Arm or Architecture.Arm64 => 0x4000 | 0x8000 | CloExec, // O_DIRECTORY 040000, O_NOFOLLOW 0100000
            Architecture.X64 or Architecture.X86 or Architecture.RiscV64 or Architecture.LoongArch64
                => 0x10000 | 0x20000 | CloExec, // O_DIRECTORY 0200000, O_NOFOLLOW 0400000
            _ => null,
        };
    }

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // Doku: man7.org/linux/man-pages/man2/geteuid.2.html — kann nicht fehlschlagen (abgerufen 2026-11-11).
    // Doku: man7.org/linux/man-pages/man2/fchmod.2.html — EPERM, wenn der Prozess nicht Besitzer ist (abgerufen 2026-12-02).
#pragma warning disable SYSLIB1054 // DllImport reicht hier; LibraryImport bräuchte AllowUnsafeBlocks.
    [DllImport("libc", SetLastError = false)]
    private static extern uint geteuid();

    [DllImport("libc", SetLastError = false)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", SetLastError = false)]
    private static extern int fchmod(int fd, uint mode);

    [DllImport("libc", SetLastError = false)]
    private static extern int statx(int dirfd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, [Out] byte[] info);

    [DllImport("libc", SetLastError = false)]
    private static extern int close(int fd);
#pragma warning restore SYSLIB1054
}
