using System.Linq;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class ParkSpotTests
    {
        static readonly Vec3 GifuCall = new Vec3(0f, 0f, 8f);
        const float GifuHalfWidth = 1.3f, GifuHalfLength = 4.6f;

        static bool Same(Vec3 a, float x, float z) => System.Math.Abs(a.x - x) < 1e-3f && System.Math.Abs(a.z - z) < 1e-3f;

        [Test]
        public void TriesTheOldFourFirst()
        {
            var ahead = ParkSpot.Offsets(GifuCall, GifuHalfWidth, GifuHalfLength);
            Assert.That(Same(ahead[0], 0f, 8f));
            Assert.That(Same(ahead[1], 0f, 11f));
            Assert.That(Same(ahead[2], 3f, 8f));
            Assert.That(Same(ahead[3], -3f, 8f));

            var van = ParkSpot.Offsets(new Vec3(3.5f, 0f, 2f), 1f, 2.3f);
            Assert.That(Same(van[0], 3.5f, 2f));
            Assert.That(Same(van[1], 3.5f, 6f));
            Assert.That(Same(van[2], 3.5f, -2f));
            Assert.That(Same(van[3], 6.5f, 2f));
        }

        [Test]
        public void KeepsTheMopedsOwnSpotNextToThePlayer()
        {
            // The moped parks 2.5 m ahead, its van-sized footprint over the player's feet: that one stays.
            var moped = ParkSpot.Offsets(new Vec3(0f, 0f, 2.5f), 1f, 2.3f);
            Assert.That(Same(moped[0], 0f, 2.5f));
        }

        [Test]
        public void GoesOnToRingsWhenTheFirstFourAreUneven()
        {
            var tried = ParkSpot.Offsets(GifuCall, GifuHalfWidth, GifuHalfLength);
            Assert.That(tried.Count, Is.GreaterThan(10));
        }

        [Test]
        public void ACalledVehicleNeverGoesBehindThePlayer()
        {
            foreach (var o in ParkSpot.Offsets(GifuCall, GifuHalfWidth, GifuHalfLength))
                Assert.That(o.z, Is.GreaterThan(0f));
        }

        [Test]
        public void AVehicleParkedToTheSideStaysOnItsSide()
        {
            foreach (var o in ParkSpot.Offsets(new Vec3(3.5f, 0f, 2f), 1f, 2.3f))
                Assert.That(o.x, Is.GreaterThan(0f));
            foreach (var o in ParkSpot.Offsets(new Vec3(-3.5f, 0f, 2f), 1f, 2.3f))
                Assert.That(o.x, Is.LessThan(0f));
        }

        [Test]
        public void RingSpotsKeepTheFootprintOffThePlayer()
        {
            var tried = ParkSpot.Offsets(GifuCall, GifuHalfWidth, GifuHalfLength);
            foreach (var o in tried.Skip(4))
                Assert.That(ParkSpot.Covers(o, GifuHalfWidth, GifuHalfLength), Is.False, $"{o.x},{o.z}");
        }

        [Test]
        public void NoSpotIsTriedTwice()
        {
            var tried = ParkSpot.Offsets(GifuCall, GifuHalfWidth, GifuHalfLength);
            for (int i = 0; i < tried.Count; i++)
                for (int j = i + 1; j < tried.Count; j++)
                    Assert.That(Same(tried[i], tried[j].x, tried[j].z), Is.False);
        }

        [Test]
        public void SetsItDownOverTheHighestGround()
        {
            Assert.That(ParkSpot.Highest(new float?[] { 875.3f, null, 877.1f, 874.0f }), Is.EqualTo(877.1f));
            Assert.That(ParkSpot.Highest(new float?[] { null, null }), Is.Null);
        }

        [Test]
        public void LooksAlongTheWholeLengthNoMoreThanASphereApart()
        {
            foreach (var half in new[] { GifuHalfLength, 2.3f, 0.4f })
            {
                var along = ParkSpot.Along(half, 0.5f);
                float end = System.Math.Max(0f, half - 0.5f);
                Assert.That(along.First(), Is.EqualTo(-end).Within(1e-4f), $"{half}");
                Assert.That(along.Last(), Is.EqualTo(end).Within(1e-4f), $"{half}");
                for (int i = 1; i < along.Count; i++)
                    Assert.That(along[i] - along[i - 1], Is.LessThanOrEqualTo(1f + 1e-4f), $"{half}");
            }
            Assert.That(ParkSpot.Along(GifuHalfLength, 0.5f).Count, Is.EqualTo(10));
        }
    }
}
