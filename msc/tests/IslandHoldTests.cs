using System.Collections.Generic;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class IslandHoldTests
    {
        static KeyValuePair<int, int> Chunk(int x, int y) => new KeyValuePair<int, int>(x, y);

        [Test]
        public void HeldWithoutGroundUnderItsMiddle()
        {
            Assert.That(IslandHold.Hold(false, false, false), Is.True);
            Assert.That(IslandHold.Hold(false, false, true), Is.True);
            Assert.That(IslandHold.Hold(true, false, true), Is.True);
        }

        [Test]
        public void HeldUntilEveryChunkAroundItHasCome()
        {
            Assert.That(IslandHold.Hold(false, true, false), Is.True);
            Assert.That(IslandHold.Hold(false, true, true), Is.False);
        }

        [Test]
        public void ADrivenVehicleGoesByItsMiddle()
        {
            Assert.That(IslandHold.Hold(true, true, false), Is.False);
        }

        [Test]
        public void TheSatsumaOverItsPitWaitsForBothChunksOfTheBorder()
        {
            // The playtest: over the pit at Skyrim (14229, -15787), 107 units west of the border at x 14336. Its middle
            // and wheels are all in chunk (6,-8), but the floor of (7,-8) reaches over the border and came 6 s first:
            // let go on it, the car tipped into the pit. It waits for (7,-8) too.
            var around = IslandHold.Around(14229f, -15787f, 1f, 2.3f);
            Assert.That(around, Is.EquivalentTo(new[] { Chunk(6, -8), Chunk(7, -8) }));
        }

        [Test]
        public void FarFromABorderItWaitsForItsOwnChunk()
        {
            Assert.That(IslandHold.Around(1024f, 1024f, 1f, 2.3f), Is.EquivalentTo(new[] { Chunk(0, 0) }));
        }

        [Test]
        public void AtACornerItWaitsForAllFour()
        {
            Assert.That(IslandHold.Around(0f, 0f, 1f, 2.3f),
                Is.EquivalentTo(new[] { Chunk(-1, -1), Chunk(0, -1), Chunk(-1, 0), Chunk(0, 0) }));
        }

        [Test]
        public void TheGifusLengthReachesFurther()
        {
            // 8.78 m around its origin (half 1.3 by 4.6, plus the margin): 615 units. 600 units from a border, a van
            // (6.5 m: 456 units) waits for its own chunk only, the Gifu for the next one too.
            Assert.That(IslandHold.Around(600f, 1024f, 1f, 2.3f), Is.EquivalentTo(new[] { Chunk(0, 0) }));
            Assert.That(IslandHold.Around(600f, 1024f, 1.3f, 4.6f), Is.EquivalentTo(new[] { Chunk(-1, 0), Chunk(0, 0) }));
        }

        [Test]
        public void AllThereOnlyWithEveryChunkAround()
        {
            // The Satsuma over its pit: (6,-8) with its middle, (7,-8) across the border, as the playtest had them.
            var have = new HashSet<KeyValuePair<int, int>> { Chunk(7, -8) };
            System.Func<int, int, bool> has = (x, y) => have.Contains(Chunk(x, y));
            Assert.That(IslandHold.AllThere(0, 14229f, -15787f, 1f, 2.3f, has), Is.False);
            have.Clear();
            have.Add(Chunk(6, -8));
            Assert.That(IslandHold.AllThere(0, 14229f, -15787f, 1f, 2.3f, has), Is.False);
            have.Add(Chunk(7, -8));
            Assert.That(IslandHold.AllThere(0, 14229f, -15787f, 1f, 2.3f, has), Is.True);
        }

        [Test]
        public void AnInteriorNeverWaitsForChunks()
        {
            Assert.That(IslandHold.AllThere(0x00015207, -1301f, -1273f, 1f, 2.3f, (x, y) => false), Is.True);
            Assert.That(IslandHold.AllThere(0, -1301f, -1273f, 1f, 2.3f, (x, y) => false), Is.False);
        }
    }
}
