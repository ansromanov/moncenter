using System.Runtime.InteropServices;
using System.Diagnostics;

namespace MonCenter.Desktop;

internal sealed record MonitorSnapshot(string Name, IReadOnlyDictionary<byte, uint> Values);
internal sealed record MonitorConnection(MonitorController Controller, MonitorSnapshot Snapshot);

internal sealed class MonitorController : IDisposable
{
    private readonly IntPtr _monitor;
    private readonly SemaphoreSlim _io = new(1, 1);
    private bool _disposed;

    private MonitorController(IntPtr monitor, string name) => (_monitor, Name) = (monitor, name);

    public string Name { get; }

    public static Task<MonitorController?> OpenFirstAsync() => Task.Run(() =>
    {
        MonitorController? found = null;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hmonitor, _, _, _) =>
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hmonitor, out var count))
            {
                Trace.TraceWarning("GetNumberOfPhysicalMonitorsFromHMONITOR failed: 0x{0:X8}", Marshal.GetLastWin32Error());
                return true;
            }
            if (count == 0)
                return true;
            var physical = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hmonitor, count, physical))
            {
                Trace.TraceWarning("GetPhysicalMonitorsFromHMONITOR failed: 0x{0:X8}", Marshal.GetLastWin32Error());
                return true;
            }
            foreach (var item in physical)
            {
                if (found is null && item.MonitorHandle != IntPtr.Zero)
                    found = new MonitorController(item.MonitorHandle, item.Description.TrimEnd('\0').Trim());
                else if (item.MonitorHandle != IntPtr.Zero)
                    DestroyPhysicalMonitor(item.MonitorHandle);
            }
            return found is null;
        }, IntPtr.Zero);
        return found;
    });

    internal static async Task<T?> RetryDiscoveryAsync<T>(Func<Task<T?>> probe, TimeSpan delay) where T : class
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (attempt != 0) await Task.Delay(delay);
            if (await probe() is { } result) return result;
        }
        return null;
    }

    public static Task<MonitorConnection?> OpenResponsiveAsync() =>
        RetryDiscoveryAsync<MonitorConnection>(async () =>
        {
            var controller = await OpenFirstAsync();
            if (controller is null) return null;
            var keep = false;
            try
            {
                var snapshot = await controller.ReadAsync();
                if (snapshot.Values.Count == 0) return null;
                keep = true;
                return new MonitorConnection(controller, snapshot);
            }
            finally
            {
                if (!keep) controller.Dispose();
            }
        }, TimeSpan.FromMilliseconds(750));

    public async Task<MonitorSnapshot> ReadAsync()
    {
        await _io.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                var result = new Dictionary<byte, uint>();
                foreach (byte code in new byte[] { 0x10, 0x12, 0x87, 0x14, 0x16, 0x18, 0x1A, 0x60, 0x62, 0x8D, 0xAE, 0xC0, 0xC9 })
                    if (GetVCPFeatureAndVCPFeatureReply(_monitor, code, out _, out var value, out _))
                        result[code] = value;
                return new MonitorSnapshot(Name, result);
            });
        }
        finally { _io.Release(); }
    }

    public async Task<bool> WriteAsync(byte code, uint value)
    {
        await _io.WaitAsync();
        try { return await Task.Run(() => !_disposed && SetVCPFeature(_monitor, code, value)); }
        finally { _io.Release(); }
    }

    public async Task<uint?> ReadValueAsync(byte code)
    {
        await _io.WaitAsync();
        try
        {
            return await Task.Run<uint?>(() =>
                !_disposed && GetVCPFeatureAndVCPFeatureReply(_monitor, code, out _, out var value, out _)
                    ? value : null);
        }
        finally { _io.Release(); }
    }

    public void Dispose()
    {
        _io.Wait();
        try
        {
            if (_disposed) return;
            _disposed = true;
            DestroyPhysicalMonitor(_monitor);
        }
        finally { _io.Release(); }
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr MonitorHandle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("Dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hmonitor, out uint count);

    [DllImport("Dxva2.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hmonitor, uint count, [Out] PhysicalMonitor[] monitors);

    [DllImport("Dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitor(IntPtr monitor);

    [DllImport("Dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, out uint type, out uint current, out uint maximum);

    [DllImport("Dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetVCPFeature(IntPtr monitor, byte code, uint value);
}
