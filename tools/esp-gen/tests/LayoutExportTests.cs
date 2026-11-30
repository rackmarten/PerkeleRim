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

    (string Text, List<string> Notes) Export(SkyrimMod scratch)
    {
        ScratchPlugin.Write(scratch, PluginPath);
        var cache = skyrim.ToImmutableLinkCache();
        var notes = new List<string>();
        var read = PlacedReader.ReadFile(PluginPath, notes);
        var layout = LayoutExport.Export(Layout.Load(LayoutPath), read, k => cache.TryResolve<ISkyrimMajorRecordGetter>(k, out var r) ? r.EditorID : null, notes);
        return (layout.ToText(), notes);
    }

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
        Assert.That(notes, Has.Some.StartsWith("PRGarageVanMarker is missing"));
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
}
