// The Creation Kit round trip for a layout file (layout/README.md has the format): seed turns the
// layout into the scratch plugin's pieces, export turns what the CK saved back into the layout. Export
// keeps the layout's order and what the CK doesn't know (id, label, list, radius), matches pieces by
// name (the reference's Editor ID), and changes a value only when the CK moved it past the file's
// rounding, so an untouched piece keeps its line and a diff shows only real changes.

using Mutagen.Bethesda.Plugins;
using Noggog;

namespace PerkeleRim.EspGen;

static class LayoutExport
{
    /// <summary>PerkeleRim.esp: pieces whose base it defines itself (the garage board) are seeded with a stand-in.</summary>
    public static readonly ModKey Self = ModKey.FromFileName("PerkeleRim.esp");

    /// <summary>The layout's pieces for the scratch plugin, and the vanilla references it turns off.
    /// <paramref name="standIn"/> gives a Skyrim.esm base for one of PerkeleRim.esp's own.</summary>
    public static (List<SeedPiece> Pieces, List<FormKey> Disabled) Seed(Layout layout, Func<FormKey, FormKey> standIn)
    {
        var pieces = layout.Pieces.Select(p =>
        {
            var key = Layout.ParseForm(p.Base, Self);
            return new SeedPiece(p.Name, key.ModKey == Self ? standIn(key) : key,
                new P3Float(p.Pos[0], p.Pos[1], p.Pos[2]), new P3Float(Layout.Rad(p.Rot[0]), Layout.Rad(p.Rot[1]), Layout.Rad(p.Rot[2])),
                p.Scale ?? 1f, p.Persistent == true, p.Radius);
        }).ToList();
        var disabled = layout.Disable.Select(d => new FormKey(ModKey.FromFileName(d.Master), Convert.ToUInt32(d.Ref, 16))).ToList();
        return (pieces, disabled);
    }

    /// <summary>The layout with the scratch plugin's pieces put back. <paramref name="label"/> names a base
    /// object (its editor id) for pieces new to the layout, or null. What changed, and what it couldn't take,
    /// goes to <paramref name="notes"/>.</summary>
    public static Layout Export(Layout layout, IReadOnlyList<PlacedPiece> read, Func<FormKey, string?> label, List<string> notes)
    {
        var names = layout.Pieces.Select(p => p.Name).ToHashSet();
        var byName = new Dictionary<string, PlacedPiece>();
        var fresh = new List<PlacedPiece>();
        foreach (var p in read.Where(p => p.IsNew))
        {
            if (p.EditorId != null && names.Contains(p.EditorId) && byName.TryAdd(p.EditorId, p)) continue;
            if (p.EditorId != null && byName.ContainsKey(p.EditorId))
                notes.Add($"{p.EditorId} is on two pieces (a copy keeps the Editor ID): the second becomes a new piece");
            fresh.Add(p);
        }

        var result = new Layout { Version = layout.Version };
        foreach (var old in layout.Pieces)
        {
            if (!byName.TryGetValue(old.Name, out var p))
            {
                if (old.Id != null)
                {
                    notes.Add($"{old.Name} is missing, but it has a fixed id ({old.Id}) the plugin and old saves look up: kept as it was");
                    result.Pieces.Add(old);
                }
                else notes.Add($"{old.Name} removed");
                continue;
            }
            var piece = Copy(old);
            bool changed = false;
            // A base of PerkeleRim.esp's own was seeded as a stand-in: it stays.
            if (Layout.ParseForm(old.Base, Self).ModKey != Self && Layout.FormRef(p.Base) != old.Base)
            {
                piece.Base = Layout.FormRef(p.Base);
                piece.Label = label(p.Base);
                changed = true;
            }
            var pos = new[] { p.Position.X, p.Position.Y, p.Position.Z };
            if (Enumerable.Range(0, 3).Any(i => Math.Round(pos[i], 2) != Math.Round(old.Pos[i], 2)))
            {
                piece.Pos = pos;
                changed = true;
            }
            var rot = Degrees(p.Rotation);
            if (Enumerable.Range(0, 3).Any(i => AngleApart(rot[i], old.Rot[i]) >= 0.005f))
            {
                piece.Rot = rot;
                changed = true;
            }
            if (Math.Round(p.Scale, 2) != Math.Round(old.Scale ?? 1f, 2))
            {
                piece.Scale = p.Scale == 1f ? null : p.Scale;
                changed = true;
            }
            if (changed) notes.Add($"{old.Name} changed");
            result.Pieces.Add(piece);
        }

        var taken = result.Pieces.Select(p => p.Name).ToHashSet();
        foreach (var p in fresh)
        {
            var l = label(p.Base);
            var name = p.EditorId;
            if (name == null || taken.Contains(name))
            {
                var stem = "PerkeleRimGarage" + (l ?? $"{p.Base.ModKey.Name}{p.Base.ID:X6}");
                int n = 1;
                while (taken.Contains($"{stem}{n:00}")) n++;
                name = $"{stem}{n:00}";
            }
            taken.Add(name);
            result.Pieces.Add(new Layout.Piece
            {
                Name = name,
                Base = Layout.FormRef(p.Base),
                Label = l,
                Persistent = p.Persistent ? true : null,
                Pos = new[] { p.Position.X, p.Position.Y, p.Position.Z },
                Rot = Degrees(p.Rotation),
                Scale = p.Scale == 1f ? null : p.Scale,
                Radius = p.Radius,
            });
            notes.Add($"{name} added");
        }

        // Vanilla references turned off: the layout's in its order, then new ones; one turned back on goes.
        var off = read.Where(p => !p.IsNew && (p.Disabled || p.Deleted)).ToList();
        foreach (var p in read.Where(p => !p.IsNew && !p.Disabled && !p.Deleted))
            notes.Add($"{Layout.FormRef(p.Ref)} ({label(p.Base) ?? Layout.FormRef(p.Base)}) is a vanilla reference the CK changed but didn't disable: not exported (only Initially Disabled is)");
        foreach (var p in off.Where(p => p.Deleted))
            notes.Add($"{Layout.FormRef(p.Ref)} was deleted in the CK: exported as disabled (use Initially Disabled instead)");
        var offKeys = off.Select(p => p.Ref).ToHashSet();
        foreach (var d in layout.Disable)
        {
            if (offKeys.Remove(new FormKey(ModKey.FromFileName(d.Master), Convert.ToUInt32(d.Ref, 16)))) result.Disable.Add(d);
            else notes.Add($"{d.Master}:{d.Ref} turned back on");
        }
        foreach (var p in off.Where(p => offKeys.Contains(p.Ref)))
        {
            result.Disable.Add(new Layout.Disabled { Master = p.Ref.ModKey.FileName, Ref = $"0x{p.Ref.ID:X6}", Label = label(p.Base) });
            notes.Add($"{Layout.FormRef(p.Ref)} disabled");
        }
        return result;
    }

    /// <summary>The Satsuma's slot map (msc/src/Link/SatsumaBay.cs) puts parts on the shelves where it expects
    /// them, measured from the bay marker (0xD00), and esp-gen refuses a layout without a shelf piece at each.
    /// One line per shelf of the map that has none, with where the nearest shelf piece now stands in the bay's
    /// frame: the numbers to put in SatsumaBay.Shelves if the move was meant.</summary>
    public static List<string> ShelfMismatches(Layout layout, FormKey shelfBase)
    {
        var problems = new List<string>();
        var bay = layout.Pieces.FirstOrDefault(p => p.Id != null && Convert.ToUInt32(p.Id, 16) == 0xD00);
        if (bay == null) return new List<string> { "no Satsuma bay marker (id 0xD00): esp-gen needs it" };
        float h = Layout.Rad(bay.Rot[2]), s = MathF.Sin(h), c = MathF.Cos(h);
        var shelves = layout.Pieces.Where(p => Layout.ParseForm(p.Base, Self) == shelfBase).ToList();
        for (int i = 0; i < SatsumaBay.Shelves.Length; i++)
        {
            var shelf = SatsumaBay.Shelves[i];
            SatsumaBay.ToWorld(shelf.X, shelf.Y, 0f, bay.Pos[0], bay.Pos[1], bay.Pos[2], h, out var x, out var y, out _);
            if (shelves.Any(p => MathF.Abs(p.Pos[0] - x) < 8f && MathF.Abs(p.Pos[1] - y) < 8f)) continue;
            var line = $"Satsuma shelf {i} ({shelf.Section}, bay {shelf.X:0},{shelf.Y:0}) has no {SatsumaBay.ShelfPiece} at world {x:0},{y:0}";
            var nearest = shelves.OrderBy(p => (p.Pos[0] - x) * (p.Pos[0] - x) + (p.Pos[1] - y) * (p.Pos[1] - y)).FirstOrDefault();
            if (nearest != null)
            {
                float dx = nearest.Pos[0] - bay.Pos[0], dy = nearest.Pos[1] - bay.Pos[1];
                float far = MathF.Sqrt((nearest.Pos[0] - x) * (nearest.Pos[0] - x) + (nearest.Pos[1] - y) * (nearest.Pos[1] - y));
                line += $"; the nearest, {nearest.Name}, is {far:0} away at bay {dx * s + dy * c:0},{-dx * c + dy * s:0}";
            }
            problems.Add(line);
        }
        return problems;
    }

    static Layout.Piece Copy(Layout.Piece p) => new()
    {
        Name = p.Name, Base = p.Base, Label = p.Label, Id = p.Id, Persistent = p.Persistent, List = p.List,
        Pos = (float[])p.Pos.Clone(), Rot = (float[])p.Rot.Clone(), Scale = p.Scale, Radius = p.Radius,
    };

    // Degrees from the plugin's radians, 0 to 360 as the CK shows them.
    static float[] Degrees(P3Float radians) => new[] { radians.X, radians.Y, radians.Z }
        .Select(r => { float d = Layout.Deg(r) % 360f; if (d < 0f) d += 360f; return MathF.Round(d, 2) >= 360f ? 0f : d; }).ToArray();

    static float AngleApart(float a, float b)
    {
        float d = MathF.Abs(a - b) % 360f;
        return MathF.Min(d, 360f - d);
    }
}
