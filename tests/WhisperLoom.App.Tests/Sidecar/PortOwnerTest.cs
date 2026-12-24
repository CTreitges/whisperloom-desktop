using System.Net;
using System.Net.Sockets;
using WhisperLoom.App.Platform.Sidecar;

namespace WhisperLoom.App.Tests.Sidecar;

/// <summary>Wem ein lauschender Port gehört (Audit F8): echte Abfrage des Systems mit einem Listener im Testprozess.</summary>
public sealed class PortOwnerTest
{
    /// <summary>Irgendeine PID, die nicht die eigene ist.</summary>
    private static int OtherPid => Environment.ProcessId == 1 ? 2 : 1;

    [Fact]
    public void Eigener_Listener_gehoert_nur_dem_eigenen_Prozess()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            Assert.True(PortOwner.HeldOnlyBy(port, Environment.ProcessId));
            Assert.False(PortOwner.HeldOnlyBy(port, OtherPid));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void Port_ohne_Listener_gehoert_niemandem()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        Assert.False(PortOwner.HeldOnlyBy(port, Environment.ProcessId));
    }

    [Fact]
    public void Linux_Tabelle_liefert_nur_lauschende_Sockets_des_Ports()
    {
        string[] table =
        [
            "  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode",
            "   0: 0100007F:1F90 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 4711 1 0000000000000000 100 0 0 10 0",
            "   1: 00000000:1F90 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1001        0 4712 1 0000000000000000 100 0 0 10 0",
            "   2: 0100007F:1F91 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 4713 1 0000000000000000 100 0 0 10 0",
            "   3: 0100007F:1F90 0100007F:D431 01 00000000:00000000 00:00000000 00000000  1000        0 4714 1 0000000000000000 20 4 30 10 -1",
            "   4: 0100007F:1F90 00000000:0000 0A",
        ];

        // Die abgeschnittene Zeile 4 zählt als Listener ohne Besitzer (Inode 0), nie als „nicht da“.
        Assert.Equal([4711UL, 4712UL, 0UL], PortOwner.LinuxListenerInodes(table, 0x1F90));
        Assert.Empty(PortOwner.LinuxListenerInodes(table, 0x1F92));
    }
}
