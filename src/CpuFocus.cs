using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Priority = System.Diagnostics.ProcessPriorityClass;

namespace Croma;

internal sealed class CpuFocus
{
    internal record Lease(int Pid,long Start,Priority Level);
    private static readonly HashSet<string> BackgroundApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome","msedge","brave","firefox","opera","opera_gx","vivaldi",
        "steamwebhelper","EpicWebHelper","Battle.net Helper","EAWebHelper","UbisoftConnectWebCore"
    };

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window,out int pid);
    private int lastId = -1;
    private long nextScan;
    private readonly int session = Process.GetCurrentProcess().SessionId;
    private readonly string system = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\";
    private readonly List<Lease> leases;
    private readonly Action remember;
    private static bool Recoverable(Exception ex) => ex is Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException;

    internal CpuFocus(List<Lease> leases, Action remember)
    {
        this.leases = leases;
        this.remember = remember;
    }

    internal static bool Return(Lease lease)
    {
        if (lease.Level is not (Priority.AboveNormal or Priority.BelowNormal)) return true;
        try
        {
            using var p = Process.GetProcessById(lease.Pid);
            if (p.StartTime.ToUniversalTime().Ticks != lease.Start || p.PriorityClass != lease.Level) return true;
            p.PriorityClass = Priority.Normal;
            return true;
        }
        catch (Win32Exception ex) { return ex.NativeErrorCode == 87; }
        catch (Exception ex) when (Recoverable(ex)) { return true; }
    }

    internal static Lease? Identity(Process p, Priority priority)
    {
        try
        {
            return p.PriorityClass == Priority.Normal ?
                new Lease(p.Id,p.StartTime.ToUniversalTime().Ticks,priority) : null;
        }
        catch (Exception ex) when (Recoverable(ex)) { return null; }
    }
    internal static bool TrySet(Lease lease)
    {
        try
        {
            using var p = Process.GetProcessById(lease.Pid);
            if (p.StartTime.ToUniversalTime().Ticks != lease.Start || p.PriorityClass != Priority.Normal) return false;
            p.PriorityClass = lease.Level;
            return true;
        }
        catch (Exception ex) when (Recoverable(ex)) { return false; }
    }

    private bool App(Process p)
    {
        try
        {
            var path = p.MainModule?.FileName;
            return p.SessionId == session && p.Id != Environment.ProcessId && p.MainWindowHandle != 0 &&
                path != null && !path.StartsWith(system,StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (Recoverable(ex)) { return false; }
    }

    internal void Update()
    {
        var handle = GetForegroundWindow();
        GetWindowThreadProcessId(handle, out int front);
        if (lastId == front && Environment.TickCount64 < nextScan) return;
        lastId = front;
        nextScan = Environment.TickCount64 + 15000;
        string? activeName = null;
        bool boost = false;
        try
        {
            using var app = Process.GetProcessById(front);
            activeName = app.ProcessName;
            boost = !BackgroundApps.Contains(activeName) && App(app);
        }
        catch (Exception ex) when (Recoverable(ex)) { }

        var requested = new Dictionary<int,Priority>();
        if (boost) requested[front] = Priority.AboveNormal;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == front || !BackgroundApps.Contains(p.ProcessName) ||
                        p.ProcessName.Equals(activeName,StringComparison.OrdinalIgnoreCase) || p.SessionId != session) continue;
                    requested[p.Id] = Priority.BelowNormal;
                }
                catch (Exception ex) when (Recoverable(ex)) { }
            }
        }
        bool dirty = false;
        foreach (var entry in leases.ToArray())
        {
            if (requested.TryGetValue(entry.Pid,out var level) && level == entry.Level)
            {
                requested.Remove(entry.Pid);
                continue;
            }
            if (Return(entry)) { leases.Remove(entry); dirty = true; }
        }
        List<Lease> proposed = [];
        foreach (var (pid,priority) in requested)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (Identity(p,priority) is Lease candidate) proposed.Add(candidate);
            }
            catch (Exception ex) when (Recoverable(ex)) { }
        }
        if (proposed.Count == 0 && !dirty) return;
        leases.AddRange(proposed);
        remember(); // Journal before writing. A reused PID is never enough to restore a process.
        bool skipped = false;
        foreach (var entry in proposed)
            if (!TrySet(entry)) { leases.Remove(entry); skipped = true; }
        if (skipped) remember();
    }
}
