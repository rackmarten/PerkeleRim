using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class ItemReachTests
    {
        [Test]
        public void AnyItemIsPickedUpFromTheUsualReach()
        {
            Assert.That(ItemReach.Reaches(false, 14f * 14f), Is.True);
            Assert.That(ItemReach.Reaches(false, 16f * 16f), Is.False);
        }

        [Test]
        public void BayPiecesAreAlsoPickedUpAcrossTheWholeHall()
        {
            // The playtest: Kumpo at the garage's door, the far shelves 17 to 20 m away, their parts missing after a load.
            Assert.That(ItemReach.Reaches(true, 20f * 20f), Is.True);
            Assert.That(ItemReach.Reaches(true, 49f * 49f), Is.True);
            Assert.That(ItemReach.Reaches(true, 51f * 51f), Is.False);
        }

        [Test]
        public void TheFarthestReachIsWhereItemsAreLetGo()
        {
            // A picked-up piece mustn't be let go again at once, nor picked up and dropped in turns.
            Assert.That(ItemReach.Radius(true), Is.EqualTo(ItemReach.Bay));
            Assert.That(ItemReach.Bay, Is.GreaterThan(ItemReach.Near));
        }

        [Test]
        public void WhatIsNearKumpoComesFirstBayPiece()
        {
            // A beer case's bottles, or a part in his hands, right by Kumpo: ahead of a part on a far shelf.
            Assert.That(ItemReach.Compare(false, 4f, true, 400f), Is.LessThan(0));
            Assert.That(ItemReach.Compare(true, 400f, false, 4f), Is.GreaterThan(0));
        }

        [Test]
        public void FarBayPiecesComeBeforeFarOtherItemsSoTheCapacityLeavesNoShelfEmpty()
        {
            Assert.That(ItemReach.Compare(true, 900f, false, 400f), Is.LessThan(0));
            Assert.That(ItemReach.Compare(false, 400f, true, 900f), Is.GreaterThan(0));
        }

        [Test]
        public void WithinTheirGroupTheClosestComeFirst()
        {
            Assert.That(ItemReach.Compare(true, 4f, true, 400f), Is.LessThan(0));
            Assert.That(ItemReach.Compare(false, 400f, false, 100f), Is.GreaterThan(0));
            Assert.That(ItemReach.Compare(false, 9f, false, 9f), Is.EqualTo(0));
        }

        [Test]
        public void TheHallFitsInTheBayReach()
        {
            // Kumpo anywhere in the hall (the diagonal of its floor, SatsumaBay.FloorHalfX by FloorHalfY, 70 units a meter)
            // has every shelf within reach.
            float diagonal = (float)System.Math.Sqrt(2 * SatsumaBay.FloorHalfX * 2 * SatsumaBay.FloorHalfX +
                                                     2 * SatsumaBay.FloorHalfY * 2 * SatsumaBay.FloorHalfY) / 70f;
            Assert.That(diagonal, Is.LessThan(ItemReach.Bay));
            Assert.That(diagonal, Is.GreaterThan(ItemReach.Near));
        }
    }
}
