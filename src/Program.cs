using System.Runtime.InteropServices;
using System.Windows;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Croma;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint hwnd, uint message, nint w, nint l);
    internal static readonly uint Reveal = RegisterWindowMessage("Croma.Open.61aa94d1-8765-4db4-b174-664c132b0096");

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--comprobar"] or ["--comprobar", _])
        {
            // Validate packaged resources without activating the running instance or changing Windows.
            Environment.ExitCode = args.Length == 2 && args[1] != Updates.Edition ? 3 : CheckPackage();
            return;
        }
        using var instance = new Mutex(true, @"Local\Croma.61aa94d1-8765-4db4-b174-664c132b0096", out var first);
        if (!first)
        {
            if (Reveal != 0) PostMessage(0xffff, Reveal, 0, 0);
            return;
        }
        var application = new Application();
        using var screen = new ScreenFilter();
        using var pc = new PcMode();
        void Reset()
        {
            try { screen.Restore(); } catch { /* Also attempted on shutdown. */ }
            pc.Dispose();
        }
        application.SessionEnding += (_, _) => Reset();
        application.DispatcherUnhandledException += (_, _) => Reset();
        try { application.Run(new MainWindow(screen,pc, resume:args.Contains("--retomar-color"))); }
        catch (Exception ex)
        {
            Reset();
            MessageBox.Show("No se pudo continuar. " + ex.Message, "Croma", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    private static int CheckPackage()
    {
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using var screen = new ScreenFilter();
            using var pc = new PcMode();
            var view = new MainWindow(screen, pc, test:true);
            view.Measure(new Size(1008,686));
            view.Arrange(new Rect(0,0,1008,686));
            view.UpdateLayout();
            bool loaded = view.Landscape.Source is { Width: > 0 } && view.MonitorTab != null && !screen.Active && !pc.Active;
            view.Close();
            app.Shutdown();
            return loaded ? 0 : 1;
        }
        catch (Exception) { return 2; }
    }
}
