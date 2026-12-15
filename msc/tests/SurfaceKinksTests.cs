using System;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SurfaceKinksTests
    {
        // A strip of cells along x, 1 m square, each cell two triangles; height(x) gives each corner's y.
        static void Strip(SurfaceKinks k, int cells, Func<float, float> height, int group = 0, float x0 = 0f)
        {
            for (int i = 0; i < cells; i++)
            {
                float xa = x0 + i, xb = x0 + i + 1;
                var a = new Vec3(xa, height(xa), 0f);
                var b = new Vec3(xb, height(xb), 0f);
                var c = new Vec3(xb, height(xb), 1f);
                var d = new Vec3(xa, height(xa), 1f);
                k.Add(a, b, c, group);
                k.Add(a, c, d, group);
            }
        }

        [Test]
        public void AFlatPlaneHasNoKinks()
        {
            var k = new SurfaceKinks();
            Strip(k, 4, x => 0f);
            var r = k.Measure();
            Assert.That(r.Triangles, Is.EqualTo(8));
            Assert.That(r.Kinks.Length, Is.EqualTo(7), "4 diagonals and 3 cell borders");
            Assert.That(SurfaceKinks.Percentile(r.Kinks, 100f), Is.LessThan(0.01f));
            Assert.That(r.Open, Is.EqualTo(10));
            Assert.That(r.Seams, Is.Empty);
        }

        [Test]
        public void ASlopeChangeIsTheAngleBetweenTheTwoSides()
        {
            var k = new SurfaceKinks();
            float up = (float)Math.Tan(2.0 * Math.PI / 180.0);
            Strip(k, 4, x => x <= 2f ? 0f : (x - 2f) * up);
            var r = k.Measure();
            Assert.That(SurfaceKinks.Percentile(r.Kinks, 100f), Is.EqualTo(2f).Within(0.01f));
            Assert.That(SurfaceKinks.ShareOver(r.Kinks, 1f), Is.EqualTo(100f / 7f).Within(0.01f), "one edge of seven");
        }

        [Test]
        public void TwoMeshesMeetAtWeldedCornersAndTheirStepIsMeasured()
        {
            var k = new SurfaceKinks();
            Strip(k, 2, x => 0f, group: 0);
            Strip(k, 2, x => 0f, group: 1, x0: 2f);
            var welded = k.Measure();
            Assert.That(welded.Kinks.Length, Is.EqualTo(7), "the border between the meshes is shared");
            Assert.That(welded.Seams.Length, Is.EqualTo(2));
            Assert.That(SurfaceKinks.Percentile(welded.Seams, 100f), Is.EqualTo(0f));

            var stepped = new SurfaceKinks();
            Strip(stepped, 2, x => 0f, group: 0);
            Strip(stepped, 2, x => 0.03f, group: 1, x0: 2f);
            var s = stepped.Measure();
            Assert.That(s.Kinks.Length, Is.EqualTo(6), "a 3 cm step leaves the border open on both sides");
            Assert.That(SurfaceKinks.Percentile(s.Seams, 100f), Is.EqualTo(0.03f).Within(0.0001f));
            Assert.That(SurfaceKinks.Text(s), Does.Contain("over 1 cm 100.0%"));
        }

        [Test]
        public void WallsAndEitherWindingAreHandled()
        {
            var k = new SurfaceKinks();
            Assert.That(k.Add(new Vec3(0f, 0f, 0f), new Vec3(1f, 0f, 0f), new Vec3(0f, 1f, 0f), 0), Is.False, "a wall");
            Assert.That(k.Add(new Vec3(0f, 0f, 0f), new Vec3(0f, 0f, 1f), new Vec3(1f, 0f, 0f), 0), Is.True);
            Assert.That(k.Add(new Vec3(0f, 0f, 0f), new Vec3(1f, 0f, 0f), new Vec3(0f, 0f, 1f), 0), Is.True);
        }
    }
}
