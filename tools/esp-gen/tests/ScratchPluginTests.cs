using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using Noggog;
using NUnit.Framework;

namespace PerkeleRim.EspGen.Tests;

public class ScratchPluginTests
{
    string dir = "";

    [SetUp]
    public void MakeDir() => Directory.CreateDirectory(dir = Path.Combine(Path.GetTempPath(), "espgen-tests-" + Guid.NewGuid().ToString("N")));

    [TearDown]
    public void RemoveDir() => Directory.Delete(dir, true);

    [Test]
    public void ReadsBackWhatItSeeds()
    {
        var pieces = new[]
        {
            new SeedPiece("spawn", Fixture.Marker, new P3Float(15790f, -14130f, -4700f), new P3Float(0f, 0f, 3.6f), Persistent: true),
            new SeedPiece("shed", Fixture.Shed, new P3Float(15170f, -14516f, -4720f), new P3Float(0f, 0f, 5.27f)),
            new SeedPiece("wall-east", Fixture.Wall, new P3Float(16400.5f, -14600.25f, -4790f), new P3Float(0.1f, -0.2f, 1.5f), 1.25f),
        };
        var path = Path.Combine(dir, ScratchPlugin.FileName);
        ScratchPlugin.Write(ScratchPlugin.Build(Fixture.FakeSkyrim(), pieces, new[] { Fixture.Boulder }), path);

        var warnings = new List<string>();
        var read = PlacedReader.ReadFile(path, warnings);
        Assert.That(warnings, Is.Empty);
        Assert.That(read.Where(p => p.IsNew).Select(p => p.EditorId), Is.EqualTo(new[] { "spawn", "shed", "wall-east" }));
        for (int i = 0; i < pieces.Length; i++)
        {
            Assert.That(read[i].Base, Is.EqualTo(pieces[i].Base));
            Assert.That(read[i].Position, Is.EqualTo(pieces[i].Position));
            Assert.That(read[i].Rotation, Is.EqualTo(pieces[i].Rotation));
            Assert.That(read[i].Scale, Is.EqualTo(pieces[i].Scale));
            Assert.That(read[i].Persistent, Is.EqualTo(pieces[i].Persistent));
        }
        Assert.That(read[1].Cell, Is.EqualTo(new P2Int(3, -4)));
        Assert.That(read[2].Cell, Is.EqualTo(new P2Int(4, -4)), "each piece in the cell it stands in");

        var boulder = read.Single(p => !p.IsNew);
        Assert.That(boulder.Ref, Is.EqualTo(Fixture.Boulder));
        Assert.That(boulder.Disabled, Is.True);
        Assert.That(boulder.Position, Is.EqualTo(new P3Float(15300f, -14400f, -4750f)), "the vanilla reference as it was");
    }

    [Test]
    public void OnlySkyrimIsItsMaster()
    {
        var path = Path.Combine(dir, ScratchPlugin.FileName);
        ScratchPlugin.Write(ScratchPlugin.Build(Fixture.FakeSkyrim(), new[] { new SeedPiece("shed", Fixture.Shed, new P3Float(15170f, -14516f, 0f), default) }, Array.Empty<FormKey>()), path);
        using var mod = SkyrimMod.CreateFromBinaryOverlay(path, SkyrimRelease.SkyrimSE);
        Assert.That(mod.ModHeader.MasterReferences.Select(m => m.Master), Is.EqualTo(new[] { Fixture.Skyrim }));
    }
}
