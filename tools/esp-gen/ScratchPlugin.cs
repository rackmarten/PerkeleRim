// Writes the scratch plugin the Creation Kit edits (PerkeleRimLayout.esp, docs/DEV_SETUP.md "Changing the
// garage layout"): a layout's pieces as references in Tamriel's cells, each named by its layout name (its
// editor id, which the CK keeps and export matches back), and the vanilla references the layout turns
// off as overrides with "Initially Disabled". Only Skyrim.esm is its master.

using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using Noggog;

namespace PerkeleRim.EspGen;

public sealed record SeedPiece(string Name, FormKey Base, P3Float Position, P3Float Rotation, float Scale = 1f, bool Persistent = false, float? Radius = null);

public static class ScratchPlugin
{
    public const string FileName = "PerkeleRimLayout.esp";
    const int PersistentFlag = 0x400, DisabledFlag = 0x800;

    /// <summary>Builds the scratch plugin over <paramref name="skyrim"/> (its Tamriel and cells): the pieces from
    /// 0x800 in order, then <paramref name="disabled"/>, Skyrim's references turned off.</summary>
    public static SkyrimMod Build(ISkyrimModGetter skyrim, IEnumerable<SeedPiece> pieces, IEnumerable<FormKey> disabled)
    {
        var cache = skyrim.ToImmutableLinkCache();
        var mod = new SkyrimMod(ModKey.FromFileName(FileName), SkyrimRelease.SkyrimSE);
        mod.ModHeader.Author = "PerkeleRim";
        mod.ModHeader.Description = "Scratch plugin for arranging PerkeleRim's buildings in the Creation Kit. Written by tools/esp-gen; never enable it in the game.";
        var tamriel = skyrim.Worldspaces.First(w => w.EditorID == "Tamriel");
        var cellContexts = skyrim.EnumerateMajorRecordContexts<ICell, ICellGetter>(cache).ToList();
        ICell Override(ICellGetter cell) => cellContexts.First(c => c.Record.FormKey == cell.FormKey).GetOrAddAsOverride(mod);
        ICellGetter ExteriorAt(float x, float y)
        {
            int cx = (int)MathF.Floor(x / 4096f), cy = (int)MathF.Floor(y / 4096f);
            return tamriel.SubCells.SelectMany(b => b.Items).SelectMany(s => s.Items)
                .FirstOrDefault(c => c.Grid != null && c.Grid.Point.X == cx && c.Grid.Point.Y == cy)
                ?? throw new InvalidOperationException($"Tamriel has no cell {cx}, {cy}");
        }

        uint id = 0x800;
        foreach (var piece in pieces)
        {
            var placed = new PlacedObject(new FormKey(mod.ModKey, id++), SkyrimRelease.SkyrimSE)
            {
                EditorID = piece.Name,
                Base = new FormLinkNullable<IPlaceableObjectGetter>(piece.Base),
                Placement = new Placement { Position = piece.Position, Rotation = piece.Rotation },
            };
            if (piece.Scale != 1f) placed.Scale = piece.Scale;
            if (piece.Radius is { } radius) placed.Radius = radius;
            if (piece.Persistent)
            {
                placed.MajorRecordFlagsRaw |= PersistentFlag;
                Override(tamriel.TopCell ?? throw new InvalidOperationException("Tamriel has no persistent cell")).Persistent.Add(placed);
            }
            else Override(ExteriorAt(piece.Position.X, piece.Position.Y)).Temporary.Add(placed);
        }
        mod.ModHeader.Stats.NextFormID = id;

        foreach (var key in disabled)
        {
            var context = cache.ResolveContext<IPlacedObject, IPlacedObjectGetter>(key);
            var copy = context.GetOrAddAsOverride(mod);
            copy.MajorRecordFlagsRaw |= DisabledFlag;
        }
        return mod;
    }

    public static void Write(SkyrimMod mod, string path)
    {
        mod.ModHeader.Stats.Version = 1.7f;  // as PerkeleRim.esp: SE 1.5.97's CK and game skip 1.71
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        mod.WriteToBinary(path);
    }
}
