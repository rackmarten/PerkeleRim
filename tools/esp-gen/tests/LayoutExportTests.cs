using System.Text.Json.Nodes;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using Noggog;
using NUnit.Framework;

namespace PerkeleRim.EspGen.Tests;

// The CK round trip on a plugin made in code: the layout seeded into the scratch plugin, that changed as
// the CK would (moved, removed, added, a vanilla reference disabled), read back and exported.
public class LayoutExportTests
{
    const string LayoutText = """
        {
          "version": 1,
          "disable": [
            {"master": "Skyrim.esm", "ref": "0x0ABCDE", "label": "RockL03 boulder"}
          ],
          "pieces": [
            {"name": "PRGarageVanMarker", "base": "Skyrim.esm:0x000034", "label": "XMarkerHeading", "id": "0x801", "persistent": true, "pos": [15170.12, -14516.5, -4650.25], "rot": [0, 0, 301.7]},
            {"name": "PRGarageBoard", "base": "PerkeleRim.esp:0x000DFF", "label": "PerkeleRimGarageBoard", "id": "0xD01", "persistent": true, "pos": [14923.56, -14140.48, -4563], "rot": [0, 0, 301.7]},
            {"name": "PRGarageShed", "base": "Skyrim.esm:0x0A1B2C", "label": "SFarmShed01", "pos": [15170, -14516, -4720], "rot": [0, 0, 31.7]},
            {"name": "PRGarageWallBack", "base": "Skyrim.esm:0x0D0E0F", "pos": [14990.4, -14650.6, -4790], "rot": [2.5, 358.75, 121.7], "scale": 1.1},
            {"name": "PRGarageLamp", "base": "Skyrim.esm:0x0D0E10", "pos": [15100, -14500, -4600], "rot": [0, 0, 0], "radius": 520}
          ]
        }

        """;

    string dir = "";
    string LayoutPath => Path.Combine(dir, "garage.json");
    string PluginPath => Path.Combine(dir, ScratchPlugin.FileName);
    SkyrimMod skyrim = null!;

    [SetUp]
    public void Setup()
    {
        Directory.CreateDirectory(dir = Path.Combine(Path.GetTempPath(), "espgen-tests-" + Guid.NewGuid().ToString("N")));
        File.WriteAllText(LayoutPath, LayoutText);
        skyrim = Fixture.FakeSkyrim();
    }

    static FormKey StandIn(FormKey own) => Fixture.Marker;

    [TearDown]
    public void RemoveDir() => Directory.Delete(dir, true);

    SkyrimMod Seeded()
    {
        var (pieces, disabled) = LayoutExport.Seed(Layout.Load(LayoutPath), StandIn);
        return ScratchPlugin.Build(skyrim, pieces, disabled);
    }

    (string Text, List<string> Notes) Export(SkyrimMod scratch, Dictionary<FormKey, string>? names = null)
    {
        ScratchPlugin.Write(scratch, PluginPath);
        var cache = skyrim.ToImmutableLinkCache();
        var notes = new List<string>();
        var read = PlacedReader.ReadFile(PluginPath, notes);
        var named = new Dictionary<FormKey, string>();
        var layout = LayoutExport.Export(Layout.Load(LayoutPath), read, k => cache.TryResolve<ISkyrimMajorRecordGetter>(k, out var r) ? r.EditorID : null, notes,
            names, named);
        if (names != null) foreach (var (k, v) in named) names[k] = v;
        return (layout.ToText(), notes);
    }

    static Cell GarageCell(SkyrimMod scratch) =>
        scratch.Worldspaces.Single().SubCells.SelectMany(b => b.Items).SelectMany(s => s.Items).Single(c => c.Grid!.Point == new P2Int(3, -4));

    static IEnumerable<PlacedObject> Refs(SkyrimMod mod) =>
        mod.Worldspaces.Single().SubCells.SelectMany(b => b.Items).SelectMany(s => s.Items).SelectMany(c => c.Temporary).OfType<PlacedObject>()
            .Concat(mod.Worldspaces.Single().TopCell!.Persistent.OfType<PlacedObject>());

    static PlacedObject Named(SkyrimMod mod, string name) => Refs(mod).Single(r => r.EditorID == name);

    static void Remove(SkyrimMod mod, string name)
    {
        foreach (var cell in mod.Worldspaces.Single().SubCells.SelectMany(b => b.Items).SelectMany(s => s.Items).Append(mod.Worldspaces.Single().TopCell!))
        {
            cell.Temporary.RemoveWhere(r => r.EditorID == name);
            cell.Persistent.RemoveWhere(r => r.EditorID == name);
        }
    }

    [Test]
    public void SeedsTheLayoutInWorldUnitsAndRadians()
    {
        var (pieces, disabled) = LayoutExport.Seed(Layout.Load(LayoutPath), StandIn);
        Assert.That(pieces.Select(p => p.Name), Is.EqualTo(new[] { "PRGarageVanMarker", "PRGarageBoard", "PRGarageShed", "PRGarageWallBack", "PRGarageLamp" }));
        Assert.That(pieces[1].Base, Is.EqualTo(Fixture.Marker), "PerkeleRim.esp's own base as its stand-in");
        Assert.That(pieces[0].Persistent, Is.True);
        Assert.That(pieces[0].Position, Is.EqualTo(new P3Float(15170.12f, -14516.5f, -4650.25f)));
        Assert.That(pieces[2].Rotation.Z, Is.EqualTo(31.7f * MathF.PI / 180f).Within(1e-6f));
        Assert.That(pieces[3].Scale, Is.EqualTo(1.1f));
        Assert.That(pieces[4].Radius, Is.EqualTo(520f));
        Assert.That(disabled, Is.EqualTo(new[] { Fixture.Boulder }));
    }

    [Test]
    public void AnUntouchedPluginExportsTheSameFile()
    {
        var (text, notes) = Export(Seeded());
        Assert.That(text, Is.EqualTo(LayoutText.ReplaceLineEndings("\n")));
        Assert.That(notes, Is.Empty);
    }

    [Test]
    public void AMovedPieceChangesOnlyItsOwnLine()
    {
        var scratch = Seeded();
        var shed = Named(scratch, "PRGarageShed");
        shed.Placement!.Position = new P3Float(15200.4567f, -14516f, -4720f);
        shed.Placement.Rotation = new P3Float(0f, 0f, 45f * MathF.PI / 180f);
        var (text, notes) = Export(scratch);

        var expected = LayoutText.ReplaceLineEndings("\n").Replace(
            """{"name": "PRGarageShed", "base": "Skyrim.esm:0x0A1B2C", "label": "SFarmShed01", "pos": [15170, -14516, -4720], "rot": [0, 0, 31.7]}""",
            """{"name": "PRGarageShed", "base": "Skyrim.esm:0x0A1B2C", "label": "SFarmShed01", "pos": [15200.46, -14516, -4720], "rot": [0, 0, 45]}""");
        Assert.That(text, Is.EqualTo(expected));
        Assert.That(notes, Is.EqualTo(new[] { "PRGarageShed changed" }));
    }

    [Test]
    public void AddedRemovedAndDisabledPiecesExport()
    {
        var scratch = Seeded();
        Remove(scratch, "PRGarageWallBack");
        Remove(scratch, "PRGarageVanMarker");  // has a fixed id: kept
        var cell = scratch.Worldspaces.Single().SubCells.SelectMany(b => b.Items).SelectMany(s => s.Items).Single(c => c.Grid!.Point == new P2Int(3, -4));
        cell.Temporary.Add(Fixture.Placed(new FormKey(scratch.ModKey, 0x900), Fixture.Shed, 15000f, -14000f, -4700f, MathF.PI / 2));
        var named = Fixture.Placed(new FormKey(scratch.ModKey, 0x901), Fixture.Wall, 15010f, -14010f, -4710f, -MathF.PI / 2);
        named.EditorID = "PRGarageWallSide";
        cell.Temporary.Add(named);
        var copy = Fixture.Placed(new FormKey(scratch.ModKey, 0x902), Fixture.Wall, 15020f, -14020f, -4720f);
        copy.EditorID = "PRGarageShed";  // the CK copied the shed's Editor ID along
        cell.Temporary.Add(copy);
        // The boulder turned back on, the bush turned off (as the CK writes them: the whole vanilla reference).
        var boulder = cell.Temporary.Single(r => r.FormKey == Fixture.Boulder);
        boulder.MajorRecordFlagsRaw &= ~0x800;
        var bush = (PlacedObject)skyrim.Worldspaces.Single().SubCells.SelectMany(b => b.Items).SelectMany(s => s.Items)
            .SelectMany(c => c.Temporary).Single(r => r.FormKey == Fixture.Bush).DeepCopy();
        bush.MajorRecordFlagsRaw |= 0x800;
        cell.Temporary.Add(bush);

        var (text, notes) = Export(scratch);
        var layout = JsonNode.Parse(text)!.AsObject();
        var pieces = layout["pieces"]!.AsArray().Select(p => p!.AsObject()).ToList();
        Assert.That(pieces.Select(p => (string)p["name"]!), Is.EqualTo(new[]
            { "PRGarageVanMarker", "PRGarageBoard", "PRGarageShed", "PRGarageLamp", "PerkeleRimGarageSFarmShed0101", "PRGarageWallSide", "PerkeleRimGarageSkyrim0D0E0F01" }));
        Assert.That((string)pieces[0]["id"]!, Is.EqualTo("0x801"), "a fixed id survives even a removal");
        Assert.That(pieces[4].ToJsonString(), Is.EqualTo("""{"name":"PerkeleRimGarageSFarmShed0101","base":"Skyrim.esm:0x0A1B2C","label":"SFarmShed01","pos":[15000,-14000,-4700],"rot":[0,0,90]}"""));
        Assert.That(pieces[5]["rot"]!.ToJsonString(), Is.EqualTo("[0,0,270]"), "headings 0 to 360, as the CK shows them");
        Assert.That(layout["disable"]!.ToJsonString(), Is.EqualTo("""[{"master":"Skyrim.esm","ref":"0x0ABCDF"}]"""));
        Assert.That(notes, Does.Contain("PRGarageWallBack removed"));
        Assert.That(notes, Has.Some.StartsWith("warning: PRGarageVanMarker is missing"));
        Assert.That(notes, Has.Some.StartsWith("PRGarageShed is on two pieces"));
        Assert.That(notes, Has.Some.Contains("0x0ABCDE").And.Contains("didn't disable"), "a vanilla reference changed but on is not exported");
        Assert.That(notes, Does.Contain("Skyrim.esm:0x0ABCDE turned back on"));
        Assert.That(notes, Does.Contain("Skyrim.esm:0x0ABCDF disabled"));
    }

    [Test]
    public void ADeletedVanillaReferenceCountsAsDisabled()
    {
        var scratch = Seeded();
        var boulder = Refs(scratch).Single(r => r.FormKey == Fixture.Boulder);
        boulder.MajorRecordFlagsRaw = (boulder.MajorRecordFlagsRaw & ~0x800) | 0x20;
        var (text, notes) = Export(scratch);
        Assert.That(text, Is.EqualTo(LayoutText.ReplaceLineEndings("\n")));
        Assert.That(notes, Has.Some.Contains("deleted in the CK"));
    }

    [Test]
    public void TheBoardMovesButKeepsItsOwnBase()
    {
        var scratch = Seeded();
        var board = Named(scratch, "PRGarageBoard");
        board.Placement!.Position = new P3Float(14900f, -14140.48f, -4563f);
        var (text, notes) = Export(scratch);
        Assert.That(text, Does.Contain("""{"name": "PRGarageBoard", "base": "PerkeleRim.esp:0x000DFF", "label": "PerkeleRimGarageBoard", "id": "0xD01", "persistent": true, "pos": [14900, -14140.48, -4563], "rot": [0, 0, 301.7]}"""));
        Assert.That(notes, Is.EqualTo(new[] { "PRGarageBoard changed" }));
    }

    // The bay marker at heading 31.7 and a CommonShelf01 where each shelf of the Satsuma's slot map is.
    static (Layout Layout, FormKey Shelf) Bay()
    {
        var shelf = new FormKey(Fixture.Skyrim, 0x0B1A5E);
        var layout = new Layout();
        float heading = 31.7f;
        layout.Pieces.Add(new Layout.Piece { Name = "Bay", Base = "Skyrim.esm:0x000034", Id = "0xD00", Persistent = true, Pos = new[] { 14438.82f, -14558.06f, -4626f }, Rot = new[] { 0f, 0f, heading } });
        for (int i = 0; i < SatsumaBay.Shelves.Length; i++)
        {
            var s = SatsumaBay.Shelves[i];
            SatsumaBay.ToWorld(s.X, s.Y, 0f, 14438.82f, -14558.06f, -4626f, Layout.Rad(heading), out var x, out var y, out var z);
            layout.Pieces.Add(new Layout.Piece { Name = $"Shelf{i}", Base = Layout.FormRef(shelf), Pos = new[] { x, y, z }, Rot = new[] { 0f, 0f, heading } });
        }
        return (layout, shelf);
    }

    [Test]
    public void ShelvesWhereTheSlotMapHasThemPass()
    {
        var (layout, shelf) = Bay();
        Assert.That(LayoutExport.ShelfMismatches(layout, shelf), Is.Empty);
    }

    [Test]
    public void AMovedShelfIsNamedWithWhereItIsNow()
    {
        var (layout, shelf) = Bay();
        var moved = layout.Pieces.Single(p => p.Name == "Shelf1");
        var s = SatsumaBay.Shelves[1];
        SatsumaBay.ToWorld(s.X + 60f, s.Y, 0f, 14438.82f, -14558.06f, -4626f, Layout.Rad(31.7f), out var x, out var y, out _);
        moved.Pos = new[] { x, y, moved.Pos[2] };
        var problems = LayoutExport.ShelfMismatches(layout, shelf);
        Assert.That(problems, Has.Count.EqualTo(1));
        Assert.That(problems[0], Does.StartWith($"Satsuma shelf 1 ({s.Section}, bay {s.X:0},{s.Y:0})"));
        Assert.That(problems[0], Does.EndWith($"the nearest, Shelf1, is 60 away at bay {s.X + 60f:0},{s.Y:0}"));
    }

    [Test]
    public void APieceAddedInTheCkKeepsItsNameAndHandEditsOnTheNextExport()
    {
        var scratch = Seeded();
        GarageCell(scratch).Temporary.Add(Fixture.Placed(new FormKey(scratch.ModKey, 0x900), Fixture.Marker, 15000f, -14000f, -4700f));
        var names = new Dictionary<FormKey, string>();
        var (text, _) = Export(scratch, names);
        Assert.That(names.Values, Is.EqualTo(new[] { "PerkeleRimGarageSkyrim00003401" }));
        // Exported, then put on the shelf spots' list by hand; the CK (still open) saves another move.
        File.WriteAllText(LayoutPath, text.Replace(
            "\"name\": \"PerkeleRimGarageSkyrim00003401\", \"base\": \"Skyrim.esm:0x000034\",",
            "\"name\": \"PerkeleRimGarageSkyrim00003401\", \"base\": \"Skyrim.esm:0x000034\", \"list\": \"PerkeleRimShelfSpots\","));
        Named(scratch, "PRGarageShed").Placement!.Position = new P3Float(15180f, -14516f, -4720f);
        var (again, notes) = Export(scratch, names);
        Assert.That(again, Does.Contain("\"name\": \"PerkeleRimGarageSkyrim00003401\", \"base\": \"Skyrim.esm:0x000034\", \"list\": \"PerkeleRimShelfSpots\""));
        Assert.That(notes, Is.EqualTo(new[] { "PRGarageShed changed" }));
    }

    [Test]
    public void ANameGivenInTheCkWinsOverAMadeUpOne()
    {
        var scratch = Seeded();
        GarageCell(scratch).Temporary.Add(Fixture.Placed(new FormKey(scratch.ModKey, 0x900), Fixture.Shed, 15000f, -14000f, -4700f));
        var named = Fixture.Placed(new FormKey(scratch.ModKey, 0x901), Fixture.Shed, 15100f, -14000f, -4700f);
        named.EditorID = "PerkeleRimGarageSFarmShed0101";
        GarageCell(scratch).Temporary.Add(named);
        var (text, _) = Export(scratch);
        Assert.That(text, Does.Contain("\"name\": \"PerkeleRimGarageSFarmShed0101\", \"base\": \"Skyrim.esm:0x0A1B2C\", \"label\": \"SFarmShed01\", \"pos\": [15100,"));
        Assert.That(text, Does.Contain("\"name\": \"PerkeleRimGarageSFarmShed0102\", \"base\": \"Skyrim.esm:0x0A1B2C\", \"label\": \"SFarmShed01\", \"pos\": [15000,"));
    }

    [Test]
    public void ABaseFromAnotherPluginIsNotExported()
    {
        var scratch = Seeded();
        GarageCell(scratch).Temporary.Add(Fixture.Placed(new FormKey(scratch.ModKey, 0x900), new FormKey(scratch.ModKey, 0x950), 15000f, -14000f, -4700f));
        var shed = Named(scratch, "PRGarageShed");
        shed.Base = new FormLinkNullable<IPlaceableObjectGetter>(new FormKey(ModKey.FromFileName("Update.esm"), 0x001234));
        var (text, notes) = Export(scratch);
        Assert.That(text, Is.EqualTo(LayoutText.ReplaceLineEndings("\n")));
        Assert.That(notes, Has.Some.StartsWith("warning: PerkeleRimLayout.esp:0x000900").And.Contains("not exported"));
        Assert.That(notes, Has.Some.StartsWith("warning: PRGarageShed's base was changed to Update.esm:0x001234"));
    }

    [Test]
    public void ACopyKeepsItsNameOnTheNextExport()
    {
        var scratch = Seeded();
        var copy = Fixture.Placed(new FormKey(scratch.ModKey, 0x900), Fixture.Shed, 15020f, -14020f, -4720f);
        copy.EditorID = "PRGarageShed";  // the CK copied the shed's Editor ID along
        GarageCell(scratch).Temporary.Add(copy);
        var names = new Dictionary<FormKey, string>();
        var (text, _) = Export(scratch, names);
        Assert.That(names.Values, Is.EqualTo(new[] { "PerkeleRimGarageSFarmShed0101" }));
        File.WriteAllText(LayoutPath, text);
        Named(scratch, "PRGarageWallBack").Placement!.Position = new P3Float(14990.4f, -14650.6f, -4700f);
        var (again, notes) = Export(scratch, names);
        Assert.That(notes, Is.EqualTo(new[] { "PRGarageWallBack changed" }));
        Assert.That(again.IndexOf("PerkeleRimGarageSFarmShed0101"), Is.GreaterThan(again.IndexOf("PRGarageLamp")), "stays where it was added");
    }
}
