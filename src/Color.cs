using System.IO;
using System.Text.Json;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Croma;

internal readonly record struct Look(int SaturationPct, int Contrast, int Brightness, int Warmth)
{
    internal static readonly Look Neutral = new(100, 100, 0, 0);
    public bool Valid => SaturationPct is >= 100 and <= 400 && Contrast is >= 70 and <= 140
        && Brightness is >= -25 and <= 25 && Warmth is >= -50 and <= 50;

    // Row-vector convention of MagSetFullscreenColorEffect. To compensate the
    // left half of the preview, undo offsets, then channel gains, then saturation.
    internal float[] Transform(bool inverse = false)
    {
        if (!Valid) throw new ArgumentOutOfRangeException(nameof(Look));
        var s = SaturationPct / 100.0;
        var k = Contrast / 100.0;
        var bias = (float)((1 - k) * .5 + Brightness / 100.0);
        double warmth = Warmth / 250.0;
        ReadOnlySpan<double> gain = [k * (1 + warmth), k, k * (1 - warmth)];
        float[] m = Saturation.Matrix(inverse ? 1 / s : s);
        for (int j = 0; j < 3; j++)
        {
            for (int i = 0; i < 3; i++)
                m[i*5+j] *= (float)(inverse ? 1 / gain[i] : gain[j]);
            m[20+j] = inverse ? -bias * (m[j] + m[j+5] + m[j+10]) : bias;
        }
        return m;
    }
}

internal sealed record Palette(Look Current, Look? Favorite = null)
{
    internal static Palette Load(string file, int legacy)
    {
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length <= 8192 &&
                JsonSerializer.Deserialize<Palette>(File.ReadAllText(file)) is { Current.Valid: true } p &&
                (p.Favorite == null || p.Favorite.Value.Valid)) return p;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new Palette(new Look(legacy is >= 100 and <= 400 ? legacy : 185, 100, 0, 0));
    }

    internal void Save(string file)
    {
        if (!Current.Valid || Favorite is { Valid: false }) throw new InvalidDataException("Ajustes de color fuera de rango.");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(this));
            File.Move(tmp, file, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}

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

    public void Set(int percent) => Set(new Look(percent, 100, 0, 0));

    public void Set(Look look)
    {
        if (look == Look.Neutral) { Restore(); return; }
        var next = look.Transform();
        if (LostControl()) throw new InvalidOperationException("Otra aplicación ha cambiado el filtro de pantalla.");
        if (!Active)
        {
            var baseline = Read();
            if (!Saturation.Same(baseline, Saturation.Matrix(1)))
                throw new InvalidOperationException("Ya hay un filtro de color de Windows en uso. Desactívalo antes de activar Croma.");
            original = baseline;
        }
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
    private readonly int stride;

    public Comparison(string? path = null)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        if (path == null) bitmap.UriSource = new Uri("pack://application:,,,/Croma;component/Art/Valle.png");
        else
        {
            if (new FileInfo(path).Length > 32_000_000) throw new InvalidDataException("La foto debe ocupar menos de 32 MB.");
            using var input = File.OpenRead(path);
            var frame = BitmapFrame.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if ((long)frame.PixelWidth * frame.PixelHeight > 64000000 || frame.PixelWidth < 32 || frame.PixelHeight < 32)
                throw new InvalidDataException("Elige una foto de entre 32 × 32 y 64 megapíxeles.");
            bitmap.UriSource = new Uri(Path.GetFullPath(path));
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            if (frame.PixelHeight > frame.PixelWidth) bitmap.DecodePixelHeight = 1280;
        }
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        if (bitmap.DecodePixelHeight == 0) bitmap.DecodePixelWidth = 1280;
        bitmap.EndInit();
        var bgr = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
        int width = bgr.PixelWidth;
        int height = Math.Min(Math.Max(1, (int)(width * .415)), bgr.PixelHeight);
        Source = new CroppedBitmap(bgr, new System.Windows.Int32Rect(0, (bgr.PixelHeight-height)/2, width, height));
        Source.Freeze();
        Adjusted = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
        stride = width * 4;
        pixels = new byte[height * stride];
        Source.CopyPixels(pixels, stride, 0);
        output = new byte[pixels.Length];
    }

    private float[]? rendered;
    public void Update(float[] m)
    {
        if (rendered != null && Saturation.Same(rendered, m)) return;
        static byte Byte(float x) => (byte)Math.Clamp((int)(x + .5f), 0, 255);
        float cr = 255 * m[20], cg = 255 * m[21], cb = 255 * m[22];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            var r = pixels[i+2]; var g = pixels[i+1]; var b = pixels[i];
            output[i+2] = Byte(r*m[0] + g*m[5] + b*m[10] + cr);
            output[i+1] = Byte(r*m[1] + g*m[6] + b*m[11] + cg);
            output[i] = Byte(r*m[2] + g*m[7] + b*m[12] + cb);
        }
        rendered = m;
        Adjusted.WritePixels(new System.Windows.Int32Rect(0, 0, Source.PixelWidth, Source.PixelHeight), output, stride, 0);
    }
}
