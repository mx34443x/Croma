using System.Runtime.InteropServices;
using System.Windows;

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
}
