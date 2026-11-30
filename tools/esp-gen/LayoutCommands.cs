// esp-gen's subcommands for buildings authored in the Creation Kit (docs/DEV_SETUP.md, "Authoring
// buildings"):
//
//   EspGen read --plugin <PerkeleRimLayout.esp> [--near x,y] [--radius r]
//       lists the placed objects the plugin has in Tamriel (what export would take)

using System.Globalization;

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
}
