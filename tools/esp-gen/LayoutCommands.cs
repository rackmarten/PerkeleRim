// esp-gen's subcommands for buildings authored in the Creation Kit (docs/DEV_SETUP.md, "Changing the
// garage layout"):
//
//   EspGen seed --data <Skyrim Data> --layout <layout.json> --plugin <PerkeleRimLayout.esp> [--force]
//       writes the layout's pieces into the scratch plugin the CK edits
//   EspGen read --plugin <PerkeleRimLayout.esp> [--near x,y] [--radius r]
//       lists the placed objects the plugin has in Tamriel (what export takes)
//   EspGen export --data <Skyrim Data> --layout <layout.json> --plugin <PerkeleRimLayout.esp>
//       writes the scratch plugin's pieces back into the layout

using System.Globalization;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;

namespace PerkeleRim.EspGen;

public static class LayoutCommands
{
    static Dictionary<string, string> Options(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) throw new ArgumentException($"unexpected {args[i]}");
            options[args[i][2..]] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "";
        }
        return options;
    }

    static (float X, float Y)? Near(Dictionary<string, string> options)
    {
        if (!options.TryGetValue("near", out var near)) return null;
        var parts = near.Split(',');
        if (parts.Length != 2) throw new ArgumentException("--near takes x,y");
        return (float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    public static int Read(string[] args)
    {
        var options = Options(args);
        if (!options.TryGetValue("plugin", out var plugin) || plugin == "")
        {
            Console.Error.WriteLine("usage: EspGen read --plugin <PerkeleRimLayout.esp> [--near x,y] [--radius r]");
            return 2;
        }
        float radius = options.TryGetValue("radius", out var r) ? float.Parse(r, CultureInfo.InvariantCulture) : 4096f;
        var warnings = new List<string>();
        var pieces = PlacedReader.ReadFile(plugin, warnings, near: Near(options), radius: radius);
        foreach (var p in pieces)
            Console.WriteLine(Describe(p));
        foreach (var w in warnings) Console.WriteLine($"warning: {w}");
        Console.WriteLine($"{pieces.Count} placed objects");
        return 0;
    }

    public static string Describe(PlacedPiece p)
    {
        static string Deg(float radians) => (radians * 180f / MathF.PI).ToString("0.##", CultureInfo.InvariantCulture);
        static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        var what = p.IsNew ? "new" : p.Deleted ? "deleted" : p.Disabled ? "disabled" : "override";
        return $"{PlacedReader.Name(p.Ref)} {what,-8} {p.EditorId ?? "-"} base {PlacedReader.Name(p.Base)} " +
            $"at ({N(p.Position.X)}, {N(p.Position.Y)}, {N(p.Position.Z)}) rot ({Deg(p.Rotation.X)}, {Deg(p.Rotation.Y)}, {Deg(p.Rotation.Z)}) deg" +
            (p.Scale != 1f ? $" scale {N(p.Scale)}" : "") + (p.Persistent ? " persistent" : "");
    }

    static string Required(Dictionary<string, string> options, string name, string usage)
    {
        if (options.TryGetValue(name, out var value) && value != "") return value;
        throw new ArgumentException($"--{name} is missing. usage: {usage}");
    }

    const string SeedUsage = "EspGen seed --data <Skyrim Data> --layout <layout.json> --plugin <PerkeleRimLayout.esp> [--force]";
    const string ExportUsage = "EspGen export --data <Skyrim Data> --layout <layout.json> --plugin <PerkeleRimLayout.esp>";

    // The names export gave pieces the CK placed without an Editor ID, by their id in the scratch plugin, so
    // the next export (the CK may still be open, saving the same plugin) finds them under the same name. A line
    // each: "0x000805 PerkeleRimGarageCommonShelf0103". Seed starts it again.
    static string NamesPath(string plugin) => plugin + ".names";

    static Dictionary<FormKey, string> LoadNames(string plugin)
    {
        var names = new Dictionary<FormKey, string>();
        if (!File.Exists(NamesPath(plugin))) return names;
        var self = ModKey.FromFileName(Path.GetFileName(plugin));
        foreach (var line in File.ReadAllLines(NamesPath(plugin)))
        {
            var parts = line.Split(' ', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2) names[new FormKey(self, Convert.ToUInt32(parts[0], 16))] = parts[1];
        }
        return names;
    }

    /// <summary>The layout as export would write it from the scratch plugin, what changed, and the names it
    /// gave pieces the CK placed without one (with the earlier ones).</summary>
    static (string Text, List<string> Notes, Dictionary<FormKey, string> Names) Exported(string layoutPath, string plugin, ISkyrimModGetter skyrim)
    {
        var cache = skyrim.ToImmutableLinkCache();
        string? Label(FormKey key) => cache.TryResolve<ISkyrimMajorRecordGetter>(key, out var record) ? record.EditorID : null;
        var notes = new List<string>();
        var read = PlacedReader.ReadFile(plugin, notes);
        for (int i = 0; i < notes.Count; i++) notes[i] = "warning: " + notes[i];
        var known = LoadNames(plugin);
        var named = new Dictionary<FormKey, string>();
        var layout = LayoutExport.Export(Layout.Load(layoutPath), read, Label, notes, known, named);
        return (layout.ToText(), notes, named);
    }

    public static int Seed(string[] args)
    {
        var options = Options(args);
        string data = Required(options, "data", SeedUsage), layoutPath = Required(options, "layout", SeedUsage), plugin = Required(options, "plugin", SeedUsage);
        using var skyrim = SkyrimMod.CreateFromBinaryOverlay(Path.Combine(data, "Skyrim.esm"), SkyrimRelease.SkyrimSE);
        if (File.Exists(plugin) && !options.ContainsKey("force"))
        {
            var (text, notes, _) = Exported(layoutPath, plugin, skyrim);
            if (text != Layout.Load(layoutPath).ToText())
            {
                Console.Error.WriteLine($"{plugin} differs from {layoutPath} (changes not exported yet, or the layout changed since):");
                foreach (var n in notes) Console.Error.WriteLine($"  {n}");
                Console.Error.WriteLine("Export them first, or seed with --force (-Force) to throw them away.");
                return 1;
            }
        }
        // PerkeleRim.esp's own bases aren't in the CK: the board shows as the war map its model is, anything
        // else (the signs) as a heading marker. Export keeps their own base.
        var board = skyrim.Statics.First(s => s.EditorID == SatsumaBay.BoardStatic).FormKey;
        var marker = new FormKey(skyrim.ModKey, 0x000034);  // XMarkerHeading
        var (pieces, disabled) = LayoutExport.Seed(Layout.Load(layoutPath), key => key.ID == 0xDFF ? board : marker);
        ScratchPlugin.Write(ScratchPlugin.Build(skyrim, pieces, disabled), plugin);
        File.Delete(NamesPath(plugin));  // every piece has its name as its Editor ID again
        Console.WriteLine($"wrote {plugin}: {pieces.Count} pieces, {disabled.Count} vanilla references disabled");
        return 0;
    }

    /// <summary>0 done, 3 done but with warnings (something not exported, or Satsuma shelves its slot map no
    /// longer finds).</summary>
    public static int Export(string[] args)
    {
        var options = Options(args);
        string data = Required(options, "data", ExportUsage), layoutPath = Required(options, "layout", ExportUsage), plugin = Required(options, "plugin", ExportUsage);
        using var skyrim = SkyrimMod.CreateFromBinaryOverlay(Path.Combine(data, "Skyrim.esm"), SkyrimRelease.SkyrimSE);
        var (text, notes, named) = Exported(layoutPath, plugin, skyrim);
        foreach (var n in notes) Console.WriteLine($"  {n}");
        if (text == Layout.Load(layoutPath).ToText()) Console.WriteLine($"{layoutPath}: no changes");
        else
        {
            File.WriteAllText(layoutPath, text);
            Console.WriteLine($"wrote {layoutPath}");
        }
        var names = LoadNames(plugin);
        foreach (var (key, name) in named) names[key] = name;
        if (names.Count > 0)
            File.WriteAllLines(NamesPath(plugin), names.OrderBy(kv => kv.Key.ID).Select(kv => $"0x{kv.Key.ID:X6} {kv.Value}"));
        int code = notes.Any(n => n.StartsWith("warning: ")) ? 3 : 0;
        // Shelves the Satsuma's slot map no longer finds: build-esp.ps1 would stop on them.
        var shelfBase = skyrim.Statics.First(s => s.EditorID == SatsumaBay.ShelfPiece).FormKey;
        var shelves = LayoutExport.ShelfMismatches(Layout.Load(layoutPath), shelfBase);
        if (shelves.Count == 0) return code;
        Console.WriteLine($"The Satsuma's slot map (msc/src/Link/SatsumaBay.cs, Shelves) doesn't match the layout any more, so scripts/build-esp.ps1 will stop:");
        foreach (var line in shelves) Console.WriteLine($"  {line}");
        Console.WriteLine("Move those shelves back in the CK and export again, or change SatsumaBay.Shelves to the numbers above (bay frame) and run scripts/test.ps1.");
        return 3;
    }
}
