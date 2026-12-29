using Croma;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

internal static class UpdateChecks
{
    static void Check(bool value, string reason)
    {
        if (!value) throw new Exception(reason);
    }
    static void Reject(Action operation)
    {
        try { operation(); }
        catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidDataException) { return; }
        throw new Exception("Se aceptó un paquete inválido.");
    }

    public static void Offline()
    {
        using var demo = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var package = new Updates.Package(735, new string('A',64),new string('0',64));
        var release = new Updates.Manifest(Updates.Project, "3.20.1", package, package with { Size=895 });
        byte[] Sign(Updates.Manifest info)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(info);
            return JsonSerializer.SerializeToUtf8Bytes(new Updates.Envelope(bytes, demo.SignData(bytes,HashAlgorithmName.SHA256)));
        }
        var good = Sign(release);
        var lite = Updates.Verify(good, "lite", demo);
        var full = Updates.Verify(good, "full", demo);
        Check(lite.Package.Size == 735 && full.Package.Size == 895 && lite.Version > new Version(3,9,12) &&
            lite.Download.AbsoluteUri == "https://github.com/mx34443x/Croma/releases/download/v3.20.1/Croma-Windows-Lite.zip"
            && full.Zip == "Croma-Windows.zip", "Comparación de versiones o edición incorrecta.");
        Reject(()=>Updates.Parse(good,"full")); // The test key is not a trusted release key.
        Reject(()=>Updates.Verify(Sign(release with { Project="otra/cuenta" }),"lite",demo));
        Reject(()=>Updates.Verify(Sign(release with { Lite=package with { Size=Updates.MaxPackage+1 } }),"lite",demo));
        Reject(()=>Updates.Verify(Sign(release with { Lite=package with { Sha256="?" } }),"lite",demo));
        Reject(()=>Updates.Verify(good,"dev",demo));
        foreach (var tag in new[]{"3.0","v3.0.2","3.0.0-beta","03.0.0","2.3.4.5","3.0.4/"})
            Reject(()=>Updates.Verify(Sign(release with { Version=tag }),"lite",demo));
        var corrupted = JsonSerializer.Deserialize<Updates.Envelope>(good)!;
        corrupted.Data[^1] ^= 1;
        Reject(()=>Updates.Verify(JsonSerializer.SerializeToUtf8Bytes(corrupted),"full",demo));
        Reject(()=>Updates.VerifyFile(new MemoryStream([1,2,3]),package.Sha256));
        Reject(()=>Updates.CopyBounded(new MemoryStream(new byte[24]),Stream.Null,16,null,default).GetAwaiter().GetResult());
        Reject(()=>Updates.Download(lite,"Croma.exe",lite.Version,null,default).GetAwaiter().GetResult());
        Reject(()=>Updates.Download(lite,"Croma.exe",new Version(4,0,0),null,default).GetAwaiter().GetResult());
        Check(Updates.Allowed(new Uri(Updates.Feed)) && !Updates.Allowed(new Uri("http://github.com/example"))
            && !Updates.Allowed(new Uri("https://github.com.example.com/pkg"))
            && !Updates.Allowed(new Uri("https://example.com@github.com/pkg"))
            && !Updates.Allowed(new Uri("https://github.com:8999/a")), "Destino no autorizado.");
        Console.WriteLine("OK firma, integridad, versiones, ediciones, límites y redirecciones.");
    }

    public static async Task Packages(bool remote, string? baseline)
    {
        foreach (var flavor in new[] { "lite","full" })
        {
            var local = Updates.Parse(File.ReadAllBytes("Croma-update.json"), flavor);
            var release = remote ? await Updates.Latest(flavor,default) : local;
            Check(release == local && release.Version == Updates.Current,"Versión o firma distinta de la compilación local.");
            using var zip = File.OpenRead(release.Zip);
            Check(release.Package.Size == zip.Length, "Tamaño del ZIP.");
            Updates.VerifyFile(zip,release.Package.Sha256);
            using (var archive = new ZipArchive(zip,ZipArchiveMode.Read,true))
            using (var app = archive.GetEntry("Croma.exe")!.Open())
                Check(Convert.ToHexString(SHA256.HashData(app))==release.Package.ExeSha256,"Ejecutable incorrecto.");
            if (baseline != null)
            {
                var old = new Version(System.Diagnostics.FileVersionInfo.GetVersionInfo(baseline).ProductVersion!.Split('+')[0]);
                var scratch = Directory.CreateTempSubdirectory("Croma_verificacion_");
                try
                {
                    string target = Path.Combine(scratch.FullName,"Croma.exe");
                    File.Copy(baseline,target);
                    var settings = Path.Combine(scratch.FullName,"preferencias.txt");
                    File.WriteAllText(settings,"conservar");
                    using var pending = remote ? await Updates.Download(release,target,old,null,default) :
                        await Updates.Prepare(release,zip,target,old,default);
                    using var existing = File.Open(target,FileMode.Open,FileAccess.Read, FileShare.Read | FileShare.Delete);
                    string backup = pending.Apply();
                    PendingUpdate.RequireVersion(target, release.Version);
                    PendingUpdate.RequireVersion(backup, old);
                    using var updated = File.OpenRead(target);
                    Updates.VerifyFile(updated,release.Package.ExeSha256);
                    Check(File.ReadAllBytes(backup).SequenceEqual(File.ReadAllBytes(baseline)) &&
                        File.ReadAllText(settings)=="conservar","La versión anterior y los datos deben conservarse.");
                }
                finally { scratch.Delete(true); }
            }
            Console.WriteLine($"OK {flavor} {release.Version}, canal público={remote}, instalación aislada={baseline!=null}.");
        }
    }
}
