using System.Runtime.InteropServices;

namespace Croma;

// Global 3D settings only. NVAPI DRS stages all writes in memory until Commit().
internal sealed class Nvidia3D : IDisposable
{
    internal const uint Power = 0x1057EB71, Textures = 0x00CE2691, OpenGlTextures = 0x20797D6C;
    internal const uint VSync = 0x00A879CF, FrameCap = 0x10835002;
    internal static readonly Dictionary<uint,uint> Performance = new()
    {
        [Power] = 1, [Textures] = 20, [OpenGlTextures] = 20
    };
    internal static readonly Dictionary<uint,uint> Uncapped = new() { [VSync] = 0x08416747, [FrameCap] = 0 };
    internal record Entry(uint Id, uint? Original, uint Applied);

    // NVDRS_SETTING_V1, packed on 4-byte boundaries. Only DWORD settings are accepted.
    [StructLayout(LayoutKind.Explicit, Size=12320)]
    private struct Setting
    {
        [FieldOffset(0)] public uint Version;
        [FieldOffset(4100)] public uint Id;
        [FieldOffset(4104)] public uint Type;
        [FieldOffset(4108)] public uint Location;
        [FieldOffset(4112)] public uint IsDefault;
        [FieldOffset(8220)] public uint Value;
    }
    [DllImport("nvapi64.dll", EntryPoint="nvapi_QueryInterface", CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Query(uint id);
    private delegate int Init();
    private delegate int Create(out nint session);
    private delegate int Operation(nint session);
    private delegate int Global(nint session, out nint profile);
    private delegate int Get(nint session, nint profile, uint id, ref Setting value);
    private delegate int Put(nint session, nint profile, ref Setting value);
    private delegate int Delete(nint session, nint profile, uint id);
    private static T Function<T>(uint id) where T:Delegate
    {
        var address = Query(id);
        if (address == 0) throw new NotSupportedException("Esta versión de NVIDIA no admite el perfil 3D.");
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }
    private static void Check(int status)
    {
        if (status != 0) throw new InvalidOperationException("El controlador de NVIDIA rechazó la operación 3D (" + status + ").");
    }
    private nint session, profile;
    private bool loaded;
    private const uint Version = 0x10000 + 12320;
    public Nvidia3D()
    {
        try
        {
            Check(Function<Init>(0x0150E828)());
            loaded = true;
            Check(Function<Create>(0x0694d52e)(out session));
            Check(Function<Operation>(0x375dbd6b)(session));
            Check(Function<Global>(0x617bff9f)(session, out profile));
        }
        catch { Dispose(); throw; }
    }

    private Setting? Read(uint id)
    {
        var data = new Setting { Version=Version };
        int status = Function<Get>(0x73bf8338)(session,profile,id,ref data);
        if (status == -160) return null; // No explicit value in this driver profile.
        Check(status);
        if (data.Id != id || data.Type != 0) throw new InvalidOperationException("Formato 3D no compatible.");
        return data;
    }
    private void Write(uint id, uint? value)
    {
        if (value is null) Check(Function<Delete>(0xe4a26362)(session,profile,id));
        else
        {
            var data = new Setting { Version=Version, Id=id, Value=value.Value };
            Check(Function<Put>(0x577dd202)(session,profile,ref data));
        }
    }

    internal List<Entry> Stage(bool performance, bool uncapped)
    {
        var result = new List<Entry>();
        foreach (var (id,wanted) in Performance.Concat(Uncapped))
        {
            if (!(Performance.ContainsKey(id) ? performance : uncapped)) continue;
            var before = Read(id);
            if (before?.Value == wanted || (before == null && id == FrameCap)) continue;
            uint? old = before is { IsDefault:0, Location:0 } custom ? custom.Value : null;
            result.Add(new(id,old,wanted));
            Write(id,wanted);
            if (Read(id)?.Value != wanted) throw new InvalidOperationException("NVIDIA no aceptó el ajuste " + id.ToString("X") + ".");
        }
        return result;
    }

    internal bool Undo(IEnumerable<Entry> saved)
    {
        bool changed = false;
        foreach (var entry in saved)
        {
            if ((!Performance.TryGetValue(entry.Id,out uint expected) && !Uncapped.TryGetValue(entry.Id,out expected)) ||
                entry.Applied != expected) throw new InvalidOperationException("Copia 3D incompatible.");
            var current = Read(entry.Id);
            if (current is not { IsDefault:0, Location:0 } || current.Value.Value != expected) continue;
            Write(entry.Id,entry.Original);
            changed = true;
        }
        return changed;
    }
    internal uint? Value(uint id) => Read(id)?.Value;
    internal void Commit() => Check(Function<Operation>(0xfcbc7e14)(session));

    public void Dispose()
    {
        if(session!=0) { Function<Operation>(0xdad9cff8)(session); session=0; }
        if(loaded) { Function<Init>(0x0D22BDD7E)(); loaded=false; }
    }
}
