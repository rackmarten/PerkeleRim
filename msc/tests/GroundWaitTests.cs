using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class GroundWaitTests
    {
        [Test]
        public void HeldWithoutGroundUnderItsMiddle()
        {
            Assert.That(GroundWait.Hold(false, false, false), Is.True);
            Assert.That(GroundWait.Hold(false, false, true), Is.True);
            Assert.That(GroundWait.Hold(true, false, true), Is.True);
        }

        [Test]
        public void HeldUntilTheChunksUnderEveryWheelHaveCome()
        {
            // The playtest: the Satsuma over its pit across a chunk border, the player driving back to it. The chunk
            // with its middle came first and it was let go on half a floor: it tipped into the pit, onto its roof.
            Assert.That(GroundWait.Hold(false, true, false), Is.True);
            Assert.That(GroundWait.Hold(false, true, true), Is.False);
        }

        [Test]
        public void ADrivenVehicleGoesByItsMiddle()
        {
            Assert.That(GroundWait.Hold(true, true, false), Is.False);
            Assert.That(GroundWait.Hold(true, true, true), Is.False);
        }
    }
}
