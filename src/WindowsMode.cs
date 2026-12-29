using Microsoft.Win32;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Croma;

internal static class WindowsMode
{
    internal sealed record Power(Guid Old, Guid New);
    internal sealed record Flag(string Name, int? Old);
    internal const string GameBar = @"Software\Microsoft\GameBar";
    internal const string Capture = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string Plans = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
    private static readonly Guid High = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid Eco = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    private static readonly string[] Names = ["AllowAutoGameMode", "AutoGameModeEnabled", "HistoricalCaptureEnabled"];
    private static string PathFor(string key) => key == Names[2] ? Capture : GameBar;
    private static int TargetOf(string key) => key == Names[2] ? 0 : 1;

    [DllImport("powrprof.dll")] private static extern int PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] private static extern int PowerSetActiveScheme(nint root, in Guid scheme);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint p);
    [DllImport("kernel32.dll")] private static extern bool GetPhysicallyInstalledSystemMemory(out ulong kib);
    [StructLayout(LayoutKind.Explicit,Size=220)]
    private struct DisplayMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        [FieldOffset(184)] public uint Hz;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? name,int mode,ref DisplayMode display);

    internal static string Cpu()
    {
        var desc = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        using (desc)
        {
            var name = desc?.GetValue("ProcessorNameString")?.ToString() ?? "Procesador";
            name = Regex.Replace(name, @"(AMD |Intel\(R\) |Core\(TM\) | Processor|\s+\d+-Core.*|\s+CPU.*|\s+@.*| with Radeon.*)","").Trim();
            return name;
        }
    }

    internal static string Gpu()
    {
        using var graphics = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        string fallback = "Gráficos";
        if (graphics != null)
            foreach (var key in graphics.GetSubKeyNames().Where(n => n.Length==4 && n.All(char.IsDigit)))
            {
                using var driver = graphics.OpenSubKey(key);
                if (driver?.GetValue("DriverDesc") is not string name) continue;
                if (name.Contains("NVIDIA",StringComparison.OrdinalIgnoreCase)) return name;
                if (!name.Contains("Microsoft")) fallback = name;
            }
        return fallback;
    }
    internal static string Memory() => GetPhysicallyInstalledSystemMemory(out var size) ?
        $"{size/(1024.0*1024):0.#} GB" : "—";

    internal static string? Resolution()
    {
        var mode = new DisplayMode {Size=220};
        return EnumDisplaySettings(null,-1,ref mode) && mode.Width > 0 ? $"{mode.Width} × {mode.Height}" : null;
    }

    internal static string Refresh()
    {
        var mode = new DisplayMode {Size=220};
        return EnumDisplaySettings(null,-1,ref mode) && mode.Hz > 1 ? mode.Hz + " Hz" : "—";
    }

    internal static Guid CurrentPlan()
    {
        int result = PowerGetActiveScheme(0,out var ptr);
        if (result != 0) throw new Win32Exception(result);
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { LocalFree(ptr); }
    }

    internal static Power? SuggestPlan()
    {
        var now = CurrentPlan();
        if (now != Balanced && now != Eco) return null; // Preserve optimized and custom plans.
        using var available = Registry.LocalMachine.OpenSubKey(Plans);
        if (available == null) return null;
        Guid? option = null;
        foreach (var key in available.GetSubKeyNames())
        {
            if (!Guid.TryParse(key,out Guid id)) continue;
            if (id == High) option = High;
            using var plan = available.OpenSubKey(key);
            var name = plan?.GetValue("FriendlyName")?.ToString();
            if (name is "Máximo rendimiento" or "Ultimate Performance") return new(now,id);
        }
        return option is Guid other ? new(now,other) : null;
    }
    internal static void ChangePlan(Guid next)
    {
        int result = PowerSetActiveScheme(0,in next);
        if (result != 0) throw new Win32Exception(result);
        if (CurrentPlan()!=next) throw new IOException("Windows no mantuvo el plan solicitado.");
    }

    internal static List<Flag> PlanFlags(string prefix = "")
    {
        List<Flag> flags = [];
        foreach (var name in Names)
        {
            using var key = Registry.CurrentUser.OpenSubKey(prefix + PathFor(name));
            object? value = key?.GetValue(name);
            if (value is not (null or int)) continue;
            if ((int?)value != TargetOf(name) && !(value == null && name == Names[2]))
                flags.Add(new(name,(int?)value));
        }
        return flags;
    }
    internal static void Set(Flag flag, bool undo, string prefix = "")
    {
        if (!Names.Contains(flag.Name)) throw new InvalidDataException("Ajuste de Windows no reconocido.");
        using var key = Registry.CurrentUser.CreateSubKey(prefix + PathFor(flag.Name));
        var target = TargetOf(flag.Name);
        var expect = undo ? target : flag.Old;
        int? wanted = undo ? flag.Old : target;
        if (!Equals(key.GetValue(flag.Name),expect)) return;
        if (wanted == null) key.DeleteValue(flag.Name,false);
        else key.SetValue(flag.Name,wanted.Value,RegistryValueKind.DWord);
        if (!Equals(key.GetValue(flag.Name),wanted)) throw new IOException("Windows no aceptó el cambio en " + flag.Name);
    }
}
