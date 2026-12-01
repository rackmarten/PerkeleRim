// A small plugin made in code the way the Creation Kit saves a scratch layout: Tamriel overridden, a
// marker in its persistent cell, pieces in an exterior cell, a vanilla reference disabled. Its base
// objects are ids in Skyrim.esm that are never looked up, so no game files are needed.

using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using Noggog;

namespace PerkeleRim.EspGen.Tests;

static class Fixture
{
    public static readonly ModKey Skyrim = ModKey.FromFileName("Skyrim.esm");
    public static readonly ModKey Layout = ModKey.FromFileName("PerkeleRimLayout.esp");
    public static readonly FormKey Shed = new(Skyrim, 0x0A1B2C);
    public static readonly FormKey Wall = new(Skyrim, 0x0D0E0F);
    public static readonly FormKey Marker = new(Skyrim, 0x000034);
    public static readonly FormKey Boulder = new(Skyrim, 0x0ABCDE);  // a vanilla reference
    public static readonly FormKey Bush = new(Skyrim, 0x0ABCDF);  // another

    public static PlacedObject Placed(FormKey key, FormKey baseObject, float x, float y, float z, float rotZ = 0f)
        => new(key, SkyrimRelease.SkyrimSE)
        {
            Base = new FormLinkNullable<IPlaceableObjectGetter>(baseObject),
            Placement = new Placement { Position = new P3Float(x, y, z), Rotation = new P3Float(0f, 0f, rotZ) },
        };

    // Vanilla cells, overridden.
    static Cell Exterior(uint id, int gx, int gy) => new(new FormKey(Skyrim, id), SkyrimRelease.SkyrimSE)
    {
        Grid = new CellGrid { Point = new P2Int(gx, gy) },
    };

    static void Add(Worldspace world, Cell cell)
    {
        var g = cell.Grid!.Point;
        static short Floor(int v, int by) => (short)Math.Floor(v / (double)by);
        var block = world.SubCells.FirstOrDefault(b => b.BlockNumberX == Floor(g.X, 32) && b.BlockNumberY == Floor(g.Y, 32));
        if (block == null) world.SubCells.Add(block = new WorldspaceBlock { BlockNumberX = Floor(g.X, 32), BlockNumberY = Floor(g.Y, 32) });
        var sub = block.Items.FirstOrDefault(s => s.BlockNumberX == Floor(g.X, 8) && s.BlockNumberY == Floor(g.Y, 8));
        if (sub == null) block.Items.Add(sub = new WorldspaceSubBlock { BlockNumberX = Floor(g.X, 8), BlockNumberY = Floor(g.Y, 8) });
        sub.Items.Add(cell);
    }

    /// <summary>Writes the fixture into <paramref name="dir"/> and returns its path.</summary>
    public static string Write(string dir)
    {
        var mod = new SkyrimMod(Layout, SkyrimRelease.SkyrimSE);
        var world = new Worldspace(new FormKey(Skyrim, 0x00003C), SkyrimRelease.SkyrimSE) { EditorID = "Tamriel" };
        world.TopCell = new Cell(new FormKey(Skyrim, 0x000D74), SkyrimRelease.SkyrimSE);
        var spawn = Placed(new FormKey(Layout, 0x800), Marker, 15790f, -14130f, -4700f, 3.6f);
        spawn.EditorID = "PerkeleRimGarageSpawnMarker";
        spawn.MajorRecordFlagsRaw |= 0x400;
        world.TopCell.Persistent.Add(spawn);

        // The garage's cell (3, -4) and one far off.
        var garage = Exterior(0x00A001, 3, -4);
        var shed = Placed(new FormKey(Layout, 0x801), Shed, 15170f, -14516f, -4720f, 5.27f);
        shed.EditorID = "GarageShed";
        garage.Temporary.Add(shed);
        var wall = Placed(new FormKey(Layout, 0x803), Wall, 15000.5f, -14600.25f, -4790f, 1.5f);
        wall.Scale = 1.25f;
        garage.Temporary.Add(wall);
        var boulder = Placed(Boulder, new FormKey(Skyrim, 0x01F00D), 15300f, -14400f, -4750f);
        boulder.MajorRecordFlagsRaw |= 0x800;  // Initially Disabled
        garage.Temporary.Add(boulder);
        garage.Temporary.Add(new PlacedNpc(new FormKey(Layout, 0x804), SkyrimRelease.SkyrimSE)
        {
            Base = new FormLinkNullable<INpcGetter>(new FormKey(Skyrim, 0x013BBF)),
            Placement = new Placement { Position = new P3Float(15100f, -14500f, -4700f) },
        });
        Add(world, garage);

        var far = Exterior(0x00A002, -20, 18);
        far.Temporary.Add(Placed(new FormKey(Layout, 0x802), Wall, -80000f, 75000f, 0f));
        Add(world, far);

        mod.Worldspaces.Add(world);
        mod.ModHeader.Stats.NextFormID = 0x805;
        var path = Path.Combine(dir, Layout.FileName);
        mod.WriteToBinary(path);
        return path;
    }

    // A stand-in for Skyrim.esm: Tamriel with its persistent cell, the garage's cell with a boulder in it, and a cell
    // next to it.
    public static SkyrimMod FakeSkyrim()
    {
        var skyrim = new SkyrimMod(Skyrim, SkyrimRelease.SkyrimSE);
        var world = new Worldspace(new FormKey(Skyrim, 0x00003C), SkyrimRelease.SkyrimSE) { EditorID = "Tamriel" };
        world.TopCell = new Cell(new FormKey(Skyrim, 0x000D74), SkyrimRelease.SkyrimSE);
        var garage = new Cell(new FormKey(Skyrim, 0x00A001), SkyrimRelease.SkyrimSE) { Grid = new CellGrid { Point = new P2Int(3, -4) } };
        garage.Temporary.Add(Placed(Boulder, new FormKey(Skyrim, 0x01F00D), 15300f, -14400f, -4750f));
        garage.Temporary.Add(Placed(Bush, new FormKey(Skyrim, 0x01F00E), 15400f, -14450f, -4740f));
        var next = new Cell(new FormKey(Skyrim, 0x00A003), SkyrimRelease.SkyrimSE) { Grid = new CellGrid { Point = new P2Int(4, -4) } };
        world.SubCells.Add(new WorldspaceBlock
        {
            BlockNumberX = 0, BlockNumberY = -1,
            Items = { new WorldspaceSubBlock { BlockNumberX = 0, BlockNumberY = -1, Items = { garage, next } } },
        });
        skyrim.Worldspaces.Add(world);
        skyrim.Statics.Add(new Static(Shed, SkyrimRelease.SkyrimSE) { EditorID = "SFarmShed01" });
        skyrim.Statics.Add(new Static(new FormKey(Skyrim, 0x01F00D), SkyrimRelease.SkyrimSE) { EditorID = "RockL03" });
        return skyrim;
    }
}
