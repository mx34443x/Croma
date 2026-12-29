using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Croma;

// GitHub hosts public bytes. Only manifests signed with the project's release
// key can authorize a replacement. Neither paths nor URLs come from the feed.
internal static class Updates
{
    internal const string Project = "mx34443x/Croma";
    internal const string Releases = "https://github.com/" + Project + "/releases";
    internal const string Feed = Releases + "/latest/download/Croma-update.json";
    internal const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE9/z0Cwvpt9GRocDreyuwL0hlq2hVn+067H39PG8Uylc4s8P3+9KYRktdoZnFcqkZBgGdGfL8gZx0GIp4NFewTA==";
    internal static readonly Version Current = Version.Parse(typeof(Updates).Assembly.GetName().Version!.ToString(3));
    internal static readonly string Edition = typeof(Updates).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "CromaEdition")?.Value ?? "dev";
    internal static bool Supported => Edition is "lite" or "full" &&
        string.Equals(Path.GetFileName(Environment.ProcessPath), "Croma.exe", StringComparison.OrdinalIgnoreCase);
    internal const int MaxPackage = 128 * 1024 * 1024;
    private const int MaxExe = 192 * 1024 * 1024;
    private const int MaxManifest = 16 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal sealed record Envelope(byte[] Data, byte[] Signature);
    internal sealed record Package(long Size, string Sha256, string ExeSha256);
    internal sealed record Manifest(string Project, string Version, Package Lite, Package Full);
    internal sealed record Release(Version Version, string Edition, Package Package)
    {
        public string Zip => Edition == "lite" ? "Croma-Windows-Lite.zip" : "Croma-Windows.zip";
        public Uri Download => new($"{Releases}/download/v{Version}/{Zip}");
    }

    internal static Release Parse(byte[] bytes, string edition)
    {
        using var verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        return Verify(bytes, edition, verifier);
    }

    internal static Release Verify(byte[] bytes, string edition, ECDsa verifier)
    {
        if (bytes.Length is 0 or > MaxManifest) throw new InvalidDataException("Tamaño de manifiesto incorrecto.");
        var file = JsonSerializer.Deserialize<Envelope>(bytes);
        if (file?.Data is null || file.Signature is not { Length: 64 } ||
            !verifier.VerifyData(file.Data, file.Signature, HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new CryptographicException("La firma de la actualización no es válida.");
        var info = JsonSerializer.Deserialize<Manifest>(file.Data);
        if (info?.Project != Project || !Version.TryParse(info.Version, out Version? version) ||
            version.Build < 0 || version.Revision >= 0 || version.ToString(3) != info.Version)
            throw new InvalidDataException("Canal o versión incorrectos.");
        var package = edition switch { "lite" => info.Lite, "full" => info.Full, _ => null };
        static bool ValidHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
        if (package == null || package.Size is <= 0 or > MaxPackage ||
            !ValidHash(package.Sha256) || !ValidHash(package.ExeSha256))
            throw new InvalidDataException("Descripción del paquete incorrecta.");
        return new(version, edition, package);
    }

    internal static bool Allowed(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == "https" && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.IdnHost is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com";

    private static async Task Receive(Uri uri, Stream output, long limit, IProgress<int>? progress, CancellationToken token)
    {
        for (int hop = 0; hop <= 5 && Allowed(uri); hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd($"Croma/{Current}");
            request.Headers.CacheControl = new() { NoCache = true };
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.MovedPermanently or
                HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not Uri location) break;
                uri = new Uri(uri, location);
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Tamaño incorrecto.");
            using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await CopyBounded(body, output, limit, progress, token).ConfigureAwait(false);
            return;
        }
        throw new InvalidDataException("Redirección no admitida.");
    }

    internal static async Task CopyBounded(Stream source, Stream output, long limit, IProgress<int>? progress, CancellationToken token)
    {
        byte[] buffer = new byte[81920];
        long received = 0;
        int previous = -1;
        int count;
        while ((count = await source.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            received += count;
            if (received > limit) throw new InvalidDataException("El archivo excede el límite.");
            await output.WriteAsync(buffer.AsMemory(0,count), token).ConfigureAwait(false);
            int pct = (int)(100 * received / limit);
            if (previous != pct) progress?.Report(previous = pct);
        }
    }

    internal static async Task<Release> Latest(string edition, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var data = new MemoryStream();
        await Receive(new Uri(Feed), data, MaxManifest, null, timeout.Token).ConfigureAwait(false);
        return Parse(data.ToArray(), edition);
    }

    internal static async Task<PendingUpdate> Download(Release release, string target, Version current,
        IProgress<int>? progress, CancellationToken token)
    {
        if (release.Version <= current) throw new InvalidDataException("Se requiere una versión posterior.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(6));
        string cache = Path.Combine(Path.GetTempPath(), $"Croma-{Guid.NewGuid():N}.zip");
        using var zip = new FileStream(cache, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        await Receive(release.Download, zip, release.Package.Size, progress, timeout.Token).ConfigureAwait(false);
        return await Prepare(release, zip, target, current, timeout.Token).ConfigureAwait(false);
    }

    internal static void VerifyFile(Stream stream, string expected)
    {
        stream.Position = 0;
        var actual = Convert.ToHexString(SHA256.HashData(stream));
        if (!actual.Equals(expected,StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("El archivo difiere de la versión firmada.");
        stream.Position = 0;
    }

    internal static async Task<PendingUpdate> Prepare(Release release, Stream zip, string target, Version current, CancellationToken token)
    {
        if (release.Version <= current || zip.Length != release.Package.Size)
            throw new InvalidDataException("Versión o tamaño incorrectos.");
        VerifyFile(zip, release.Package.Sha256);
        target = Path.GetFullPath(target);
        var directory = Path.GetDirectoryName(target)!;
        if (!Path.GetFileName(target).Equals("Croma.exe", StringComparison.OrdinalIgnoreCase) ||
            new Uri(target).IsUnc || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Usa una carpeta local de Croma.");
        PendingUpdate.RequireVersion(target, current);
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen:true);
        var entries = archive.Entries.Where(x => x.FullName.Equals("Croma.exe",StringComparison.OrdinalIgnoreCase)).ToArray();
        if (entries.Length != 1 || entries[0].Length is <= 0 or > MaxExe)
            throw new InvalidDataException("El ZIP no contiene una aplicación válida.");
        var stage = Path.Combine(directory, $"Croma-{Guid.NewGuid():N}.tmp.exe");
        var pending = new PendingUpdate(target, stage, release, current);
        try
        {
            using (var dest = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            using (var source = entries[0].Open())
            {
                await CopyBounded(source, dest, entries[0].Length, null, token).ConfigureAwait(false);
                dest.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            using var guard = File.Open(stage, FileMode.Open, FileAccess.Read, FileShare.Read);
            VerifyFile(guard, release.Package.ExeSha256);
            PendingUpdate.RequireVersion(stage, release.Version);
            using var probe = Process.Start(new ProcessStartInfo(stage)
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = directory, ArgumentList = { "--comprobar", release.Edition }
            }) ?? throw new IOException("No se pudo comprobar el arranque.");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(35));
            try { await probe.WaitForExitAsync(deadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                if (!probe.HasExited) { probe.Kill(); await probe.WaitForExitAsync().ConfigureAwait(false); }
                throw;
            }
            if (probe.ExitCode != 0) throw new InvalidDataException("La nueva versión no pudo arrancar.");
            return pending;
        }
        catch { pending.Dispose(); throw; }
    }
}

internal sealed class PendingUpdate(string target, string stage, Updates.Release release, Version current) : IDisposable
{
    public Version Version => release.Version;
    internal static void RequireVersion(string file, Version expected)
    {
        if ((File.GetAttributes(file) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
            throw new IOException("La aplicación es de solo lectura o un enlace.");
        var info = FileVersionInfo.GetVersionInfo(file);
        if (info.ProductName != "Croma" || info.ProductVersion?.Split('+')[0] != expected.ToString(3))
            throw new IOException("La versión del archivo ha cambiado.");
    }
    public string Apply()
    {
        RequireVersion(target, current);
        RequireVersion(stage, Version);
        using (var candidate = File.OpenRead(stage)) Updates.VerifyFile(candidate, release.Package.ExeSha256);
        string previous = Path.Combine(Path.GetDirectoryName(target)!, $"Croma-{current}-{Guid.NewGuid():N}.exe.bak");
        // Mapped Windows executables can be renamed, but some filesystems deny ReplaceFile.
        try { File.Replace(stage, target, previous); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // ReplaceFile can fail after Windows has already moved the old name.
            if (!File.Exists(target) && File.Exists(previous)) File.Move(previous, target);
            if (!File.Exists(stage) || !File.Exists(target) || File.Exists(previous)) throw;
            File.Move(target, previous);
            try { File.Move(stage, target); }
            catch
            {
                if (!File.Exists(target)) File.Move(previous, target);
                throw;
            }
        }
        return previous;
    }

    public void Dispose()
    {
        try { File.Delete(stage); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
