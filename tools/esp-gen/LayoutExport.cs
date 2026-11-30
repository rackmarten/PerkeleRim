// The Creation Kit round trip for a layout file (layout/*.json, its README has the format): seed turns
// the layout into the scratch plugin's pieces, export turns what the CK saved back into the layout.
// Export keeps the layout's order and every field the CK doesn't know (id, label, radius), matches
// pieces by name (the reference's Editor ID), and leaves a value as it was written unless the CK
// actually moved it, so an untouched piece exports byte for byte and diffs show only real changes.

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Mutagen.Bethesda.Plugins;
using Noggog;

namespace PerkeleRim.EspGen;

public static class LayoutExport
{
    static FormKey ParseForm(string text)
    {
        int colon = text.LastIndexOf(':');
        if (colon < 0) throw new FormatException($"{text}: not master:formid");
        return new FormKey(ModKey.FromFileName(text[..colon]), Convert.ToUInt32(text[(colon + 1)..], 16));
    }

    static FormKey ParseRef(JsonNode entry) =>
        new(ModKey.FromFileName((string)entry["master"]!), Convert.ToUInt32((string)entry["ref"]!, 16));

    static float Radians(double degrees) => (float)(degrees * Math.PI / 180.0);

    static float[] Vector(JsonNode? node, float fallback = 0f) =>
        node is JsonArray a ? a.Select(v => (float)(double)v!).ToArray() : new[] { fallback, fallback, fallback };

    /// <summary>The layout's pieces for the scratch plugin, and the vanilla references it turns off.</summary>
    public static (List<SeedPiece> Pieces, List<FormKey> Disabled) Seed(JsonObject layout)
    {
        var pieces = new List<SeedPiece>();
        foreach (var piece in (JsonArray)layout["pieces"]!)
        {
            var pos = Vector(piece!["pos"]);
            var rot = Vector(piece["rot"]);
            pieces.Add(new SeedPiece((string)piece["name"]!, ParseForm((string)piece["base"]!),
                new P3Float(pos[0], pos[1], pos[2]), new P3Float(Radians(rot[0]), Radians(rot[1]), Radians(rot[2])),
                piece["scale"] is { } s ? (float)(double)s : 1f, piece["persistent"] is { } p && (bool)p,
                piece["radius"] is { } r ? (float)(double)r : null));
        }
        var disabled = ((JsonArray?)layout["disable"] ?? new JsonArray()).Select(d => ParseRef(d!)).ToList();
        return (pieces, disabled);
    }

    /// <summary>The layout with the scratch plugin's pieces put back. <paramref name="label"/> names a base
    /// object (its editor id) for pieces new to the layout, or null. What it couldn't take goes to
    /// <paramref name="notes"/>, with what changed.</summary>
    public static JsonObject Export(JsonObject layout, IReadOnlyList<PlacedPiece> read, Func<FormKey, string?> label, List<string> notes)
    {
        var result = (JsonObject)layout.DeepClone();
        var oldPieces = (JsonArray)layout["pieces"]!;
        var byName = new Dictionary<string, PlacedPiece>();
        var fresh = new List<PlacedPiece>();
        var names = new HashSet<string>(oldPieces.Select(p => (string)p!["name"]!));
        foreach (var p in read.Where(p => p.IsNew))
        {
            if (p.EditorId != null && names.Contains(p.EditorId) && byName.TryAdd(p.EditorId, p)) continue;
            if (p.EditorId != null && byName.ContainsKey(p.EditorId))
                notes.Add($"{p.EditorId} is on two pieces (a copy keeps the Editor ID): the second becomes a new piece");
            fresh.Add(p);
        }

        var pieces = new JsonArray();
        foreach (var old in oldPieces)
        {
            var name = (string)old!["name"]!;
            if (!byName.TryGetValue(name, out var p))
            {
                if (old["id"] != null)
                {
                    notes.Add($"{name} is missing, but it has a fixed id ({old["id"]}) the plugin and old saves look up: kept as it was");
                    pieces.Add(old.DeepClone());
                }
                else notes.Add($"{name} removed");
                continue;
            }
            var piece = (JsonObject)old.DeepClone();
            bool changed = false;
            if (p.Base != ParseForm((string)old["base"]!))
            {
                piece["base"] = PlacedReader.Name(p.Base);
                piece.Remove("label");
                if (label(p.Base) is { } l) piece["label"] = l;
                changed = true;
            }
            changed |= Put(piece, "pos", Vector(old["pos"]), new[] { p.Position.X, p.Position.Y, p.Position.Z }, v => v, 2);
            var rot = Vector(old["rot"]);
            changed |= Put(piece, "rot", rot, new[] { p.Rotation.X, p.Rotation.Y, p.Rotation.Z }, d => Radians(d), 3, true);
            float oldScale = old["scale"] is { } s ? (float)(double)s : 1f;
            if (p.Scale != oldScale)
            {
                piece["scale"] = Round(p.Scale, 4);
                changed = true;
            }
            if (changed) notes.Add($"{name} changed");
            pieces.Add(Order(piece));
        }

        var taken = new HashSet<string>(pieces.Select(p => (string)p!["name"]!));
        foreach (var p in fresh)
        {
            var l = label(p.Base);
            var name = p.EditorId;
            if (name == null || taken.Contains(name))
            {
                var stem = l ?? $"{p.Base.ModKey.Name}{p.Base.ID:X6}";
                int n = 1;
                while (taken.Contains($"{stem}{n}")) n++;
                name = $"{stem}{n}";
            }
            taken.Add(name);
            var piece = new JsonObject { ["name"] = name, ["base"] = PlacedReader.Name(p.Base) };
            if (l != null) piece["label"] = l;
            if (p.Persistent) piece["persistent"] = true;
            piece["pos"] = new JsonArray(Round(p.Position.X, 2), Round(p.Position.Y, 2), Round(p.Position.Z, 2));
            piece["rot"] = new JsonArray(Degrees(p.Rotation.X), Degrees(p.Rotation.Y), Degrees(p.Rotation.Z));
            if (p.Scale != 1f) piece["scale"] = Round(p.Scale, 4);
            if (p.Radius is { } r) piece["radius"] = r;
            pieces.Add(piece);
            notes.Add($"{name} added");
        }
        result["pieces"] = pieces;

        // Vanilla references turned off: the layout's, in its order, then new ones; a reference turned back on goes.
        var off = read.Where(p => !p.IsNew && (p.Disabled || p.Deleted)).ToList();
        foreach (var p in read.Where(p => !p.IsNew && !p.Disabled && !p.Deleted))
            notes.Add($"{PlacedReader.Name(p.Ref)} ({label(p.Base) ?? PlacedReader.Name(p.Base)}) is a vanilla reference the CK changed but didn't disable: not exported (only Initially Disabled is)");
        foreach (var p in off.Where(p => p.Deleted))
            notes.Add($"{PlacedReader.Name(p.Ref)} was deleted in the CK: exported as disabled (use Initially Disabled instead)");
        var disable = new JsonArray();
        var offKeys = off.Select(p => p.Ref).ToHashSet();
        foreach (var d in (JsonArray?)layout["disable"] ?? new JsonArray())
        {
            if (offKeys.Remove(ParseRef(d!))) disable.Add(d!.DeepClone());
            else notes.Add($"{d!["master"]}:{d["ref"]} turned back on");
        }
        foreach (var p in off.Where(p => offKeys.Contains(p.Ref)))
        {
            var entry = new JsonObject { ["master"] = p.Ref.ModKey.FileName.String, ["ref"] = $"0x{p.Ref.ID:X6}" };
            if (label(p.Base) is { } l) entry["label"] = l;
            disable.Add(entry);
            notes.Add($"{PlacedReader.Name(p.Ref)} disabled");
        }
        result["disable"] = disable;
        return Order(result);
    }

    // Writes the CK's value into piece[key] unless it is what the layout's own value comes to in the
    // plugin (to float precision): then the layout's text stays.
    static bool Put(JsonObject piece, string key, float[] old, float[] now, Func<float, float> toPlugin, int digits, bool degrees = false)
    {
        bool same = true;
        for (int i = 0; i < 3; i++)
            same &= MathF.Abs(toPlugin(old[i]) - now[i]) <= (degrees ? 1e-6f : MathF.Max(1e-3f, MathF.Abs(now[i]) * 1e-7f));
        if (same) return false;
        piece[key] = degrees
            ? new JsonArray(Degrees(now[0]), Degrees(now[1]), Degrees(now[2]))
            : new JsonArray(Round(now[0], digits), Round(now[1], digits), Round(now[2], digits));
        return true;
    }

    // Degrees from the plugin's radians, to 0.001, 0 to 360 for the heading's sake (the CK shows them so).
    static double Degrees(float radians)
    {
        double d = Math.Round(radians * 180.0 / Math.PI, 3);
        d = ((d % 360.0) + 360.0) % 360.0;
        return Math.Round(d, 3) == 360.0 ? 0.0 : Math.Round(d, 3);
    }

    static double Round(float value, int digits) => Math.Round((double)value, digits);

    static readonly string[] PieceOrder = { "name", "base", "label", "id", "persistent", "pos", "rot", "scale", "radius" };
    static readonly string[] FileOrder = { "version", "disable", "pieces" };

    static JsonObject Order(JsonObject o)
    {
        var order = o.ContainsKey("pieces") ? FileOrder : PieceOrder;
        var sorted = new JsonObject();
        foreach (var key in order.Concat(o.Select(kv => kv.Key).Where(k => !order.Contains(k))).ToList())
            if (o.TryGetPropertyValue(key, out var v)) { o.Remove(key); sorted[key] = v; }
        return sorted;
    }

    /// <summary>The layout as text: one line per disabled reference and per piece, so a diff shows what moved.</summary>
    public static string Format(JsonObject layout)
    {
        // {"a": 1, "b": [1, 2]}: compact JSON with a space after each colon and comma.
        static string Line(JsonNode? n) => n switch
        {
            JsonObject o => "{" + string.Join(", ", o.Select(kv => $"{JsonValue.Create(kv.Key)!.ToJsonString()}: {Line(kv.Value)}")) + "}",
            JsonArray a => "[" + string.Join(", ", a.Select(Line)) + "]",
            null => "null",
            _ => n.ToJsonString(),
        };
        var sb = new StringBuilder("{\n");
        var keys = layout.Select(kv => kv.Key).ToList();
        for (int k = 0; k < keys.Count; k++)
        {
            var value = layout[keys[k]];
            sb.Append($"  \"{keys[k]}\": ");
            if (value is JsonArray list && keys[k] is "disable" or "pieces")
            {
                if (list.Count == 0) sb.Append("[]");
                else
                {
                    sb.Append("[\n");
                    for (int i = 0; i < list.Count; i++)
                        sb.Append("    ").Append(Line(list[i])).Append(i + 1 < list.Count ? ",\n" : "\n");
                    sb.Append("  ]");
                }
            }
            else sb.Append(Line(value));
            sb.Append(k + 1 < keys.Count ? ",\n" : "\n");
        }
        return sb.Append("}\n").ToString();
    }

    public static JsonObject Load(string path) =>
        JsonNode.Parse(File.ReadAllText(path), documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!.AsObject();
}
