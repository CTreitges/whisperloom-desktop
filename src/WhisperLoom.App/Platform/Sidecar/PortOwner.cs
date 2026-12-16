using System.Globalization;
using System.Runtime.InteropServices;

namespace WhisperLoom.App.Platform.Sidecar;

/// <summary>
/// Wem gehört ein lauschender TCP-Port (IPv4)? „Gesund“ zählt für einen Begleitprozess nur, wenn er selbst den Port hält —
/// sonst könnte ein fremdes lokales Programm an seiner Stelle antworten (Sicherheits-Audit 2026-12-09, Befund F8).
/// </summary>
// Doku: https://learn.microsoft.com/windows/win32/api/iphlpapi/nf-iphlpapi-getextendedtcptable (abgerufen 2026-12-16)
// Doku: https://www.kernel.org/doc/html/latest/networking/proc_net_tcp.html (abgerufen 2026-12-16)
internal static class PortOwner
{
    /// <summary>
    /// Wahr, wenn auf <paramref name="port"/> mindestens ein Listener lauscht und jeder davon dem Prozess
    /// <paramref name="pid"/> gehört. Nicht feststellbar zählt als „nein“.
    /// </summary>
    public static bool HeldOnlyBy(int port, int pid)
    {
        if (OperatingSystem.IsWindows())
        {
            var owners = WindowsListenerPids(port);
            return owners.Count > 0 && owners.All(owner => owner == pid);
        }
        try
        {
            var listeners = LinuxListenerInodes(File.ReadLines("/proc/net/tcp"), port);
            if (listeners.Count == 0) return false;
            var own = LinuxSocketInodes(pid);
            return listeners.All(own.Contains);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Inodes der lauschenden Sockets auf <paramref name="port"/> aus <c>/proc/net/tcp</c> (Zustand 0A = LISTEN).</summary>
    internal static List<ulong> LinuxListenerInodes(IEnumerable<string> procNetTcp, int port)
    {
        var inodes = new List<ulong>();
        foreach (var line in procNetTcp)
        {
            // „0: 0100007F:1F90 00000000:0000 0A … uid timeout inode …“: Feld 1 = Adresse:Port (hex), 3 = Zustand, 9 = Inode.
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 4 || fields[3] != "0A") continue;
            var local = fields[1];
            var colon = local.LastIndexOf(':');
            if (colon < 0 || !int.TryParse(local.AsSpan(colon + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var localPort)) continue;
            if (localPort != port) continue;
            // Fehlender oder unlesbarer Inode = 0: gehört dann niemandem, der Port gilt als fremd.
            inodes.Add(fields.Length > 9 && ulong.TryParse(fields[9], NumberStyles.None, CultureInfo.InvariantCulture, out var inode) ? inode : 0);
        }
        return inodes;
    }

    /// <summary>Inodes aller Sockets, die der Prozess offen hält (<c>/proc/&lt;pid&gt;/fd/*</c> zeigt auf „socket:[inode]“).</summary>
    private static HashSet<ulong> LinuxSocketInodes(int pid)
    {
        const string prefix = "socket:[";
        var inodes = new HashSet<ulong>();
        foreach (var fd in Directory.EnumerateFileSystemEntries($"/proc/{pid}/fd"))
        {
            string? target;
            try
            {
                target = new FileInfo(fd).LinkTarget;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue; // inzwischen geschlossen (etwa die Verbindung der Health-Anfrage)
            }
            if (target is null || !target.StartsWith(prefix, StringComparison.Ordinal) || !target.EndsWith(']')) continue;
            if (ulong.TryParse(target.AsSpan(prefix.Length, target.Length - prefix.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var inode))
            {
                inodes.Add(inode);
            }
        }
        return inodes;
    }

    /// <summary>PIDs aller IPv4-Listener auf <paramref name="port"/> (leer auch bei einem Fehler der Abfrage).</summary>
    private static List<int> WindowsListenerPids(int port)
    {
        const int afInet = 2;
        const int ownerPidListener = 3; // TCP_TABLE_OWNER_PID_LISTENER
        const uint insufficientBuffer = 122;
        const int rowSize = 24; // MIB_TCPROW_OWNER_PID: Zustand, lokale Adresse, lokaler Port, ferne Adresse, ferner Port, PID
        var pids = new List<int>();
        var buffer = IntPtr.Zero;
        var size = 0;
        try
        {
            // Erst die Größe erfragen, dann lesen; die Tabelle kann dazwischen wachsen.
            uint result;
            while ((result = GetExtendedTcpTable(buffer, ref size, false, afInet, ownerPidListener, 0)) == insufficientBuffer)
            {
                Marshal.FreeHGlobal(buffer);
                buffer = Marshal.AllocHGlobal(size);
            }
            if (result != 0 || buffer == IntPtr.Zero) return pids;
            var rows = Marshal.ReadInt32(buffer);
            for (var i = 0; i < rows; i++)
            {
                var row = buffer + 4 + (i * rowSize);
                // Lokaler Port: Netzwerk-Bytefolge in den ersten beiden Bytes.
                var localPort = (Marshal.ReadByte(row, 8) << 8) | Marshal.ReadByte(row, 9);
                if (localPort == port) pids.Add(Marshal.ReadInt32(row, 20));
            }
            return pids;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

#pragma warning disable SYSLIB1054 // DllImport reicht hier; LibraryImport bräuchte AllowUnsafeBlocks (wie ProcessGuard).
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, uint reserved);
#pragma warning restore SYSLIB1054
}
