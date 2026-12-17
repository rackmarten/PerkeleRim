using NUnit.Framework;

namespace PerkeleRim.EspGen.Tests;

public class PlacedReaderTests
{
    string dir = "";

    [SetUp]
    public void MakeDir() => Directory.CreateDirectory(dir = Path.Combine(Path.GetTempPath(), "espgen-tests-" + Guid.NewGuid().ToString("N")));

    [TearDown]
    public void RemoveDir() => Directory.Delete(dir, true);

    [Test]
    public void ReadsEveryObjectWithItsBaseAndPlacement()
    {
        var warnings = new List<string>();
        var pieces = PlacedReader.ReadFile(Fixture.Write(dir), warnings);

        Assert.That(pieces.Select(p => PlacedReader.Name(p.Ref)), Is.EqualTo(new[]
        {
            "PerkeleRimLayout.esp:0x000800", "PerkeleRimLayout.esp:0x000801", "PerkeleRimLayout.esp:0x000802",
            "PerkeleRimLayout.esp:0x000803", "Skyrim.esm:0x0ABCDE",
        }));

        var spawn = pieces[0];
        Assert.That(spawn.EditorId, Is.EqualTo("PerkeleRimGarageSpawnMarker"));
        Assert.That(spawn.IsNew && spawn.Persistent && spawn.Cell == null, Is.True);
        Assert.That(spawn.Base, Is.EqualTo(Fixture.Marker));

        var wall = pieces[3];
        Assert.That(wall.Base, Is.EqualTo(Fixture.Wall));
        Assert.That(wall.Position.X, Is.EqualTo(15000.5f));
        Assert.That(wall.Position.Y, Is.EqualTo(-14600.25f));
        Assert.That(wall.Rotation.Z, Is.EqualTo(1.5f));
        Assert.That(wall.Scale, Is.EqualTo(1.25f));
        Assert.That(wall.Cell!.Value.X, Is.EqualTo(3));
        Assert.That(wall.Cell!.Value.Y, Is.EqualTo(-4));
        Assert.That(pieces[1].Scale, Is.EqualTo(1f), "no scale is 1");
    }

    [Test]
    public void AVanillaReferenceTurnedOffIsAnOverride()
    {
        var boulder = PlacedReader.ReadFile(Fixture.Write(dir), new List<string>()).Single(p => !p.IsNew);
        Assert.That(boulder.Ref, Is.EqualTo(Fixture.Boulder));
        Assert.That(boulder.Disabled, Is.True);
        Assert.That(boulder.Deleted, Is.False);
    }

    [Test]
    public void SkipsWhatIsNotAnObjectAndSaysSo()
    {
        var warnings = new List<string>();
        PlacedReader.ReadFile(Fixture.Write(dir), warnings);
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.Contain("PlacedNpc"));
    }

    [Test]
    public void NearKeepsOnlyWhatIsAround()
    {
        var pieces = PlacedReader.ReadFile(Fixture.Write(dir), new List<string>(), near: (15170f, -14516f), radius: 2000f);
        Assert.That(pieces.Select(p => p.Ref.ID), Has.No.Member(0x802u));
        Assert.That(pieces, Has.Count.EqualTo(4));
    }

    [Test]
    public void AnotherWorldspaceIsAnError()
    {
        Assert.Throws<InvalidOperationException>(() => PlacedReader.ReadFile(Fixture.Write(dir), new List<string>(), worldspace: "DLC2SolstheimWorld"));
    }
}
