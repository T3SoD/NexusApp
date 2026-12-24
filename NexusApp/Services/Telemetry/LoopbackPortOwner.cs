using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NexusApp.Services.Telemetry;

/// <summary>Finds which process listens on a local TCP port, so that the telemetry passphrase goes
/// to the game only. It reads the listener table of Windows and the ids of the running processes.
/// It opens no handle on any process. Every failure counts as "not the game".</summary>
public static class LoopbackPortOwner
{
    private const uint NoError = 0;
    private const uint ErrorInsufficientBuffer = 122;
    private const uint AfInet = 2;
    private const int TcpTableOwnerPidListener = 3;

    // MIB_TCPTABLE_OWNER_PID: a 4-byte row count, then rows of six 4-byte fields:
    // state, local address, local port, remote address, remote port, owning process id.
    private const int HeaderSize = 4;
    private const int RowSize = 24;
    private const int AddressOffset = 4;
    private const int PortOffset = 8;
    private const int PidOffset = 20;

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref uint size,
        [MarshalAs(UnmanagedType.Bool)] bool order, uint addressFamily, int tableClass, uint reserved);

    /// <summary>The process that a connection to 127.0.0.1 on this port reaches, or null when there is
    /// none, when it is not clear which one it is, or when the table cannot be read.</summary>
    public static int? ListenerPid(int port)
    {
        try { return ReadTable() is { } table ? FindListener(table, port) : null; }
        catch { return null; }
    }

    /// <summary>True when a running Star Citizen process listens on this port.</summary>
    public static bool OwnedByGame(int port)
    {
        try { return ListenerPid(port) is { } pid && OwnedBy(pid, GamePids()); }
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

    private static byte[]? ReadTable()
    {
        uint size = 0;
        if (GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidListener, 0)
            != ErrorInsufficientBuffer) return null;

        // The table can grow between the two calls. The failed read gives the new size, so try once more.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var length = checked((int)size);
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                var result = GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidListener, 0);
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

    // Different processes can listen on 127.0.0.1 and on all interfaces (0.0.0.0) with the same port.
    // Windows gives the connection to the exact address, so that one wins.
    internal static int? FindListener(ReadOnlySpan<byte> table, int port)
    {
        if (table.Length < HeaderSize) return null;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        if (count > (table.Length - HeaderSize) / RowSize) return null;

        int? exact = null, any = null;
        bool exactShared = false, anyShared = false;
        for (var i = 0; i < count; i++)
        {
            var row = table.Slice(HeaderSize + i * RowSize, RowSize);
            // Network byte order, in the first two bytes of the field. The other two can hold anything.
            if (BinaryPrimitives.ReadUInt16BigEndian(row[PortOffset..]) != port) continue;
            var pid = BinaryPrimitives.ReadInt32LittleEndian(row[PidOffset..]);
            // The address bytes are in the order they are written: 127, 0, 0, 1.
            switch (BinaryPrimitives.ReadUInt32BigEndian(row[AddressOffset..]))
            {
                case 0x7F000001:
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
