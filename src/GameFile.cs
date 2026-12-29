using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Croma;

internal sealed class GameFile
{
    internal static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Croma");
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex RustLine = new(@"^([ \t]*)([\w.]+)([ \t]+"")([^""\r\n]*)(""[ \t]*)(?=\r?$)", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex MinecraftLine = new(@"^([ \t]*)([\w.]+)(:)([^\r\n]*?)()(?=\r?$)", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex IniLine = new(@"^([ \t]*)([\w.]+)([ \t]*=[ \t]*)([^#;\r\n]*?)([ \t]*(?:[#;][^\r\n]*)?)(?=\r?$)", RegexOptions.Multiline | RegexOptions.Compiled);
    private readonly Target target;
    private readonly string snapshot, statePath;
    private readonly Dictionary<string,string> current = new();
    private readonly Dictionary<string,string> baseline;
    private readonly List<Change> saved;
    private readonly Regex lines;
    private readonly bool hasBom;

    public GameFile(Target target, string? backupRoot = null)
    {
        this.target = target;
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.FileName.ToUpperInvariant())));
        statePath = Path.Combine(backupRoot ?? Path.Combine(Data,"Perfiles"), id + ".json");
        if (new FileInfo(target.FileName).Length > 4_000_000) throw new InvalidDataException("El archivo es demasiado grande.");
        var bytes = File.ReadAllBytes(target.FileName);
        hasBom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        snapshot = Utf8.GetString(bytes.AsSpan(hasBom ? 3 : 0));
        if (snapshot.IndexOf('\0') >= 0) throw new InvalidDataException("El formato del archivo no es compatible.");
        lines = target.Game switch { Game.Rust => RustLine, Game.Anachronic => IniLine, _ => MinecraftLine };
        var allowed = Presets.Options(target.Game).Select(o => o.Key).ToHashSet();
        foreach (Match m in lines.Matches(snapshot))
        {
            var key = m.Groups[2].Value;
            if (allowed.Contains(key) && !current.TryAdd(key, m.Groups[4].Value))
                throw new InvalidDataException("La opción " + key + " está duplicada. No se modificará el archivo.");
        }
        bool known = target.Game switch
        {
            Game.Rust => current.ContainsKey("graphics.shadowmode"),
            Game.Anachronic => current.ContainsKey("upscaler_mode") && current.ContainsKey("draw_scale") &&
                current.ContainsKey("texture_detail") && Regex.IsMatch(snapshot, @"(?im)^[ \t]*\[picture\][ \t]*\r?$"),
            _ => current.ContainsKey("renderDistance")
        };
        if (current.Count < 3 || !known)
            throw new InvalidDataException("No se reconoce la configuración. Abre el juego una vez y ciérralo.");
        saved = File.Exists(statePath) ? JsonSerializer.Deserialize<List<Change>>(File.ReadAllText(statePath)) ??
            throw new InvalidDataException("No se puede leer la copia de ajustes.") : [];
        baseline = new(current);
        foreach (var old in saved)
        {
            if (!allowed.Contains(old.Key) || old.Before.IndexOfAny(['\r', '\n','\0']) >= 0 ||
                (target.Game == Game.Rust && old.Before.Contains('"')))
                throw new InvalidDataException("La copia no es compatible con este juego.");
            // A later manual edit takes precedence over Croma's copy.
            if (current.TryGetValue(old.Key, out var value) && value == old.After) baseline[old.Key] = old.Before;
        }
    }

    private List<Change> Desired(bool max, bool undo) => undo ? [] : Presets.Plan(target.Game, baseline, max);
    public List<Change> Plan(bool max, bool undo = false)
    {
        var next = Desired(max, undo).ToDictionary(x => x.Key, x => x.After);
        var changes = new List<Change>();
        foreach (var option in Presets.Options(target.Game))
        {
            if (!current.TryGetValue(option.Key, out var before)) continue;
            var after = next.GetValueOrDefault(option.Key, baseline[option.Key]);
            if (after != before) changes.Add(new Change(option.Key, option.Label, before, after));
        }
        return changes;
    }

    public string Render(List<Change> changes)
    {
        var map = changes.ToDictionary(x => x.Key, x => x.After);
        return lines.Replace(snapshot, m => map.TryGetValue(m.Groups[2].Value, out var after)
            ? m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + after + m.Groups[5].Value
            : m.Value);
    }

    public void Apply(bool maximum, bool undo, bool checkRunning = true)
    {
        var changes = Plan(maximum, undo);
        if (changes.Count == 0) return;
        if (checkRunning) target.RequireClosed();
        var path = target.FileName;
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
            throw new IOException("El archivo es de solo lectura o es un enlace. No se ha modificado.");
        var desired = Desired(maximum, undo);
        var newText = Render(changes);
        var temp = path + ".croma-" + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        try
        {
            File.WriteAllText(temp, newText, new UTF8Encoding(hasBom, true));
            using var guard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(guard, Utf8, true);
            if (reader.ReadToEnd() != snapshot)
                throw new IOException("Los ajustes han cambiado. Revisa la lista actualizada y vuelve a intentarlo.");
            // Save only the values we touch. Other settings, accounts and keys never enter the backup.
            if (!undo)
            {
                var history = saved.Concat(desired).Distinct().ToList();
                SaveState(history);
            }
            File.Replace(temp, path, null);
            if (desired.Count == 0) File.Delete(statePath);
            else SaveState(desired);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private void SaveState(List<Change> changes)
    {
        var temp = statePath + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(changes, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, statePath, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
