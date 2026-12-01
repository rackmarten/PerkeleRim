using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;
using Noggog;

namespace PerkeleRim.EspGen;

// The garage site's placements as data (tools/esp-gen/layout/README.md has the format): every
// reference esp-gen puts there, by a stable name, its base object as "master:formid", its world position
// and its rotation in degrees as the Creation Kit shows them, so the layout can be arranged in the
// Creation Kit and exported back. esp-gen reads it (--layout) instead of computing the placements, or
// writes what it computed (--write-layout) to seed it.
sealed class Layout
{
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("disable")] public List<Disabled> Disable { get; set; } = new();
    [JsonPropertyName("pieces")] public List<Piece> Pieces { get; set; } = new();

    public sealed class Disabled
    {
        [JsonPropertyName("master")] public string Master { get; set; } = "";
        [JsonPropertyName("ref")] public string Ref { get; set; } = "";
        [JsonPropertyName("label")] public string? Label { get; set; }
    }

    public sealed class Piece
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("base")] public string Base { get; set; } = "";
        [JsonPropertyName("label")] public string? Label { get; set; }
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("persistent")] public bool? Persistent { get; set; }
        [JsonPropertyName("list")] public string? List { get; set; }
        [JsonPropertyName("pos")] public float[] Pos { get; set; } = new float[3];
        [JsonPropertyName("rot")] public float[] Rot { get; set; } = new float[3];
        [JsonPropertyName("scale")] public float? Scale { get; set; }
        [JsonPropertyName("radius")] public float? Radius { get; set; }
        [JsonPropertyName("fade")] public float? Fade { get; set; }
    }

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Layout Load(string path) =>
        JsonSerializer.Deserialize<Layout>(File.ReadAllText(path), Options) ?? throw new InvalidDataException($"{path}: empty layout");

    // One piece per line keeps the file diffable: the arrays inline, two decimals.
    public void Save(string path) => File.WriteAllText(path, ToText());

    public string ToText()
    {
        using var w = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        w.WriteLine("{");
        w.WriteLine($"  \"version\": {Version},");
        w.WriteLine("  \"disable\": [");
        for (int i = 0; i < Disable.Count; i++)
        {
            var d = Disable[i];
            w.WriteLine($"    {{\"master\": {Q(d.Master)}, \"ref\": {Q(d.Ref)}" + (d.Label != null ? $", \"label\": {Q(d.Label)}" : "") + "}" + (i + 1 < Disable.Count ? "," : ""));
        }
        w.WriteLine("  ],");
        w.WriteLine("  \"pieces\": [");
        for (int i = 0; i < Pieces.Count; i++)
        {
            var p = Pieces[i];
            var parts = new List<string> { $"\"name\": {Q(p.Name)}", $"\"base\": {Q(p.Base)}" };
            if (p.Label != null) parts.Add($"\"label\": {Q(p.Label)}");
            if (p.Id != null) parts.Add($"\"id\": {Q(p.Id)}");
            if (p.Persistent == true) parts.Add("\"persistent\": true");
            if (p.List != null) parts.Add($"\"list\": {Q(p.List)}");
            parts.Add($"\"pos\": [{N(p.Pos[0])}, {N(p.Pos[1])}, {N(p.Pos[2])}]");
            parts.Add($"\"rot\": [{N(p.Rot[0])}, {N(p.Rot[1])}, {N(p.Rot[2])}]");
            if (p.Scale != null) parts.Add($"\"scale\": {N(p.Scale.Value)}");
            if (p.Radius != null) parts.Add($"\"radius\": {N(p.Radius.Value)}");
            if (p.Fade != null) parts.Add($"\"fade\": {N(p.Fade.Value)}");
            w.WriteLine("    {" + string.Join(", ", parts) + "}" + (i + 1 < Pieces.Count ? "," : ""));
        }
        w.WriteLine("  ]");
        w.WriteLine("}");
        return w.ToString();
    }

    static string Q(string s) => JsonSerializer.Serialize(s);
    static string N(float f) => Math.Round(f, 2).ToString("0.##", CultureInfo.InvariantCulture);

    public static string FormRef(FormKey key) => $"{key.ModKey.FileName}:0x{key.ID:X6}";

    public static FormKey ParseForm(string text, ModKey self)
    {
        int colon = text.LastIndexOf(':');
        if (colon <= 0) throw new InvalidDataException($"'{text}': want master:formid");
        var master = text[..colon];
        var id = Convert.ToUInt32(text[(colon + 1)..], 16);
        var key = string.Equals(master, self.FileName, StringComparison.OrdinalIgnoreCase) ? self : ModKey.FromFileName(master);
        return new FormKey(key, id & 0xFFFFFF);
    }

    public static float Deg(float rad) => rad * 180f / MathF.PI;
    public static float Rad(float deg) => deg * MathF.PI / 180f;

    // A placed reference as a piece.
    public static Piece From(PlacedObject p, string name, string? label, string? list, bool fixedId) => new()
    {
        Name = name,
        Base = FormRef(p.Base.FormKey),
        Label = label,
        Id = fixedId ? $"0x{p.FormKey.ID:X3}" : null,
        Persistent = (p.MajorRecordFlagsRaw & (int)PlacedObject.StaticMajorFlag.Persistent) != 0 ? true : null,
        List = list,
        Pos = new[] { p.Placement!.Position.X, p.Placement.Position.Y, p.Placement.Position.Z },
        Rot = new[] { Deg(p.Placement.Rotation.X), Deg(p.Placement.Rotation.Y), Deg(p.Placement.Rotation.Z) },
        Scale = p.Scale,
        Radius = p.Radius,
        Fade = p.LightData?.FadeOffset,
    };

    // The references, with their form ids: a piece's own id when it has one, else the next free one in
    // the ranges given (skipping every fixed id). The name becomes the reference's Editor ID.
    public List<(Piece Piece, PlacedObject Ref)> Build(ModKey self, IEnumerable<(uint From, uint To)> ranges)
    {
        var fixedIds = new HashSet<uint>(Pieces.Where(p => p.Id != null).Select(p => Convert.ToUInt32(p.Id, 16)));
        var names = new HashSet<string>();
        var usedIds = new HashSet<uint>();
        var free = ranges.SelectMany(r => Enumerable.Range((int)r.From, (int)(r.To - r.From + 1)).Select(i => (uint)i)).Where(i => !fixedIds.Contains(i)).GetEnumerator();
        var result = new List<(Piece, PlacedObject)>();
        foreach (var p in Pieces)
        {
            if (!names.Add(p.Name)) throw new InvalidDataException($"layout: the name {p.Name} twice");
            uint id;
            if (p.Id != null)
            {
                id = Convert.ToUInt32(p.Id, 16);
                if (!ranges.Any(r => id >= r.From && id <= r.To)) throw new InvalidDataException($"layout: {p.Name}'s id 0x{id:X3} outside the garage site's ranges");
                if (!usedIds.Add(id)) throw new InvalidDataException($"layout: the id 0x{id:X3} twice");
            }
            else if (free.MoveNext()) id = free.Current;
            else throw new InvalidDataException("layout: more pieces than form ids for them");
            var placed = new PlacedObject(new FormKey(self, id), SkyrimRelease.SkyrimSE)
            {
                EditorID = p.Name,
                Base = new FormLinkNullable<IPlaceableObjectGetter>(ParseForm(p.Base, self)),
                Placement = new Placement
                {
                    Position = new P3Float(p.Pos[0], p.Pos[1], p.Pos[2]),
                    Rotation = new P3Float(Rad(p.Rot[0]), Rad(p.Rot[1]), Rad(p.Rot[2])),
                },
            };
            if (p.Scale is float scale && scale != 1f) placed.Scale = scale;
            if (p.Radius is float radius) placed.Radius = radius;
            if (p.Fade is float fade) placed.LightData = new LightData { FadeOffset = fade };
            if (p.Persistent == true) placed.MajorRecordFlagsRaw |= (int)PlacedObject.StaticMajorFlag.Persistent;
            result.Add((p, placed));
        }
        return result;
    }
}
