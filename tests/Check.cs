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
        if (args.Length is 1 or 2 && args[0] is "--paquetes" or "--canal")
        {
            UpdateChecks.Packages(args[0]=="--canal",args.ElementAtOrDefault(1)).GetAwaiter().GetResult();
            return;
        }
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
        UpdateChecks.Offline();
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
        foreach (var look in new[] { Look.Neutral, new Look(160,115,-9,21), new Look(400,70,25,-50), new Look(100,140,-25,50) })
        {
            var a=look.Transform();
            var b=look.Transform(true);
            for (int i=0;i<5;i++) for(int j=0;j<5;j++)
            {
                double sum=0;
                for(int k=0;k<5;k++) sum += a[5*i+k]*b[5*k+j];
                Expect(Math.Abs(sum-(i==j?1:0))<0.00001,"Color e inversa");
            }
        }
        Expect(!new Look(85,100,0,0).Valid && !new Look(120,50,0,0).Valid,"Rangos de color");
        Expect(Sensors.Load(0,0,20,50)==null && Sensors.Load(20,50,30,100)==80,"Deltas de CPU");
        var history = new History();
        history.Begin();
        for (int i=0;i<3610;i++) history.Append(new Reading(DateTimeOffset.UnixEpoch.AddSeconds(i),30.25,null,40,4,10,null,null,null));
        Expect(!history.Recording && history.Session.Count==3600 && history.Recent.Count==60,"Límites de muestras");
        var csv=Reading.Csv(history.Session);
        Expect(csv.Split("\r\n",StringSplitOptions.RemoveEmptyEntries).Length==3601 && csv.Contains(";30.25;;40;4;10;;;"),"Valores ausentes y formato CSV");
        Expect(history.Unsaved && !history.HasBaseline,"Registro pendiente de exportar");
        history.MarkExported();
        Expect(!history.Unsaved,"Registro exportado");
        history.Begin();
        history.Append(new Reading(DateTimeOffset.UnixEpoch,20.25,69,41,4,10,5,8,66));
        history.MarkExported();
        history.Append(new Reading(DateTimeOffset.UnixEpoch.AddSeconds(1),40.25,null,43,4,10,6,8,70));
        history.Stop();
        var report = history.Summary();
        Expect(history.HasBaseline && history.Unsaved && report[0].Prior==30.25 && report[0].Average==30.25 &&
            report[0].Peak==40.25 && report[0].Delta=="0 pp" && report[1].Average==69 && report[1].Delta=="—" &&
            report[2].Delta=="+2 pp" && report[5].Average==68,"Comparar partidas con sensores opcionales");
        if (args.Contains("--sensores"))
        {
            using var sensors=new Sensors();
            sensors.Sample(); Thread.Sleep(450);
            var live=sensors.Sample();
            Expect(live.Cpu is >= 0 and <= 100 && live.Memory is >0 and <=100,"Contadores locales");
            Console.WriteLine($"Sensores en vivo, CPU {live.Cpu:0} %, RAM {live.Memory:0} %, GPU {live.Gpu:0} %, VRAM {live.VramTotal:0} GiB y {live.Temperature} °C.");
        }
        Console.WriteLine("OK transformaciones de color, límites y registro CSV.");
        var temp = Directory.CreateTempSubdirectory("Croma_Test_");
        try
        {
            var colors=Path.Combine(temp.FullName,"mix.json");
            var palette=new Palette(new Look(254,102,-2,-12),new Look(195,114,2,12));
            palette.Save(colors);
            Expect(Palette.Load(colors,185)==palette,"Mezcla persistente");
            File.WriteAllText(colors,"{");
            Expect(Palette.Load(colors,307).Current.SaturationPct==307,"Migración desde 2.0");
            var ini=Path.Combine(temp.FullName,"7952987A","settings.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
            const string sampleIni="[picture]\r\nupscaler_mode = balanced  ; escala\r\ntexture_detail=full\r\nresolution=1920x1080\r\ndraw_scale = 90%\r\nframe_generation = 2x\r\ntraffic_density=75%\r\n[untested]\r\nwater_quality=medium";
            File.WriteAllText(ini,sampleIni,Encoding.UTF8);
            var source=Target.FromFile(ini);
            GameFile Config() => new(source,temp.FullName);
            var prior=File.ReadAllBytes(ini);
            Config().Apply(true,false,false);
            string changed=File.ReadAllText(ini);
            Expect(changed.Contains("mode = performance  ; escala") && changed.Contains("resolution=1920x1080") && changed.Contains("frame_generation = 2x"),"Perfil gráfico y comentarios");
            Config().Apply(false,true,false);
            Expect(prior.SequenceEqual(File.ReadAllBytes(ini)),"Restaurar INI byte a byte");
            File.AppendAllText(ini,"\r\ndraw_scale=10%");
            try { Config(); throw new Exception("Clave duplicada aceptada"); } catch (InvalidDataException) { }
            var rust=Path.Combine(temp.FullName,"client.cfg");
            File.WriteAllText(rust,"graphics.shadowmode \"4\"\ngrass.quality \"55\"\nfps.limit \"120\"");
            var cfg=Target.FromFile(rust);
            var rustBytes=File.ReadAllBytes(rust);
            new GameFile(cfg,temp.FullName).Apply(true,false,false);
            Expect(File.ReadAllText(rust).Contains("fps.limit \"-1\""),"Rust FPS");
            new GameFile(cfg,temp.FullName).Apply(false,true,false);
            Expect(rustBytes.SequenceEqual(File.ReadAllBytes(rust)),"Restaurar Rust");
            int id = 0;
            foreach (var t in args.Contains("--local") ? Target.Detect() : new List<Target>())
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
        using var pc = new PcMode(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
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
            var bmp = new RenderTargetBitmap(1008,686,96,96,PixelFormats.Pbgra32);
            bmp.Render((Visual)w.Content);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(name + ".png");
            enc.Save(stream);
        }
        var example = Directory.CreateTempSubdirectory("Croma_UI_");
        var settings=Path.Combine(example.FullName,"options.txt");
        File.WriteAllText(settings,"renderDistance:16\nsimulationDistance:12\nparticles:0\nentityShadows:true\nweatherRadius:8\nenableVsync:true\nmaxFps:120\nrenderClouds:true");
        w.UsePreviewTarget(new Target(Game.Minecraft,"Minecraft  ·  Java",settings));
        w.CpuName.Text="Ryzen 7 5700X"; w.GpuName.Text="RTX 5060"; w.Ram.Text="32 GB"; w.Hertz.Text="240 Hz"; w.ResolutionNow.Text="1920 × 1080";
        Click(w.PcBalanced);
        Expect(w.CpuOpt.IsChecked==true && w.NvOpt.IsChecked==false && w.LimitOpt.IsChecked==false, "Equilibrado");
        Click(w.DurationButton);
        Expect(w.DurationText.Text=="30 min","Temporizador");
        foreach (var label in new[] {"60 min","120 min","Hasta cerrar","30 min"})
        {
            Click(w.DurationButton);
            Expect(w.DurationText.Text == label, "Duración de la sesión " + label);
        }
        for (int i=0; i<60; i++) w.AppendReading(new Reading(DateTimeOffset.UnixEpoch.AddSeconds(i),
            42 + Math.Sin(i*.32)*8 + Math.Sin(i*2.7)*5, 76+Math.Cos(i*.27)*11+Math.Sin(i*1.65)*4, 55+i*.12+Math.Cos(i*.38)*1.3,19.7,32,5.1,8,66));
        Paint("PC");
        Click(w.ColorTab);
        w.Contrast.Value=108; w.Brightness.Value=3; w.Warmth.Value=8;
        Click(w.SaveLook);
        Click(w.Mild);
        Click(w.Favorite);
        Expect(w.Contrast.Value==108 && w.Warmth.Value==8 && w.Intensity.Value==185,"Recuperar mezcla");
        Paint("Color");
        Click(w.Extreme);
        Expect(w.Intensity.Value==400,"Selector 400");
        Click(w.Rust);
        Click(w.FpsTab);
        Click(w.Fast);
        Paint("FPS");
        Click(w.Balanced);
        example.Delete(true);
        Click(w.MonitorTab);
        Expect(w.CpuLine.Points.Count==60,"Gráfica");
        Paint("Monitor");
        Click(w.PausePlot);
        Click(w.Record);
        w.AppendReading(new Reading(DateTimeOffset.UnixEpoch.AddSeconds(61),55,null,50,4,8,null,null,null));
        Click(w.Record);
        Expect(w.Export.IsEnabled && w.CpuLine.Points.Count==60,"Pausa visual y registro");
        Expect(w.SessionSummary.Visibility==Visibility.Visible && w.SummaryRows.Items.Count==6,"Resumen");
        Click(w.SummaryButton);
        Click(w.PausePlot);
        Expect(w.GpuLoad.Text=="—","Sin GPU");
        for (int pass=0; pass<2; pass++)
        {
            Click(w.Record);
            for (int i=0;i<60;i++) w.AppendReading(new Reading(DateTimeOffset.UnixEpoch.AddHours(18).AddSeconds(i+pass*90),
                42 + Math.Sin(i*.32)*8 - 3.2*pass, 76+Math.Cos(i*.27)*11 + 4*pass, 55+i*.12+pass,17.6+i*.0384+.32*pass,32,5.1+.2*pass,8,66+i/10-pass*2));
            Click(w.Record);
        }
        Expect(w.SummaryRows.Items[0] is Metric { Prior: not null },"Historial de dos partidas");
        Paint("Resumen");
        Click(w.SummaryButton);
        Click(w.ColorTab);
        Click(w.UpdatesTab);
        Expect(w.UpdatesPage.Visibility == Visibility.Visible && w.MonitorPage.Visibility == Visibility.Collapsed
            && w.BuildLabel.Text.Contains(Updates.Current.ToString()),"Actualizaciones");
        Paint("Actualizaciones");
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
