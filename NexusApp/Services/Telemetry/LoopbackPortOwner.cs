using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NexusApp.Services.Telemetry;

/// <summary>Finds which process listens on a local TCP port, and which one has the other end of a local
/// connection, so that the telemetry passphrase goes to the game only. It reads the TCP tables of
/// Windows and the ids of the running processes. It opens no handle on any process. Every failure counts as "not the game".</summary>
public static class LoopbackPortOwner
{
    private const uint NoError = 0;
    private const uint ErrorInsufficientBuffer = 122;
    private const uint AfInet = 2;
    private const int TcpTableOwnerPidListener = 3;
    private const int TcpTableOwnerPidConnections = 4;

    // MIB_TCPTABLE_OWNER_PID: a 4-byte row count, then rows of six 4-byte fields:
    // state, local address, local port, remote address, remote port, owning process id.
    private const int HeaderSize = 4;
    private const int RowSize = 24;
    private const int AddressOffset = 4;
    private const int PortOffset = 8;
    private const int RemoteAddressOffset = 12;
    private const int RemotePortOffset = 16;
    private const int PidOffset = 20;

    private const uint Loopback = 0x7F000001;

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref uint size,
        [MarshalAs(UnmanagedType.Bool)] bool order, uint addressFamily, int tableClass, uint reserved);

    /// <summary>The process that a connection to 127.0.0.1 on this port reaches, or null when there is
    /// none, when it is not clear which one it is, or when the table cannot be read.</summary>
    public static int? ListenerPid(int port)
    {
        try { return ReadTable(TcpTableOwnerPidListener) is { } table ? FindListener(table, port) : null; }
        catch { return null; }
    }

    /// <summary>True when a running Star Citizen process listens on this port.</summary>
    public static bool OwnedByGame(int port)
    {
        try { return ListenerPid(port) is { } pid && OwnedBy(pid, GamePids()); }
        catch { return false; }
    }

    /// <summary>The process that Windows reports for the server end of the connection between these two
    /// ports on 127.0.0.1, or null when there is not exactly one or when the table cannot be read. Windows
    /// reports the process that created the listening socket. Windows shows
    /// the server end as soon as the connect succeeds, before the server accepts it.</summary>
    public static int? ConnectionPid(int serverPort, int clientPort)
    {
        try { return ReadTable(TcpTableOwnerPidConnections) is { } table ? FindConnection(table, serverPort, clientPort) : null; }
        catch { return null; }
    }

    /// <summary>True when a running Star Citizen process has the server end of this connection.</summary>
    public static bool ConnectionOwnedByGame(int serverPort, int clientPort)
    {
        try { return ConnectionPid(serverPort, clientPort) is { } pid && OwnedBy(pid, GamePids()); }
        catch { return false; }
    }

    internal static bool OwnedBy(int? listenerPid, IReadOnlyCollection<int> gamePids) =>
        listenerPid is { } pid && gamePids.Contains(pid);

    private static List<int> GamePids()
    {
        var pids = new List<int>();
        foreach (var process in Process.GetProcessesByName("StarCitizen"))
            using (process) pids.Add(process.Id);
        return pids;
    }

    private static byte[]? ReadTable(int tableClass)
    {
        uint size = 0;
        if (GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, tableClass, 0)
            != ErrorInsufficientBuffer) return null;

        // The table can grow between the two calls. The failed read gives the new size, so try once more.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var length = checked((int)size);
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                var result = GetExtendedTcpTable(buffer, ref size, false, AfInet, tableClass, 0);
                if (result == NoError)
                {
                    var table = new byte[length];
                    Marshal.Copy(buffer, table, 0, length);
                    return table;
                }
                if (result != ErrorInsufficientBuffer) return null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        return null;
    }

    // 0 also for a table that is cut off or damaged: with no rows, no process is found.
    private static int RowCount(ReadOnlySpan<byte> table)
    {
        if (table.Length < HeaderSize) return 0;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        return count <= (table.Length - HeaderSize) / RowSize ? (int)count : 0;
    }

    private static ReadOnlySpan<byte> RowAt(ReadOnlySpan<byte> table, int index) =>
        table.Slice(HeaderSize + index * RowSize, RowSize);

    // The address bytes are in the order they are written: 127, 0, 0, 1.
    private static uint AddressAt(ReadOnlySpan<byte> row, int offset) => BinaryPrimitives.ReadUInt32BigEndian(row[offset..]);

    // Network byte order, in the first two bytes of the field. The other two can hold anything.
    private static int PortAt(ReadOnlySpan<byte> row, int offset) => BinaryPrimitives.ReadUInt16BigEndian(row[offset..]);

    private static int PidOf(ReadOnlySpan<byte> row) => BinaryPrimitives.ReadInt32LittleEndian(row[PidOffset..]);

    // The table has a row for each end of a local connection. In the row of the server end, the server
    // port is the local one. The other row belongs to this app.
    internal static int? FindConnection(ReadOnlySpan<byte> table, int serverPort, int clientPort)
    {
        int? found = null;
        var count = RowCount(table);
        for (var i = 0; i < count; i++)
        {
            var row = RowAt(table, i);
            if (PortAt(row, PortOffset) != serverPort || PortAt(row, RemotePortOffset) != clientPort
                || AddressAt(row, AddressOffset) != Loopback || AddressAt(row, RemoteAddressOffset) != Loopback) continue;
            if (found is not null) return null;
            found = PidOf(row);
        }
        return found;
    }

    // Different processes can listen on 127.0.0.1 and on all interfaces (0.0.0.0) with the same port.
    // Windows gives the connection to the exact address, so that one wins.
    internal static int? FindListener(ReadOnlySpan<byte> table, int port)
    {
        int? exact = null, any = null;
        bool exactShared = false, anyShared = false;
        var count = RowCount(table);
        for (var i = 0; i < count; i++)
        {
            var row = RowAt(table, i);
            if (PortAt(row, PortOffset) != port) continue;
            var pid = PidOf(row);
            switch (AddressAt(row, AddressOffset))
            {
                case Loopback:
                    exactShared |= exact is { } e && e != pid;
                    exact = pid;
                    break;
                case 0:
                    anyShared |= any is { } a && a != pid;
                    any = pid;
                    break;
            }
        }
        // Two processes on the same address: it is not clear which one gets the connection.
        if (exact is not null) return exactShared ? null : exact;
        return anyShared ? null : any;
    }
}
