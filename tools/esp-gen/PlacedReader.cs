// Reads the placed objects out of a plugin the Creation Kit saved (the scratch PerkeleRimLayout.esp a
// building is arranged in): every reference in one worldspace's cells, the persistent cell's too, as
// base object (master + id), position, rotation and scale, and which master references the plugin
// turns off (a boulder in the way, "Initially Disabled" in the CK). Reads only that plugin, never its
// masters, so it works on a plugin made in code without the game installed.

using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using Noggog;

namespace PerkeleRim.EspGen;

public sealed record PlacedPiece
{
    /// <summary>The reference itself: the plugin's own id for one it placed, a master's for an override.</summary>
    public required FormKey Ref { get; init; }
    /// <summary>Its editor id, when it has one (the CK's "Reference Editor ID").</summary>
    public string? EditorId { get; init; }
    /// <summary>Placed by this plugin; false when it overrides a master's reference.</summary>
    public required bool IsNew { get; init; }
    /// <summary>The base object, as its master and id.</summary>
    public required FormKey Base { get; init; }
    /// <summary>Game units, world space.</summary>
    public required P3Float Position { get; init; }
    /// <summary>Radians, Skyrim's angles (z the heading, clockwise from north). The CK shows degrees.</summary>
    public required P3Float Rotation { get; init; }
    public float Scale { get; init; } = 1f;
    /// <summary>A light's radius override, when it has one.</summary>
    public float? Radius { get; init; }
    /// <summary>"Initially Disabled": how a plugin removes a master's reference without deleting it.</summary>
    public bool Disabled { get; init; }
    /// <summary>Deleted outright (the CK's Delete on a master's reference: bad practice, treated as disabled).</summary>
    public bool Deleted { get; init; }
    public bool Persistent { get; init; }
    /// <summary>The exterior cell it is in (grid), null for the persistent cell.</summary>
    public P2Int? Cell { get; init; }
}

public static class PlacedReader
{
    // REFR record flags (UESP, "Mod File Format/REFR").
    const int DeletedFlag = 0x20, PersistentFlag = 0x400, DisabledFlag = 0x800;

    /// <summary>Every placed object of <paramref name="mod"/> in the worldspace with that editor id, sorted by
    /// reference id. With <paramref name="near"/>, only those within <paramref name="radius"/> of it (x, y).
    /// Other kinds of reference (an NPC, a hazard) are skipped and named in <paramref name="warnings"/>.</summary>
    public static List<PlacedPiece> Read(ISkyrimModGetter mod, List<string> warnings, string worldspace = "Tamriel",
        (float X, float Y)? near = null, float radius = 4096f)
    {
        var world = mod.Worldspaces.FirstOrDefault(w => w.EditorID == worldspace)
            ?? throw new InvalidOperationException($"{mod.ModKey} has nothing in the {worldspace} worldspace");
        var found = new List<PlacedPiece>();

        void Take(IPlacedGetter placed, P2Int? cell)
        {
            if (placed is not IPlacedObjectGetter obj)
            {
                warnings.Add($"{placed.FormKey} ({placed.GetType().Name.Replace("Binary", "").Replace("Overlay", "")}) skipped: only objects are read");
                return;
            }
            int flags = obj.MajorRecordFlagsRaw;
            if ((flags & DeletedFlag) != 0 && obj.FormKey.ModKey != mod.ModKey)
            {
                // The CK writes a deleted reference with nothing but its header.
                found.Add(new PlacedPiece
                {
                    Ref = obj.FormKey, IsNew = false, Base = obj.Base.FormKey, Deleted = true, Cell = cell,
                    Position = obj.Placement?.Position ?? default, Rotation = obj.Placement?.Rotation ?? default,
                });
                return;
            }
            if (obj.Placement == null || obj.Base.IsNull)
            {
                warnings.Add($"{obj.FormKey} skipped: no base object or position");
                return;
            }
            var at = obj.Placement.Position;
            if (near is { } n && MathF.Sqrt((at.X - n.X) * (at.X - n.X) + (at.Y - n.Y) * (at.Y - n.Y)) > radius) return;
            found.Add(new PlacedPiece
            {
                Ref = obj.FormKey,
                EditorId = obj.EditorID,
                IsNew = obj.FormKey.ModKey == mod.ModKey,
                Base = obj.Base.FormKey,
                Position = at,
                Rotation = obj.Placement.Rotation,
                Scale = obj.Scale ?? 1f,
                Radius = obj.Radius,
                Disabled = (flags & DisabledFlag) != 0,
                Deleted = (flags & DeletedFlag) != 0,
                Persistent = (flags & PersistentFlag) != 0,
                Cell = cell,
            });
        }

        if (world.TopCell is { } top)
            foreach (var p in top.Persistent.Concat(top.Temporary)) Take(p, null);
        foreach (var block in world.SubCells)
        foreach (var sub in block.Items)
        foreach (var cell in sub.Items)
        foreach (var p in cell.Persistent.Concat(cell.Temporary))
            Take(p, cell.Grid?.Point);

        // What the plugin placed anywhere else is never read: say so.
        int elsewhere = mod.Worldspaces.Where(w => w.EditorID != worldspace)
            .SelectMany(w => (w.TopCell == null ? Enumerable.Empty<ICellGetter>() : new[] { w.TopCell })
                .Concat(w.SubCells.SelectMany(b => b.Items).SelectMany(s => s.Items)))
            .Concat(mod.Cells.SelectMany(b => b.SubBlocks).SelectMany(s => s.Cells))
            .Sum(c => c.Persistent.Concat(c.Temporary).Count(r => r.FormKey.ModKey == mod.ModKey));
        if (elsewhere > 0) warnings.Add($"{elsewhere} references placed outside {worldspace} (an interior or another worldspace) skipped");

        found.Sort((a, b) => a.Ref.ModKey == b.Ref.ModKey
            ? a.Ref.ID.CompareTo(b.Ref.ID)
            : string.CompareOrdinal(a.Ref.ModKey.FileName, b.Ref.ModKey.FileName));
        return found;
    }

    /// <summary>Opens a plugin file and reads it (see <see cref="Read"/>).</summary>
    public static List<PlacedPiece> ReadFile(string path, List<string> warnings, string worldspace = "Tamriel",
        (float X, float Y)? near = null, float radius = 4096f)
    {
        using var mod = SkyrimMod.CreateFromBinaryOverlay(path, SkyrimRelease.SkyrimSE);
        return Read(mod, warnings, worldspace, near, radius);
    }

    /// <summary>"Skyrim.esm:0x01A2B3": how a form is named in the layout and the tools' output.</summary>
    public static string Name(FormKey key) => $"{key.ModKey.FileName}:0x{key.ID:X6}";
}
