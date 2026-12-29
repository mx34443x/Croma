using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Croma;

// Local measurements. Percentages describe the whole machine, not a game's FPS.
internal readonly record struct Reading(DateTimeOffset Time, double? Cpu, double? Gpu, double? Memory,
    double? RamUsed, double? RamTotal, double? VramUsed, double? VramTotal, double? Temperature)
{
    internal static string Csv(IEnumerable<Reading> rows)
    {
        var csv = new StringBuilder("hora;cpu_pct;gpu_pct;ram_pct;ram_GiB;ram_total_GiB;vram_GiB;vram_total_GiB;gpu_C\r\n");
        foreach (var r in rows)
        {
            csv.Append(r.Time.ToString("O", CultureInfo.InvariantCulture));
            foreach (var n in new[] { r.Cpu, r.Gpu, r.Memory, r.RamUsed, r.RamTotal, r.VramUsed, r.VramTotal, r.Temperature })
                csv.Append(';').Append(n?.ToString("0.##", CultureInfo.InvariantCulture));
            csv.Append("\r\n");
        }
        return csv.ToString();
    }
}

internal sealed class Sensors : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, Swap, SwapAvailable, Virtual, VirtualAvailable, Extended;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GpuMemory { public ulong Total, Free, Used; }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    // Only the driver in Windows' system directory is eligible. No external helper process.
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
    private static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
    private static extern int nvmlDeviceGetUtilizationRates(nint device, out Utilization usage);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
    private static extern int nvmlDeviceGetMemoryInfo(nint device, out GpuMemory mem);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
    private static extern int nvmlDeviceGetTemperature(nint device, uint type, out uint degrees);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("nvml.dll")]
    private static extern int nvmlShutdown();

    private const double GiB = 1073741824d;
    private nint gpu;
    private bool opened, probed;
    private ulong idle, total;
    internal static double? Load(ulong lastIdle, ulong lastTotal, ulong nextIdle, ulong nextTotal)
    {
        if (lastTotal == 0 || nextTotal <= lastTotal || nextIdle < lastIdle) return null;
        return Math.Clamp(100d * (1d - (nextIdle - lastIdle) / (double)(nextTotal - lastTotal)), 0, 100);
    }

    private static bool Missing(Exception e) => e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;
    internal Reading Sample()
    {
        double? cpu = null, ram = null, used = null, capacity = null, load = null, video = null, size = null, temp = null;
        if (GetSystemTimes(out var rest, out var kernel, out var user))
        {
            cpu = Load(idle, total, rest, kernel + user);
            (idle,total) = (rest,kernel + user);
        }
        MemoryStatus m = new() { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref m) && m.Total > 0 && m.Total >= m.Available)
        {
            capacity = m.Total / GiB;
            used = (m.Total - m.Available) / GiB;
            ram = used / capacity * 100;
        }
        try
        {
            if (!probed)
            {
                probed = true;
                opened = nvmlInit_v2() == 0;
                if (opened && nvmlDeviceGetHandleByIndex_v2(0, out gpu) != 0) gpu = 0;
            }
            if (gpu != 0)
            {
                if (nvmlDeviceGetUtilizationRates(gpu,out var u) == 0 && u.Gpu <= 100) load = u.Gpu;
                if (nvmlDeviceGetMemoryInfo(gpu, out var mem) == 0 && mem.Total > 0 && mem.Used <= mem.Total)
                {
                    video = mem.Used / GiB;
                    size = mem.Total / GiB;
                }
                if (nvmlDeviceGetTemperature(gpu,0,out var degrees) == 0 && degrees < 160) temp = degrees;
            }
        }
        catch (Exception ex) when (Missing(ex)) { gpu = 0; }
        return new(DateTimeOffset.Now,cpu,load,ram,used,capacity,video,size,temp);
    }
    internal void Resume() { idle = total = 0; }
    public void Dispose()
    {
        if (opened)
        {
            try { nvmlShutdown(); } catch (Exception ex) when (Missing(ex)) { }
            opened = false;
        }
        gpu = 0;
    }
}

internal sealed record Metric(string Label, string Unit, double? Average, double? Peak, double? Prior)
{
    private string Format(double? n) => n is double d ? $"{d:0.#} {Unit}" : "—";
    public string Name => Label;
    public string Current => Format(Average);
    public string Maximum => Format(Peak);
    public string Previous => Format(Prior);
    public string Delta => Average - Prior is double d ?
        d.ToString("+0.#;-0.#;0") + (Unit == "%" ? " pp" : " " + Unit) : "—";

    internal static Metric[] Summarize(IReadOnlyList<Reading> rows, Metric[]? reference = null)
    {
        Metric Measure(string name, string unit, Func<Reading,double?> selector) =>
            new(name, unit, rows.Average(selector), rows.Max(selector), reference?.FirstOrDefault(m => m.Label == name)?.Average);
        return [
            Measure("Procesador", "%", r => r.Cpu),
            Measure("Gráfica", "%", r => r.Gpu),
            Measure("Memoria RAM", "%", r => r.Memory),
            Measure("RAM utilizada", "GB", r => r.RamUsed),
            Measure("Memoria gráfica", "GB", r => r.VramUsed),
            Measure("Temperatura GPU", "°C", r => r.Temperature)
        ];
    }
}

internal sealed class History
{
    public const int Limit = 3600;
    private readonly Queue<Reading> recent = new();
    private readonly List<Reading> recording = [];
    public IReadOnlyCollection<Reading> Recent => recent;
    public IReadOnlyList<Reading> Session => recording;
    public bool Recording { get; private set; }
    private int exported;
    private Metric[]? baseline;
    public bool Unsaved => recording.Count > exported;
    public bool HasBaseline => baseline != null;
    public void MarkExported() => exported = recording.Count;
    public Metric[] Summary() => Metric.Summarize(recording, baseline);
    public void Begin()
    {
        if (recording.Count > 0) baseline = Metric.Summarize(recording);
        exported = 0;
        recording.Clear();
        Recording = true;
    }
    public void Stop() => Recording = false;
    public void Append(Reading r)
    {
        recent.Enqueue(r);
        while (recent.Count > 60 || r.Time - recent.Peek().Time >= TimeSpan.FromMinutes(1)) recent.Dequeue();
        if (!Recording) return;
        recording.Add(r);
        if (recording.Count >= Limit) Stop();
    }
}
