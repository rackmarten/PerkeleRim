using NUnit.Framework;

namespace PerkeleRim.EspGen.Tests;

// The garage site as tools/esp-gen/layout/garage.json has it: its floor tiles overlap their neighbours, so MSC's collision
// island (which leaves out the skin Havok puts round each tile) has no crack at a seam for a wheel to drop into.
public class GarageLayoutTests
{
    const float MinOverlap = 2f;  // the cracks measured about 1 wide
    const float MaxKink = 4.5f * MathF.PI / 180f;  // the ramp's foot eases onto the road under about 4 degrees a kink

    // Slope: radians from level, from its rotation (applied about Z, then Y, then X: its up's height is cos X cos Y).
    sealed record Tile(string Name, float X, float Y, float Z, float Scale, bool Flat, float Slope);

    static List<Tile> FloorTiles()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "tools/esp-gen/layout/garage.json"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "garage.json not found above the test's folder");
        var layout = Layout.Load(Path.Combine(dir!.FullName, "tools/esp-gen/layout/garage.json"));
        var bay = layout.Pieces.Single(p => p.Id == "0xD00");
        float h = Layout.Rad(bay.Rot[2]), s = MathF.Sin(h), c = MathF.Cos(h);
        // Skyrim world to the bay's frame (msc/src/Link/SatsumaBay.cs ToWorld, inverted).
        return layout.Pieces.Where(p => p.Label == SatsumaBay.FloorPiece).Select(p =>
        {
            float dx = p.Pos[0] - bay.Pos[0], dy = p.Pos[1] - bay.Pos[1];
            float slope = MathF.Acos(Math.Clamp(MathF.Cos(Layout.Rad(p.Rot[0])) * MathF.Cos(Layout.Rad(p.Rot[1])), -1f, 1f));
            return new Tile(p.Name, dx * s + dy * c, -dx * c + dy * s, p.Pos[2] - bay.Pos[2], p.Scale ?? 1f, p.Rot[0] == 0f && p.Rot[1] == 0f, slope);
        }).ToList();
    }

    [Test]
    public void EveryFloorTileIsScaledToOverlap()
    {
        foreach (var t in FloorTiles())
            Assert.That(t.Scale, Is.GreaterThanOrEqualTo(SatsumaBay.FloorTileScale), $"{t.Name} at bay {t.X:0},{t.Y:0}");
    }

    [Test]
    public void FlatTilesOverlapTheirNeighboursAtEverySeam()
    {
        var flat = FloorTiles().Where(t => t.Flat).ToList();
        int seams = 0;
        foreach (var a in flat)
        foreach (var b in flat)
        {
            if (string.CompareOrdinal(a.Name, b.Name) >= 0 || MathF.Abs(a.Z - b.Z) > 0.5f) continue;
            float dx = MathF.Abs(a.X - b.X), dy = MathF.Abs(a.Y - b.Y);
            float apart = dy < 1f ? dx : dx < 1f ? dy : -1f;  // side by side along X or along Y
            if (MathF.Abs(apart - SatsumaBay.Tile) > 16f) continue;  // neighbours, not across a lane strip
            seams++;
            float overlap = SatsumaBay.Tile * (a.Scale + b.Scale) / 2f - apart;
            Assert.That(overlap, Is.GreaterThanOrEqualTo(MinOverlap), $"{a.Name} and {b.Name} at bay {a.X:0},{a.Y:0} and {b.X:0},{b.Y:0}");
        }
        Assert.That(seams, Is.GreaterThanOrEqualTo(30), "the hall's floor has its seams (32 now)");
    }

    [Test]
    public void EachRampsTilesLieInOnePlaneEaseAtTheFootOverlapEndToEndAndReachOverTheFloorsEdge()
    {
        var tiles = FloorTiles();
        foreach (var lane in SatsumaBay.PitY)
        {
            var ramp = tiles.Where(t => !t.Flat && MathF.Abs(t.Y - lane) < 1f).OrderBy(t => t.X).ToList();
            Assert.That(ramp, Has.Count.GreaterThan(2), $"the ramp into the lane at {lane}");
            // One plane down to the last tile: a tile set lower than the one before it leaves a step down at that one's end.
            float ux = ramp[1].X - ramp[0].X, uz = ramp[1].Z - ramp[0].Z, ul = MathF.Sqrt(ux * ux + uz * uz);
            foreach (var t in ramp.Skip(2).SkipLast(1))
                Assert.That(MathF.Abs(((t.X - ramp[0].X) * uz - (t.Z - ramp[0].Z) * ux) / ul), Is.LessThan(0.25f), $"{t.Name} off the deck's plane");
            // The last tile may lie gentler (easing onto the road), hinged on the one before it: no step there, and
            // under MaxKink change of grade.
            float pitch = MathF.Atan2(-uz, ux);
            var prev = ramp[^2];
            var last = ramp[^1];
            float hx = prev.X + SatsumaBay.Tile / 2f * MathF.Cos(pitch), hz = prev.Z - SatsumaBay.Tile / 2f * MathF.Sin(pitch);
            float pitch2 = last.Slope;
            Assert.That(last.X - SatsumaBay.Tile / 2f * MathF.Cos(pitch2), Is.EqualTo(hx).Within(0.25f), $"{last.Name} starts at {prev.Name}'s end");
            Assert.That(last.Z + SatsumaBay.Tile / 2f * MathF.Sin(pitch2), Is.EqualTo(hz).Within(0.25f), $"{last.Name} meets {prev.Name} at the hinge, no step");
            Assert.That(pitch - pitch2, Is.InRange(-0.002f, MaxKink), $"{last.Name}'s change of grade from the deck");
            for (int i = 1; i < ramp.Count; i++)
            {
                float d = MathF.Sqrt((ramp[i].X - ramp[i - 1].X) * (ramp[i].X - ramp[i - 1].X) + (ramp[i].Z - ramp[i - 1].Z) * (ramp[i].Z - ramp[i - 1].Z));
                float overlap = SatsumaBay.Tile * (ramp[i].Scale + ramp[i - 1].Scale) / 2f - d;
                Assert.That(overlap, Is.GreaterThanOrEqualTo(MinOverlap), $"{ramp[i - 1].Name} and {ramp[i].Name}");
            }
            // Its top tile's upper end against the floor's front row in that lane's wheel tracks.
            float slope = MathF.Atan2(ramp[0].Z - ramp[1].Z, ramp[1].X - ramp[0].X);
            float top = ramp[0].X - SatsumaBay.Tile * ramp[0].Scale / 2f * MathF.Cos(slope);
            var front = tiles.Where(t => t.Flat && MathF.Abs(MathF.Abs(t.Y - lane) - (SatsumaBay.PitHalfWidth + SatsumaBay.Tile / 2f)) < 1f).Max(t => t.X + SatsumaBay.Tile * t.Scale / 2f);
            Assert.That(front - top, Is.GreaterThanOrEqualTo(MinOverlap), $"the ramp into the lane at {lane} meets the floor's edge");
        }
    }
}
