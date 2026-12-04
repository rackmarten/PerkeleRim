using System.Collections.Generic;
using NUnit.Framework;
using PerkeleRim.Protocol;

namespace PerkeleRim.Tests
{
    public class DashPathTests
    {
        const float Size = Wire.CollisionChunkUnits;

        static System.Func<long, bool> Built(params (int x, int y)[] chunks)
        {
            var set = new HashSet<long>();
            foreach (var c in chunks) set.Add(CollisionChunk.KeyOf(c.x, c.y));
            return set.Contains;
        }

        [Test]
        public void AllBuiltGoesTheWholeWay()
        {
            var built = Built((0, 0), (1, 0), (2, 0));
            Assert.That(DashPath.Clear(100f, 100f, 1f, 0f, 2.5f * Size, built), Is.EqualTo(2.5f * Size));
        }

        [Test]
        public void AllBuiltGivesTheWholeDashInMetres()
        {
            // The chunks around the start built: every length a dash or a step asks for comes back
            // whole, never a hair short (the round trip through units lost an ulp).
            var built = Built((-1, -1), (0, -1), (1, -1), (-1, 0), (0, 0), (1, 0), (-1, 1), (0, 1), (1, 1));
            foreach (float m in new[] { 0.5f, 1f, 1.0000001f, 15.5f, 23.5f, 30.5f, 0.37f, 12.3456f })
            {
                float clear;
                Assert.That(DashPath.Metres(1024f, 1024f, 0.6f, 0.8f, m, built, out clear), Is.True, $"{m} m");
                Assert.That(clear, Is.EqualTo(m), $"{m} m");
            }
        }

        [Test]
        public void MetresStopAtTheEdge()
        {
            var built = Built((0, 0));
            float edge = (Size - 100f) * (float)Coords.MetersPerUnit, clear;
            Assert.That(DashPath.Metres(100f, 100f, 1f, 0f, 30f, built, out clear), Is.False);
            Assert.That(clear, Is.EqualTo(edge).Within(1e-3f));
            Assert.That(DashPath.Metres(100f, 100f, 1f, 0f, 30f, Built(), out clear), Is.False);
            Assert.That(clear, Is.EqualTo(0f));
        }

        [Test]
        public void StopsAtTheFirstChunkNotBuilt()
        {
            var built = Built((0, 0), (2, 0));
            Assert.That(DashPath.Clear(100f, 100f, 1f, 0f, 2.5f * Size, built), Is.EqualTo(Size - 100f).Within(0.01f));
        }

        [Test]
        public void NothingUnderTheStartIsNowhere()
        {
            Assert.That(DashPath.Clear(100f, 100f, 1f, 0f, 1000f, Built((1, 0))), Is.EqualTo(0f));
        }

        [Test]
        public void ShortOfTheBorderNeedsNoNeighbour()
        {
            Assert.That(DashPath.Clear(100f, 100f, 1f, 0f, Size - 200f, Built((0, 0))), Is.EqualTo(Size - 200f));
        }

        [Test]
        public void NegativeDirectionsAndCoordinates()
        {
            // From (-100, -100), in chunk (-1, -1), heading west into (-2, -1).
            var built = Built((-1, -1));
            Assert.That(DashPath.Clear(-100f, -100f, -1f, 0f, Size, built), Is.EqualTo(Size - 100f).Within(0.01f));
            built = Built((-1, -1), (-2, -1));
            Assert.That(DashPath.Clear(-100f, -100f, -1f, 0f, Size, built), Is.EqualTo(Size));
        }

        [Test]
        public void DiagonalCrossesBothNeighboursItTouches()
        {
            // South-east from near the chunk's south-east corner: first into the chunk south (y - 1),
            // then east of that.
            float d = 0.70710678f;
            var from = (x: Size - 300f, y: 100f);
            // Line reaches y = 0 at 100/d, x border at 300/d: (0,0) -> (0,-1) -> (1,-1).
            var all = Built((0, 0), (0, -1), (1, -1));
            Assert.That(DashPath.Clear(from.x, from.y, d, -d, 1000f, all), Is.EqualTo(1000f));
            var noSouth = Built((0, 0), (1, -1));
            Assert.That(DashPath.Clear(from.x, from.y, d, -d, 1000f, noSouth), Is.EqualTo(100f / d).Within(0.1f));
            var noCorner = Built((0, 0), (0, -1));
            Assert.That(DashPath.Clear(from.x, from.y, d, -d, 1000f, noCorner), Is.EqualTo(300f / d).Within(0.1f));
        }

        [Test]
        public void ThroughACornerTakesTheDiagonalChunk()
        {
            float d = 0.70710678f;
            // From (Size - 100, Size - 100) north-east: through the corner straight into (1, 1).
            Assert.That(DashPath.Clear(Size - 100f, Size - 100f, d, d, 1000f, Built((0, 0), (1, 1))), Is.EqualTo(1000f));
            Assert.That(DashPath.Clear(Size - 100f, Size - 100f, d, d, 1000f, Built((0, 0))), Is.EqualTo(100f / d).Within(0.1f));
        }
    }
}
