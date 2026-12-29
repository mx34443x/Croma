using System.IO;
using System.Text.Json;

namespace Croma;

internal sealed class PcMode : IDisposable
{
    internal sealed class Backup
    {
        public WindowsMode.Power? Energy { get; set; }
        public List<WindowsMode.Flag> Flags { get; set; } = [];
        public List<Nvidia3D.Entry> Driver { get; set; } = [];
        public List<CpuFocus.Lease> Priorities { get; set; } = [];
        public bool Empty => Energy == null && Flags.Count == 0 && Driver.Count == 0 && Priorities.Count == 0;
    }
    private readonly string path;
    private readonly string testRoot;
    private Backup saved = new();
    private CpuFocus? focus;
    public bool Active { get; private set; }
    public bool Recovery => !Active && File.Exists(path);
    public bool Limited { get; private set; }
    public int LowPriority => saved.Priorities.Count(p => p.Level == System.Diagnostics.ProcessPriorityClass.BelowNormal);
    public bool Focus => focus != null;

    internal PcMode(string? directory = null, string temporaryKey = "")
    {
        path = Path.Combine(directory ?? GameFile.Data,"modo-pc.json");
        testRoot = temporaryKey;
    }

    private void Store()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp,JsonSerializer.Serialize(saved));
        File.Move(tmp,path,true);
    }
    internal List<string> Start(bool windows, bool performance, bool noCap, bool prioritize)
    {
        if (Active || Recovery) throw new InvalidOperationException("Primero restaura la sesión anterior.");
        saved = new();
        var issues = new List<string>();
        Store();
        Active = true;
        try
        {
            if (windows)
            {
                try
                {
                    saved.Flags = WindowsMode.PlanFlags(testRoot);
                    Store();
                    foreach (var flag in saved.Flags) WindowsMode.Set(flag,false,testRoot);
                }
                catch (Exception ex) { issues.Add("Modo Juego de Windows. " + ex.Message); }
                if (testRoot.Length == 0)
                    try
                    {
                        saved.Energy = WindowsMode.SuggestPlan();
                        Store();
                        if (saved.Energy != null) WindowsMode.ChangePlan(saved.Energy.New);
                    }
                    catch (Exception ex) { issues.Add("Plan de energía. " + ex.Message); }
            }
            if (performance || noCap)
            {
                try
                {
                    using var nv = new Nvidia3D();
                    saved.Driver = nv.Stage(performance,noCap);
                    if (saved.Driver.Count > 0) { Store(); nv.Commit(); }
                }
                catch (Exception ex) { issues.Add("Perfil global de NVIDIA. " + ex.Message); }
            }
            if (prioritize)
            {
                focus = new CpuFocus(saved.Priorities,Store);
                focus.Update();
            }
            Limited = issues.Count != 0;
            return issues;
        }
        catch
        {
            Stop();
            throw;
        }
    }

    internal void Update() => focus?.Update();

    internal List<string> Stop()
    {
        focus = null;
        if (!Active)
        {
            if (!Recovery) return [];
            saved = JsonSerializer.Deserialize<Backup>(File.ReadAllText(path)) ?? throw new InvalidDataException("Copia del modo FPS no válida.");
        }
        var issues = new List<string>();
        saved.Priorities.RemoveAll(CpuFocus.Return);
        if (saved.Priorities.Count > 0) issues.Add("No se pudieron devolver todas las prioridades. Cierra las aplicaciones afectadas y vuelve a intentarlo.");
        foreach (var flag in saved.Flags.ToArray())
        {
            try { WindowsMode.Set(flag,true,testRoot); saved.Flags.Remove(flag); }
            catch (Exception ex) { issues.Add("Windows. " + ex.Message); }
        }
        if (saved.Energy != null)
        {
            try
            {
                if (WindowsMode.CurrentPlan() == saved.Energy.New) WindowsMode.ChangePlan(saved.Energy.Old);
                saved.Energy = null;
            }
            catch (Exception ex) { issues.Add("Plan de energía. " + ex.Message); }
        }
        if (saved.Driver.Count > 0)
        {
            try
            {
                using var nv = new Nvidia3D();
                if (nv.Undo(saved.Driver)) nv.Commit();
                saved.Driver.Clear();
            }
            catch (Exception ex) { issues.Add("NVIDIA. " + ex.Message); }
        }
        if (saved.Empty) File.Delete(path); else Store();
        Active = false;
        Limited = false;
        return issues;
    }
    public void Dispose()
    {
        try { if (Active) Stop(); } catch { /* On the next launch the PC page offers recovery. */ }
    }
}
