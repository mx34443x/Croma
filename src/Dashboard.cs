using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Croma;

public partial class MainWindow
{
    private static readonly string PaletteFile = Path.Combine(GameFile.Data, "color-v3.json");
    private Look? favoriteLook;
    private Look CurrentLook => new(percent, (int)Contrast.Value, (int)Brightness.Value, (int)Warmth.Value);

    private void SetLook(Look look)
    {
        if (!look.Valid) return;
        Intensity.Value = look.SaturationPct;
        Contrast.Value = look.Contrast;
        Brightness.Value = look.Brightness;
        Warmth.Value = look.Warmth;
        if (ready) Labels();
    }

    private void FavoriteClick(object sender, RoutedEventArgs e)
    {
        if (favoriteLook is Look saved) SetLook(saved);
    }

    private void SaveLookClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!programmaticTest) new Palette(CurrentLook, CurrentLook).Save(PaletteFile);
            favoriteLook = CurrentLook;
            Labels();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn(ex.Message); }
    }

    private void ChooseImage(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = "Comparar con una foto de este PC",
            Filter = "Fotos|*.jpg;*.jpeg;*.png;*.bmp",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            photo = new Comparison(picker.FileName);
            Position(View.Width / 2);
            DrawPhoto();
        }
        catch (Exception) { Warn("No se pudo abrir la imagen. Prueba con un JPEG o PNG de menos de 32 MB y 64 megapíxeles."); }
    }

    private readonly Sensors sensors = new();
    private readonly History history = new();
    private readonly DispatcherTimer sampleClock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer expiryClock = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool frozen;
    private int duration;
    private long deadline;

    private void InitDashboard()
    {
        ResolutionNow.Text = $"{(int)SystemParameters.PrimaryScreenWidth} × {(int)SystemParameters.PrimaryScreenHeight}";
        var display = WindowsMode.Resolution();
        if (display != null) ResolutionNow.Text = display;
        sampleClock.Tick += (_,_) => TakeReading();
        expiryClock.Tick += (_,_) =>
        {
            if (!pc.Active) { expiryClock.Stop(); return; }
            if (deadline > Environment.TickCount64) { ShowDuration(); return; }
            expiryClock.Stop();
            PcClick(PcButton, new RoutedEventArgs());
        };
        Loaded += (_,_) => RunSampler();
    }

    private void DurationClick(object sender, RoutedEventArgs e)
    {
        duration = duration switch { 0 => 30, 30 => 60, 60 => 120, _ => 0 };
        if (pc.Active) SetDeadline();
        ShowDuration();
    }

    private void SetDeadline()
    {
        deadline = Environment.TickCount64 + duration * 60000L;
        if (duration > 0) expiryClock.Start();
        else expiryClock.Stop();
    }

    private void ShowDuration()
    {
        var left = TimeSpan.FromMilliseconds(Math.Max(0,deadline - Environment.TickCount64));
        DurationText.Text = duration == 0 ? "Hasta cerrar" : pc.Active ? "Quedan " + left.ToString(@"hh\:mm\:ss") : duration + " min";
        DurationButton.ToolTip = "Restaurar el modo FPS al cerrar o tras 30, 60 o 120 minutos. Pulsa para cambiar.";
    }

    private void ChoosePc(object sender, RoutedEventArgs e)
    {
        if (pc.Active || pc.Recovery) return;
        WinOpt.IsChecked = CpuOpt.IsChecked = true;
        NvOpt.IsChecked = LimitOpt.IsChecked = nvAvailable && sender == PcFast;
        PcDisplay();
    }

    private void UpdatePcControls(bool engaged)
    {
        if (!pc.Active) expiryClock.Stop();
        PcBalanced.IsEnabled = !engaged;
        PcFast.IsEnabled = !engaged && nvAvailable;
        DurationButton.IsEnabled = !pc.Recovery;
        bool essentials = WinOpt.IsChecked == true && CpuOpt.IsChecked == true;
        PcBalanced.Tag = essentials && NvOpt.IsChecked != true && LimitOpt.IsChecked != true ? "on" : null;
        PcFast.Tag = essentials && NvOpt.IsChecked == true && LimitOpt.IsChecked == true ? "on" : null;
        ShowDuration();
    }

    private void RunSampler()
    {
        if (programmaticTest) return;
        bool live = WindowState != WindowState.Minimized &&
            (PcPage.Visibility == Visibility.Visible || MonitorPage.Visibility == Visibility.Visible && LiveView.Visibility == Visibility.Visible && !frozen);
        if (!live && !history.Recording) { sampleClock.Stop(); return; }
        if (sampleClock.IsEnabled) return;
        sensors.Resume();
        TakeReading();
        sampleClock.Start();
    }

    private static string Pct(double? n) => n is double d ? $"{d:0} %" : "—";
    private static string Size(double? used, double? total) => used.HasValue && total.HasValue ? $"{used:0.0} / {total:0.#} GB" : "—";

    private void TakeReading()
    {
        var row = sensors.Sample();
        bool before = history.Recording;
        AppendReading(row);
        if (before && !history.Recording) RunSampler();
    }

    internal void AppendReading(Reading row)
    {
        bool recording = history.Recording;
        history.Append(row);
        CpuNow.Text = Pct(row.Cpu);
        GpuNow.Text = Pct(row.Gpu) + (row.Temperature.HasValue ? $"   ·   {row.Temperature:0} °C" : "");
        RamNow.Text = row.RamUsed == null ? "—" : $"{row.RamUsed:0.0} GB en uso";
        if (!frozen && LiveView.Visibility == Visibility.Visible && MonitorPage.Visibility == Visibility.Visible && WindowState != WindowState.Minimized)
            RenderMonitor();
        if (recording)
        {
            ShowRecording();
            if (!history.Recording) ShowSummary(true);
        }
    }

    private void RenderMonitor()
    {
        if (history.Recent.Count == 0) return;
        var last = history.Recent.Last();
        CpuLoad.Text = Pct(last.Cpu);
        CpuDetail.Text = CpuName.Text;
        GpuLoad.Text = Pct(last.Gpu);
        GpuDetail.Text = last.Gpu.HasValue ? GpuName.Text : "Lectura NVIDIA no disponible";
        MemoryLoad.Text = Pct(last.Memory);
        MemoryDetail.Text = Size(last.RamUsed,last.RamTotal);
        TempValue.Text = last.Temperature.HasValue ? $"{last.Temperature:0} °C" : "—";
        VramValue.Text = Size(last.VramUsed,last.VramTotal);
        var recent = history.Recent;
        PeakValue.Text = string.Join("   ·   ", Pct(recent.Max(r=>r.Cpu)), Pct(recent.Max(r=>r.Gpu)), Pct(recent.Max(r=>r.Memory)));
        void Plot(Polyline line, Ellipse dot, Func<Reading,double?> value)
        {
            var points = new PointCollection();
            DateTimeOffset? previous = null;
            foreach (var r in recent)
            {
                if (previous != null && (r.Time - previous.Value).TotalSeconds > 3) points.Clear();
                previous = r.Time;
                if (value(r) is not double d) { points.Clear(); continue; }
                double x = 650 * Math.Clamp(1 - (last.Time-r.Time).TotalSeconds / 60, 0, 1);
                points.Add(new Point(x, 152 * (1 - Math.Clamp(d / 100, 0, 1))));
            }
            line.Points = points;
            dot.Visibility = points.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (points.Count == 0) return;
            Canvas.SetLeft(dot, points[^1].X - 3.5);
            Canvas.SetTop(dot, points[^1].Y - 3.5);
        }
        Plot(CpuLine,CpuPoint,r=>r.Cpu);
        Plot(GpuLine,GpuPoint,r=>r.Gpu);
        Plot(MemoryLine,MemoryPoint,r=>r.Memory);
    }

    private void PauseClick(object sender, RoutedEventArgs e)
    {
        frozen = !frozen;
        PausePlot.Content = frozen ? "Reanudar" : "Pausar gráfica";
        PresentLabel.Text = frozen ? "Pausa" : "Ahora";
        LiveLabel.Text = frozen ? "Vista en pausa" : "En directo";
        LiveDot.Fill = (Brush)FindResource(frozen ? "Muted" : "Mint");
        if (!frozen) RenderMonitor();
        RunSampler();
    }

    private void RecordClick(object sender, RoutedEventArgs e)
    {
        if (history.Recording) history.Stop();
        else
        {
            if (history.Unsaved && !programmaticTest &&
                MessageBox.Show(this, "El registro anterior tiene muestras sin exportar. Solo se conservará su resumen para comparar. ¿Continuar?", "Croma",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            history.Begin();
        }
        ShowRecording();
        ShowSummary(!history.Recording && history.Session.Count > 0);
        RunSampler();
    }

    private void ToggleSummary(object sender, RoutedEventArgs e)
    {
        ShowSummary(SessionSummary.Visibility != Visibility.Visible);
        RunSampler();
    }

    private void ShowSummary(bool open)
    {
        LiveView.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        SessionSummary.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SummaryButton.Content = open ? "Ver gráfica" : "Resumen";
        if (!open)
        {
            if (!frozen) RenderMonitor();
            return;
        }
        var rows = history.Session;
        SummaryRows.ItemsSource = history.Summary();
        SummaryTime.Text = $"{rows[0].Time:HH:mm:ss}   –   {rows[^1].Time:HH:mm:ss}";
        SummaryNote.Text = history.HasBaseline
            ? "Comparación de medias con el registro anterior. Los cambios de uso se expresan en puntos porcentuales (pp)."
            : "Inicia otro registro para comparar las medias. Prueba la misma escena con otros ajustes.";
    }

    private void ShowRecording()
    {
        int count = history.Session.Count;
        SummaryButton.Visibility = !history.Recording && count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Record.Content = history.Recording ? "Detener" : "Nuevo registro";
        Record.Background = (Brush)FindResource(history.Recording ? "Mint" : "Accent");
        SessionLabel.Text = (history.Recording ? "Registrando" : "Registro detenido") + $"   ·   {count} " + (count==1?"muestra":"muestras");
        SessionHint.Text = history.Recording ? "Se detiene al llegar a 3600 muestras. Puedes minimizar." :
            count == 0 ? "Sin muestras. Espera al menos un segundo." :
            history.Unsaved ? "Exporta antes de iniciar otro registro o salir." : "CSV guardado en este equipo.";
        Export.IsEnabled = count > 0;
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        if (history.Session.Count == 0) return;
        var file = new SaveFileDialog { Filter = "Archivo CSV|*.csv", FileName = $"Croma-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
        if (file.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(file.FileName, Reading.Csv(history.Session), new UTF8Encoding(true));
            history.MarkExported();
            SessionHint.Text = "CSV guardado en este equipo.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn(ex.Message); }
    }
}
