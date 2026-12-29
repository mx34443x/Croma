using Croma;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

internal static class Check
{
    static void Expect(bool condition, string note)
    {
        if (!condition) throw new Exception(note);
    }
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--roundtrip"))
        {
            using var running = new PcMode();
            if (running.Recovery) throw new Exception("Hay una sesión previa pendiente. Prueba cancelada.");
            var oldPlan = WindowsMode.CurrentPlan();
            var oldWin = WindowsMode.PlanFlags();
            var ids = Nvidia3D.Performance.Keys.Concat(Nvidia3D.Uncapped.Keys);
            Dictionary<uint,uint?> oldDriver;
            using (var nv = new Nvidia3D()) oldDriver = ids.ToDictionary(k=>k,nv.Value);
            try
            {
                var issues = running.Start(true,true,true,false);
                foreach (var issue in issues) Console.WriteLine(issue);
                Console.WriteLine($"Windows pendientes tras encender: {WindowsMode.PlanFlags().Count}");
                using var nv = new Nvidia3D();
                foreach(var k in ids) Console.WriteLine($"NVIDIA {k:X8} = {nv.Value(k):X8}");
                Expect(issues.Count==0 && WindowsMode.PlanFlags().Count==0,"Activar");
                foreach (var (k,v) in Nvidia3D.Performance.Concat(Nvidia3D.Uncapped))
                    Expect((nv.Value(k) ?? 0)==v,"Confirmar valor en controlador");
            }
            finally
            {
                foreach (var error in running.Stop()) Console.WriteLine(error);
                Expect(!running.Recovery && WindowsMode.CurrentPlan()==oldPlan && WindowsMode.PlanFlags().SequenceEqual(oldWin),"Restaurar Windows");
                using var nv = new Nvidia3D();
                foreach(var (k,v) in oldDriver) Expect(nv.Value(k) == v,"Estado original de NVIDIA " + k.ToString("X8"));
                Console.WriteLine("OK Windows y NVIDIA originales verificados.");
            }
            return;
        }
        if (args.Contains("--pc"))
        {
            CheckPC();
            return;
        }
        if (args.Contains("--nvtest"))
        {
            using var nv = new Nvidia3D();
            var before = Nvidia3D.Performance.Keys.Concat(Nvidia3D.Uncapped.Keys).ToDictionary(k => k,nv.Value);
            foreach(var pair in before) Console.WriteLine($"{pair.Key:X8} = {pair.Value:X8}");
            var entries = nv.Stage(true,true);
            Console.WriteLine($"NVIDIA 3D: {entries.Count} cambios en memoria.");
            nv.Undo(entries);
            foreach(var (k,v) in before) Expect(nv.Value(k) == v, $"Reversión NVAPI {k:X8}");
            Console.WriteLine("OK perfil global en memoria, sin guardar en el controlador.");
            return;
        }
        foreach (var intensity in new[] { 1.0, 1.85, 2.7, 4.0 })
        {
            var matrix = Saturation.Matrix(intensity);
            var inverse = Saturation.Matrix(1 / intensity);
            for (int col = 0; col < 3; col++)
            {
                Expect(Math.Abs(matrix[col]+matrix[col+5]+matrix[col+10]-1) < 0.00001, "Grises");
                for (int row = 0; row < 3; row++)
                {
                    double dot = 0;
                    for (int k = 0; k < 3; k++) dot += matrix[row*5+k]*inverse[k*5+col];
                    Expect(Math.Abs(dot-(row == col ? 1 : 0)) < 0.00001, "Inversa");
                }
            }
            Expect(Math.Abs((matrix[0]-matrix[1])-intensity) < 0.00001,"Saturación");
        }
        Console.WriteLine("OK matriz, grises e inversa al 100, 185, 270 y 400 %.");
        var temp = Directory.CreateTempSubdirectory("Croma_Test_");
        try
        {
            int id = 0;
            foreach (var t in Target.Detect())
            {
                var original = File.ReadAllBytes(t.FileName);
                var sample = t with {FileName = Path.Combine(temp.FullName, (++id).ToString() + ".txt")};
                File.WriteAllBytes(sample.FileName, original);
                GameFile Read() => new(sample, temp.FullName);
                var profile = Read();
                Console.WriteLine($"{t.Name}  competitivo {profile.Plan(false).Count}, máximo {profile.Plan(true).Count}");
                foreach (var mode in new[]{true, false, true})
                {
                    Read().Apply(mode, false, false);
                    Expect(Read().Plan(mode).Count == 0,"Aplicación repetida");
                }
                Read().Apply(false, true, false);
                Expect(File.ReadAllBytes(sample.FileName).SequenceEqual(original), "Fallo al restaurar " + t.Name);
                Expect(File.ReadAllBytes(t.FileName).SequenceEqual(original), "Se cambió el original");
            }
            var file = Path.Combine(temp.FullName, "options.txt");
            var target = Target.FromFile(file);
            GameFile Load() => new(target, temp.FullName);
            const string data = "version:4903\r\nrenderDistance:16\r\nsimulationDistance:12\r\nrenderClouds:\"true\"\r\nunknown:test\r\nparticles:0";
            File.WriteAllText(file,data,Encoding.UTF8);
            Load().Apply(true,false,false);
            Expect(File.ReadAllText(file).Contains("renderClouds:\"false\""),"Nubes en 26.2");
            File.WriteAllText(file,File.ReadAllText(file).Replace("renderDistance:6","renderDistance:8").Replace("unknown:test","unknown:otro"),Encoding.UTF8);
            Load().Apply(false,true,false);
            Expect(File.ReadAllText(file)==data.Replace("Distance:16","Distance:8").Replace("unknown:test","unknown:otro"),"Conservar ediciones de terceros");
            var old = Load();
            File.AppendAllText(file,"\r\nother:abc");
            try { old.Apply(true,false,false); throw new Exception("Escritura obsoleta"); }
            catch (IOException) { }
            Console.WriteLine("OK ciclos de perfiles, restauración byte a byte, BOM, edición concurrente y cambios manuales.");
        }
        finally { temp.Delete(true); }

        var app = new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        using var screen = new ScreenFilter();
        using var pc = new PcMode();
        var w = new MainWindow(screen,pc,true)
        {
            ShowInTaskbar=false,ShowActivated=false, WindowStartupLocation=WindowStartupLocation.Manual,
            Left=-10000, Top=-10000
        };
        w.Show();
        void Paint(string name)
        {
            w.UpdateLayout();
            w.Dispatcher.Invoke(()=>{}, DispatcherPriority.ApplicationIdle);
            var bmp = new RenderTargetBitmap(680,606,96,96,PixelFormats.Pbgra32);
            bmp.Render((Visual)w.Content);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(name + ".png");
            enc.Save(stream);
        }
        Paint("PC");
        Click(w.ColorTab);
        Paint("Color");
        Click(w.Extreme);
        Expect(w.Intensity.Value==400,"Selector 400");
        Click(w.Rust);
        Click(w.FpsTab);
        Paint("FPS");
        Click(w.Balanced);
        Click(w.ColorTab);
        if (args.Contains("--desktop"))
        {
            var before = screen.Read();
            if (Saturation.Same(before,Saturation.Matrix(1)))
            {
                w.Intensity.Value=101;
                Click(w.Toggle);
                Expect(Saturation.Same(screen.Read(),Saturation.Matrix(1.01)) && screen.Active, "No se activó");
                Click(w.Toggle);
                Expect(Saturation.Same(before,screen.Read()) && !screen.Active,"No se restauró");
                screen.Set(101);
                w.Close();
                Expect(Saturation.Same(before,screen.Read()) && !screen.Active,"No se restauró al salir");
                Console.WriteLine("OK prueba de pantalla real al 101 %, botón, vuelta al original y cierre con filtro.");
            }
            else { w.Close(); Console.WriteLine("Se omite la prueba de pantalla porque hay otro filtro."); }
        }
        else w.Close();
        app.Shutdown();
        Console.WriteLine("OK interfaz");
    }

    static void CheckPC()
    {
        const string mode = "AutoGameModeEnabled";
        const string record = "HistoricalCaptureEnabled";
        string prefix = @"Software\CromaTest-" + Guid.NewGuid().ToString("N") + @"\";
        var temp = Directory.CreateTempSubdirectory("CromaSessionCheck");
        try
        {
            using var gaming = Registry.CurrentUser.CreateSubKey(prefix + WindowsMode.GameBar);
            using var dvr = Registry.CurrentUser.CreateSubKey(prefix + WindowsMode.Capture);
            gaming.SetValue(mode,0);
            dvr.SetValue(record,1);
            using var test = new PcMode(temp.FullName,prefix);
            Expect(test.Start(true,false,false,false).Count==0 && test.Active,"Activación temporal");
            Expect(Equals(gaming.GetValue(mode),1) && Equals(dvr.GetValue(record),0),"Modo juego y DVR");
            Expect(test.Stop().Count == 0 && !test.Recovery,"Restauración normal");
            Expect(Equals(gaming.GetValue(mode),0) && gaming.GetValue("AllowAutoGameMode")==null && Equals(dvr.GetValue(record),1),"Recuperar valores ausentes");
            Expect(test.Start(true,false,false,false).Count==0,"Segunda sesión");
            gaming.SetValue(mode,2);
            using var other = new PcMode(temp.FullName,prefix);
            Expect(other.Recovery && other.Stop().Count==0,"Sesión interrumpida");
            Expect(Equals(gaming.GetValue(mode),2) && Equals(dvr.GetValue(record),1),"Respetar cambio manual");
            Console.WriteLine("OK Windows aislado, copia local, recuperación y cambios del usuario.");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(prefix.TrimEnd('\\'),false);
            temp.Delete(true);
        }
        using var self = Process.GetCurrentProcess();
        foreach (var level in new[] {ProcessPriorityClass.BelowNormal,ProcessPriorityClass.AboveNormal})
        {
            self.Refresh();
            var lease = CpuFocus.Identity(self,level) ?? throw new Exception("Prioridad inicial");
            try
            {
                Expect(CpuFocus.TrySet(lease),"Prioridad rechazada");
                self.Refresh();
                Expect(self.PriorityClass==level,"Cambio de prioridad");
            }
            finally { Expect(CpuFocus.Return(lease),"Restaurar prioridad"); }
            self.Refresh();
            Expect(self.PriorityClass==ProcessPriorityClass.Normal,"Estado de CPU original");
        }
        Console.WriteLine("OK prioridad de proceso inferior y superior a normal y restauración.");
        Console.WriteLine($"Plan {WindowsMode.CurrentPlan()}  necesita cambio: {WindowsMode.SuggestPlan()!=null}");
        Console.WriteLine($"Valores de Windows que cambiarán: {WindowsMode.PlanFlags().Count}");
    }
}
