using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Croma;

internal static class Saturation
{
    // Windows multiplies [R G B A 1] by this matrix on the right.
    // result = luminance + amount * (source - luminance)
    public static float[] Matrix(double amount)
    {
        ReadOnlySpan<double> weight = [0.2126, 0.7152, 0.0722];
        var m = new float[25];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                m[5 * i + j] = (float)(weight[i] * (1 - amount) + (i == j ? amount : 0));
        m[18] = m[24] = 1;
        return m;
    }

    public static bool Same(float[] a, float[] b)
    {
        for (int i = 0; i < 25; i++)
            if (!float.IsFinite(a[i]) || Math.Abs(a[i] - b[i]) > 0.00001f) return false;
        return true;
    }
}

internal sealed class ScreenFilter : IDisposable
{
    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagInitialize();
    [DllImport("Magnification.dll")]
    private static extern bool MagUninitialize();
    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagGetFullscreenColorEffect([Out] float[] effect);
    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagSetFullscreenColorEffect([In] float[] effect);

    private bool ready;
    private float[]? original, applied;
    public bool Active => applied != null;

    private static InvalidOperationException Failure() =>
        new("Windows no pudo ajustar el color. " + new Win32Exception(Marshal.GetLastWin32Error()).Message);

    internal float[] Read()
    {
        if (!ready && !(ready = MagInitialize())) throw Failure();
        var values = new float[25];
        if (!MagGetFullscreenColorEffect(values)) throw Failure();
        return values;
    }

    // Another program or Windows accessibility can take ownership at any time.
    public bool LostControl()
    {
        if (applied is null || Saturation.Same(Read(), applied)) return false;
        applied = original = null;
        return true;
    }

    public void Set(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(percent, 100);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 400);
        if (percent == 100) { Restore(); return; }
        if (LostControl()) throw new InvalidOperationException("Otra aplicación ha cambiado el filtro de pantalla.");
        if (!Active)
        {
            var baseline = Read();
            if (!Saturation.Same(baseline, Saturation.Matrix(1)))
                throw new InvalidOperationException("Ya hay un filtro de color de Windows en uso. Desactívalo antes de activar Croma.");
            original = baseline;
        }
        var next = Saturation.Matrix(percent / 100.0);
        if (!MagSetFullscreenColorEffect(next)) throw Failure();
        applied = next;
        if (LostControl()) throw new InvalidOperationException("Windows no mantuvo el filtro. Comprueba los filtros de accesibilidad.");
    }

    public void Restore()
    {
        if (!Active || LostControl()) return;
        if (!MagSetFullscreenColorEffect(original!)) throw Failure();
        if (Saturation.Same(Read(), applied!)) throw new InvalidOperationException("No se ha podido desactivar el filtro. Vuelve a intentarlo.");
        applied = original = null;
    }

    public void Dispose()
    {
        try { Restore(); } catch { }
        if (ready) MagUninitialize();
        ready = false;
    }
}

// Only render when the setting changes. No screen captures or render loop during play.
internal sealed class Comparison
{
    public BitmapSource Source { get; }
    public WriteableBitmap Adjusted { get; }
    private readonly byte[] pixels, output;
    private readonly double[] lightness;
    private readonly int stride;

    public Comparison()
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri("pack://application:,,,/Croma;component/Art/Valle.png");
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = 1280;
        bitmap.EndInit();
        var bgr = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
        const int width = 1280;
        int height = Math.Min(500, bgr.PixelHeight);
        Source = new CroppedBitmap(bgr, new System.Windows.Int32Rect(0, (bgr.PixelHeight-height)/2, width, height));
        Source.Freeze();
        Adjusted = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
        stride = width * 4;
        pixels = new byte[height * stride];
        Source.CopyPixels(pixels, stride, 0);
        lightness = new double[width * height];
        for (int i = 0; i < pixels.Length; i += 4)
            lightness[i / 4] = pixels[i + 2] * 0.2126 + pixels[i + 1] * 0.7152 + pixels[i] * 0.0722;
        output = new byte[pixels.Length];
    }

    public void Update(double factor)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            double y = lightness[i / 4];
            for (int c = i; c < i + 3; c++)
                output[c] = (byte)Math.Clamp((int)(y + (pixels[c] - y) * factor + 0.5), 0, 255);
        }
        Adjusted.WritePixels(new System.Windows.Int32Rect(0, 0, Source.PixelWidth, Source.PixelHeight), output, stride, 0);
    }
}
