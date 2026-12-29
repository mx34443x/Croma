using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Croma;

internal enum Game { Rust, Minecraft, Anachronic }
internal sealed record Target(Game Game, string Name, string FileName)
{
    internal static Target FromFile(string path)
    {
        var file = new FileInfo(path);
        if (file.Name.Equals("client.cfg", StringComparison.OrdinalIgnoreCase))
            return new(Game.Rust, "Rust  ·  " + file.Directory?.Parent?.Name, file.FullName);
        if (file.Name.Equals("options.txt", StringComparison.OrdinalIgnoreCase))
            return new(Game.Minecraft, "Minecraft  ·  " + file.Directory?.Name, file.FullName);
        if (file.Name.Equals("settings.ini", StringComparison.OrdinalIgnoreCase) &&
            file.Directory?.Name.Equals("7952987A", StringComparison.OrdinalIgnoreCase) == true)
            return new(Game.Anachronic, "Anachronic  ·  " + file.Directory.Parent?.Name, file.FullName);
        throw new InvalidDataException("Elige client.cfg de Rust, options.txt de Minecraft o settings.ini de Anachronic.");
    }

    internal static List<Target> Detect()
    {
        var found = new List<Target>();
        void Add(Game game, string label, string path)
        {
            if (File.Exists(path) && !found.Any(t => string.Equals(t.FileName, path, StringComparison.OrdinalIgnoreCase)))
                found.Add(new Target(game, label, Path.GetFullPath(path)));
        }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var steam = key?.GetValue("SteamPath") as string ??
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            void Look(string path) => Add(Game.Rust, "Rust  ·  Steam", Path.Combine(path, @"steamapps\common\Rust\cfg\client.cfg"));
            Look(steam);
            var libraries = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(libraries))
                foreach (var line in File.ReadLines(libraries))
                {
                    var m = Regex.Match(line, "^\\s*\"path\"\\s*\"([^\"]+)\"");
                    if (m.Success) Look(m.Groups[1].Value.Replace(@"\\", @"\"));
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        void Instances(string path, string launcher)
        {
            try
            {
                if (!Directory.Exists(path)) return;
                foreach (var dir in new DirectoryInfo(path).EnumerateDirectories().OrderBy(d => d.Name))
                    foreach (var rel in new[]{ "options.txt", @"minecraft\options.txt", @".minecraft\options.txt" })
                        Add(Game.Minecraft, "Minecraft  ·  " + launcher + "  /  " + dir.Name, Path.Combine(dir.FullName, rel));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Instances(Path.Combine(roaming, @"ModrinthApp\profiles"), "Modrinth");
        Instances(Path.Combine(roaming, @"PrismLauncher\instances"), "Prism");
        Instances(Path.Combine(roaming, @".minecraft\instances"), "Instancias");
        Add(Game.Minecraft, "Minecraft  ·  Launcher oficial", Path.Combine(roaming, @".minecraft\options.txt"));
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Anachronic");
        Add(Game.Anachronic, "Anachronic  ·  Historia", Path.Combine(folder, @"data-series-s\7952987A\settings.ini"));
        Add(Game.Anachronic, "Anachronic  ·  Online", Path.Combine(folder, @"Online\data\7952987A\settings.ini"));
        return found;
    }

    internal void RequireClosed()
    {
        if (Game == Game.Anachronic)
        {
            foreach (string exe in new[] { "Anachronic", "larp", "shadermaker", "vimp" })
            {
                var open = Process.GetProcessesByName(exe);
                foreach (var process in open) process.Dispose();
                if (open.Length > 0) throw new InvalidOperationException("Cierra el juego, Anachronic y VI:MP antes de cambiar el perfil.");
            }
            return;
        }
        const string wait = "Cierra Minecraft antes de cambiar los ajustes.";
        if (Game == Game.Minecraft)
        {
            var logPath = Path.Combine(Path.GetDirectoryName(FileName)!, "logs", "latest.log");
            if (File.Exists(logPath))
            {
                try { using var file = File.Open(logPath, FileMode.Open, FileAccess.Read, FileShare.None); }
                catch (IOException) { throw new InvalidOperationException(wait); }
            }
        }
        string[] names = Game == Game.Rust ? ["RustClient", "Rust"] : ["javaw", "java", "Minecraft"];
        foreach (var name in names)
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (Game == Game.Rust)
                        throw new InvalidOperationException("Cierra Rust antes de cambiar los ajustes.");
                    if (name == "Minecraft" || process.MainWindowTitle.Contains("Minecraft", StringComparison.OrdinalIgnoreCase) ||
                        process.MainWindowTitle.Contains("Lunar Client", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(wait);
                }
            }
    }
}

internal record Option(string Key, string Label, string Competitive, string Fast, bool Cap = false);
internal record Change(string Key, string Label, string Before, string After)
{
    public string Title => Label;
    public string Old => Display(Before);
    public string New => Display(After);
    private string Display(string input)
    {
        var v = input.Trim('"');
        return (Key, v.ToLowerInvariant()) switch
        {
            ("particles", "0") => "Todas", ("particles","1") => "Reducidas", ("particles","2") => "Mínimas",
            ("graphics.shadowmode", "1") => "Bajas", ("graphics.shadowmode", "2") => "Medias",
            ("graphics.shadowmode", "3") => "Altas", ("graphics.shadowmode", "4") => "Muy altas",
            ("fps.limit", "-1" or "0") or ("maxFps","260") => "Sin límite",
            ("renderDistance" or "simulationDistance", _) => v + " chunks",
            ("upscaler_mode","balanced") => "Equilibrado", ("upscaler_mode","performance") => "Rendimiento",
            ("upscaler_mode","ultra performance") => "Ultra rendimiento", ("upscaler_mode","quality") => "Calidad",
            ("texture_detail","full") => "Completa", ("texture_detail","1 level down") => "Un nivel menos",
            ("texture_detail","2 levels down") => "Dos niveles menos",
            (_, "low") => "Bajo", (_, "medium") => "Medio", (_, "high") => "Alto",
            (_, "off") => "No", (_, "on") => "Sí",
            (_, "false") => "No", (_, "true") => "Sí",
            _ => v
        };
    }
}

internal static class Presets
{
    // Cap numeric workload settings rather than increasing the user's existing workload.
    private static readonly Option[] Rust =
    [
        new("graphics.shadowmode", "Calidad de sombras", "2", "1", true),
        new("graphics.shadowlights", "Luces con sombras", "1", "0", true),
        new("graphics.contactshadows", "Sombras de contacto", "False", "False"),
        new("water.reflections", "Reflejos del agua", "0", "0", true),
        new("water.quality", "Calidad del agua", "1", "0", true),
        new("reflection.planarreflections", "Reflejos planos", "False", "False"),
        new("effects.ao", "Oclusión ambiental", "False", "False"),
        new("effects.motionblur", "Desenfoque de movimiento", "False", "False"),
        new("effects.shafts", "Rayos de luz", "False", "False"),
        new("effects.bloom", "Resplandor", "", "False"),
        new("effects.lensdirt", "Suciedad de lente", "", "False"),
        new("graphics.dof", "Profundidad de campo", "False", "False"),
        new("graphics.advancedweather", "Clima avanzado", "", "False"),
        new("graphics.parallax", "Relieve de superficies", "1", "0", true),
        new("graphics.volumetric_clouds", "Nubes volumétricas", "1", "1", true),
        new("grass.displacement", "Movimiento de la hierba", "False", "False"),
        new("grass.quality", "Calidad de la hierba", "40", "20", true),
        new("particle.quality", "Calidad de partículas", "40", "20", true),
        new("tree.quality", "Calidad de los árboles", "80", "50", true),
        new("tree.meshes", "Detalle de los árboles", "60", "40", true),
        new("terrain.quality", "Detalle del terreno", "50", "25", true),
        new("mesh.quality", "Detalle de objetos", "100", "75", true),
        new("decor.quality", "Detalle del entorno", "40", "20", true),
        new("graphics.drawdistance", "Distancia de dibujado", "1800", "1200", true),
        new("graphicssettings.softparticles", "Partículas suaves", "", "False"),
        new("graphics.vsync", "Sincronización vertical", "0", "0"),
        new("graphics.vsyncmode", "Modo de sincronización", "0", "0"),
        new("fps.limit", "Límite de FPS", "", "-1")
    ];
    private static readonly Option[] Minecraft =
    [
        new("renderDistance", "Distancia de dibujado", "10", "6", true),
        new("simulationDistance", "Distancia de simulación", "6", "5", true),
        new("particles", "Partículas", "1", "2"),
        new("ao", "Iluminación suave", "", "false"),
        new("biomeBlendRadius", "Mezcla de biomas", "1", "0", true),
        new("renderClouds", "Nubes", "false", "false"),
        new("entityShadows", "Sombras de entidades", "false", "false"),
        new("improvedTransparency", "Transparencia mejorada", "false", "false"),
        new("cutoutLeaves", "Hojas transparentes", "", "false"),
        new("weatherRadius", "Radio del clima", "5", "3", true),
        new("graphicsMode", "Gráficos rápidos", "0", "0"),
        new("graphicsPreset", "Perfil de gráficos", "\"custom\"", "\"custom\""),
        new("enableVsync", "Sincronización vertical", "false", "false"),
        new("maxFps", "Límite de FPS", "", "260")
    ];

    // Only graphics keys already present. Preserve the selected display resolution,
    // rendering backend, frame generation multiplier and all game data.
    private static readonly Option[] Anachronic =
    [
        new("upscaler_mode", "Modo de escalado", "balanced", "performance"),
        new("texture_detail", "Detalle de texturas", "full", "1 level down"),
        new("draw_scale", "Distancia de dibujado", "90%", "60%"),
        new("traffic_density", "Tráfico", "75%", "40%"),
        new("crowd_density", "Peatones", "75%", "40%"),
        new("fast_simulation", "Simulación lejana reducida", "on", "on"),
        new("directional_shadow_quality", "Sombras de sol", "medium", "low"),
        new("local_shadow_quality", "Sombras locales", "medium", "low"),
        new("shadow_grass_shadows", "Sombras de hierba", "medium", "low"),
        new("reflection_quality", "Reflejos", "medium", "low"),
        new("volumetrics_quality", "Volumetría", "medium", "low"),
        new("water_quality", "Agua", "medium", "low"),
        new("particle_quality", "Partículas", "medium", "low"),
        new("deepsurface_quality", "Superficies", "medium", "low"),
        new("path_tracing", "Trazado de trayectorias", "off", "off"),
        new("rt_ultra", "Trazado de rayos ultra", "off", "off"),
        new("full_reflections", "Reflejos completos", "off", "off"),
        new("motion_blur", "Desenfoque de movimiento", "off", "off"),
        new("depth_of_field", "Profundidad de campo", "off", "off"),
        new("live_vsync", "Sincronización vertical", "", "off")
    ];
    internal static IReadOnlyList<Option> Options(Game game) => game switch
    {
        Game.Rust => Rust, Game.Minecraft => Minecraft, Game.Anachronic => Anachronic,
        _ => throw new ArgumentOutOfRangeException(nameof(game))
    };
    internal static List<Change> Plan(Game game, Dictionary<string,string> current, bool maximum)
    {
        var changes = new List<Change>();
        foreach (var opt in Options(game))
        {
            var next = maximum ? opt.Fast : opt.Competitive;
            if (next == "" || !current.TryGetValue(opt.Key, out string? value)) continue;
            if (opt.Cap && (!int.TryParse(value, out var n) || n <= int.Parse(next))) continue;
            if (opt.Key == "particles" && int.TryParse(value, out var p) && p >= int.Parse(next)) continue;
            if (opt.Key == "fps.limit" && value == "0") continue;
            if (opt.Key == "renderClouds" && value.StartsWith('"')) next = "\"false\"";
            if (opt.Key == "ao" && value is "0" or "1" or "2") next = "0";
            if (!next.Equals(value, StringComparison.OrdinalIgnoreCase))
                changes.Add(new Change(opt.Key, opt.Label, value, next));
        }
        return changes;
    }
}
