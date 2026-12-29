using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Croma;

public partial class MainWindow : Window
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attr, ref int value, int size);

    private readonly ScreenFilter screen;
    private readonly PcMode pc;
    private readonly DispatcherTimer foreground = new() { Interval = TimeSpan.FromMilliseconds(1250) };
    private readonly CheckBox[] options;
    private static readonly string PcOptions = Path.Combine(GameFile.Data, "opciones-pc.txt");
    private bool nvAvailable;
    private Comparison photo;
    private readonly DispatcherTimer throttle = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(3) };
    private static readonly string Settings = Path.Combine(GameFile.Data, "color.txt");
    private const int ShortcutId = 0x5154;
    private nint hwnd;
    private bool ready, registered;
    private int percent => (int)Intensity.Value;
    private double split = 372;
    private readonly List<Target> targets = [];
    private Target? selection;
    private GameFile? file;
    private bool maximum, undo;
    private readonly bool programmaticTest;

    internal MainWindow(ScreenFilter filter, PcMode boost, bool test = false, bool resume = false)
    {
        screen = filter;
        pc = boost;
        programmaticTest = test;
        InitializeComponent();
        options = [WinOpt,NvOpt,LimitOpt,CpuOpt];
        LoadPc();
        photo = new Comparison();
        Landscape.Source = photo.Source;
        if (!test)
        {
            double scale = Math.Min(1, Math.Min((SystemParameters.WorkArea.Height-20) / Height, (SystemParameters.WorkArea.Width-20) / Width));
            Width *= scale;
            Height *= scale;
            try
            {
                if (int.TryParse(File.ReadAllText(Settings), out int stored) && stored is >= 100 and <= 400) Intensity.Value = stored;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var savedLook = Palette.Load(PaletteFile, percent);
            favoriteLook = savedLook.Favorite;
            SetLook(savedLook.Current);
            if (resume && CurrentLook != Look.Neutral)
            {
                try { screen.Set(CurrentLook); }
                catch (Exception ex) { Loaded += (_,_) => Warn(ex.Message); }
            }
        }
        throttle.Tick += (_, _) => { throttle.Stop(); UpdateFilter(); };
        watch.Tick += (_, _) => {
            try
            {
                if (screen.LostControl()) { DisplayState(); DrawPhoto(); }
            }
            catch (Exception) { watch.Stop(); }
        };
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) DrawPhoto(); RunSampler(); };
        InitDashboard();
        InitUpdates();
        ready = true;
        Labels();
        DisplayState();
        DrawPhoto();
    }

    private void InitWindow(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        int on = 1, round = 2;
        DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
        HwndSource.FromHwnd(hwnd)?.AddHook(Messages);
        if (programmaticTest) return;
        const uint CtrlAltNoRepeat = 0x4003;
        registered = RegisterHotKey(hwnd, ShortcutId, CtrlAltNoRepeat, 0x43);
        if (!registered)
        {
            registered = RegisterHotKey(hwnd, ShortcutId, CtrlAltNoRepeat, 0x78);
            Shortcut.Text = registered ? "Ctrl + Alt + F9 para alternar" : "Atajo ocupado. Usa el botón de la derecha.";
        }
    }

    private nint Messages(nint h, int message, nint w, nint l, ref bool taken)
    {
        if (message == 0x0312 && w == ShortcutId && registered && IsEnabled)
        {
            taken = true;
            Switch();
        }
        if (Program.Reveal != 0 && message == Program.Reveal)
        {
            taken = true;
            WindowState = WindowState.Normal;
            Activate();
        }
        return 0;
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (history.Unsaved && !programmaticTest &&
            MessageBox.Show(this, "Hay muestras sin exportar. ¿Salir y descartarlas?",
                "Croma", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        throttle.Stop();
        foreground.Stop();
        if (pc.Active)
        {
            try
            {
                var warnings = pc.Stop();
                if (warnings.Count != 0) Warn("Quedan cambios pendientes. Podrás restaurarlos al abrir Croma.\n\n" + string.Join("\n", warnings));
            }
            catch (Exception ex) { Warn(ex.Message); }
        }
        try { screen.Restore(); }
        catch (Exception ex)
        {
            e.Cancel = true;
            Warn(ex.Message);
            return;
        }
        if (programmaticTest) return;
        try
        {
            Directory.CreateDirectory(GameFile.Data);
            new Palette(CurrentLook, favoriteLook).Save(PaletteFile);
            File.WriteAllText(Settings, percent.ToString());
            File.WriteAllText(PcOptions,string.Concat(options.Select(b => b.IsChecked == true ? "1" : "0")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void WindowClosed(object? sender, EventArgs e)
    {
        watch.Stop();
        sampleClock.Stop();
        expiryClock.Stop();
        sensors.Dispose();
        if (!programmaticTest) FinishUpdate();
        if (registered) UnregisterHotKey(hwnd, ShortcutId);
    }
    private void DragTitle(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    private void Minimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Quit(object s, RoutedEventArgs e) => Close();

    private void PageClick(object s, RoutedEventArgs e)
    {
        bool fps = s == FpsTab;
        UpdatesPage.Visibility = s == UpdatesTab ? Visibility.Visible : Visibility.Collapsed;
        UpdatesTab.Tag = s == UpdatesTab ? "on" : null;
        MonitorPage.Visibility = s == MonitorTab ? Visibility.Visible : Visibility.Collapsed;
        MonitorTab.Tag = s == MonitorTab ? "on" : null;
        PageTitle.Text = s == UpdatesTab ? "Actualizaciones" : s == MonitorTab ? "Monitor del sistema" : s == ColorTab ? "Color de pantalla" :
            fps ? "Perfiles de juego" : "Rendimiento del PC";
        PcPage.Visibility = s == PcTab ? Visibility.Visible : Visibility.Collapsed;
        ColorPage.Visibility = s == ColorTab ? Visibility.Visible : Visibility.Collapsed;
        FpsPage.Visibility = fps ? Visibility.Visible : Visibility.Collapsed;
        PcTab.Tag = s == PcTab ? "on" : null;
        ColorTab.Tag = s == ColorTab ? "on" : null;
        FpsTab.Tag = fps ? "on" : null;
        if (fps)
        {
            if (targets.Count == 0) targets.AddRange(Target.Detect());
            selection ??= targets.FirstOrDefault();
            RefreshSettings();
        }
        else if (s == ColorTab) DrawPhoto();
        else if (s == PcTab) { Hertz.Text = WindowsMode.Refresh(); PcDisplay(); }
        else if (s == MonitorTab && !frozen) RenderMonitor();
        RunSampler();
    }

    private void LoadPc()
    {
        string gpu;
        try { gpu = WindowsMode.Gpu(); } catch { gpu = "—"; }
        try { CpuName.Text = WindowsMode.Cpu(); } catch { CpuName.Text = "—"; }
        CpuName.ToolTip = CpuName.Text;
        GpuName.Text = gpu.Replace("NVIDIA GeForce ", "").Replace("AMD Radeon ", "");
        GpuName.ToolTip = gpu;
        nvAvailable = gpu.Contains("NVIDIA",StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(Environment.SystemDirectory,"nvapi64.dll"));
        Ram.Text = WindowsMode.Memory();
        Hertz.Text = WindowsMode.Refresh();
        if (!programmaticTest)
        {
            try
            {
                var values = File.ReadAllText(PcOptions);
                if (values.Length == options.Length)
                    for(int i=0;i<values.Length;i++) options[i].IsChecked = values[i] == '1';
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        if (!nvAvailable)
        {
            NvOpt.IsChecked = LimitOpt.IsChecked = false;
            NvOpt.Tag = LimitOpt.Tag = "Requiere una gráfica NVIDIA con su controlador instalado.";
        }
        foreach (var box in options)
            box.Click += (_,_) => PcDisplay();
        foreground.Tick += (_,_) =>
        {
            try
            {
                pc.Update();
                if (PcPage.Visibility == Visibility.Visible && WindowState == WindowState.Normal) PcStatus();
            }
            catch (Exception ex)
            {
                foreground.Stop();
                try { pc.Stop(); } catch { }
                PcDisplay();
                Warn(ex.Message);
            }
        };
        PcDisplay();
    }

    private void PcDisplay()
    {
        bool restore = pc.Recovery;
        bool engaged = pc.Active || restore;
        foreach (var box in options) box.IsEnabled = !engaged && (nvAvailable || (box != NvOpt && box != LimitOpt));
        PcState.Text = restore ? "Restauración pendiente" : pc.Active ? (pc.Limited ? "Parcial" : "Activo") : "Inactivo";
        PcLed.Fill = PcState.Foreground = (Brush)FindResource(restore || pc.Limited ? "Accent" : pc.Active ? "Mint" : "Muted");
        PcAction.Text = restore ? "Restaurar PC" : pc.Active ? "Desactivar modo" : "Activar modo FPS";
        PcButton.IsEnabled = engaged || options.Any(b => b.IsChecked == true);
        PcButton.Background = (Brush)FindResource(pc.Active ? "Mint" : "Accent");
        PcInfo.Text = restore ? "Sesión anterior sin restaurar" : pc.Active ? "Se restaura al cerrar Croma" : "Ajustes temporales";
        UpdatePcControls(engaged);
        PcStatus();
    }

    private void PcStatus()
    {
        PcHint.Text = pc.Recovery ? "Recupera los valores previos antes de continuar." :
            !pc.Active ? "Actívalo antes de jugar y minimiza Croma." :
            pc.Focus ? $"Procesos en segundo plano con prioridad reducida: {pc.LowPriority}" :
            "Puedes minimizar la aplicación para jugar.";
    }

    private void PcClick(object sender, RoutedEventArgs e)
    {
        if (programmaticTest) return;
        bool starting = !pc.Active && !pc.Recovery;
        foreground.Stop();
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var issues = pc.Active || pc.Recovery ? pc.Stop() : pc.Start(WinOpt.IsChecked == true,
                NvOpt.IsChecked == true, LimitOpt.IsChecked == true, CpuOpt.IsChecked == true);
            if (pc.Focus) foreground.Start();
            if (starting && pc.Active) SetDeadline();
            if (issues.Count > 0) Warn("Algunos ajustes no se pudieron completar.\n\n" + string.Join("\n",issues));
        }
        catch (Exception ex) { Warn(ex.Message); }
        finally
        {
            Mouse.OverrideCursor = null;
            PcDisplay();
        }
    }

    private void Position(double x)
    {
        split = Math.Round(Math.Clamp(x, 18, View.Width - 18));
        Canvas.SetLeft(Divider, split - 1);
        Canvas.SetLeft(Knob, split - 17);
        RightHalf.Rect = new Rect(split, 0, View.Width - split, View.Height);
        LeftCaption.Visibility = split < 100 ? Visibility.Hidden : Visibility.Visible;
        RightCaption.Visibility = split > View.Width - 110 ? Visibility.Hidden : Visibility.Visible;
    }
    private void DragStart(object sender, MouseButtonEventArgs e)
    {
        View.Focus();
        View.CaptureMouse();
        Position(e.ClickCount > 1 ? View.Width / 2 : e.GetPosition(View).X);
    }
    private void Drag(object sender, MouseEventArgs e)
    {
        if (View.IsMouseCaptured) Position(e.GetPosition(View).X);
    }
    private void DragEnd(object sender, MouseButtonEventArgs e) => View.ReleaseMouseCapture();
    private void SplitKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
        {
            Position(split + (e.Key == Key.Left ? -12 : 12));
            e.Handled = true;
        }
    }

    private void IntensityChanged(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!ready) return;
        Labels();
        if (!throttle.IsEnabled) throttle.Start();
    }
    private void Wheel(object s, MouseWheelEventArgs e)
    {
        if (s is Slider slider) slider.Value += Math.Sign(e.Delta) * (slider == Intensity ? 5 : 1);
        e.Handled = true;
    }
    private void PresetClick(object s, RoutedEventArgs e) =>
        SetLook(new Look(s == Mild ? 130 : s == Rust ? 185 : s == Strong ? 270 : 400, 100, 0, 0));
    private void Reset(object s, RoutedEventArgs e)
    {
        SetLook(Look.Neutral);
        throttle.Stop();
        UpdateFilter();
    }

    private void Labels()
    {
        var look = CurrentLook;
        ValueNumber.Text = percent + " %";
        ContrastValue.Text = look.Contrast + " %";
        LightValue.Text = look.Brightness.ToString("+0;-0;0") + " %";
        WarmValue.Text = look.Warmth.ToString("+0;-0;0");
        foreach (var (b, pct) in new[] { (Mild,130), (Rust,185), (Strong,270), (Extreme,400) })
            b.Tag = look == new Look(pct,100,0,0) ? "on" : null;
        Favorite.IsEnabled = favoriteLook != null;
        Favorite.Tag = favoriteLook == look ? "on" : null;
        Favorite.ToolTip = favoriteLook == null ? "Guarda primero una mezcla" : "Recuperar la última mezcla guardada";
        SaveLook.Content = favoriteLook == look ? "Guardada ✓" : "Guardar mezcla";
    }

    private void ToggleColor(object s, RoutedEventArgs e) => Switch();
    private void Switch()
    {
        throttle.Stop();
        try
        {
            if (screen.Active) screen.Restore();
            else
            {
                if (CurrentLook == Look.Neutral) Intensity.Value = 185;
                screen.Set(CurrentLook);
            }
        }
        catch (Exception ex) { Warn(ex.Message); }
        DisplayState();
        DrawPhoto();
    }

    private void UpdateFilter()
    {
        if (screen.Active)
        {
            try { screen.Set(CurrentLook); }
            catch (Exception ex)
            {
                try { screen.Restore(); } catch { }
                Warn(ex.Message);
            }
        }
        DisplayState();
        DrawPhoto();
    }

    private void DrawPhoto()
    {
        if (ColorPage.Visibility != Visibility.Visible || WindowState == WindowState.Minimized) return;
        // The global effect already covers this window. Invert it on the left to avoid double saturation.
        photo.Update(CurrentLook.Transform(screen.Active));
        Before.Source = screen.Active ? photo.Adjusted : photo.Source;
        After.Source = screen.Active ? photo.Source : photo.Adjusted;
    }

    private void DisplayState()
    {
        ActiveDot.Visibility = screen.Active ? Visibility.Visible : Visibility.Collapsed;
        ToggleText.Text = screen.Active ? "Desactivar filtro" : CurrentLook == Look.Neutral ? "Activar al 185 %" : "Activar filtro";
        ColorNote.Text = screen.Active ? "Filtro activo en todas las pantallas" : "Vista previa · Todas las pantallas";
        Toggle.Background = (Brush)FindResource(screen.Active ? "Mint" : "Accent");
        if (screen.Active) watch.Start(); else watch.Stop();
    }

    internal void UsePreviewTarget(Target sample)
    {
        if (!programmaticTest) throw new InvalidOperationException();
        targets.Clear();
        targets.Add(sample);
        selection = sample;
    }

    private void ShowMenu(object sender, RoutedEventArgs e)
    {
        GameList.Children.Clear();
        foreach (var target in Target.Detect())
            if (!targets.Any(t => t.FileName.Equals(target.FileName, StringComparison.OrdinalIgnoreCase))) targets.Add(target);
        if (targets.Count == 0) { Browse(sender, e); return; }
        foreach (var target in targets)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = target.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                ToolTip = target.FileName, HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = selection == target ? (Brush)FindResource("Accent") : Brushes.Transparent,
                Foreground = selection == target ? Brushes.Black : Brushes.WhiteSmoke,
                BorderThickness = new Thickness(0), Padding = new Thickness(12,10,12,10)
            };
            button.Click += (_, _) => { Games.IsOpen = false; selection = target; RefreshSettings(); };
            GameList.Children.Add(button);
        }
        Games.IsOpen = true;
    }
    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Configuración de juego|client.cfg;options.txt;settings.ini", CheckFileExists = true,
            Title = "Elegir configuración del juego"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var chosen = Target.FromFile(dialog.FileName);
            selection = targets.FirstOrDefault(t => t.FileName.Equals(chosen.FileName, StringComparison.OrdinalIgnoreCase)) ?? chosen;
            if (!targets.Contains(selection)) targets.Add(selection);
            RefreshSettings();
        }
        catch (Exception ex) { Warn(ex.Message); }
    }

    private void RefreshSettings()
    {
        undo = false;
        file = null;
        GameName.Text = selection?.Name ?? "Buscar juego";
        GameSelect.ToolTip = selection?.FileName;
        try
        {
            if (selection != null) file = new GameFile(selection);
            ShowPlan();
        }
        catch (Exception ex) { file = null; ShowPlan(ex.Message); }
    }

    private void UndoClick(object s, RoutedEventArgs e) { undo = !undo; ShowPlan(); }
    private void ModeClick(object s, RoutedEventArgs e)
    {
        maximum = s == Fast;
        undo = false;
        ShowPlan();
    }

    private void ShowPlan(string? error = null)
    {
        Restore.IsEnabled = file?.Plan(false, true).Count > 0;
        RestoreText.Text = undo ? "Cancelar" : "Restaurar";
        bool anachronic = selection?.Game == Game.Anachronic;
        BalancedLabel.Text = anachronic ? "Equilibrado" : "Competitivo";
        GameHint.Text = anachronic ? "Se conservan la resolución y la generación de fotogramas." : "Cierra el juego antes de aplicar los cambios.";
        Balanced.Tag = !undo && !maximum ? "on" : null;
        Fast.Tag = !undo && maximum ? "on" : null;
        NextLabel.Text = undo ? "Original" : "Nuevo";
        Apply.Content = undo ? "Restaurar ajustes" : "Aplicar perfil";
        BackupInfo.Text = undo ? "Solo se revierten los cambios de Croma" : "Copia automática de los ajustes";
        var changes = file?.Plan(maximum, undo) ?? [];
        Rows.ItemsSource = changes;
        Count.Text = changes.Count == 1 ? "1 ajuste" : changes.Count + " ajustes";
        NoChanges.Visibility = changes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoChanges.Text = error ?? (file == null ? "Elige client.cfg de Rust, options.txt de Minecraft Java o settings.ini de Anachronic."
            : "El juego ya tiene los ajustes de este perfil.");
        Apply.IsEnabled = changes.Count > 0;
        ListScroll.ScrollToTop();
    }

    private void ApplyClick(object s, RoutedEventArgs e)
    {
        if (file == null || selection == null) return;
        bool restoring = undo;
        try
        {
            file.Apply(maximum, restoring);
            RefreshSettings();
            if (restoring)
            {
                MessageBox.Show(this, "Se han recuperado los ajustes originales. Ya puedes abrir el juego.", "Croma",
                                MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else NoChanges.Text = "Perfil aplicado. Ya puedes abrir el juego.\nUsa «Restaurar» para recuperar tus ajustes anteriores.";
        }
        catch (Exception ex) { RefreshSettings(); Warn(ex.Message); }
    }

    private void Warn(string message)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        MessageBox.Show(this, message, "Croma", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
