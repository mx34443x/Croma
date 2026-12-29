using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Croma;

public partial class MainWindow
{
    private static readonly string ManualOnly = Path.Combine(GameFile.Data, "actualizaciones-manuales.flag");
    private readonly DispatcherTimer updateClock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    private CancellationTokenSource? checking;
    private PendingUpdate? pending;
    private bool ending;

    private void InitUpdates()
    {
        BuildLabel.Text = "Croma   " + Updates.Current;
        bool enabled = programmaticTest || Updates.Supported;
        EditionLabel.Text = "Versión " + Updates.Current + "   ·   Windows x64   ·   " +
            (programmaticTest ? "Lite" : Updates.Edition switch { "lite" => "Lite", "full" => "Completa", _ => "Desarrollo" });
        AutoUpdate.IsChecked = enabled && (programmaticTest || !File.Exists(ManualOnly));
        AutoUpdate.IsEnabled = CheckNow.IsEnabled = enabled;
        if (!enabled)
        {
            Status("Actualizador no disponible", "Abre el archivo de la versión publicada con el nombre Croma.exe.", "Muted");
            return;
        }
        if (programmaticTest)
        {
            Status("Estás al día", "La versión instalada coincide con la última publicación estable.", "Mint");
            LastChecked.Text = "Última consulta  ·  Hoy, 18:31";
            return;
        }
        updateClock.Tick += async (_, _) =>
        {
            updateClock.Interval = TimeSpan.FromHours(6);
            await CheckUpdates();
        };
        Loaded += (_,_) => { if (AutoUpdate.IsChecked == true) updateClock.Start(); };
        if (AutoUpdate.IsChecked == false) ManualStatus();
    }

    private void Status(string title, string detail, string color)
    {
        UpdateHeadline.Text = title;
        UpdateDetail.Text = detail;
        UpdateIcon.Foreground = (Brush)FindResource(color);
        UpdateIcon.Text = pending != null ? "\uE896" : color == "Mint" ? "\uE73E" : color == "Accent" ? "\uE946" : "\uE895";
        UpdateReady.Visibility = pending != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ManualStatus() => Status("Actualización manual",
        "Puedes buscar y descargar una versión con el botón de la derecha.", "Muted");

    private void AutoClick(object sender, RoutedEventArgs e)
    {
        if (programmaticTest) return;
        bool automatic = AutoUpdate.IsChecked == true;
        try
        {
            if (automatic) File.Delete(ManualOnly);
            else
            {
                Directory.CreateDirectory(GameFile.Data);
                File.WriteAllText(ManualOnly,"manual");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AutoUpdate.IsChecked = !automatic;
            Warn("No se pudo guardar la preferencia. " + ex.Message);
            return;
        }
        updateClock.Stop();
        if (automatic)
        {
            if (pending == null)
            {
                updateClock.Interval = TimeSpan.FromSeconds(1);
                updateClock.Start();
            }
            return;
        }
        checking?.Cancel();
        pending?.Dispose();
        pending = null;
        CheckNow.Content = "Buscar ahora";
        ManualStatus();
    }

    private async void CheckClick(object sender, RoutedEventArgs e)
    {
        if (programmaticTest) return;
        if (pending != null) { Close(); return; }
        await CheckUpdates();
    }

    private async Task CheckUpdates()
    {
        if (checking != null || ending || pending != null || !Updates.Supported) return;
        using var request = new CancellationTokenSource();
        checking = request;
        CheckNow.IsEnabled = false;
        CheckNow.Content = "Buscando…";
        Status("Buscando actualizaciones", "Consultando la última versión estable en GitHub.", "Muted");
        try
        {
            var next = await Updates.Latest(Updates.Edition, request.Token);
            request.Token.ThrowIfCancellationRequested();
            LastChecked.Text = "Última consulta  ·  " + DateTime.Now.ToString("dd/MM/yyyy   HH:mm");
            if (next.Version <= Updates.Current)
            {
                Status("Estás al día", "Ya tienes la última versión estable disponible para tu edición.", "Mint");
                return;
            }
            CheckNow.Content = "Descargando…";
            UpdateProgress.Value = 0;
            UpdateProgress.Visibility = Visibility.Visible;
            Status($"Descargando Croma {next.Version}", "Puedes seguir usando la aplicación.", "Muted");
            var progress = new Progress<int>(pct =>
            {
                if (checking != request || request.IsCancellationRequested) return;
                UpdateProgress.Value = pct;
                UpdateDetail.Text = pct == 100 ? "Comprobando los archivos y el arranque." :
                    $"{pct} % de {next.Package.Size / 1048576d:0.#} MB   ·   Puedes seguir usando Croma.";
            });
            var candidate = await Updates.Download(next, Environment.ProcessPath!, Updates.Current, progress, request.Token);
            if (ending || request.IsCancellationRequested) { candidate.Dispose(); return; }
            pending = candidate;
            updateClock.Stop();
            Status($"Croma {next.Version} lista", "Se instalará al cerrar. Tus ajustes y perfiles se conservarán.", "Mint");
        }
        catch (Exception) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var problem = ex switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "La última publicación aún no incluye la actualización firmada.",
                HttpRequestException or OperationCanceledException => "Comprueba la conexión e inténtalo más tarde.",
                CryptographicException or JsonException or InvalidDataException => "No se pudo verificar el paquete. Se ha descartado.",
                UnauthorizedAccessException or IOException => "Comprueba el espacio y los permisos de la carpeta de Croma.",
                _ => "Se ha conservado la versión instalada. Vuelve a intentarlo más tarde."
            };
            Status("Actualización pendiente", problem, "Accent");
        }
        finally
        {
            checking = null;
            CheckNow.Content = pending != null ? "Cerrar y actualizar" : "Buscar ahora";
            CheckNow.IsEnabled = true;
            UpdateProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void FinishUpdate()
    {
        ending = true;
        updateClock.Stop();
        checking?.Cancel();
        if (pending == null) return;
        try { pending.Apply(); }
        catch (Exception ex)
        {
            MessageBox.Show("No se pudo completar la actualización. Vuelve a abrir Croma para reintentar.\n\n" + ex.Message,
                "Croma", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { pending.Dispose(); pending = null; }
    }

    private void OpenReleases(object sender, RoutedEventArgs e)
    {
        if (programmaticTest) return;
        try { Process.Start(new ProcessStartInfo(Updates.Releases) { UseShellExecute = true }); }
        catch (Exception) { Warn("Abre " + Updates.Releases + " en tu navegador."); }
    }
}
